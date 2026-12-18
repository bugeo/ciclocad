using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CicloCAD.Geometry;
using CicloCAD.IO;
using SkiaSharp;

namespace CicloCAD.Controls;

/// <summary>Un pezzo di mappa di sfondo: da dove si scarica e dove va (dai pixel dell'immagine alle coordinate del progetto).</summary>
public sealed record TileReq(string Group, string Key, string Url, Matrix M, int W, int H, TimeSpan MaxAge, OrthoSource? Src, Func<int, TileReq?> Parent);

/// <summary>
/// Mappe di sfondo da internet (OpenStreetMap e ortofoto WMS) condivise da mappa 2D e vista 3D:
/// cosa è acceso, i pezzi già scaricati (in memoria e nella cartella del PC) e quali pezzi chiedere per una zona.
/// </summary>
public static class WebBase
{
    static bool _osmOn;
    public static bool OsmOn { get => _osmOn; set { _osmOn = value; OsmError = null; Changed?.Invoke(); } }
    /// <summary>Ortofoto accese, dal basso verso l'alto.</summary>
    public static List<OrthoSource> OrthoLayers { get; } = new();
    static double _opacity = 1;
    public static double OrthoOpacity { get => _opacity; set { _opacity = value; Changed?.Invoke(); } }
    public static string? OsmError { get; private set; }
    /// <summary>Servizi WMS tematici accesi (catasto, carte tecniche…), sopra le ortofoto.</summary>
    public static List<OrthoSource> OverlayLayers { get; } = new();
    static double _ovOpacity = 0.85;
    public static double OverlayOpacity { get => _ovOpacity; set { _ovOpacity = value; Changed?.Invoke(); } }
    public static bool Any => _osmOn || OrthoLayers.Count > 0 || OverlayLayers.Count > 0;

    /// <summary>Acceso/spento o opacità cambiati.</summary>
    public static event Action? Changed;
    /// <summary>Sono arrivati pezzi di immagine (al massimo un avviso ogni ~120 ms, per non ridisegnare a ogni pezzo).</summary>
    public static event Action? TileArrived;
    static bool _arrivePosted;
    static void NotifyArrived()
    {
        if (_arrivePosted) return;
        _arrivePosted = true;
        _ = Task.Delay(120).ContinueWith(_ => Dispatcher.UIThread.Post(() => { _arrivePosted = false; TileArrived?.Invoke(); }));
    }
    /// <summary>Un servizio ha risposto con un errore o è tornato a funzionare.</summary>
    public static event Action? StatusChanged;
    public static void NotifyChanged() => Changed?.Invoke();

    sealed class Entry { public Bitmap? Bmp; public byte[] Bytes = Array.Empty<byte>(); public SKImage? Sk; public long Tick; }
    static readonly Dictionary<string, Entry> _tiles = new();
    static long _tick;
    /// <summary>Cresce a ogni pezzo arrivato (per sapere quando ricomporre il terreno della vista 3D).</summary>
    public static long Version { get; private set; }
    static readonly HashSet<string> _pending = new();
    static readonly Dictionary<string, DateTime> _failed = new();
    static readonly Dictionary<object, HashSet<string>> _wanted = new();
    static readonly object _lock = new();
    static readonly SemaphoreSlim Gate = new(10);

    public static bool Has(string key) => _tiles.ContainsKey(key);

    public static Bitmap? Bitmap(string key)
    {
        if (!_tiles.TryGetValue(key, out var e)) return null;
        e.Tick = ++_tick;
        return e.Bmp;
    }

    public static SKImage? Image(string key)
    {
        if (!_tiles.TryGetValue(key, out var e)) return null;
        e.Tick = ++_tick;
        return e.Sk ??= SKImage.FromEncodedData(e.Bytes);
    }

    /// <summary>Inizio di un disegno: i pezzi che servono a chi disegna (mappa 2D o vista 3D) si ricominciano a contare.</summary>
    public static void BeginFrame(object who) { lock (_lock) { if (_wanted.TryGetValue(who, out var s)) s.Clear(); else _wanted[who] = new(); } }
    public static void EndUse(object who) { lock (_lock) _wanted.Remove(who); }

    /// <summary>Segna il pezzo come necessario e, se manca, lo chiede.</summary>
    public static void Want(object who, TileReq t)
    {
        lock (_lock) { if (!_wanted.TryGetValue(who, out var s)) _wanted[who] = s = new(); s.Add(t.Key); }
        if (!_tiles.ContainsKey(t.Key)) Request(t);
    }

    static bool StillWanted(string key) { lock (_lock) return _wanted.Values.Any(s => s.Contains(key)); }

    static void Request(TileReq t)
    {
        if (_pending.Contains(t.Key)) return;
        if (_failed.TryGetValue(t.Key, out var ft) && DateTime.UtcNow - ft < TimeSpan.FromSeconds(30)) return;
        _pending.Add(t.Key);
        _ = Task.Run(async () =>
        {
            await Gate.WaitAsync();
            try
            {
                if (!StillWanted(t.Key)) { Dispatcher.UIThread.Post(() => _pending.Remove(t.Key)); return; }
                var bytes = await TileFetcher.Get(t.Group, t.Key, t.Url, t.MaxAge);
                var bmp = new Bitmap(new MemoryStream(bytes));
                Dispatcher.UIThread.Post(() =>
                {
                    _pending.Remove(t.Key);
                    _tiles[t.Key] = new Entry { Bmp = bmp, Bytes = bytes, Tick = ++_tick };
                    Version++;
                    if (_tiles.Count > 400)
                        foreach (var k in _tiles.OrderBy(x => x.Value.Tick).Take(_tiles.Count - 320).Select(x => x.Key).ToList()) _tiles.Remove(k);
                    bool ch = false;
                    if (t.Src != null && t.Src.Error != null) { t.Src.Error = null; ch = true; }
                    if (t.Src == null && OsmError != null) { OsmError = null; ch = true; }
                    if (ch) StatusChanged?.Invoke();
                    NotifyArrived();
                });
            }
            catch (Exception ex)
            {
                var msg = ex is TaskCanceledException ? "il servizio non risponde" : ex is HttpRequestException ? "servizio non raggiungibile" : ex.Message;
                Dispatcher.UIThread.Post(() =>
                {
                    _pending.Remove(t.Key);
                    _failed[t.Key] = DateTime.UtcNow;
                    if (t.Src != null) { if (t.Src.Error != msg) { t.Src.Error = msg; StatusChanged?.Invoke(); } }
                    else if (OsmError != msg) { OsmError = msg; StatusChanged?.Invoke(); }
                });
            }
            finally { Gate.Release(); }
        });
    }

    static void SetOsmError(string msg) { if (OsmError != msg) { OsmError = msg; StatusChanged?.Invoke(); } }

    /// <summary>Crediti delle mappe accese (le licenze chiedono di citare la fonte).</summary>
    public static string Credits()
    {
        var parts = OrthoLayers.Concat(OverlayLayers).Select(s => s.Credit.Length > 0 ? s.Credit : s.Name).Distinct().ToList();
        if (_osmOn) parts.Add("© OpenStreetMap contributors");
        return string.Join("  ·  ", parts);
    }

    // ───────────── ortofoto (WMS): pezzi quadrati nelle coordinate del progetto ─────────────

    const int WmsPx = 512;

    /// <summary>Pezzi di un'ortofoto per coprire il riquadro (coordinate locali) con <paramref name="mpp"/> metri per pixel.</summary>
    public static List<TileReq> WmsTiles(GeoRef g, OrthoSource s, double minx, double miny, double maxx, double maxy, double mpp, int max = 48)
    {
        var res = new List<TileReq>();
        if (s.Caps == null || s.Layer == null) return res;
        int k = Math.Max(-3, (int)Math.Round(Math.Log2(Math.Max(1e-6, mpp))));
        var o = g.Origin;
        long ix0, ix1, iy0, iy1;
        while (true)
        {
            double T = WmsPx * Math.Pow(2, k);
            ix0 = (long)Math.Floor((minx + o.X) / T); ix1 = (long)Math.Floor((maxx + o.X) / T);
            iy0 = (long)Math.Floor((miny + o.Y) / T); iy1 = (long)Math.Floor((maxy + o.Y) / T);
            if ((ix1 - ix0 + 1) * (iy1 - iy0 + 1) <= max || k > 14) break;
            k++;
        }
        for (long iy = iy1; iy >= iy0; iy--)
            for (long ix = ix0; ix <= ix1; ix++)
                if (MakeWms(g, s, k, ix, iy) is { } t) res.Add(t);
        return res;
    }

    static TileReq? MakeWms(GeoRef g, OrthoSource s, int k, long ix, long iy)
    {
        if (s.Caps is not { } caps || s.Layer is not { } layer) return null;
        double T = WmsPx * Math.Pow(2, k);
        double ax = ix * T, ay = iy * T;
        var p0 = new V2(ax - g.Origin.X, ay - g.Origin.Y);
        int crs = s.Crs;
        string group = $"wms|{s.Url}|{layer.Name}|{crs}" + (s.Overlay ? "|t" : "");
        string key = $"{group}|{g.Code}|{k}|{ix}|{iy}";
        Func<int, TileReq?> parent = l => MakeWms(g, s, k + l, FloorDiv(ix, 1L << l), FloorDiv(iy, 1L << l));
        var age = TimeSpan.FromDays(30);
        if (g.SameAsProject(crs))
        {
            var url = caps.GetMapUrl(s.Url, layer.Name, crs, ax, ay, ax + T, ay + T, WmsPx, WmsPx, s.Overlay);
            return new TileReq(group, key, url, new Matrix(T / WmsPx, 0, 0, -T / WmsPx, p0.X, p0.Y + T), WmsPx, WmsPx, age, s, parent);
        }
        // altro sistema: il quadrato diventa un quadrilatero (quasi un parallelogramma); si chiede il riquadro che lo contiene
        if (g.To(crs, p0) is not { } q0 || g.To(crs, p0 + new V2(T, 0)) is not { } q1 || g.To(crs, p0 + new V2(0, T)) is not { } q2 || g.To(crs, p0 + new V2(T, T)) is not { } q3) return null;
        double bx0 = Math.Min(Math.Min(q0.X, q1.X), Math.Min(q2.X, q3.X)), bx1 = Math.Max(Math.Max(q0.X, q1.X), Math.Max(q2.X, q3.X));
        double by0 = Math.Min(Math.Min(q0.Y, q1.Y), Math.Min(q2.Y, q3.Y)), by1 = Math.Max(Math.Max(q0.Y, q1.Y), Math.Max(q2.Y, q3.Y));
        double bw = bx1 - bx0, bh = by1 - by0;
        if (!(bw > 0) || !(bh > 0)) return null;
        int w = WmsPx, h = Math.Clamp((int)Math.Round(WmsPx * bh / bw), 64, 2048);
        // dal progetto al servizio (affine sui tre spigoli), poi all'indietro: pixel → servizio → progetto
        double a11 = (q1.X - q0.X) / T, a12 = (q1.Y - q0.Y) / T, a21 = (q2.X - q0.X) / T, a22 = (q2.Y - q0.Y) / T;
        var ls = new Matrix(a11, a12, a21, a22, q0.X - (p0.X * a11 + p0.Y * a21), q0.Y - (p0.X * a12 + p0.Y * a22));
        if (!ls.TryInvert(out var sl)) return null;
        var ps = new Matrix(bw / w, 0, 0, -bh / h, bx0, by1);
        var url2 = caps.GetMapUrl(s.Url, layer.Name, crs, bx0, by0, bx1, by1, w, h, s.Overlay);
        return new TileReq(group, key, url2, ps * sl, w, h, age, s, parent);
    }

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    // ───────────── OpenStreetMap: pezzi 256×256 in Web Mercator ─────────────

    static readonly string OsmUrl = Environment.GetEnvironmentVariable("CICLOCAD_OSM_URL") ?? "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    static readonly Dictionary<string, Matrix?> _osmMat = new();
    static GeoRef? _osmGeo;

    /// <summary>Pezzi di OpenStreetMap per coprire i punti dati (coordinate locali).</summary>
    public static List<TileReq> OsmTiles(GeoRef g, IReadOnlyList<V2> corners, double mpp, V2 guess, int max = 48)
    {
        var res = new List<TileReq>();
        if (!ReferenceEquals(g, _osmGeo)) { _osmGeo = g; _osmMat.Clear(); }
        var ll = corners.Select(c => g.LatLon(c)).ToList();
        if (ll.Any(x => x == null)) { SetOsmError("sistema di riferimento del progetto non riconosciuto"); return res; }
        double latMin = ll.Min(x => x!.Value.lat), latMax = ll.Max(x => x!.Value.lat), lonMin = ll.Min(x => x!.Value.lon), lonMax = ll.Max(x => x!.Value.lon);
        double latC = (latMin + latMax) / 2;
        int z = Math.Clamp((int)Math.Round(Math.Log2(156543.034 * Math.Cos(latC * Math.PI / 180) / Math.Max(1e-6, mpp))), 1, 19);
        int x0, x1, y0, y1;
        while (true)
        {
            x0 = OsmX(lonMin, z); x1 = OsmX(lonMax, z); y0 = OsmY(latMax, z); y1 = OsmY(latMin, z);
            if ((x1 - x0 + 1) * (y1 - y0 + 1) <= max || z <= 1) break;
            z--;
        }
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (MakeOsm(g, z, x, y, guess) is { } t) res.Add(t);
        return res;
    }

    static int OsmX(double lon, int z) => Math.Clamp((int)Math.Floor((lon + 180) / 360 * (1 << z)), 0, (1 << z) - 1);
    static int OsmY(double lat, int z)
    {
        double r = lat * Math.PI / 180;
        return Math.Clamp((int)Math.Floor((1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * (1 << z)), 0, (1 << z) - 1);
    }
    static double OsmLon(int x, int z) => x / (double)(1 << z) * 360 - 180;
    static double OsmLat(int y, int z) => Math.Atan(Math.Sinh(Math.PI * (1 - 2.0 * y / (1 << z)))) * 180 / Math.PI;

    static TileReq? MakeOsm(GeoRef g, int z, int x, int y, V2 guess)
    {
        if (z < 1) return null;
        string key = $"osm|{z}|{x}|{y}";
        if (!_osmMat.TryGetValue(key, out var m))
        {
            var tl = g.FromLatLon(OsmLat(y, z), OsmLon(x, z), guess);
            var tr = tl is { } a ? g.FromLatLon(OsmLat(y, z), OsmLon(x + 1, z), a) : null;
            var bl = tl is { } b ? g.FromLatLon(OsmLat(y + 1, z), OsmLon(x, z), b) : null;
            m = tl is { } p && tr is { } r && bl is { } q
                ? new Matrix((r.X - p.X) / 256, (r.Y - p.Y) / 256, (q.X - p.X) / 256, (q.Y - p.Y) / 256, p.X, p.Y) : null;
            if (_osmMat.Count > 3000) _osmMat.Clear();
            _osmMat[key] = m;
        }
        if (m is not { } mm) return null;
        return new TileReq("osm", key, OsmUrl.Replace("{z}", z.ToString()).Replace("{x}", x.ToString()).Replace("{y}", y.ToString()), mm, 256, 256, TimeSpan.FromDays(7), null,
            l => MakeOsm(g, z - l, x >> l, y >> l, guess));
    }

    /// <summary>
    /// Pezzi da disegnare per una zona, in ordine: prima i sostituti più grossolani di quelli che mancano, poi quelli giusti.
    /// Ogni gruppo ha la sua opacità (OSM piena, ortofoto quella scelta).
    /// </summary>
    public static List<(List<TileReq> tiles, double opacity)> Plan(object who, GeoRef g, double minx, double miny, double maxx, double maxy, IReadOnlyList<V2> corners, double mpp, V2 guess, int max = 48, bool keepFrame = false)
    {
        var res = new List<(List<TileReq>, double)>();
        if (!keepFrame) BeginFrame(who);
        var center = new V2((minx + maxx) / 2, (miny + maxy) / 2);
        if (_osmOn) res.Add((Order(who, OsmTiles(g, corners, mpp, guess, max), center), 1));
        foreach (var s in OrthoLayers)
            if (s.Layer != null && s.Caps != null) res.Add((Order(who, WmsTiles(g, s, minx, miny, maxx, maxy, mpp, max), center), _opacity));
        foreach (var s in OverlayLayers)
            if (s.Layer != null && s.Caps != null) res.Add((Order(who, WmsTiles(g, s, minx, miny, maxx, maxy, mpp, max), center), _ovOpacity));
        return res;
    }

    static List<TileReq> Order(object who, List<TileReq> list, V2 center)
    {
        // si chiedono prima i pezzi vicini al centro della vista
        list = list.OrderBy(t => { var c = t.M.Transform(new Point(t.W / 2.0, t.H / 2.0)); return (c.X - center.X) * (c.X - center.X) + (c.Y - center.Y) * (c.Y - center.Y); }).ToList();
        var res = new List<TileReq>();
        var done = new HashSet<string>();
        foreach (var t in list)
        {
            Want(who, t);
            if (Has(t.Key)) continue;
            for (int l = 1; l <= 5; l++)
                if (t.Parent(l) is { } p && Has(p.Key)) { if (done.Add(p.Key)) res.Add(p); break; }
        }
        res.AddRange(list.Where(t => Has(t.Key)));
        return res;
    }
}
