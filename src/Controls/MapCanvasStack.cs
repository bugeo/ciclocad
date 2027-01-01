using Avalonia;
using Avalonia.Media;
using CicloCAD.Geometry;
using CicloCAD.Model;

namespace CicloCAD.Controls;

/// <summary>Stack sulla mappa: pulsanti «+» sui bordi e sul bordo interno di ogni elemento, tratti in cui le larghezze non tornano.</summary>
public partial class MapCanvas
{
    static readonly IBrush StackMissFill = B("#E53935", 90), StackExcFill = B("#FB8C00", 70), StackExcLine = B("#EF6C00");
    const double StackBtnR = 12;
    readonly List<(Point c, int side, int index)> _stackBtns = new();
    int? _hoverStackBtn;
    /// <summary>Clic su un «+» dello stack: bordo (1 sinistro, −1 destro) e posizione del nuovo elemento da quel bordo.</summary>
    public event Action<int, int>? StackAddRequested;
    /// <summary>Spazio coperto dai riquadri ai lati della mappa (px): i «+» si mettono dove si vedono.</summary>
    public Thickness Covered { get; set; }

    /// <summary>Elemento da mettere in evidenza: quello della riga di «Ottimizza» sotto il mouse (0 = nessuno).</summary>
    public int HighlightId { get => _highlight; set { if (_highlight != value) { _highlight = value; InvalidateVisual(); } } }
    int _highlight;
    static readonly IBrush LightFill = B("#FF5A0A", 70);
    static readonly Pen LightHalo = new(Brushes.White, 7, lineJoin: PenLineJoin.Round), LightLine = new(B("#FF5A0A"), 3.5, lineJoin: PenLineJoin.Round);

    void DrawHighlight(DrawingContext ctx, Project p)
    {
        if (_highlight == 0 || p.Find(_highlight) is not { } e) return;
        foreach (var part in (e.Parts ?? new()).Prepend(e))   // un opzionale può essere in più tratti
        {
            if (part.Error != null || part.Polygon.Count < 3) continue;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(ToScreen(part.Polygon[0]), true);
                foreach (var v in part.Polygon.Skip(1)) c.LineTo(ToScreen(v));
                c.EndFigure(true);
            }
            ctx.DrawGeometry(null, LightHalo, g); ctx.DrawGeometry(LightFill, LightLine, g);
        }
    }

    /// <summary>Il «+» di «Ottimizza» sotto il mouse: lo stack, e gli elementi a sinistra e a destra del punto (0 = il bordo dello stack).</summary>
    public (int stack, int left, int right)? HighlightGap { get => _gap; set { if (_gap != value) { _gap = value; InvalidateVisual(); } } }
    (int stack, int left, int right)? _gap;

    /// <summary>I due bordi tra cui entrerebbe un nuovo elemento.</summary>
    void DrawGap(DrawingContext ctx, Project p, int stack, int left, int right)
    {
        if (p.Find(stack) is not { Error: null, Stack: { Rungs: { Count: > 0 } r } } s || s.Inner.Count < 2 || s.Outer.Count < 2) return;
        var edges = new List<List<V2>>();
        void Side(int id, bool leftEdge)
        {
            if (id == 0)
            {
                // il bordo dello stack da quella parte
                var m = r[r.Count / 2]; var at = leftEdge ? m.Q : m.P;
                edges.Add(PL.Project(s.Inner, at).Distance <= PL.Project(s.Outer, at).Distance ? s.Inner : s.Outer); return;
            }
            if (p.Find(id) is not { } e) return;
            // Inner è dalla parte del bordo dello stack a cui l'elemento è agganciato
            foreach (var part in (e.Parts ?? new()).Prepend(e)) if (part.Error == null) edges.Add(leftEdge == (e.StackSide >= 0) ? part.Inner : part.Outer);
        }
        Side(left, false); Side(right, true);
        var gs = edges.Where(l => l.Count >= 2).Select(l =>
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(ToScreen(l[0]), false); foreach (var v in l.Skip(1)) c.LineTo(ToScreen(v)); c.EndFigure(false); }
            return g;
        }).ToList();
        foreach (var g in gs) ctx.DrawGeometry(null, GapHalo, g);
        foreach (var g in gs) ctx.DrawGeometry(null, GapLine, g);
    }
    static readonly Pen GapHalo = new(Brushes.White, 9, lineJoin: PenLineJoin.Round), GapLine = new(B("#FF5A0A"), 5, lineJoin: PenLineJoin.Round);

    /// <summary>Mentre «Ottimizza» è aperto: per ogni elemento, la linea su cui si misura la sua larghezza nel punto sotto il mouse, e la larghezza.</summary>
    public IReadOnlyList<(V2 p, V2 q, string text)> HereLines { get => _hereLines; set { if (!_hereLines.SequenceEqual(value)) { _hereLines = value; InvalidateVisual(); } } }
    IReadOnlyList<(V2 p, V2 q, string text)> _hereLines = Array.Empty<(V2, V2, string)>();
    static readonly Pen HereHalo = new(Brushes.White, 6, lineCap: PenLineCap.Round), HerePen = new(B("#D500F9"), 2.5, lineCap: PenLineCap.Round);

    static readonly IBrush HereText = Brushes.White, HereBack = B("#8E00A8");

    void DrawHere(DrawingContext ctx)
    {
        // come una quota: un trattino a ogni capo, per vedere dove finisce un elemento e comincia l'altro
        var ls = _hereLines.Select(h => (a: ToScreen(h.p), b: ToScreen(h.q))).ToList();
        foreach (var pen in new[] { HereHalo, HerePen })
            foreach (var (a, b) in ls)
            {
                var d = b - a; double l = Math.Sqrt(d.X * d.X + d.Y * d.Y); if (l < 1) continue;
                var n = new Vector(-d.Y, d.X) * (6 / l);
                ctx.DrawLine(pen, a, b); ctx.DrawLine(pen, a - n, a + n); ctx.DrawLine(pen, b - n, b + n);
            }
        // la larghezza accanto alla sua linea: a destra, o dal primo lato dove non copre le altre
        var used = new List<Rect>();
        for (int i = 0; i < ls.Count; i++)
        {
            var (a, b) = ls[i]; var d = b - a; double l = Math.Max(1, Math.Sqrt(d.X * d.X + d.Y * d.Y)); var n = new Vector(-d.Y, d.X) / l; if (n.X < 0 || Math.Abs(n.X) < 0.01 && n.Y > 0) n = -n;
            var ft = Text(_hereLines[i].text, 13, HereText, true); double w = ft.Width + 10, h = ft.Height + 4;
            // quanto spazio serve dalla linea al centro della scritta
            double off = 11 + (Math.Abs(n.X) * w + Math.Abs(n.Y) * h) / 2, step = Math.Abs(n.X) * w + Math.Abs(n.Y) * h + 3; Rect box = default;
            foreach (double o in new[] { off, -off, off + step, -off - step, off + 2 * step, -off - 2 * step })
            {
                var c = a + d / 2 + n * o; box = new Rect(c.X - w / 2, c.Y - h / 2, w, h);
                if (!used.Any(u => u.Intersects(box))) break;
            }
            used.Add(box); ctx.DrawRectangle(HereBack, null, box, 4, 4); ctx.DrawText(ft, new Point(box.X + 5, box.Y + 2));
        }
    }

    int? HitStackBtn(Point sp)
    {
        for (int i = 0; i < _stackBtns.Count; i++) if (Point.Distance(_stackBtns[i].c, sp) <= StackBtnR + 2) return i;
        return null;
    }

    /// <summary>Il nome dello stack si scrive solo finché è vuoto o quando è selezionato: sotto ci sono i nomi degli elementi.</summary>
    static bool StackLabelOn(Editor ed, Element e) => !e.IsStack || e.Stack is not { Lines.Count: > 0 };

    /// <summary>Fascia cliccabile fuori dai due bordi di stack e strade (px dello schermo: uguale a ogni zoom).</summary>
    const double StackBand = 10;
    static readonly IBrush StackLine = B("#6A4FA0"), StackBandFill = B("#6A4FA0", 105), StackBandHot = B("#6A4FA0", 190),
        RoadLine = B("#5B6B82"), RoadBandFill = B("#5B6B82", 105), RoadBandHot = B("#5B6B82", 190);
    Element? _hoverStack;

    static bool HasBand(Element e) => e.IsContainer && e.Error == null && e.Polygon.Count >= 3;

    /// <summary>I bordi che portano la fascia: il sinistro e il destro; per una strada disegnata come poligono tutto il contorno.</summary>
    static List<V2>[] BandLines(Element e) => e.Mode == ElementMode.Polygon ? new[] { e.Polygon.Append(e.Polygon[0]).ToList() } : new[] { e.Inner, e.Outer };

    /// <summary>I bordi sinistro e destro di ogni stack e di ogni strada: una linea sul bordo vero e una fascia che si estende solo verso l'esterno.
    /// Si vede anche quando gli elementi riempiono lo stack o la strada; non fa parte del disegno (niente stampe né esportazioni).</summary>
    void DrawStackBands(DrawingContext ctx, Editor ed)
    {
        foreach (var e in ed.Project.Shown.Where(HasBand).OrderBy(e => e.IsStack))   // uno stack sul bordo della strada resta sopra
        {
            if (EditingThis(ed, e)) continue;
            // tutto tranne l'interno: la fascia resta fuori anche in curva e sugli spigoli
            var bb = BBox.Of(e.Polygon); double m = 3 * StackBand / _s;
            var outside = new StreamGeometry();
            using (var c = outside.Open())
            {
                c.SetFillRule(FillRule.EvenOdd);
                void Fig(IEnumerable<Point> ps) { bool first = true; foreach (var q in ps) { if (first) c.BeginFigure(q, true); else c.LineTo(q); first = false; } c.EndFigure(true); }
                Fig(new[] { new Point(bb.MinX - m, bb.MinY - m), new Point(bb.MaxX + m, bb.MinY - m), new Point(bb.MaxX + m, bb.MaxY + m), new Point(bb.MinX - m, bb.MaxY + m) });
                Fig(e.Polygon.Select(v => new Point(v.X, v.Y)));
            }
            bool hot = ReferenceEquals(e, _hoverStack) || ReferenceEquals(e, ed.Selected);
            using (ctx.PushGeometryClip(outside))
                foreach (var l in BandLines(e))
                    ctx.DrawGeometry(null, P(e.IsRoad ? hot ? RoadBandHot : RoadBandFill : hot ? StackBandHot : StackBandFill, 2 * StackBand, null, PenLineCap.Flat), e.Mode == ElementMode.Polygon ? Line(e.Polygon, true, true) : Line(l));
            foreach (var l in BandLines(e)) ctx.DrawGeometry(null, P(e.IsRoad ? RoadLine : StackLine, 2, null, PenLineCap.Flat), e.Mode == ElementMode.Polygon ? Line(e.Polygon, true, true) : Line(l));
        }
    }

    /// <summary>Lo stack o la strada di cui si tocca il bordo (se i bordi coincidono, lo stack): sulla linea o sulla fascia esterna. Un elemento vicino troppo sottile
    /// a questo zoom (la fascia lo coprirebbe tutto) ha la precedenza.</summary>
    Element? HitStackBand(Editor ed, V2 w)
    {
        Element? best = null; double bd = StackBand / _s;
        foreach (var e in ed.Project.Shown.Where(HasBand).OrderBy(e => e.IsStack))
        {
            bool inside = PL.PointInRing(e.Polygon, w);
            foreach (var l in BandLines(e))
            {
                if (l.Count < 2) continue;
                double d = PL.Project(l, w).Distance;
                if (d <= (inside ? 2 / _s : StackBand / _s) && d <= bd + (e.IsStack && best is { IsRoad: true } ? 1 / _s : 0)) { bd = d; best = e; }
            }
        }
        if (best != null && ed.ElementAt(w) is { IsContainer: false } o && o.StackId != best.Id && o.Mode != ElementMode.Polygon
            && o.Metrics.WMean * _s < 1.6 * StackBand && bd > 3 / _s) return null;
        return best;
    }

    /// <summary>Frecce per proseguire lo stack selezionato: capo (0 inizio, 1 fine) e centro del pulsante.</summary>
    readonly List<(int end, Point c)> _stackArrows = new();
    int? _hoverStackArrow;
    /// <summary>Clic su una freccia: prosegui lo stack da quel capo (0 inizio, 1 fine).</summary>
    public event Action<int>? StackContinueRequested;

    int? HitStackArrow(Point sp)
    {
        foreach (var (end, c) in _stackArrows) if (Point.Distance(c, sp) <= 18) return end;
        return null;
    }

    /// <summary>Oltre ogni capo dello stack, a metà della testata, una freccia verso l'esterno con «inizio» o «fine» accanto.</summary>
    void DrawStackArrows(DrawingContext ctx, List<StackRung> rungs)
    {
        foreach (int end in new[] { 0, 1 })
        {
            var r = end == 1 ? rungs[^1] : rungs[0]; Point p = ToScreen(r.P), q = ToScreen(r.Q); var m = p + (q - p) / 2;
            // verso l'esterno: perpendicolare alla testata, dalla parte opposta allo stack
            var d = q - p; double l = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (l < 1e-6) continue;
            var un = new Vector(-d.Y, d.X) / l;
            int i = end == 1 ? rungs.Count - 1 : 0, step = end == 1 ? -1 : 1;
            for (int k = i + step; k >= 0 && k < rungs.Count; k += step)
            {
                var o = m - ToScreen((rungs[k].P + rungs[k].Q) * 0.5); double s = o.X * un.X + o.Y * un.Y;
                if (Math.Abs(s) < 1e-3) continue;
                if (s < 0) un = -un;
                break;
            }
            var c = m + un * 34;
            _stackArrows.Add((end, c));
            DrawArrowBadge(ctx, c, un, _hoverStackArrow == end);
            Label(ctx, c + new Vector(un.X < -0.3 ? -56 : 22, -8), end == 1 ? "fine" : "inizio", TextBrush);
        }
    }

    void DrawStackButtons(DrawingContext ctx, StackLayout lay, bool arrows)
    {
        var rungs = lay.Rungs;
        if (rungs.Count == 0) return;
        if (arrows) DrawStackArrows(ctx, rungs);
        else
        {
            Label(ctx, ToScreen((rungs[0].P + rungs[0].Q) * 0.5) + new Vector(8, -22), "inizio", TextBrush);
            Label(ctx, ToScreen((rungs[^1].P + rungs[^1].Q) * 0.5) + new Vector(8, 6), "fine", TextBrush);
        }

        // la traversa a metà dello stack; se non si vede, quella visibile più vicina al centro della vista
        var view = new Rect(Bounds.Size).Deflate(Covered).Deflate(30);
        Point Mid(int i) => ToScreen((rungs[i].P + rungs[i].Q) * 0.5);
        int At(double s) { int lo = 0, hi = rungs.Count - 1; while (lo < hi) { int m = (lo + hi) / 2; if (rungs[m].S < s) lo = m + 1; else hi = m; } return lo; }
        int k = At(lay.Length / 2);
        if (!view.Contains(ToScreen(rungs[k].P)) || !view.Contains(ToScreen(rungs[k].Q)))
        {
            var c = view.Center; double best = double.MaxValue;
            for (int i = 0; i < rungs.Count; i++) { double d = Point.Distance(Mid(i), c); if (d < best) { best = d; k = i; } }
        }

        // ogni «+» sta sul suo bordo; se si toccherebbero, quello dopo si sposta più avanti o più indietro lungo lo stesso bordo
        double gap = 2 * StackBtnR + 5;
        var btns = Editor.StackPlusPoints(lay, k).OrderBy(b => V2.Dist(b.p, rungs[k].P)).ToList();
        for (int n = 0; n < btns.Count; n++)
        {
            var (p, side, index) = btns[n];
            // i due elementi più interni si toccano: un pulsante solo
            if (n > 0 && index > 0 && btns[n - 1].index > 0 && btns[n - 1].side != side && V2.Dist(p, btns[n - 1].p) < 0.02) continue;
            Point c = ToScreen(p);
            for (int tr = 0; tr < 2 * btns.Count + 2 && _stackBtns.Any(o => Point.Distance(o.c, c) < gap); tr++)
            {
                double s = rungs[k].S + (tr % 2 == 0 ? 1 : -1) * (tr / 2 + 1) * gap / _s;
                if (s < 0 || s > lay.Length) continue;
                int j = At(s);
                c = ToScreen(Editor.StackPlusPoints(lay, j).First(o => o.side == side && o.index == index).p);
            }
            if (_stackBtns.Any(o => Point.Distance(o.c, c) < gap - 3)) continue;   // troppo lontani per starci tutti: avvicinandosi ricompare
            _stackBtns.Add((c, side, index));
        }
        // il «+» sotto il mouse: i bordi tra cui entra il nuovo elemento
        if (_hoverStackBtn is { } hv && hv < _stackBtns.Count && _ed is { CurrentStack: { } cs } he)
        {
            var ids = StackCalc.Items(he.Project, cs).Select(e => e.Id).ToList(); var (_, sd, ix) = _stackBtns[hv];
            int g = sd > 0 ? ix : ids.Count - ix;
            DrawGap(ctx, he.Project, cs.Id, g > 0 ? ids[g - 1] : 0, g < ids.Count ? ids[g] : 0);
        }
        for (int i = 0; i < _stackBtns.Count; i++)
        {
            var c = _stackBtns[i].c;
            ctx.DrawEllipse(_hoverStackBtn == i ? SideBtnHot : SideBtnFill, new Pen(Brushes.White, 2), c, StackBtnR, StackBtnR);
            var pp = new Pen(Brushes.White, 2.4, lineCap: PenLineCap.Round);
            ctx.DrawLine(pp, c + new Vector(-5.5, 0), c + new Vector(5.5, 0));
            ctx.DrawLine(pp, c + new Vector(0, -5.5), c + new Vector(0, 5.5));
        }
    }

    void DrawStackIssueLabels(DrawingContext ctx, Editor ed)
    {
        foreach (var st in ed.Project.Shown)
            if (st.Stack is { } lay)
                foreach (var i in lay.Issues)
                {
                    // al centro del tratto, spostata verso il bordo di sinistra per non coprire i «+»
                    var r = lay.Rungs.MinBy(q => Math.Abs(q.S - (i.S0 + i.S1) / 2));
                    if ((i.S1 - i.S0) * _s < 24 && !ReferenceEquals(st, ed.CurrentStack)) continue;
                    var at = ToScreen(r.P); var d = ToScreen(r.P) - ToScreen(r.Q); double l = Math.Max(1, Math.Sqrt(d.X * d.X + d.Y * d.Y));
                    Label(ctx, at + d / l * 26 + new Vector(-40, -8), (i.Gap < 0 ? "mancano " : "avanzano ") + Math.Abs(i.Gap).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " m",
                        i.Gap < 0 ? ErrBrush : StackExcLine, true);
                }
    }
}
