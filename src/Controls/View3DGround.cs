using Avalonia;
using Avalonia.Media;
using CicloCAD.Geometry;
using CicloCAD.IO;
using SkiaSharp;

namespace CicloCAD.Controls;

/// <summary>
/// Terreno della vista 3D con OpenStreetMap o le ortofoto accese (gli stessi pezzi della mappa 2D):
/// un'immagine quadrata attorno al punto guardato, ricomposta quando ci si sposta molto o arrivano pezzi nuovi,
/// stesa a terra come una griglia di triangoli (fitta, perché la prospettiva non deformi la foto).
/// </summary>
public partial class View3D
{
    const int GroundPx = 2048, GroundGrid = 32;

    /// <summary>Un'immagine stesa a terra: la larga (fino all'orizzonte) e quella fine attorno al punto guardato.</summary>
    sealed class GroundLevel
    {
        public SKImage? Img;
        public double X0, Y0, Size;
        public string Sig = "";
        public long Ver = -1;
        public Mesh? Mesh;
        public DateTime At;
        public bool Later;
    }
    readonly GroundLevel[] _groundLv = { new(), new() };
    GeoRef? _geo3; GpkgData? _geo3Data;
    bool _webHooked;
    bool HasGround => _groundLv[0].Img != null;

    void HookWeb()
    {
        if (_webHooked) return;
        _webHooked = true;
        WebBase.Changed += () => { if (IsVisible) InvalidateVisual(); };
        WebBase.TileArrived += () => { if (IsVisible) InvalidateVisual(); };
    }

    void UpdateGround()
    {
        HookWeb();
        var d = _ed?.Data;
        if (!WebBase.Any || d == null)
        {
            foreach (var l in _groundLv) { l.Img = null; l.Mesh = null; l.Sig = ""; }
            WebBase.EndUse(this);
            return;
        }
        if (!ReferenceEquals(d, _geo3Data)) { _geo3Data = d; _geo3 = new GeoRef(d); }
        // lato di potenza di 2 e centro agganciato a un passo: ruotando o spostandosi di poco l'immagine resta la stessa
        double step = Math.Pow(2, Math.Ceiling(Math.Log2(Math.Clamp(Dist * 4, 80, 4000) / 4)));
        string layers = $"{WebBase.OsmOn}|{WebBase.OrthoOpacity}|{string.Join(",", WebBase.OrthoLayers.Select(s => s.Id + ":" + s.Layer?.Name))}|{WebBase.OverlayOpacity}|{string.Join(",", WebBase.OverlayLayers.Select(s => s.Id + ":" + s.Layer?.Name))}";
        WebBase.BeginFrame(this);
        Compose(_groundLv[0], step, layers);
        Compose(_groundLv[1], step / 4, layers);
    }

    void Compose(GroundLevel lv, double step, string layers)
    {
        double R = step * 4;
        double cx = Math.Round(Tx / step) * step, cy = Math.Round(Ty / step) * step;
        double x0 = cx - R, y0 = cy - R, size = 2 * R, mpp = size / GroundPx;
        string sig = $"{cx}|{cy}|{R}|{layers}";
        var corners = new[] { new V2(x0, y0), new V2(x0 + size, y0), new V2(x0, y0 + size), new V2(x0 + size, y0 + size) };
        var plan = WebBase.Plan(this, _geo3!, x0, y0, x0 + size, y0 + size, corners, mpp, new V2(cx, cy), 80, keepFrame: true);
        if (sig == lv.Sig && WebBase.Version == lv.Ver && lv.Img != null) return;
        // pezzi nuovi arrivati per la stessa zona: si ricompone al massimo ogni 400 ms (comporre costa)
        if (sig == lv.Sig && lv.Img != null && (DateTime.UtcNow - lv.At).TotalMilliseconds < 400)
        {
            if (!lv.Later) { lv.Later = true; _ = Task.Delay(420).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => { lv.Later = false; InvalidateVisual(); })); }
            return;
        }
        lv.Sig = sig; lv.Ver = WebBase.Version; lv.At = DateTime.UtcNow;
        using var surf = SKSurface.Create(new SKImageInfo(GroundPx, GroundPx, SKColorType.Rgba8888, SKAlphaType.Premul));
        var cv = surf.Canvas;
        cv.Clear(new SKColor(0xE9, 0xE7, 0xE1));
        var toImg = new Matrix(1 / mpp, 0, 0, -1 / mpp, -x0 / mpp, (y0 + size) / mpp);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        foreach (var (tiles, op) in plan)
        {
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(op * 255)), IsAntialias = true };
            foreach (var t in tiles)
            {
                if (WebBase.Image(t.Key) is not { } img) continue;
                var m = t.M * toImg;
                cv.Save();
                cv.SetMatrix(new SKMatrix((float)m.M11, (float)m.M21, (float)m.M31, (float)m.M12, (float)m.M22, (float)m.M32, 0, 0, 1));
                cv.DrawImage(img, new SKRect(0, 0, img.Width, img.Height), new SKRect(0, 0, t.W, t.H), sampling, paint);
                cv.Restore();
            }
        }
        lv.Img = surf.Snapshot();
        if (lv.Mesh == null || lv.X0 != x0 || lv.Y0 != y0 || lv.Size != size) { lv.X0 = x0; lv.Y0 = y0; lv.Size = size; lv.Mesh = GroundMesh(x0, y0, size); }
    }

    static Mesh GroundMesh(double x0, double y0, double size)
    {
        int n = GroundGrid, tris = n * n * 2;
        var m = new Mesh
        {
            P = new float[tris * 9], C = new SKColor[tris], N = new float[tris * 3], Tall = new bool[tris], B = new int[tris],
            Z = new float[tris], A = new float[tris], G = new int[tris], T = new float[tris * 6], CT = new SKColor[tris], Ground = true,
        };
        double cell = size / n, tp = GroundPx / (double)n;
        const float Zg = -0.03f;   // appena sotto tutto il resto
        int t = 0;
        void Tri(int i0, int j0, int i1, int j1, int i2, int j2)
        {
            int[] ii = { i0, i1, i2 }, jj = { j0, j1, j2 };
            for (int k = 0; k < 3; k++)
            {
                m.P[9 * t + 3 * k] = (float)(x0 + ii[k] * cell);
                m.P[9 * t + 3 * k + 1] = (float)(y0 + jj[k] * cell);
                m.P[9 * t + 3 * k + 2] = Zg;
                m.T[6 * t + 2 * k] = (float)(ii[k] * tp);
                m.T[6 * t + 2 * k + 1] = (float)(GroundPx - jj[k] * tp);
            }
            m.N[3 * t + 2] = 1;
            m.C[t] = m.CT[t] = SKColors.White;
            m.B[t] = -1; m.Z[t] = Zg; m.A[t] = float.MaxValue;
            t++;
        }
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) { Tri(i, j, i + 1, j, i + 1, j + 1); Tri(i, j, i + 1, j + 1, i, j + 1); }
        return m;
    }

    void DrawWebCredits(DrawingContext ctx)
    {
        if (!WebBase.Any || !HasGround) return;
        var text = WebBase.Credits();
        if (text.Length == 0) return;
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Inter, sans-serif"), 11, MapCanvas.CreditInk);
        var r = new Rect(8, Bounds.Height - ft.Height - 14, ft.Width + 12, ft.Height + 6);
        ctx.DrawRectangle(MapCanvas.CreditBg, null, r, 4, 4);
        ctx.DrawText(ft, new Point(r.X + 6, r.Y + 3));
    }
}
