using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD.Controls;

/// <summary>
/// Mappe di sfondo da internet sotto il disegno (OpenStreetMap e ortofoto, vedi <see cref="WebBase"/>).
/// Finché un pezzo non arriva si mostra quello del livello di zoom sopra, sgranato. Solo a schermo: mai negli export.
/// </summary>
public partial class MapCanvas
{
    public bool OsmOn { get => WebBase.OsmOn; set => WebBase.OsmOn = value; }
    public List<OrthoSource> OrthoLayers => WebBase.OrthoLayers;
    public double OrthoOpacity { get => WebBase.OrthoOpacity; set => WebBase.OrthoOpacity = value; }
    public string? OsmError => WebBase.OsmError;
    bool _webHooked;

    GeoRef? _geo; GpkgData? _geoData;
    GeoRef? GeoTiles
    {
        get
        {
            var d = _ed?.Data;
            if (d == null) return null;
            if (!ReferenceEquals(d, _geoData)) { _geoData = d; _geo = new GeoRef(d); }
            return _geo;
        }
    }

    bool HasWebLayers => WebBase.Any;

    void HookWeb()
    {
        if (_webHooked) return;
        _webHooked = true;
        WebBase.Changed += InvalidateVisual;
        WebBase.TileArrived += () => { if (IsVisible) InvalidateVisual(); };
    }

    void DrawWebTiles(DrawingContext ctx)
    {
        HookWeb();
        if (Print || !HasWebLayers || Bounds.Width < 2) { WebBase.EndUse(this); return; }
        var g = GeoTiles;
        if (g == null) return;
        double scale = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double mpp = 1 / (_s * scale);
        var cs = new[] { ToWorld(new Point(0, 0)), ToWorld(new Point(Bounds.Width, 0)), ToWorld(new Point(0, Bounds.Height)), ToWorld(new Point(Bounds.Width, Bounds.Height)) };
        double minx = cs.Min(c => c.X), maxx = cs.Max(c => c.X), miny = cs.Min(c => c.Y), maxy = cs.Max(c => c.Y);
        var plan = WebBase.Plan(this, g, minx, miny, maxx, maxy, cs, mpp, new V2(_cx, _cy));
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
            foreach (var (tiles, op) in plan)
            {
                using var _ = op < 0.999 ? ctx.PushOpacity(op) : default(DrawingContext.PushedState?);
                foreach (var t in tiles)
                    if (WebBase.Bitmap(t.Key) is { } bmp)
                        using (ctx.PushTransform(t.M * WorldToScreen))
                            ctx.DrawImage(bmp, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height), new Rect(0, 0, t.W, t.H));
            }
    }

    /// <summary>Crediti delle mappe di sfondo accese, in basso a sinistra (le licenze chiedono di citare la fonte).</summary>
    void DrawWebCredits(DrawingContext ctx)
    {
        if (Print || !HasWebLayers) return;
        var text = WebBase.Credits();
        if (OsmOn && OsmError is { } err) text = "OpenStreetMap: " + err + (text.Length > 0 ? "  ·  " + text : "");   // perché la mappa non si vede
        if (text.Length == 0) return;
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Inter, sans-serif"), 11, CreditInk);
        var r = new Rect(8, Bounds.Height - 22 - ScaleBarLift - 22 - ft.Height, ft.Width + 12, ft.Height + 6);
        ctx.DrawRectangle(CreditBg, null, r, 4, 4);
        ctx.DrawText(ft, new Point(r.X + 6, r.Y + 3));
    }
    static readonly IBrush ScaleBg = new SolidColorBrush(Color.FromArgb(200, 236, 238, 240));
    internal static readonly IBrush CreditBg = new SolidColorBrush(Color.FromArgb(190, 20, 23, 28));
    internal static readonly IBrush CreditInk = new SolidColorBrush(Color.FromArgb(235, 230, 232, 236));
}
