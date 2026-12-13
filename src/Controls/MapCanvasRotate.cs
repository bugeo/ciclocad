using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using CicloCAD.Geometry;

namespace CicloCAD.Controls;

/// <summary>
/// Vista planimetrica: «Ruota». Al centro della mappa un perno fisso e un'asticella che indica il nord; trascinando la
/// pallina in cima all'asticella la mappa gira attorno al centro e il nord la segue.
/// </summary>
public partial class MapCanvas
{
    bool _rotateTool;
    /// <summary>Strumento «Ruota» acceso: perno e asticella al centro della mappa.</summary>
    public bool RotateTool { get => _rotateTool; set { _rotateTool = value; _rotDrag = null; InvalidateVisual(); } }
    double? _rotDrag;   // angolo (sullo schermo, gradi) del puntatore all'ultimo spostamento
    const double RotArm = 110;
    static readonly IBrush RotBrush = new SolidColorBrush(Color.Parse("#178A43"));

    Point RotCenter => new(Bounds.Width / 2, Bounds.Height / 2);
    /// <summary>Cima dell'asticella: verso il nord del disegno.</summary>
    Point RotHandle { get { var d = ScreenDir(new V2(0, 1)); return RotCenter + d * RotArm; } }

    static double ScreenAngle(Point c, Point p) => Math.Atan2(-(p.Y - c.Y), p.X - c.X) * 180 / Math.PI;

    /// <summary>Il punto è sull'asticella o sulla sua pallina?</summary>
    bool HitRotHandle(Point p)
    {
        if (!_rotateTool) return false;
        var c = RotCenter; var h = RotHandle;
        if (Math.Sqrt((p.X - h.X) * (p.X - h.X) + (p.Y - h.Y) * (p.Y - h.Y)) < 20) return true;
        var d = h - c; double L2 = d.X * d.X + d.Y * d.Y;
        double t = Math.Clamp(((p.X - c.X) * d.X + (p.Y - c.Y) * d.Y) / L2, 0, 1);
        var q = c + d * t; return t > 0.25 && Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)) < 8;
    }

    bool RotPressed(PointerPressedEventArgs e, Point sp)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !HitRotHandle(sp)) return false;
        _rotDrag = ScreenAngle(RotCenter, sp);
        e.Pointer.Capture(this); e.Handled = true;
        return true;
    }

    bool RotMoved(Point sp)
    {
        if (_rotDrag is not { } a0) { if (_rotateTool) Cursor = HitRotHandle(sp) ? new Cursor(StandardCursorType.Hand) : Cursor.Default; return false; }
        double a1 = ScreenAngle(RotCenter, sp), d = a1 - a0;
        if (d > 180) d -= 360; if (d < -180) d += 360;
        _rotDrag = a1;
        // vicino al nord in alto si aggancia lì
        double r = Rotation + d, rn = ((r % 360) + 540) % 360 - 180;
        Rotate(Math.Abs(rn) < 1.5 ? -Rotation : d);
        return true;
    }

    bool RotReleased(PointerReleasedEventArgs e)
    {
        if (_rotDrag == null) return false;
        _rotDrag = null; e.Pointer.Capture(null); InvalidateVisual();
        return true;
    }

    void DrawRotateTool(DrawingContext ctx)
    {
        if (!_rotateTool) return;
        var c = RotCenter; var h = RotHandle;
        var halo = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 7);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 23, 138, 67)), 1.5, new DashStyle(new double[] { 4, 4 }, 0)), c, RotArm, RotArm);
        ctx.DrawLine(halo, c, h);
        ctx.DrawLine(new Pen(RotBrush, 3, lineCap: PenLineCap.Round), c, h);
        ctx.DrawEllipse(Brushes.White, new Pen(RotBrush, 2.5), c, 6, 6);   // perno fisso
        bool on = _rotDrag != null;
        ctx.DrawEllipse(RotBrush, new Pen(Brushes.White, 2.5), h, on ? 13 : 11, on ? 13 : 11);
        var ft = new FormattedText("N", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter", FontStyle.Normal, FontWeight.Bold), 12, Brushes.White);
        ctx.DrawText(ft, h - new Vector(ft.Width / 2, ft.Height / 2));
        double r = Rotation;
        var lab = new FormattedText($"{(r > 0 ? "+" : "")}{r.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT"))}°",
            System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter", FontStyle.Normal, FontWeight.SemiBold), 12, Brushes.Black);
        var lp = c + new Vector(12, 10);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), null, new Rect(lp.X - 4, lp.Y - 2, lab.Width + 8, lab.Height + 4), 4, 4);
        ctx.DrawText(lab, lp);
    }
}
