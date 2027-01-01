using System.ComponentModel;
using System.Runtime.CompilerServices;
using CicloCAD.Geometry;
using Microsoft.Data.Sqlite;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace CicloCAD.IO;

/// <summary>Come si disegna un livello nel 3D: lo decide l'altezza (fino a 50 cm marciapiede, fino a 3 m muretto, oltre edificio).</summary>
public enum Look3D { None, Slab, Wall, Building, Trees }

/// <summary>Poligono (con eventuali buchi) in coordinate locali, con l'altezza letta dagli attributi (NaN se assente).</summary>
public record LocalPolygon(Polygon Poly, double Height);

public class Ring
{
    public List<V2> Pts = new();
    public bool Closed;
    public BBox Box;
}

public class GpkgLayer : INotifyPropertyChanged
{
    public string Name { get; set; } = "";
    public string GeomType { get; set; } = "";
    public int FeatureCount { get; set; }
    public List<Ring> Rings { get; } = new();
    /// <summary>Poligoni completi (per il 3D), coordinate locali.</summary>
    public List<LocalPolygon> Polys { get; } = new();
    /// <summary>Punti (es. alberi), coordinate locali.</summary>
    public List<V2> Points { get; } = new();
    public bool IsTrees => GpkgReader.IsTreeName(Name);

    // ── oggetti nascosti a uno a uno (un albero, un edificio…): Rings, Polys e Points contengono solo quelli visibili ──
    List<Ring>? _allRings; List<LocalPolygon>? _allPolys; List<V2>? _allPoints;
    public IReadOnlyList<Ring> AllRings => _allRings ?? Rings;
    public IReadOnlyList<LocalPolygon> AllPolys => _allPolys ?? Polys;
    public IReadOnlyList<V2> AllPoints => _allPoints ?? Points;
    /// <summary>Chiavi degli oggetti nascosti (posizione assoluta arrotondata al centimetro: resta valida riaprendo il file).</summary>
    public HashSet<string> HiddenKeys { get; private set; } = new();
    public int HiddenCount => HiddenKeys.Count;

    public static string PointKey(V2 local, V2 origin) => FormattableString.Invariant($"p:{local.X + origin.X:0.00}_{local.Y + origin.Y:0.00}");
    public static string PolyKey(LocalPolygon p, V2 origin) { var c = p.Poly.ExteriorRing.Centroid; return FormattableString.Invariant($"g:{c.X + origin.X:0.00}_{c.Y + origin.Y:0.00}"); }
    public static string RingKey(Ring r, V2 origin) { double x = 0, y = 0; foreach (var q in r.Pts) { x += q.X; y += q.Y; } int n = Math.Max(1, r.Pts.Count); return FormattableString.Invariant($"r:{x / n + origin.X:0.00}_{y / n + origin.Y:0.00}"); }

    /// <summary>Nasconde gli oggetti con quelle chiavi (e rimette gli altri). Gli anelli di un poligono nascosto spariscono con lui.</summary>
    public void SetHidden(IEnumerable<string> keys, V2 origin)
    {
        _allRings ??= new List<Ring>(Rings); _allPolys ??= new List<LocalPolygon>(Polys); _allPoints ??= new List<V2>(Points);
        HiddenKeys = new HashSet<string>(keys);
        Points.Clear(); Points.AddRange(_allPoints.Where(p => !HiddenKeys.Contains(PointKey(p, origin))));
        Polys.Clear(); Polys.AddRange(_allPolys.Where(p => !HiddenKeys.Contains(PolyKey(p, origin))));
        var hiddenPolys = _allPolys.Where(p => HiddenKeys.Contains(PolyKey(p, origin))).Select(p => p.Poly).ToList();
        bool OfHidden(Ring r)
        {
            if (r.Pts.Count == 0) return false;
            foreach (var hp in hiddenPolys)
            {
                var env = hp.EnvelopeInternal;
                if (r.Box.MinX < env.MinX - 0.02 || r.Box.MaxX > env.MaxX + 0.02 || r.Box.MinY < env.MinY - 0.02 || r.Box.MaxY > env.MaxY + 0.02) continue;
                var pt = hp.Factory.CreatePoint(new NetTopologySuite.Geometries.Coordinate(r.Pts[0].X, r.Pts[0].Y));
                if (hp.Boundary.Distance(pt) < 0.02) return true;
            }
            return false;
        }
        Rings.Clear(); Rings.AddRange(_allRings.Where(r => !HiddenKeys.Contains(RingKey(r, origin)) && !OfHidden(r)));
    }
    /// <summary>Colonna con l'altezza degli edifici, se trovata.</summary>
    public string? HeightColumn { get; set; }
    public BBox Box = BBox.Empty;
    /// <summary>Riga sotto al nome: il codice del file, che cosa contiene.</summary>
    public string Info => $"{Name} · {GeomType.ToLowerInvariant()} · {FeatureCount} elementi" + (Drawable ? "" : " · punti: non si disegnano");

    public bool IsPoints => GeomType.ToUpperInvariant().Contains("POINT");
    bool _dragging;
    /// <summary>Lo si sta trascinando nell'elenco.</summary>
    public bool Dragging { get => _dragging; set => Set(ref _dragging, value, nameof(Dragging)); }
    /// <summary>I punti che non sono alberi si contano soltanto.</summary>
    public bool Drawable => !IsPoints || IsTrees;

    // ── impostazioni del livello, tutte visibili e modificabili in «Livelli» ──

    /// <summary>Valori proposti all'apertura (<see cref="LayerProposals"/>): nel progetto si salva solo ciò che è diverso.</summary>
    public LayerSettings Proposed { get; set; } = new("");
    public LayerSettings Settings
    {
        get => new(Title, Visible, Snap, Is3D, HeightFromFile, Height3D, Obstacle);
        set { Title = value.Title; Visible = value.Visible; Snap = value.Snap; Is3D = value.Is3D; HeightFromFile = value.HeightFromFile; Height3D = value.Height; Obstacle = value.Obstacle; }
    }

    void Set<T>(ref T f, T v, params string[] names)
    {
        if (EqualityComparer<T>.Default.Equals(f, v)) return;
        f = v; foreach (var n in names) OnChanged(n);
    }

    string _title = "";
    /// <summary>Nome libero; vuoto = quello proposto. Il codice del file resta <see cref="Name"/>.</summary>
    public string Title
    {
        get => _title.Length > 0 ? _title : Name;
        set { var t = (value ?? "").Trim(); if (t.Length == 0) t = Proposed.Title; if (t == Title) OnChanged(); else Set(ref _title, t, nameof(Title)); }
    }

    bool _visible = true;
    /// <summary>Disegnato sulla mappa. 3D e ostacolo non dipendono dall'occhio.</summary>
    public bool Visible { get => _visible; set => Set(ref _visible, value, nameof(Visible), nameof(SnapActive)); }

    bool _snap = true;
    /// <summary>«Aggancia bordi»: i punti si agganciano alle sue linee e la calamita le segue.</summary>
    public bool Snap { get => _snap; set => Set(ref _snap, value, nameof(Snap), nameof(SnapActive)); }
    /// <summary>Il livello aggancia davvero: «Aggancia bordi» acceso e livello visibile.</summary>
    public bool SnapActive => _snap && _visible;

    bool _is3D, _fromFile, _obstacle; double _height = 3;
    public bool Is3D { get => _is3D; set => Set(ref _is3D, value, nameof(Is3D), nameof(AsksHeight), nameof(AsksSource)); }
    /// <summary>Altezza di ogni oggetto da <see cref="HeightColumn"/>; dove manca vale <see cref="Height3D"/>.</summary>
    public bool HeightFromFile { get => _fromFile && HeightColumn != null; set => Set(ref _fromFile, value, nameof(HeightFromFile), nameof(SourceLabel)); }
    public double Height3D { get => _height; set => Set(ref _height, Math.Clamp(value, 0.01, 400), nameof(Height3D), nameof(HeightValue), nameof(SourceLabel)); }
    /// <summary>Ostacolo per «Manovra mezzo» e per la distanza tra gli ostacoli nelle sezioni; sulla mappa è pieno.</summary>
    public bool Obstacle { get => _obstacle; set => Set(ref _obstacle, value, nameof(Obstacle)); }

    // per l'elenco
    public bool AsksHeight => Is3D && !IsPoints;
    public bool AsksSource => AsksHeight && HeightColumn != null;
    public string SourceLabel => HeightFromFile ? $"Dal file ({HeightColumn}), {Height3D:0.##} m se manca" : $"Altezza dal file ({HeightColumn})";
    public decimal? HeightValue { get => (decimal)Math.Round(Height3D, 3); set { if (value is { } v) Height3D = (double)v; } }

    static bool Valid(double h) => h is > 0.3 and < 400;
    public double HeightOf(LocalPolygon p) => HeightFromFile && Valid(p.Height) ? p.Height : Height3D;

    (bool, int, double)? _lookKey; Look3D _look;
    /// <summary>Aspetto nel 3D, dall'altezza del livello (quella di mezzo, se sono nel file).</summary>
    public Look3D Look
    {
        get
        {
            if (!Is3D) return Look3D.None;
            if (IsPoints) return IsTrees ? Look3D.Trees : Look3D.None;
            var key = (HeightFromFile, AllPolys.Count, Height3D);
            if (_lookKey == key) return _look;
            double h = Height3D;
            if (HeightFromFile && AllPolys.Where(p => Valid(p.Height)).Select(p => p.Height).OrderBy(x => x).ToList() is { Count: > 0 } hs) h = hs[hs.Count / 2];
            _look = h <= 0.5 ? Look3D.Slab : h <= 3 ? Look3D.Wall : Look3D.Building; _lookKey = key;
            return _look;
        }
    }
    /// <summary>Edificio: alto nel 3D, oppure ostacolo senza 3D (l'impronta, quando i volumi stanno in un altro livello).</summary>
    public bool IsBuilding => Look == Look3D.Building || Obstacle && !Is3D;

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public class GpkgData
{
    public string Path = "";
    /// <summary>Nell'ordine scelto dall'utente: sulla mappa chi sta prima copre gli altri.</summary>
    public List<GpkgLayer> Layers = new();
    /// <summary>L'ordine proposto all'apertura (nomi).</summary>
    public List<string> ProposedOrder = new();
    public bool Reordered => !Layers.Select(l => l.Name).SequenceEqual(ProposedOrder);

    /// <summary>Ordine salvato; i livelli che non ci sono (file dei livelli cambiato) vanno dopo, nell'ordine proposto.</summary>
    public void ApplyOrder(IReadOnlyList<string>? names)
    {
        int At(IReadOnlyList<string> l, GpkgLayer x) { for (int i = 0; i < l.Count; i++) if (l[i] == x.Name) return i; return int.MaxValue; }
        Layers = Layers.OrderBy(l => names == null ? 0 : At(names, l)).ThenBy(l => At(ProposedOrder, l)).ToList();
    }
    /// <summary>Origine locale: coordinate assolute = locali + Origin.</summary>
    public V2 Origin;
    public string Crs = "";
    public bool Geographic;
    public BBox Box = BBox.Empty;
    /// <summary>Codice del sistema di riferimento (es. EPSG) e sua definizione WKT, per la conversione in WGS84.</summary>
    public int SrsCode;
    public string SrsDefinition = "";
    /// <summary>Coordinate geografiche: centro e fattori della proiezione locale in metri.</summary>
    public double GeoLon0, GeoLat0, GeoKx, GeoKy;
    /// <summary>Cresce a ogni oggetto nascosto o rimesso (la vista 3D si ricalcola).</summary>
    public int HiddenVersion;

    /// <summary>Applica gli oggetti nascosti salvati nel progetto (livello → chiavi).</summary>
    public void ApplyHidden(Dictionary<string, List<string>>? hidden)
    {
        foreach (var l in Layers)
        {
            var keys = hidden != null && hidden.TryGetValue(l.Name, out var k) ? k : new List<string>();
            if (keys.Count == 0 && l.HiddenCount == 0) continue;
            l.SetHidden(keys, Origin);
        }
        HiddenVersion++;
    }

    public Dictionary<string, List<string>>? HiddenFeatures()
    {
        var d = Layers.Where(l => l.HiddenCount > 0).ToDictionary(l => l.Name, l => l.HiddenKeys.OrderBy(x => x).ToList());
        return d.Count == 0 ? null : d;
    }

    /// <summary>Linee dei livelli a cui ci si può agganciare (calamita accesa e livello visibile).</summary>
    public IEnumerable<(GpkgLayer layer, int idx, Ring ring)> SnapRings()
    {
        foreach (var l in Layers)
            if (l.SnapActive)
                for (int i = 0; i < l.Rings.Count; i++) yield return (l, i, l.Rings[i]);
    }

    /// <summary>Ingombro degli ostacoli che toccano il riquadro. Una linea vale come un muro di 25 cm, come nel 3D.</summary>
    public IEnumerable<(GpkgLayer layer, NetTopologySuite.Geometries.Geometry shape)> Obstacles(BBox area)
    {
        foreach (var l in Layers.Where(l => l.Obstacle))
            foreach (var r in l.Rings)
            {
                if (!r.Box.Intersects(area)) continue;
                if (r.Closed) { if (r.Pts.Count >= 3 && Model.Project.ToNts(r.Pts) is { } g) yield return (l, g.IsValid ? g : g.Buffer(0)); }
                else if (r.Pts.Count >= 2) yield return (l, WallOfLine(r));
            }
    }

    public static NetTopologySuite.Geometries.Geometry WallOfLine(Ring r)
        => new GeometryFactory().CreateLineString(r.Pts.Select(q => new Coordinate(q.X, q.Y)).ToArray())
            .Buffer(0.125, new NetTopologySuite.Operation.Buffer.BufferParameters { EndCapStyle = NetTopologySuite.Operation.Buffer.EndCapStyle.Flat });

    public bool InsideObstacle(V2 p)
    {
        foreach (var l in Layers.Where(l => l.Obstacle))
            foreach (var r in l.Rings)
                if (r.Closed && r.Box.Contains(p) && PL.PointInRing(r.Pts, p)) return true;
        return false;
    }
}

public static class GpkgReader
{
    const double R = 6378137.0;

    public static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    public static GpkgData Load(string path, V2? originOverride = null)
    {
        var data = new GpkgData { Path = path };
        using var con = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        con.Open();

        var cols = new List<(string table, string col, string type, int srs)>();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT table_name, column_name, geometry_type_name, srs_id FROM gpkg_geometry_columns";
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) cols.Add((rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.GetInt32(3)));
        }
        if (cols.Count == 0) throw new InvalidDataException("Il file non contiene livelli vettoriali (gpkg_geometry_columns è vuota).");

        // Sistema di riferimento (si usa quello del primo livello)
        int srs = cols[0].srs;
        string def = "";
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT srs_name, organization, organization_coordsys_id, definition FROM gpkg_spatial_ref_sys WHERE srs_id=$id";
            cmd.Parameters.AddWithValue("$id", srs);
            using var rd = cmd.ExecuteReader();
            if (rd.Read())
            {
                def = rd.IsDBNull(3) ? "" : rd.GetString(3);
                data.SrsDefinition = def;
                data.SrsCode = rd.IsDBNull(2) ? srs : (int.TryParse(Convert.ToString(rd.GetValue(2), System.Globalization.CultureInfo.InvariantCulture), out var oc) ? oc : srs);
                data.Crs = $"{(rd.IsDBNull(1) ? "" : rd.GetString(1))}:{(rd.IsDBNull(2) ? "" : rd.GetValue(2))} {(rd.IsDBNull(0) ? "" : rd.GetString(0))}".Trim();
            }
        }
        var d = def.TrimStart().ToUpperInvariant();
        data.Geographic = srs == 4326 || d.StartsWith("GEOGCS") || d.StartsWith("GEOGCRS") || d.StartsWith("GEODCRS");
        if (cols.Select(c => c.srs).Distinct().Count() > 1)
            data.Crs += " (attenzione: i livelli hanno sistemi di riferimento diversi)";

        var reader = new WKBReader();
        var raw = new List<(GpkgLayer layer, List<(List<V2> pts, bool closed)> rings)>();
        var rawPolys = new Dictionary<GpkgLayer, List<(Polygon p, double h)>>();
        var rawPoints = new Dictionary<GpkgLayer, List<(double x, double y)>>();
        foreach (var (table, col, type, _) in cols)
        {
            var layer = new GpkgLayer { Name = table, GeomType = type };
            var rings = new List<(List<V2>, bool)>();
            if (type.ToUpperInvariant().Contains("POINT"))
            {
                if (IsTreeName(table))
                {
                    // alberi: servono per il 3D
                    var pts = new List<(double, double)>();
                    using var pc = con.CreateCommand();
                    pc.CommandText = $"SELECT {Q(col)} FROM {Q(table)}";
                    using var prd = pc.ExecuteReader();
                    while (prd.Read())
                    {
                        if (prd.IsDBNull(0)) continue;
                        var g = ParseBlob((byte[])prd.GetValue(0), reader);
                        if (g == null || g.IsEmpty) continue;
                        layer.FeatureCount++;
                        foreach (var c in g.Coordinates) pts.Add((c.X, c.Y));
                    }
                    rawPoints[layer] = pts;
                }
                else
                {
                    // gli altri punti non servono per disegnare: si contano soltanto
                    using var cc = con.CreateCommand();
                    cc.CommandText = $"SELECT count(*) FROM {Q(table)}";
                    layer.FeatureCount = Convert.ToInt32(cc.ExecuteScalar());
                }
                raw.Add((layer, rings));
                continue;
            }
            layer.HeightColumn = FindHeightColumn(con, table);
            // livelli "a classi" (es. base DBT per la pianificazione: una sola tabella con edifici, marciapiedi, carreggiate…):
            // si dividono in un livello per classe, così ciascuno ha le sue impostazioni
            var classCol = FindClassColumn(con, table);
            var groups = new Dictionary<string, (GpkgLayer layer, List<(List<V2>, bool)> rings, List<(Polygon, double)> polys)>();
            (GpkgLayer layer, List<(List<V2>, bool)> rings, List<(Polygon, double)> polys) Group(string? key)
            {
                key ??= "";
                if (groups.TryGetValue(key, out var gr)) return gr;
                var l = classCol == null ? layer : new GpkgLayer { Name = $"{ClassLabel(key)} · {table}", GeomType = type, HeightColumn = layer.HeightColumn };
                gr = (l, classCol == null ? rings : new List<(List<V2>, bool)>(), new List<(Polygon, double)>());
                return groups[key] = gr;
            }
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT {Q(col)}, {(layer.HeightColumn != null ? Q(layer.HeightColumn) : "NULL")}, {(classCol != null ? Q(classCol) : "NULL")} FROM {Q(table)}";
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                if (rd.IsDBNull(0)) continue;
                var blob = (byte[])rd.GetValue(0);
                var g = ParseBlob(blob, reader);
                if (g == null || g.IsEmpty) continue;
                var gr = Group(rd.IsDBNull(2) ? null : Convert.ToString(rd.GetValue(2), System.Globalization.CultureInfo.InvariantCulture));
                gr.layer.FeatureCount++;
                Collect(g, gr.rings);
                double h = double.NaN;
                if (layer.HeightColumn != null && !rd.IsDBNull(1))
                    try { h = Convert.ToDouble(rd.GetValue(1), System.Globalization.CultureInfo.InvariantCulture); } catch { }
                for (int i = 0; i < g.NumGeometries; i++)
                    if (g.GetGeometryN(i) is Polygon pg && !pg.IsEmpty) gr.polys.Add((pg, h));
            }
            if (groups.Count == 0) Group(null);
            foreach (var gr in groups.OrderBy(k => k.Key).Select(k => k.Value))
            {
                raw.Add((gr.layer, gr.rings));
                rawPolys[gr.layer] = gr.polys;
            }
        }

        // Coordinate geografiche: proiezione locale equirettangolare in metri
        Func<double, double, V2> proj = (x, y) => new V2(x, y);
        if (data.Geographic)
        {
            var all = BBox.Of(raw.SelectMany(r => r.rings.SelectMany(x => x.pts)));
            double lon0 = (all.MinX + all.MaxX) / 2, lat0 = (all.MinY + all.MaxY) / 2;
            // raggi dell'ellissoide WGS84 alla latitudine centrale: N (primo verticale, per Est) e M (meridiano, per Nord)
            const double E2 = 0.00669437999014;
            double sl = Math.Sin(lat0 * Math.PI / 180), w = 1 - E2 * sl * sl;
            double kx = R / Math.Sqrt(w) * Math.Cos(lat0 * Math.PI / 180) * Math.PI / 180, ky = R * (1 - E2) / (w * Math.Sqrt(w)) * Math.PI / 180;
            proj = (x, y) => new V2(kx * (x - lon0), ky * (y - lat0));
            data.GeoLon0 = lon0; data.GeoLat0 = lat0; data.GeoKx = kx; data.GeoKy = ky;
            foreach (var (_, rings) in raw)
                foreach (var (pts, _) in rings)
                    for (int i = 0; i < pts.Count; i++)
                        pts[i] = proj(pts[i].X, pts[i].Y);
        }

        var box = BBox.Of(raw.SelectMany(r => r.rings.SelectMany(x => x.pts)));
        data.Origin = originOverride ?? (box.IsEmpty ? new V2(0, 0)
            : new V2(Math.Round((box.MinX + box.MaxX) / 2 / 100) * 100, Math.Round((box.MinY + box.MaxY) / 2 / 100) * 100));

        foreach (var (layer, rings) in raw)
        {
            foreach (var (pts, closed) in rings)
            {
                var local = pts.Select(p => p - data.Origin).ToList();
                if (closed && local.Count > 1 && V2.Dist(local[0], local[^1]) < 1e-9) local.RemoveAt(local.Count - 1);
                if (local.Count < 2) continue;
                var r = new Ring { Pts = local, Closed = closed, Box = BBox.Of(local) };
                layer.Rings.Add(r);
                layer.Box = layer.Box.Union(r.Box);
            }
            if (rawPolys.TryGetValue(layer, out var lp))
                foreach (var (pg, h) in lp)
                {
                    var o = data.Origin;
                    LinearRing Loc(LineString ls) => Gf.CreateLinearRing(ls.Coordinates.Select(c => { var v = proj(c.X, c.Y) - o; return new Coordinate(v.X, v.Y); }).ToArray());
                    try { layer.Polys.Add(new LocalPolygon(Gf.CreatePolygon(Loc(pg.ExteriorRing), pg.InteriorRings.Select(Loc).ToArray()), h)); } catch { }
                }
            if (rawPoints.TryGetValue(layer, out var rp))
                foreach (var (x, y) in rp) layer.Points.Add(proj(x, y) - data.Origin);
            data.Box = data.Box.Union(layer.Box);
            data.Layers.Add(layer);
        }
        LayerProposals.Apply(data);
        return data;
    }

    static readonly GeometryFactory Gf = new();

    // nomi tipici della colonna con l'altezza dell'edificio (DBGT: UN_VOL_AV = altezza della unità volumetrica)
    static readonly string[] HeightNames = { "UN_VOL_AV", "ALTEZZA", "ALTEZZA_M", "ALT_GRONDA", "H_GRONDA", "ALTEZZA_GRONDA", "HEIGHT", "BUILDING_HEIGHT", "ALTEZZA_EDIFICIO", "H_EDIFICIO", "H", "ALT", "HGT" };

    /// <summary>Etichetta breve di una classe: senza il codice numerico iniziale (es. 020102_EDIFC → EDIFC).</summary>
    static string ClassLabel(string key)
    {
        if (key.Length == 0) return "senza classe";
        var k = System.Text.RegularExpressions.Regex.Replace(key, @"^[0-9]+[_\- ]+", "");
        return k.Length > 0 ? k : key;
    }

    static readonly string[] ClassNames = { "codice_classe", "dataset", "classe", "class", "categoria", "layer_name" };

    /// <summary>Colonna che distingue classi diverse nella stessa tabella (da 2 a 40 valori distinti).</summary>
    static string? FindClassColumn(SqliteConnection con, string table)
    {
        var cols = new List<string>();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = $"PRAGMA table_info({Q(table)})";
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) cols.Add(rd.GetString(1));
        }
        foreach (var n in ClassNames)
        {
            var c = cols.FirstOrDefault(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (c == null) continue;
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT count(DISTINCT {Q(c)}) FROM {Q(table)}";
            var k = Convert.ToInt32(cmd.ExecuteScalar());
            if (k >= 2 && k <= 40) return c;
        }
        return null;
    }

    static string? FindHeightColumn(SqliteConnection con, string table)
    {
        var cols = new List<string>();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({Q(table)})";
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) cols.Add(rd.GetString(1));
        foreach (var n in HeightNames)
        {
            var c = cols.FirstOrDefault(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (c != null) return c;
        }
        return null;
    }

    public static bool IsTreeName(string name)
    {
        var n = name.ToLowerInvariant();
        return n.Contains("albero") || n.Contains("alberi") || n.Contains("tree") || n.Contains("alberat");
    }

    static readonly string[] BuildingWords = { "edific", "edifc", "edi_min", "fabbric", "build", "muri", "muro", "casa", "case", "costruz", "unita_vol", "uvol", "un_vol" };

    /// <summary>Il nome del livello indica edifici (muri delle abitazioni)?</summary>
    public static bool IsBuildingName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.StartsWith("edifc") && n.EndsWith("_me")) return false;
        return BuildingWords.Any(n.Contains);
    }

    public static NetTopologySuite.Geometries.Geometry? ParseBlob(byte[] b, WKBReader reader)
    {
        try
        {
            if (b.Length > 8 && b[0] == (byte)'G' && b[1] == (byte)'P')
            {
                int flags = b[3];
                int env = ((flags >> 1) & 7) switch { 1 => 32, 2 => 48, 3 => 48, 4 => 64, _ => 0 };
                int off = 8 + env;
                var wkb = new byte[b.Length - off];
                Buffer.BlockCopy(b, off, wkb, 0, wkb.Length);
                return reader.Read(wkb);
            }
            return reader.Read(b); // WKB semplice
        }
        catch { return null; }
    }

    public static void Collect(NetTopologySuite.Geometries.Geometry g, List<(List<V2>, bool)> rings)
    {
        switch (g)
        {
            case Polygon p:
                rings.Add((Pts(p.ExteriorRing), true));
                foreach (var h in p.InteriorRings) rings.Add((Pts(h), true));
                break;
            case LinearRing lr:
                rings.Add((Pts(lr), true));
                break;
            case LineString ls:
                rings.Add((Pts(ls), ls.IsClosed && ls.NumPoints > 3));
                break;
            case GeometryCollection gc:
                foreach (var c in gc.Geometries) Collect(c, rings);
                break;
        }
    }

    static List<V2> Pts(LineString l) => l.Coordinates.Select(c => new V2(c.X, c.Y)).ToList();
}
