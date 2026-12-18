using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using CicloCAD.Geometry;

namespace CicloCAD.IO;

/// <summary>
/// Dalle coordinate del progetto a latitudine/longitudine e ritorno (il ritorno per approssimazioni successive),
/// e verso i sistemi in cui lavorano i servizi di immagini (UTM, Web Mercator, WGS84).
/// </summary>
public sealed class GeoRef
{
    readonly GpkgData _d;
    public GeoRef(GpkgData d) { _d = d; }
    public GpkgData Data => _d;
    public int Code => _d.SrsCode;
    public V2 Origin => _d.Origin;

    public (double lat, double lon)? LatLon(V2 local) => Wgs84.FromLocal(_d, local);

    /// <summary>Punto locale a una latitudine e longitudine (metodo di Newton partendo da <paramref name="guess"/>).</summary>
    public V2? FromLatLon(double lat, double lon, V2 guess)
    {
        var p = guess;
        for (int i = 0; i < 8; i++)
        {
            var a = LatLon(p); var ax = LatLon(p + new V2(1, 0)); var ay = LatLon(p + new V2(0, 1));
            if (a is not { } A || ax is not { } X || ay is not { } Y) return null;
            double j11 = X.lat - A.lat, j12 = Y.lat - A.lat, j21 = X.lon - A.lon, j22 = Y.lon - A.lon;
            double det = j11 * j22 - j12 * j21;
            if (det == 0 || double.IsNaN(det)) return null;
            double dl = lat - A.lat, dn = lon - A.lon;
            double dx = (j22 * dl - j12 * dn) / det, dy = (-j21 * dl + j11 * dn) / det;
            p = new V2(p.X + dx, p.Y + dy);
            if (Math.Abs(dx) + Math.Abs(dy) < 1e-3) break;
        }
        return p;
    }

    /// <summary>Fuso UTM (32, 33…) dei sistemi «UTM» equivalenti tra loro al metro (WGS84, ETRS89, RDN2008), altrimenti 0.</summary>
    public static int UtmFamily(int code) => code switch
    {
        >= 32601 and <= 32660 => code - 32600,
        >= 25828 and <= 25838 => code - 25800,
        7791 => 32, 7792 => 33, 6707 => 32, 6708 => 33, 3044 => 32, 3045 => 33,
        _ => 0
    };

    /// <summary>Nei WMS 1.3.0 questi sistemi vogliono il riquadro con prima la Y (nord) e poi la X.</summary>
    public static bool NorthFirst(int code) => code is 4326 or 4258 or 6706 or 4265 or 6707 or 6708 or 3044 or 3045;

    /// <summary>Punto locale nelle coordinate di un sistema (null se non si sa convertire).</summary>
    public V2? To(int code, V2 local)
    {
        if (code == Code || (UtmFamily(code) != 0 && UtmFamily(code) == UtmFamily(Code))) return local + Origin;
        if (LatLon(local) is not { } ll) return null;
        if (code is 3857 or 900913) return Merc(ll.lat, ll.lon);
        if (code is 4326 or 4258 or 6706) return new V2(ll.lon, ll.lat);
        int z = UtmFamily(code);
        if (z != 0) return Utm.Forward(ll.lon, ll.lat, z);
        return null;
    }

    /// <summary>Il sistema coincide con quello del progetto (basta spostare l'origine).</summary>
    public bool SameAsProject(int code) => code == Code || (UtmFamily(code) != 0 && UtmFamily(code) == UtmFamily(Code));

    public static V2 Merc(double lat, double lon)
    {
        const double R = 6378137;
        double la = Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180;
        return new V2(R * lon * Math.PI / 180, R * Math.Log(Math.Tan(Math.PI / 4 + la / 2)));
    }
}

/// <summary>Un servizio WMS di ortofoto (già pronto nel programma o incollato dall'utente).</summary>
public sealed class OrthoSource
{
    public string Id = "";
    public string Name = "";
    public string Url = "";
    public string Credit = "";
    public bool Builtin;
    /// <summary>Zona coperta, approssimata: latMin, latMax, lonMin, lonMax.</summary>
    public double[]? Area;
    /// <summary>Testo che individua il livello da mostrare di solito (anno…), se il servizio ne ha molti.</summary>
    public string? LayerHint;
    /// <summary>Servizio tematico (catasto, carta tecnica…): immagini trasparenti disegnate sopra le ortofoto.</summary>
    public bool Overlay;
    /// <summary>Regione del servizio (per il catalogo del pulsante «WMS»), "Italia" per quelli nazionali.</summary>
    public string Region = "";

    // stato durante l'uso
    public WmsCaps? Caps;
    public string? Error;
    public bool Loading;
    /// <summary>Livello del servizio mostrato e sistema in cui si chiedono le immagini.</summary>
    public WmsLayer? Layer;
    public int Crs;

    public bool Covers(double lat, double lon) => Area is not { Length: 4 } a || (lat >= a[0] && lat <= a[1] && lon >= a[2] && lon <= a[3]);

    static readonly string Rl = "https://www.cartografia.servizirl.it/arcgis2/services/BaseMap/";

    public static List<OrthoSource> Builtins()
    {
        var l = new List<OrthoSource>
        {
        new() { Id = "lom2021", Name = "Lombardia – AGEA 2021", Url = Rl + "Ortofoto2021/ImageServer/WMSServer", Credit = "Ortofoto AGEA 2021 – Regione Lombardia", Area = Lom },
        new() { Id = "lom2018", Name = "Lombardia – AGEA 2018-2019", Url = Rl + "Ortofoto2018_2019/ImageServer/WMSServer", Credit = "Ortofoto AGEA 2018 – Regione Lombardia", Area = Lom },
        new() { Id = "lom2015", Name = "Lombardia – AGEA 2015", Url = Rl + "ortofoto2015UTM32N/ImageServer/WMSServer", Credit = "Ortofoto AGEA 2015 – Regione Lombardia", Area = Lom },
        new() { Id = "lom2012", Name = "Lombardia – AGEA 2012", Url = Rl + "ortofoto2012UTM/ImageServer/WMSServer", Credit = "Ortofoto AGEA 2012 – Regione Lombardia", Area = Lom },
        new() { Id = "pie2018", Name = "Piemonte – AGEA 2018", Url = "http://opengis.csi.it/mp/regp_agea_2018", Credit = "Ortofoto AGEA 2018 – Regione Piemonte", Area = new[] { 44.05, 46.47, 6.62, 9.22 } },
        new() { Id = "er2022", Name = "Emilia-Romagna – 2022", Url = "http://servizigis.regione.emilia-romagna.it/wms/rer2022_rgb", Credit = "Ortofoto 2022 – Regione Emilia-Romagna", Area = new[] { 43.73, 45.14, 9.19, 12.76 } },
        new() { Id = "tos", Name = "Toscana – ortofoto regionali", Url = "https://www502.regione.toscana.it/wmsraster/com.rt.wms.RTmap/wms?map=wmsofc", Credit = "Ortofoto – Regione Toscana (CC BY-NC-ND)", Area = new[] { 42.23, 44.48, 9.68, 12.38 }, LayerHint = "2023" },
        new() { Id = "bz", Name = "Alto Adige – ortofoto", Url = "https://geoservices.buergernetz.bz.it/mapproxy/ows", Credit = "Ortofoto – Provincia Autonoma di Bolzano", Area = new[] { 46.21, 47.10, 10.38, 12.48 }, LayerHint = "Ortofoto 2023" },
        new() { Id = "ita2012", Name = "Italia – AGEA 2012 (nazionale)", Url = "http://wms.pcn.minambiente.it/ogc?map=/ms_ogc/WMS_v1.3/raster/ortofoto_colore_12.map", Credit = "Ortofoto AGEA 2012 – Geoportale Nazionale (MASE)", LayerHint = "2012" },
        };
        foreach (var s in l) s.Builtin = true;
        return l;
    }
    static readonly double[] Lom = { 44.67, 46.64, 8.49, 11.43 };

    /// <summary>Toglie dal link incollato i parametri che mette il programma (service, request, bbox…), tiene gli altri (map=…).</summary>
    public static string CleanUrl(string url)
    {
        url = url.Trim();
        int q = url.IndexOf('?');
        if (q < 0) return url;
        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "service", "request", "version", "layers", "styles", "bbox", "crs", "srs", "width", "height", "format", "transparent" };
        var keep = url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !drop.Contains(p.Split('=')[0])).ToList();
        return keep.Count == 0 ? url[..q] : url[..q] + "?" + string.Join("&", keep);
    }
}

public sealed class WmsLayer
{
    public string Name = "", Title = "";
    public List<int> Crs = new();
    public double[]? GeoBox;   // ovest, est, sud, nord
    public bool Leaf;
    public override string ToString() => string.IsNullOrWhiteSpace(Title) ? Name : Title;
}

/// <summary>Cosa offre un servizio WMS (letto da GetCapabilities).</summary>
public sealed class WmsCaps
{
    public string Version = "1.3.0";
    public string Title = "";
    public string Format = "image/jpeg";
    /// <summary>Tutti i formati offerti da GetMap (per i servizi tematici si sceglie un PNG trasparente).</summary>
    public List<string> Formats = new();
    public List<WmsLayer> Layers = new();

    public static WmsCaps Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new Exception("risposta vuota");
        if (root.Name.LocalName.Contains("Exception")) throw new Exception(Text(root).Trim());
        var c = new WmsCaps { Version = (string?)root.Attribute("version") ?? "1.3.0" };
        var svc = Child(root, "Service");
        c.Title = svc != null ? Child(svc, "Title")?.Value.Trim() ?? "" : "";
        var cap = Child(root, "Capability") ?? throw new Exception("GetCapabilities non valido");
        var gm = Child(Child(cap, "Request"), "GetMap");
        var fmts = gm?.Elements().Where(e => e.Name.LocalName == "Format").Select(e => e.Value.Trim()).ToList() ?? new();
        c.Formats = fmts;
        c.Format = fmts.FirstOrDefault(f => f.Contains("jpeg", StringComparison.OrdinalIgnoreCase))
                   ?? fmts.FirstOrDefault(f => f.Contains("png", StringComparison.OrdinalIgnoreCase)) ?? "image/jpeg";
        foreach (var l in cap.Elements().Where(e => e.Name.LocalName == "Layer")) Walk(c, l, new List<int>(), null);
        if (c.Layers.Count == 0) throw new Exception("il servizio non ha livelli");
        return c;
    }

    static void Walk(WmsCaps c, XElement l, List<int> crs, double[]? box)
    {
        var my = new List<int>(crs);
        foreach (var e in l.Elements().Where(e => e.Name.LocalName is "CRS" or "SRS"))
            foreach (var t in e.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var s = t.Trim().ToUpperInvariant();
                if (s == "CRS:84") s = "EPSG:4326";
                if (s.StartsWith("EPSG:") && int.TryParse(s[5..], out var code) && !my.Contains(code)) my.Add(code);
            }
        var gb = Child(l, "EX_GeographicBoundingBox");
        if (gb != null)
            box = new[] { D(Child(gb, "westBoundLongitude")), D(Child(gb, "eastBoundLongitude")), D(Child(gb, "southBoundLatitude")), D(Child(gb, "northBoundLatitude")) };
        else if (Child(l, "LatLonBoundingBox") is { } lb)
            box = new[] { A(lb, "minx"), A(lb, "maxx"), A(lb, "miny"), A(lb, "maxy") };
        var kids = l.Elements().Where(e => e.Name.LocalName == "Layer").ToList();
        var name = Child(l, "Name")?.Value.Trim();
        if (!string.IsNullOrEmpty(name))
            c.Layers.Add(new WmsLayer { Name = name, Title = Child(l, "Title")?.Value.Trim() ?? "", Crs = my, GeoBox = box, Leaf = kids.Count == 0 });
        foreach (var k in kids) Walk(c, k, my, box);
    }

    static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    static string Text(XElement e) => string.Concat(e.DescendantNodes().OfType<XText>().Select(t => t.Value));
    static double D(XElement? e) => double.TryParse(e?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static double A(XElement e, string a) => double.TryParse((string?)e.Attribute(a), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>Livello da mostrare se l'utente non ne ha scelto uno.</summary>
    public WmsLayer DefaultLayer(string? hint, double lat, double lon)
    {
        var cand = Layers.Where(l => l.Leaf).ToList();
        if (cand.Count == 0) cand = Layers;
        return cand.OrderByDescending(l =>
        {
            int s = 0;
            var t = l.Name + " " + l.Title;
            if (!string.IsNullOrEmpty(hint) && t.Contains(hint, StringComparison.OrdinalIgnoreCase)) s += 4;
            if (t.Contains("CIR", StringComparison.Ordinal) || t.Contains("IRC", StringComparison.Ordinal) || t.Contains("NIR", StringComparison.OrdinalIgnoreCase)
                || t.Contains("quadro", StringComparison.OrdinalIgnoreCase) || t.Contains("unione", StringComparison.OrdinalIgnoreCase)) s -= 3;
            if (l.GeoBox is { } b && lon >= b[0] && lon <= b[1] && lat >= b[2] && lat <= b[3]) s += 2;
            return s;
        }).First();
    }

    /// <summary>Sistema di riferimento in cui chiedere le immagini: quello del progetto se c'è, poi UTM, Web Mercator, WGS84.</summary>
    public static int PickCrs(WmsLayer l, GeoRef g)
    {
        var list = l.Crs;
        if (list.Count == 0) return g.SameAsProject(32632) ? 32632 : g.SameAsProject(32633) ? 32633 : 3857;
        if (list.Contains(g.Code)) return g.Code;
        foreach (var c in list.OrderBy(c => GeoRef.NorthFirst(c) ? 1 : 0))
            if (g.SameAsProject(c)) return c;
        int zone = 32;
        if (g.LatLon(new V2(0, 0)) is { } ll) zone = Utm.Zone(ll.lon);
        foreach (var c in new[] { 32600 + zone, 25800 + zone, zone == 32 ? 7791 : 7792 }) if (list.Contains(c)) return c;
        if (list.Contains(3857)) return 3857;
        if (list.Contains(900913)) return 900913;
        if (list.Contains(4326)) return 4326;
        foreach (var c in list) if (GeoRef.UtmFamily(c) != 0) return c;
        return list[0];
    }

    /// <summary>Livello da mostrare per un servizio tematico: quello indicato dal suggerimento, altrimenti il primo
    /// dell'elenco (di solito il gruppo che li contiene tutti).</summary>
    public WmsLayer OverlayLayer(string? hint)
    {
        if (!string.IsNullOrEmpty(hint) && Layers.FirstOrDefault(l => (l.Name + " " + l.Title).Contains(hint, StringComparison.OrdinalIgnoreCase)) is { } h) return h;
        return Layers[0];
    }

    /// <summary>Formato per le immagini trasparenti (PNG se il servizio lo offre).</summary>
    public string TransparentFormat => Formats.FirstOrDefault(f => f.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        ?? Formats.FirstOrDefault(f => f.Contains("png", StringComparison.OrdinalIgnoreCase)) ?? "image/png";

    public string GetMapUrl(string baseUrl, string layer, int crs, double minx, double miny, double maxx, double maxy, int w, int h, bool transparent = false)
    {
        bool v13 = Version.StartsWith("1.3");
        var fmt = transparent ? TransparentFormat : Format;
        string bb = v13 && GeoRef.NorthFirst(crs) ? F(miny, minx, maxy, maxx) : F(minx, miny, maxx, maxy);
        var sb = new StringBuilder(baseUrl);
        sb.Append(baseUrl.Contains('?') ? (baseUrl.EndsWith('?') || baseUrl.EndsWith('&') ? "" : "&") : "?");
        sb.Append("SERVICE=WMS&VERSION=").Append(Version).Append("&REQUEST=GetMap&LAYERS=").Append(Uri.EscapeDataString(layer))
          .Append("&STYLES=&FORMAT=").Append(Uri.EscapeDataString(fmt)).Append(v13 ? "&CRS=" : "&SRS=").Append("EPSG:").Append(crs)
          .Append("&BBOX=").Append(bb).Append("&WIDTH=").Append(w).Append("&HEIGHT=").Append(h);
        if (transparent) sb.Append("&TRANSPARENT=TRUE");
        return sb.ToString();
    }
    static string F(params double[] v) => string.Join(",", v.Select(x => x.ToString("0.########", CultureInfo.InvariantCulture)));
}

/// <summary>Scarica (e tiene in una cartella sul PC per qualche giorno) le immagini delle mappe di sfondo.</summary>
public static class TileFetcher
{
    static HttpClient? _http;
    public static HttpClient Http
    {
        get
        {
            if (_http != null) return _http;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("CicloCAD/1.0 (+https://github.com/bugeo/ciclocad)");
            return _http = h;
        }
    }

    public static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CicloCAD", "sfondi");

    public static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..16].ToLowerInvariant();

    /// <summary>Immagine dalla cartella del PC (se non troppo vecchia) o da internet. Errore = eccezione con un messaggio leggibile.</summary>
    public static async Task<byte[]> Get(string group, string key, string url, TimeSpan maxAge, CancellationToken ct = default)
    {
        var p = Path.Combine(CacheDir, Hash(group), Hash(key) + ".img");
        try
        {
            if (File.Exists(p) && DateTime.UtcNow - File.GetLastWriteTimeUtc(p) < maxAge) return await File.ReadAllBytesAsync(p, ct);
        }
        catch { }
        using var resp = await Http.GetAsync(url, ct);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new Exception($"il server risponde {(int)resp.StatusCode}");
        if (bytes.Length > 0 && (bytes[0] == '<' || (resp.Content.Headers.ContentType?.MediaType?.Contains("xml") ?? false)))
        {
            var msg = Encoding.UTF8.GetString(bytes);
            try { msg = string.Concat(XDocument.Parse(msg).DescendantNodes().OfType<XText>().Select(t => t.Value)).Trim(); } catch { }
            throw new Exception(msg.Length > 160 ? msg[..160] + "…" : msg);
        }
        try { Directory.CreateDirectory(Path.GetDirectoryName(p)!); await File.WriteAllBytesAsync(p, bytes, ct); } catch { }
        return bytes;
    }

    /// <summary>GetCapabilities del servizio (tenuto una settimana).</summary>
    public static async Task<WmsCaps> Caps(string baseUrl)
    {
        string sep = baseUrl.Contains('?') ? (baseUrl.EndsWith('?') || baseUrl.EndsWith('&') ? "" : "&") : "?";
        var p = Path.Combine(CacheDir, "caps", Hash(baseUrl) + ".xml");
        try
        {
            if (File.Exists(p) && DateTime.UtcNow - File.GetLastWriteTimeUtc(p) < TimeSpan.FromDays(7)) return WmsCaps.Parse(await File.ReadAllTextAsync(p));
        }
        catch { }
        Exception? last = null;
        foreach (var v in new[] { "1.3.0", "1.1.1" })
        {
            try
            {
                var xml = await Http.GetStringAsync(baseUrl + sep + "SERVICE=WMS&REQUEST=GetCapabilities&VERSION=" + v);
                var c = WmsCaps.Parse(xml);
                try { Directory.CreateDirectory(Path.GetDirectoryName(p)!); await File.WriteAllTextAsync(p, xml); } catch { }
                return c;
            }
            catch (HttpRequestException e) { throw new Exception("servizio non raggiungibile (" + e.Message + ")"); }
            catch (TaskCanceledException) { throw new Exception("il servizio non risponde"); }
            catch (Exception e) { last = e; }
        }
        throw last ?? new Exception("GetCapabilities non valido");
    }
}
