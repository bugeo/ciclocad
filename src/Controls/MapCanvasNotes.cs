using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD.Controls;

/// <summary>Vista planimetrica: note a mano libera e di testo.</summary>
public partial class MapCanvas
{
    // ───────────── note: penna e testo ─────────────

    public enum NoteTool { None, Pen, Text, Eraser }
    NoteTool _tool;
    /// <summary>Strumento delle note attivo (penna, testo, gomma) o nessuno.</summary>
    public NoteTool Tool { get => _tool; set { _tool = value; _stroke = null; Cursor = value == NoteTool.None ? Cursor.Default : new Cursor(value == NoteTool.Text ? StandardCursorType.Ibeam : StandardCursorType.Cross); InvalidateVisual(); } }
    public string NoteColor = "#E53935";
    public double PenSize = 4;
    public double TextSize = 16;
    /// <summary>Disegno per la stampa (PDF): fondo bianco, niente selezioni, maniglie, note e scala.</summary>
    public bool Print;
    /// <summary>In stampa: sezioni e fotoinserimenti da mostrare (null = tutti).</summary>
    public HashSet<CrossSection>? PrintSections;
    public HashSet<PhotoInsertRef>? PrintPhotos;
    bool _showGroups = true;
    /// <summary>Bordi colorati degli elementi dei gruppi (pulsante «Gruppi» in alto). Nella modifica di un gruppo si vedono sempre.</summary>
    public bool ShowGroups { get => _showGroups; set { _showGroups = value; InvalidateVisual(); } }
    bool _showNotes = true;
    public bool ShowNotes { get => _showNotes; set { _showNotes = value; InvalidateVisual(); } }
    List<V2>? _stroke;
    /// <summary>Clic con lo strumento testo: dove scrivere (mondo, schermo) ed eventuale nota esistente da modificare.</summary>
    public event Action<V2, Point, Annotation?>? TextRequested;

    Annotation? HitNote(Point sp)
    {
        var ed = _ed; if (ed == null) return null;
        for (int k = ed.Project.Annotations.Count - 1; k >= 0; k--)
        {
            var a = ed.Project.Annotations[k];
            if (a.IsText)
            {
                if (a.Pts.Count == 0) continue;
                var ft = NoteText(a);
                var p = ToScreen(a.Pts[0]);
                if (new Rect(p.X - 4, p.Y - 4, ft.Width + 8, ft.Height + 8).Contains(sp)) return a;
            }
            else
                for (int i = 0; i + 1 < a.Pts.Count; i++)
                {
                    var p1 = ToScreen(a.Pts[i]); var p2 = ToScreen(a.Pts[i + 1]);
                    var d = p2 - p1; double L2 = d.X * d.X + d.Y * d.Y;
                    double t = L2 < 1e-9 ? 0 : Math.Clamp(((sp.X - p1.X) * d.X + (sp.Y - p1.Y) * d.Y) / L2, 0, 1);
                    var q = p1 + d * t;
                    if (Math.Sqrt((sp.X - q.X) * (sp.X - q.X) + (sp.Y - q.Y) * (sp.Y - q.Y)) < a.Size / 2 + 5) return a;
                }
        }
        return null;
    }

    static FormattedText NoteText(Annotation a) =>
        new(a.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), a.Size, new SolidColorBrush(Color.Parse(a.Color)));

    void DrawNotes(DrawingContext ctx)
    {
        var ed = _ed; if (ed == null || !_showNotes) return;
        void Stroke(List<V2> pts, string col, double size)
        {
            if (pts.Count == 0) return;
            var pen = new Pen(new SolidColorBrush(Color.Parse(col)), size, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            if (pts.Count == 1) { var p = ToScreen(pts[0]); ctx.DrawEllipse(pen.Brush, null, p, size / 2, size / 2); return; }
            ctx.DrawGeometry(null, pen, ScreenLine(pts));
        }
        var halo = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
        foreach (var a in ed.Project.Annotations)
        {
            if (!a.IsText) { Stroke(a.Pts, a.Color, a.Size); continue; }
            if (a.Pts.Count == 0 || string.IsNullOrEmpty(a.Text)) continue;
            var ft = NoteText(a); var p = ToScreen(a.Pts[0]);
            ctx.FillRectangle(halo, new Rect(p.X - 3, p.Y - 1, ft.Width + 6, ft.Height + 2), 3);
            ctx.DrawText(ft, p);
        }
        if (_stroke != null) Stroke(_stroke, NoteColor, PenSize);
    }

    /// <summary>Clic con uno strumento delle note; true se il clic è stato usato.</summary>
    bool NotePressed(PointerPressedEventArgs e, Point sp, V2 w)
    {
        var ed = _ed; if (ed == null || _tool == NoteTool.None || ed.Mode != Mode.Idle) return false;
        switch (_tool)
        {
            case NoteTool.Pen:
                _stroke = new List<V2> { w }; e.Pointer.Capture(this); InvalidateVisual(); return true;
            case NoteTool.Text:
                var hit = HitNote(sp);
                if (hit is { IsText: true }) TextRequested?.Invoke(hit.Pts[0], ToScreen(hit.Pts[0]), hit);
                else TextRequested?.Invoke(w, sp, null);
                return true;
            case NoteTool.Eraser:
                if (HitNote(sp) is { } er) { ed.Project.Annotations.Remove(er); ed.NotifyAll(); }
                return true;
        }
        return false;
    }
}
