using Avalonia;
using Avalonia.Media;
using CicloCAD.Model;

namespace CicloCAD.Controls;

/// <summary>Tracciati irregolari più stretti della loro larghezza minima: bordi in rosso e misura nel punto più stretto.</summary>
public partial class MapCanvas
{
    static IEnumerable<WidthCheck> Narrow(Editor ed) => ed.Project.Shown.Select(e => ed.Project.CheckWidth(e)).OfType<WidthCheck>().Where(c => !c.Ok);

    void DrawNarrow(DrawingContext ctx, Editor ed)
    {
        foreach (var c in Narrow(ed))
        {
            foreach (var r in c.Right.Concat(c.Left)) ctx.DrawGeometry(null, P(ErrBrush, 4, null, PenLineCap.Flat), Line(r.Line));
            ctx.DrawLine(P(ErrBrush, 2, null, PenLineCap.Flat), new Point(c.A.X, c.A.Y), new Point(c.B.X, c.B.Y));
        }
    }

    void DrawNarrowLabels(DrawingContext ctx, Editor ed)
    {
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        foreach (var c in Narrow(ed))
            Label(ctx, ToScreen((c.A + c.B) * 0.5) + new Vector(10, -8), $"{c.Narrowest.ToString("0.00", it)} m · minimo {c.Min.ToString("0.00", it)}", ErrBrush, true);
    }
}
