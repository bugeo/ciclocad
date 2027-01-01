using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CicloCAD.Controls;

/// <summary>
/// Le due animazioni dello stato «Inizio», linee bianche su nero: «disegno libero» (elementi tracciati uno per uno, dove si vuole) e
/// «disegno a stack» (un blocco che si divide in fasce, e ogni fascia riceve il suo contenuto). Si ripetono finché il riquadro è aperto.
/// </summary>
public class StartAnimation : Control
{
    /// <summary>Disegno a stack; altrimenti disegno libero.</summary>
    public bool Stack { get; set; }

    /// <summary>Durata di un giro (s): disegno, pausa sul risultato e dissolvenza.</summary>
    public const double Loop = 7.5;
    const double FadeAt = 6.9;
    const double W = 300, H = 170;   // misure del disegno, poi adattato allo spazio

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly System.Diagnostics.Stopwatch _clock = new();

    public StartAnimation()
    {
        ClipToBounds = true;
        _timer.Tick += (_, _) => InvalidateVisual();
        DetachedFromVisualTree += (_, _) => Playing = false;
    }

    public bool Playing
    {
        get => _timer.IsEnabled;
        set
        {
            if (value == _timer.IsEnabled) return;
            if (value) { _clock.Restart(); _timer.Start(); InvalidateVisual(); } else { _timer.Stop(); _clock.Reset(); }
        }
    }

    static readonly IBrush White = Brushes.White;
    static readonly Pen Line = new(White, 2.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    static readonly Pen Thin = new(White, 1.6, lineCap: PenLineCap.Round);
    static readonly Pen Dashed = new(White, 1.6, new DashStyle(new double[] { 5, 4 }, 0));

    static double Phase(double t, double from, double to)
    {
        double k = Math.Clamp((t - from) / (to - from), 0, 1);
        return k * k * (3 - 2 * k);
    }

    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(Brushes.Black, new Rect(size), 8);
        double t = _clock.Elapsed.TotalSeconds % Loop, s = Math.Min(size.Width / W, size.Height / H);
        if (s <= 0) return;
        using var fade = g.PushOpacity(1 - Phase(t, FadeAt, Loop));
        using var fit = g.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation((size.Width - W * s) / 2, (size.Height - H * s) / 2));
        if (Stack) DrawStack(g, t); else DrawFree(g, t);
    }

    /// <summary>La parte iniziale k (0–1) di una linea, con il puntatore che la sta tracciando.</summary>
    static void Trace(DrawingContext g, IReadOnlyList<Point> p, double k, Pen pen)
    {
        if (k <= 0) return;
        double left = 0;
        for (int i = 1; i < p.Count; i++) left += Point.Distance(p[i - 1], p[i]);
        left *= k;
        var tip = p[0];
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(p[0], false);
            for (int i = 1; i < p.Count && left > 0; i++)
            {
                double d = Point.Distance(p[i - 1], p[i]);
                tip = d <= left || d < 1e-6 ? p[i] : p[i - 1] + (p[i] - p[i - 1]) * (left / d);
                c.LineTo(tip); left -= d;
            }
            c.EndFigure(false);
        }
        g.DrawGeometry(null, pen, geo);
        if (k < 1) g.DrawEllipse(White, null, tip, 4.5, 4.5);
    }

    /// <summary>Striscia curva da sinistra a destra, larga w.</summary>
    static List<Point> Band(double y, double w)
    {
        var a = new List<Point>(); var b = new List<Point>();
        for (int i = 0; i <= 30; i++)
        {
            double x = 22 + i * 256 / 30.0, u = i / 30.0, yy = y - 26 * u * u * (3 - 2 * u);
            a.Add(new(x, yy - w / 2)); b.Add(new(x, yy + w / 2));
        }
        b.Reverse(); a.AddRange(b); a.Add(a[0]);
        return a;
    }

    static List<Point> Circle(double x, double y, double r) =>
        Enumerable.Range(0, 33).Select(i => new Point(x + r * Math.Cos(i * Math.PI / 16), y + r * Math.Sin(i * Math.PI / 16))).ToList();

    static void DrawFree(DrawingContext g, double t)
    {
        // ogni elemento per conto suo: una striscia, un'area, due alberi
        Trace(g, Band(132, 24), Phase(t, 0.3, 2.3), Line);
        Trace(g, new Point[] { new(40, 74), new(58, 26), new(128, 22), new(146, 62), new(92, 84), new(40, 74) }, Phase(t, 2.6, 4.0), Line);
        Trace(g, Circle(196, 52, 17), Phase(t, 4.3, 5.0), Line);
        Trace(g, Circle(246, 38, 17), Phase(t, 5.2, 5.9), Line);
    }

    static void DrawStack(DrawingContext g, double t)
    {
        const double L = 24, R = 276, T = 18, B = 152;
        // il blocco, poi le divisioni una alla volta, poi che cosa c'è in ogni fascia
        Trace(g, new Point[] { new(L, T), new(R, T), new(R, B), new(L, B), new(L, T) }, Phase(t, 0.3, 1.7), Line);
        double[] y = { T, 50, 76, 120, B };
        for (int i = 1; i < 4; i++) Trace(g, new Point[] { new(L, y[i]), new(R, y[i]) }, Phase(t, 1.4 + i * 0.6, 1.95 + i * 0.6), Line);
        using (g.PushOpacity(Phase(t, 4.0, 4.4)))   // alberi
            for (int i = 0; i < 6; i++) g.DrawEllipse(null, Thin, new Point(L + 21 + i * 42, (y[0] + y[1]) / 2), 9, 9);
        using (g.PushOpacity(Phase(t, 4.5, 4.9)))   // pista: frecce
            for (int i = 0; i < 4; i++)
            {
                double x = L + 42 + i * 62, m = (y[1] + y[2]) / 2;
                g.DrawLine(Thin, new(x - 12, m), new(x + 12, m)); g.DrawLine(Thin, new(x + 12, m), new(x + 6, m - 5)); g.DrawLine(Thin, new(x + 12, m), new(x + 6, m + 5));
            }
        using (g.PushOpacity(Phase(t, 5.0, 5.4)))   // strada: mezzeria
            g.DrawLine(Dashed, new(L + 8, (y[2] + y[3]) / 2), new(R - 8, (y[2] + y[3]) / 2));
        using (g.PushOpacity(Phase(t, 5.5, 5.9)))   // sosta: stalli
            for (int i = 1; i < 6; i++) g.DrawLine(Thin, new(L + i * 42, y[3]), new(L + i * 42, y[4]));
    }
}
