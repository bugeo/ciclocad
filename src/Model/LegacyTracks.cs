using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Tracciati dei progetti fatti prima, quando esistevano l'interasse e le larghezze sui singoli punti. All'apertura diventano
/// tracciati a un bordo, con una larghezza sola (più i modificatori di larghezza, se servono), oppure a due bordi se la
/// larghezza cambia troppo per descriverla così. L'elemento resta dov'è: si prova ogni forma e si tiene la prima che non
/// sposta il contorno.
/// </summary>
public static class LegacyTracks
{
    /// <summary>Di quanto può spostarsi il contorno nel passaggio (m).</summary>
    const double Tol = 0.03;
    /// <summary>Oltre questo numero di cambi di larghezza l'elemento passa a due bordi.</summary>
    const int MaxVariators = 4;

    /// <summary>Tracciati portati a un bordo e a due bordi.</summary>
    public readonly record struct Result(int One, int Two)
    {
        public int Total => One + Two;
    }

    public static Result Upgrade(Project p)
    {
        int one = 0, two = 0;
        foreach (var e in p.Elements.ToList())
        {
            if (!NeedsUpgrade(p, e)) continue;
            if (Upgrade(p, e)) { if (e.Mode == ElementMode.Fill) two++; else one++; }
        }
        return new(one, two);
    }

    static bool NeedsUpgrade(Project p, Element e) =>
        e.Mode == ElementMode.Offset && e.Error == null && !e.InStack && !e.IsTree && !e.IsPoint && e.Inner.Count >= 2 && e.Outer.Count >= 2
        && (e.Centered || e.Profile.Count > 0 || OwnEdge(p, e) == null);

    static RoadEdge? OwnEdge(Project p, Element e) => e.Base.Kind == EdgeKind.Road && p.FindEdge(e.Base.Id) is { } x && x.Owner == e.Id ? x : null;

    /// <summary>Porta l'elemento a un bordo o a due bordi, lasciandolo dov'è.</summary>
    public static bool Upgrade(Project p, Element e)
    {
        var links = new Links(p, e);
        var steps = WidthSteps(e, out double w0);
        var changes = steps.Where(s => Math.Abs(s.Delta) > 0.005).ToList();
        // gli stalli dei parcheggi e i cambi di mezzeria ci sono solo con un bordo
        bool oneOk = changes.Count <= MaxVariators || e.HasStalls || e.Variators.Any(v => v.DivDelta != 0);

        if (!e.Centered)
        {
            var own = OwnEdge(p, e);
            if (own == null)
            {
                // linea presa da un altro elemento o da un bordo comune: l'elemento ne ha una sua, agganciata dov'era
                own = BorrowedLine(p, e);
                e.Base = new EdgeRef(EdgeKind.Road, own.Id); e.Start = 0; e.End = PL.Length(own.Points); e.ToEnd = true; e.Reverse = false;
            }
            if (e.Profile.Count > 0)
            {
                if (oneOk) { e.Width = w0; e.Variators = changes.Concat(e.Variators).ToList(); e.Profile = new(); }
                else
                {
                    var other = NewLine(p, e, e.Outer, null);
                    ToTwoBorders(e, new EdgeRef(EdgeKind.Road, own.Id), new EdgeRef(EdgeKind.Road, other.Id));
                }
            }
            p.Regenerate();
            links.Restore();
            return true;
        }

        var tmp = p.AddEdge("Linea di " + e.Name);
        // il bordo che si tiene: quello da cui l'elemento era stato disegnato, poi quello con più punti agganciati
        int vs = p.GetEdge(e.Base) is not null && p.FindEdge(e.Base.Id)?.Anchors is { } an0 ? Math.Sign(an0.Sum(a => a.Vs)) : 0;
        int pref = e.RefSide != 0 ? e.RefSide : vs != 0 ? vs : e.IsParking ? 1 : -1;
        double tol = changes.Count + e.Variators.Count > 0 ? 0.05 : Tol;
        Element? best = null; int bestSide = 0;
        if (oneOk)
            foreach (var (sd, how) in new[] { (pref, 0), (pref, 1), (pref, 2), (-pref, 2) })
            {
                tmp.Anchors = Anchors(p, e, sd, how);
                tmp.Points = tmp.Anchors.Select(a => new V2(a.X, a.Y)).ToList();
                if (tmp.Points.Count < 2) continue;
                p.UpdateLinkedEdges();
                var c = e.CloneAs(-1);
                c.Centered = false; c.RefSide = 0; c.Side = -sd; c.Smooth = 0; c.Reverse = false; c.Profile = new();
                c.Base = new EdgeRef(EdgeKind.Road, tmp.Id); c.Start = 0; c.End = PL.Length(tmp.Points); c.ToEnd = true;
                c.Width = w0;
                var line = PL.Dedup(tmp.Points);
                double Map(double t)
                {
                    double L = PL.Length(e.Guide);
                    if (t <= 0) return t;
                    if (t >= L) return PL.Length(line) + t - L;
                    return PL.Project(line, PL.PointAt(e.Guide, t)).Station;
                }
                c.Variators = changes.Concat(e.Variators).Select(v => new SectionVariator { T1 = Math.Round(Map(v.T1), 2), T2 = Math.Round(Map(v.T2), 2), Delta = v.Delta, DivDelta = v.DivDelta }).ToList();
                p.Build(c);
                if (c.Error != null || Deviation(c.Polygon, e.Polygon) > tol) continue;
                best = c; bestSide = sd; break;
            }

        var old = OwnEdge(p, e);
        tmp.Owner = e.Id;
        if (best != null)
        {
            e.Base = best.Base; e.Start = 0; e.End = best.End; e.ToEnd = true; e.Reverse = false; e.Other = null; e.Smooth = 0;
            e.Centered = false; e.RefSide = 0; e.Side = best.Side; e.Width = best.Width; e.Profile = new(); e.Variators = best.Variators;
        }
        else
        {
            // due bordi: quello di riferimento con i suoi agganci, se lo ridanno uguale; l'altro com'è
            bestSide = pref;
            var near = pref > 0 ? e.Inner : e.Outer; var far = pref > 0 ? e.Outer : e.Inner;
            tmp.Anchors = Anchors(p, e, pref, 0); tmp.Points = tmp.Anchors.Select(a => new V2(a.X, a.Y)).ToList();
            if (tmp.Points.Count >= 2) p.UpdateLinkedEdges();
            if (tmp.Points.Count < 2 || LineDeviation(tmp.Points, near) > 0.02) { tmp.Anchors = null; tmp.Points = PL.Dedup(near); }
            var other = NewLine(p, e, far, null);
            ToTwoBorders(e, new EdgeRef(EdgeKind.Road, tmp.Id), new EdgeRef(EdgeKind.Road, other.Id));
            bool right = pref < 0;
            tmp.Name = (right ? "Linea destra di " : "Linea sinistra di ") + e.Name; other.Name = (right ? "Linea sinistra di " : "Linea destra di ") + e.Name;
        }
        if (old != null)
        {
            if (p.Elements.Any(x => x != e && p.UsersOfEdge(old.Id).Contains(x))) old.Owner = -1; else p.Edges.Remove(old);
        }
        p.Build(e);
        // con l'interasse «Inner» era sempre il lato sinistro; ora è quello della linea
        links.Restore(swap: bestSide < 0);
        return true;
    }

    static void ToTwoBorders(Element e, EdgeRef a, EdgeRef b)
    {
        e.Mode = ElementMode.Fill; e.TwoLines = true; e.Centered = false; e.RefSide = 0; e.Side = 1; e.Smooth = 0;
        e.Base = a; e.Other = b; e.Start = 0; e.ToEnd = true; e.Reverse = false; e.Profile = new(); e.Variators = new();
    }

    static RoadEdge NewLine(Project p, Element e, List<V2> pts, List<EdgeAnchor>? an)
    {
        var ed = p.AddEdge("Linea di " + e.Name);
        ed.Owner = e.Id; ed.Points = PL.Dedup(pts); ed.Anchors = an;
        return ed;
    }

    /// <summary>Larghezza iniziale e cambi di larghezza dati dalle larghezze sui punti.</summary>
    static List<SectionVariator> WidthSteps(Element e, out double w0)
    {
        w0 = e.Width;
        if (e.Profile.Count == 0) return new();
        var tw = PL.Simplify(e.Profile.Select(q => new V2(q.T, q.W)).ToList(), 0.01);
        w0 = Math.Round(tw[0].Y, 2);
        if (e.Profile.Max(q => q.W) - e.Profile.Min(q => q.W) <= 0.015) { w0 = Math.Round(e.Profile.Average(q => q.W), 2); return new(); }
        var res = new List<SectionVariator>(); double w = w0;
        for (int i = 1; i < tw.Count; i++)
        {
            double d = Math.Round(tw[i].Y - w, 2);   // gli arrotondamenti non si sommano
            if (Math.Abs(d) < 0.005) continue;
            res.Add(new SectionVariator { T1 = tw[i - 1].X, T2 = tw[i].X, Delta = d });
            w += d;
        }
        return res;
    }

    /// <summary>
    /// Punti del bordo sd (1 sinistro, −1 destro) di un tracciato su interasse. how: 0 = i punti dell'interasse riportati sul
    /// bordo, con agganci e curve; 1 = come 0, ma le curve diventano punti; 2 = il bordo com'è, senza agganci.
    /// </summary>
    static List<EdgeAnchor> Anchors(Project p, Element e, int sd, int how)
    {
        var side = sd > 0 ? e.Inner : e.Outer;
        static EdgeAnchor At(V2 q) => new() { X = q.X, Y = q.Y };
        var ax = p.FindEdge(e.Base.Id);
        if (how == 2 || ax == null || e.Base.Kind != EdgeKind.Road) return PL.Simplify(PL.Dedup(side), 0.005).Select(At).ToList();
        var an = ax.Anchors is { Count: >= 2 } a0 ? a0 : ax.Points.Select(At).ToList();
        var nodes = new List<V2>();
        foreach (var a in an)
        {
            if (a.Vs == sd) { nodes.Add(a.El >= 0 && p.Find(a.El) is { } h && Project.AnchorPoint(h, a.S, a.Sd) is { } q ? q : a.El >= 0 ? new V2(a.X, a.Y) : new V2(a.Fx, a.Fy)); continue; }
            var (t, m, k) = e.Miter(new V2(a.X, a.Y));
            nodes.Add(PL.PointAt(e.Guide, t) + m * (sd * e.WidthAt(t) / 2 * k));
        }
        if (e.Reverse) { an = Enumerable.Reverse(an).ToList(); nodes.Reverse(); }
        var res = new List<EdgeAnchor>();
        for (int i = 0; i < an.Count; i++)
        {
            var a = an[i]; var n = At(nodes[i]);
            n.Auto = a.Auto && a.Vs != sd;
            if (a.Vs == sd && a.El >= 0) { n.El = a.El; n.S = a.S; n.Sd = a.Sd; }
            bool last = i + 1 >= an.Count, expand = false;
            if (how == 0 && a.Curve)
            {
                // la maniglia si accorcia o si allunga come i tratti accanto
                double o = 0, w = 0;
                foreach (int j in new[] { i - 1, i + 1 })
                    if (j >= 0 && j < an.Count) { o += V2.Dist(new V2(an[j].X, an[j].Y), new V2(a.X, a.Y)); w += V2.Dist(nodes[j], nodes[i]); }
                double f = o > 1e-6 ? w / o : 1;
                n.Curve = true; n.Hx = a.Hx * f; n.Hy = a.Hy * f;
            }
            if (!last)
            {
                var b = an[i + 1];
                bool curve = a.Curve || b.Curve;
                if (a.Follow && !e.Reverse && a.Vs == sd && b.Vs == sd && !curve) { n.Follow = true; n.Bg = a.Bg == null ? null : new(a.Bg); }
                else if (a.Follow) expand = true;
                else if (curve) expand = how != 0;
                else if (a.SmoothNext) { if (how == 0) n.SmoothNext = true; else expand = true; }
            }
            res.Add(n);
            if (!expand) continue;
            double s0 = PL.Project(side, nodes[i]).Station, s1 = PL.Project(side, nodes[i + 1]).Station;
            if (s1 - s0 < 0.05) continue;
            var path = PL.Simplify(PL.Sub(side, s0, s1), 0.01);
            foreach (var q in path.Skip(1).Take(path.Count - 2)) res.Add(At(q));
        }
        return res;
    }

    /// <summary>Linea propria per un tracciato che ne usava una non sua: agganciata a dov'era, se così resta uguale.</summary>
    static RoadEdge BorrowedLine(Project p, Element e)
    {
        var pts = PL.Dedup(e.Inner);
        var own = NewLine(p, e, pts, null);
        bool closed = V2.Dist(pts[0], pts[^1]) < 1e-6;
        if (e.Base.Kind is EdgeKind.Outer or EdgeKind.Inner && !closed && p.Find(e.Base.Id) is { Error: null, Mode: ElementMode.Offset } h)
        {
            int sd = e.Base.Kind == EdgeKind.Outer ? 1 : -1;
            own.Anchors = new[] { pts[0], pts[^1] }.Select(q => new EdgeAnchor { X = q.X, Y = q.Y, El = h.Id, Sd = sd, S = PL.Project(h.Guide, q).Station }).ToList();
            own.Anchors[0].Follow = true;
        }
        else if (e.Base.Kind == EdgeKind.Road && !e.Reverse && p.FindEdge(e.Base.Id) is { Anchors.Count: >= 2 } src && LineDeviation(src.Points, pts) < 0.01)
            own.Anchors = src.Anchors!.Select(a => new EdgeAnchor { X = a.X, Y = a.Y, El = a.El, S = a.S, Sd = a.Sd, Follow = a.Follow, Bg = a.Bg == null ? null : new(a.Bg), Auto = a.Auto, Curve = a.Curve, Hx = a.Hx, Hy = a.Hy, SmoothNext = a.SmoothNext }).ToList();
        if (own.Anchors != null)
        {
            p.UpdateLinkedEdges();
            if (LineDeviation(own.Points, pts) > 0.02) { own.Anchors = null; own.Points = pts; }
        }
        return own;
    }

    /// <summary>Distanza massima tra due linee (ogni punto dell'una dall'altra e viceversa).</summary>
    public static double LineDeviation(List<V2> a, List<V2> b)
    {
        if (a.Count < 2 || b.Count < 2) return double.MaxValue;
        static double One(List<V2> x, List<V2> y)
        {
            double L = PL.Length(x), m = x.Max(q => PL.Project(y, q).Distance), step = Math.Max(0.5, L / 400);
            for (double s = step; s < L; s += step) m = Math.Max(m, PL.Project(y, PL.PointAt(x, s)).Distance);
            return m;
        }
        return Math.Max(One(a, b), One(b, a));
    }

    /// <summary>Distanza massima tra due contorni chiusi.</summary>
    public static double Deviation(List<V2> a, List<V2> b) =>
        a.Count < 3 || b.Count < 3 ? double.MaxValue : LineDeviation(a.Append(a[0]).ToList(), b.Append(b[0]).ToList());

    /// <summary>
    /// Chi si appoggia all'elemento (linee agganciate ai suoi lati, elementi che usano un suo bordo, sezioni): si prende nota
    /// di dove sta prima di cambiare la linea dell'elemento, e dopo lo si rimette lì.
    /// </summary>
    public class Links
    {
        readonly Project _p; readonly Element _e;
        readonly List<(EdgeAnchor a, V2 q)> _anchors = new();
        readonly List<(CrossSection s, V2 a, V2 b)> _sections;

        public Links(Project p, Element e)
        {
            _p = p; _e = e;
            foreach (var ed in p.Edges)
                foreach (var a in ed.Anchors ?? new())
                    if (a.El == e.Id) _anchors.Add((a, Project.AnchorPoint(e, a.S, a.Sd) ?? new V2(a.X, a.Y)));
            _sections = p.Sections.Where(s => s.ElementId == e.Id).Select(s => (s, s.A, s.B)).ToList();
        }

        /// <summary>Il lato della linea (Inner) e quello opposto (Outer) si scambiano.</summary>
        public void SwapSides()
        {
            EdgeRef Swap(EdgeRef r) => r.Id == _e.Id && r.Kind is EdgeKind.Inner or EdgeKind.Outer ? new EdgeRef(r.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, r.Id) : r;
            foreach (var o in _p.Elements)
            {
                if (o == _e) continue;
                o.Base = Swap(o.Base);
                if (o.Other is { } oo) o.Other = Swap(oo);
            }
            foreach (var (a, _) in _anchors) a.Sd = -a.Sd;
        }

        public void Restore(bool swap = false)
        {
            if (swap) SwapSides();
            if (_e.Guide.Count >= 2)
                foreach (var (a, q) in _anchors) a.S = PL.Project(_e.Guide, q).Station;
            _p.Regenerate();
            foreach (var (s, a, b) in _sections) { s.A = a; s.B = b; s.MoveTo(_e); s.Sync(_p); }
        }
    }
}
