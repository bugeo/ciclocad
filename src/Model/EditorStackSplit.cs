using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>«Scomponi»: il contenitore sparisce e i suoi elementi diventano elementi normali, fermi dove sono.</summary>
public partial class Editor
{
    /// <summary>
    /// Scompone uno stack. Chi ha una larghezza (con gli eventuali variatori) diventa un tracciato regolare; i cuscinetti e chi segue lo
    /// stack punto per punto un tracciato irregolare con le sue due linee; un opzionale interrotto un elemento per ogni tratto.
    /// Ogni regolare parte dal bordo di quello prima, e le linee degli irregolari seguono i bordi dei vicini: niente vuoti.
    /// </summary>
    public void SplitStack(Element stack)
    {
        if (!stack.IsStack || Mode != Mode.Idle) return;
        var kids = StackCalc.Items(Project, stack);
        if (stack.Error != null || kids.Count == 0) { Message = $"{stack.Name} non ha elementi da lasciare."; NotifyAll(); return; }

        // le sezioni appoggiate allo stack o ai suoi elementi: dove sono adesso
        var ids = kids.Select(k => k.Id).Append(stack.Id).ToHashSet();
        var secs = Project.Sections.Where(s => s.ElementId is { } id && ids.Contains(id)).Select(s => (s, s.A, s.B, id: s.ElementId!.Value)).ToList();

        // chi era agganciato al contorno di uno di questi elementi resta dov'è
        foreach (int id in ids) FreezeLinksTo(id);
        foreach (var x in Project.Elements.Where(x => !ids.Contains(x.Id)).ToList())
        {
            EdgeRef Own(EdgeRef q) => q.Kind != EdgeKind.Road && ids.Contains(q.Id) && Project.GetEdge(q) is { Count: >= 2 } pts ? new EdgeRef(EdgeKind.Road, OwnLine(x, new(pts), "Linea").Id) : q;
            x.Base = Own(x.Base); if (x.Other is { } xo) x.Other = Own(xo);
        }

        // ogni pezzo diventa un elemento a sé, con i bordi che ha adesso
        var pieces = new List<Loose>(); var lost = new List<string>();
        foreach (var k in kids)
        {
            var ps = (k.Parts ?? new()).Prepend(k).ToList();
            if (k.Error != null) { lost.Add(k.Name); Project.Elements.Remove(k); Project.Edges.RemoveAll(x => x.Owner == k.Id); continue; }
            int at = Project.Elements.IndexOf(k);
            var made = ps.Select(q => new Loose { E = q, Left = k.StackSide >= 0, Whole = ps.Count == 1 && q.FullSpan == null, Irregular = q.StackIrregular,
                Near = new(q.Inner), Far = new(q.Outer), Vars = Tapered(q), W = q.Width, Side = q.Side }).ToList();
            foreach (var l in made)
            {
                // larghezza esplicita: quella che ha davvero, anche dove lo stack l'aveva cambiata per tutta la lunghezza
                if (l.E.Variators.Count == 0 && l.E.Metrics.WMax > 0) l.W = Math.Round(l.E.Metrics.WMax, 2);
                else if (l.Vars.Count > 0 && l.Whole && l.Vars[0] is { T1: 0, T2: 0 } j0) { l.W = Math.Round(l.W + j0.Delta, 2); l.Vars.RemoveAt(0); }
            }
            for (int i = 0; i < made.Count; i++)
            {
                var l = made[i];
                if (i > 0)
                {
                    string name = l.E.Name; l.E = k.CloneAs(Project.NextId++); l.E.Name = name;
                    Project.Elements.Insert(at + i, l.E);
                }
                pieces.Add(l);
            }
        }
        Project.Elements.Remove(stack); Project.Edges.RemoveAll(x => x.Owner == stack.Id && !Project.UsersOfEdge(x.Id).Any());
        foreach (var l in pieces)
        {
            var e = l.E;
            e.LeaveStack();
            if (OwnEdge(e.Base, e) is { } old) Project.Edges.Remove(old);
            e.Base = new EdgeRef(EdgeKind.Road, OwnLine(e, l.Near, "Linea").Id); e.Other = null;
            e.Start = 0; e.End = PL.Length(l.Near); e.ToEnd = true; e.Reverse = false; e.Centered = false; e.RefSide = 0; e.Smooth = 0;
            e.Profile = new(); e.Variators = new();
            if (l.Irregular)
            {
                e.Other = new EdgeRef(EdgeKind.Road, OwnLine(e, l.Far, "Linea").Id);
                e.Mode = ElementMode.Fill; e.TwoLines = true;
            }
        }

        var axes = new List<(Loose l, List<V2> pts)>();
        foreach (var l in pieces.Where(x => !x.Irregular)) { MakeRegular(l); axes.Add((l, OwnEdge(l.E.Base, l.E)!.Points)); }
        for (int i = 0; i < 4; i++) Project.Regenerate();
        // se in un punto molto spigoloso il bordo di partenza non basta a tenere ferma la linea, la tengono ferma i suoi punti
        foreach (var (l, pts) in axes)
            if (OwnEdge(l.E.Base, l.E) is { Anchors: { } an } own && an.Count == pts.Count && an.Zip(pts).Any(z => V2.Dist(new V2(z.First.X, z.First.Y), z.Second) > 0.1))
            { for (int i = 0; i < an.Count; i++) { an[i].Vs = 0; an[i].X = pts[i].X; an[i].Y = pts[i].Y; } own.Points = new(pts); }
        Project.Regenerate();
        foreach (var l in pieces.Where(x => x.Irregular)) NameLines(l.E);

        foreach (var (s, a, b, id) in secs)
        {
            s.A = a; s.B = b;
            var to = pieces.FirstOrDefault(x => x.E.Id == id) ?? pieces.FirstOrDefault(x => !x.Irregular) ?? pieces.FirstOrDefault();
            if (to != null) s.MoveTo(to.E); else s.ElementId = null;
        }
        Project.Regenerate();
        Selected = null; GroupSel.Clear(); VarSel = -1;
        Message = $"{stack.Name} scomposto: {(pieces.Count == 1 ? "il suo elemento ora è indipendente" : $"i suoi {pieces.Count} elementi ora sono indipendenti")} e si modifica{(pieces.Count == 1 ? "" : "no")} uno per uno."
            + (lost.Count > 0 ? $" Tolti perché non avevano spazio in nessun punto: {string.Join(", ", lost)}." : "");
        NotifyAll();
    }

    sealed class Loose
    {
        public Element E = null!; public bool Left, Whole, Irregular;
        public List<V2> Near = null!, Far = null!; public List<SectionVariator> Vars = null!; public double W; public int Side;
    }

    /// <summary>Variatori di un pezzo di stack, con i raccordi alle estremità dove l'opzionale si interrompe.</summary>
    static List<SectionVariator> Tapered(Element q)
    {
        var vs = q.Variators.Select(v => new SectionVariator { T1 = v.T1, T2 = v.T2, Delta = v.Delta }).ToList();
        if (q.FullSpan is not { } fs || q.StackIrregular) return vs;
        double L = PL.Length(q.Guide), w0 = vs.Count == 0 && q.Metrics.WMax > 0 ? Math.Round(q.Metrics.WMax, 2) : q.Width; double W(double t) => w0 + vs.Sum(v => v.Delta * v.Ramp(t));
        const double tip = 0.05;   // la punta del raccordo: la larghezza più piccola possibile
        double a = Math.Round(fs.a, 2), b = Math.Round(fs.b, 2), wa = W(a) - tip, wb = W(b) - tip;
        var res = new List<SectionVariator>();
        if (a > 0.05) { res.Add(new() { T1 = 0, T2 = 0, Delta = Math.Round(-wa, 4) }); res.Add(new() { T1 = 0, T2 = a, Delta = Math.Round(wa, 4) }); }
        res.AddRange(vs);
        if (b < L - 0.05) res.Add(new() { T1 = b, T2 = Math.Round(L, 2), Delta = Math.Round(-wb, 4) });
        return res;
    }

    /// <summary>
    /// Tracciato regolare: larghezza e variatori espliciti, con il bordo di partenza come riferimento e una vertebra per ogni spigolo e
    /// per ogni capo dei variatori (non più di quelle che servono: vedi KeepClean).
    /// </summary>
    void MakeRegular(Loose l)
    {
        var e = l.E; int side = l.Side;   // da che parte sta l'elemento rispetto al bordo di partenza (1 = a sinistra)
        double L = PL.Length(l.Near);
        double W(double t) => Math.Max(0.05, l.W + l.Vars.Sum(v => v.Delta * v.Ramp(t)));
        double End(double t) => t < 0.05 ? 0 : t > L - 0.05 ? L : t;
        var st = new List<double>();
        foreach (var t in new[] { 0, L }.Concat(l.Vars.SelectMany(v => new[] { End(v.T1), End(v.T2) }))
                     .Concat(PL.Simplify(l.Near, 0.02).Select(q => End(PL.Project(l.Near, q).Station))))
            if (st.All(x => Math.Abs(x - t) > 0.05)) st.Add(t);
        st.Sort();
        if (st.Count < 2) return;
        KeepClean(st, l.Near, W, side);
        var near = st.Select(t => PL.PointAt(l.Near, t)).ToList(); var axis = Shift(near, st, W, side * 0.5);

        // con un raccordo a zero l'asse è molto inclinato e la linea resta ferma per punti, se no per il bordo di partenza
        bool taper = Math.Min(W(0), W(L)) < 0.06;
        var line = OwnEdge(e.Base, e)!; line.Points = new(axis);
        line.Anchors = axis.Select((p, i) => new EdgeAnchor { X = p.X, Y = p.Y, Fx = near[i].X, Fy = near[i].Y, Vs = taper ? 0 : -side }).ToList();
        e.Mode = ElementMode.Offset; e.Centered = true; e.TwoLines = false; e.Side = 1; e.RefSide = -side;
        e.Width = l.W; e.Profile = new();
        var cum = PL.Cumulative(axis);
        double T(double t)   // dalla progressiva sul bordo di partenza a quella sull'asse
        {
            int i = 1; while (i < st.Count - 1 && st[i] < t) i++;
            double k = (Math.Clamp(t, st[i - 1], st[i]) - st[i - 1]) / Math.Max(1e-9, st[i] - st[i - 1]);
            return Math.Round(cum[i - 1] + (cum[i] - cum[i - 1]) * k, 3);
        }
        e.Variators = l.Vars.Select(v => new SectionVariator { T1 = T(End(v.T1)), T2 = T(End(v.T2)), Delta = v.Delta }).ToList();
        e.Start = 0; e.End = cum[^1]; e.ToEnd = true;
    }

    /// <summary>Linea parallela a quella di partenza, spostata di una parte della larghezza e con gli spigoli sulla bisettrice.</summary>
    static List<V2> Shift(List<V2> line, List<double> st, Func<double, double> width, double part)
    {
        var res = new List<V2>();
        for (int i = 0; i < line.Count; i++)
        {
            var n1 = (line[Math.Max(1, i)] - line[Math.Max(1, i) - 1]).Norm().LeftNormal;
            var n2 = (line[Math.Min(line.Count - 1, i + 1)] - line[Math.Min(line.Count - 1, i + 1) - 1]).Norm().LeftNormal;
            var m = n1 + n2; m = m.Len < 1e-6 ? n1 : m * (1 / m.Len); double c = V2.Dot(m, n1);
            res.Add(line[i] + m * (part * width(st[i]) * (c < 0.34 ? 3 : 1 / c)));
        }
        return res;
    }

    /// <summary>Toglie le vertebre così vicine, rispetto alla larghezza, che dalla parte interna della curva il bordo tornerebbe indietro.</summary>
    static void KeepClean(List<double> st, List<V2> near, Func<double, double> width, int side)
    {
        while (st.Count > 2)
        {
            var a = st.Select(t => PL.PointAt(near, t)).ToList(); var b = Shift(a, st, width, side);
            int bad = -1; double worst = 0.1;
            for (int i = 1; i < a.Count; i++)
            {
                var d = a[i] - a[i - 1]; double q = V2.Dot(b[i] - b[i - 1], d) / Math.Max(1e-9, d.Len * d.Len);
                if (q < worst) { worst = q; bad = i; }
            }
            if (bad < 0) return;
            double Off(int i) => i <= 0 || i >= a.Count - 1 ? double.MaxValue : PL.Project(new List<V2> { a[i - 1], a[i + 1] }, a[i]).Distance;
            st.RemoveAt(Off(bad) < Off(bad - 1) ? bad : bad - 1);
        }
    }
}
