using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>«Unisci»: due tracciati dello stesso tipo diventano uno solo, collegando le due facce (estremità) scelte con un clic.</summary>
public partial class Editor
{
    /// <summary>I due tracciati da unire e la faccia già scelta (elemento e capo: 0 inizio, 1 fine).</summary>
    public readonly List<Element> JoinSel = new();
    public (Element e, int end)? JoinFirst, JoinHover;

    static bool CanJoin(Element e) => e is { Error: null, IsPoint: false, IsTree: false, IsJunction: false, IsRoad: false, IsStack: false, InStack: false }
        && e.Mode != ElementMode.Polygon && e.Guide.Count >= 2 && e.Inner.Count >= 2 && e.Outer.Count >= 2;

    /// <summary>Scelti due elementi dello stesso tipo: il pulsante «Unisci» compare (se non si può, dice perché).</summary>
    public bool CanJoinSel => GroupSel.Count == 2 && GroupSel[0].Type == GroupSel[1].Type && GroupSel.All(e => e is { IsPoint: false, IsTree: false, IsJunction: false, IsRoad: false, IsStack: false });

    /// <summary>Perché i due elementi scelti non si possono unire, e come rimediare (null = si può).</summary>
    public string? JoinBlocker()
    {
        if (!CanJoinSel) return null;
        var a = GroupSel[0]; var b = GroupSel[1];
        if (GroupSel.FirstOrDefault(e => e.InStack) is { } k) return $"«{k.Name}» fa parte di uno stack e non si può unire da solo. Seleziona lo stack e premi «Scomponi»: poi i suoi elementi si uniscono come gli altri.";
        if (GroupSel.FirstOrDefault(e => e.Error != null) is { } x) return $"«{x.Name}» ha un errore ({x.Error}): correggilo prima di unire.";
        bool pa = a.Mode == ElementMode.Polygon, pb = b.Mode == ElementMode.Polygon;
        if (pa && pb) return MergeRing() != null ? null : "I due poligoni non si toccano, o insieme racchiudono un vuoto: si uniscono solo poligoni che si toccano. Avvicinali con «Modifica la linea» e riprova.";
        if (pa || pb)
        {
            var (pol, tr) = pa ? (a, b) : (b, a);
            return $"I due elementi sono disegnati in modo diverso: «{pol.Name}» è un poligono e «{tr.Name}» è un tracciato, e un poligono non ha due facce da collegare.\n\nPer unirli trasforma «{tr.Name}» in poligono (scheda Disegna, «Trasforma in»): un poligono non può tornare tracciato. I due poligoni devono poi toccarsi.";
        }
        if (a.IsIrregular != b.IsIrregular)
        {
            var (irr, reg) = a.IsIrregular ? (a, b) : (b, a);
            return $"I due tracciati sono disegnati in modo diverso: «{irr.Name}» è irregolare (due bordi disegnati a mano) e «{reg.Name}» è regolare (una linea con la sua larghezza), quindi non possono diventare una linea sola.\n\nPer unirli trasforma «{reg.Name}» in tracciato irregolare (scheda Disegna, «Trasforma in») e riprova: perderà larghezza e variatori, ma resterà dov'è. Il contrario non si può fare.";
        }
        return null;
    }

    /// <summary>Pulsante «Unisci»: i poligoni si uniscono subito, per i tracciati si scelgono le due facce.</summary>
    public void StartJoin()
    {
        if (Mode == Mode.Join) { CancelDraft(); return; }
        if (JoinBlocker() is { } why) { Message = why; NotifyAll(); return; }
        if (!CanJoinSel || !GroupSel.All(CanJoin)) { MergeSel(); return; }
        JoinSel.Clear(); JoinSel.AddRange(GroupSel);
        Mode = Mode.Join; JoinFirst = JoinHover = null; Selected = null;
        Message = $"Unisci {JoinSel[0].Name} e {JoinSel[1].Name}: clic sulla prima faccia da unire (le estremità evidenziate). Esc annulla.";
        NotifyAll();
    }

    /// <summary>Estremità di un tracciato: il segmento tra i suoi due bordi.</summary>
    public static (V2 a, V2 b) FaceOf(Element e, int end) => end == 0 ? (e.Inner[0], e.Outer[0]) : (e.Inner[^1], e.Outer[^1]);

    /// <summary>Facce che si possono scegliere adesso: tutte e quattro, poi solo quelle dell'altro elemento.</summary>
    public IEnumerable<(Element e, int end)> JoinFaces() =>
        JoinSel.Where(e => e != JoinFirst?.e).SelectMany(e => new[] { (e, 0), (e, 1) });

    (Element e, int end)? JoinFaceAt(V2 w, double tol)
    {
        double D((Element e, int end) f) { var (a, b) = FaceOf(f.e, f.end); return PL.Project(new List<V2> { a, b }, w).Distance; }
        var best = JoinFaces().Select(f => (f, d: D(f))).OrderBy(x => x.d).FirstOrDefault();
        return best.f.e != null && best.d <= Math.Max(tol * 1.5, 1.5) ? best.f : null;
    }

    public void JoinHoverAt(V2 w, double tol)
    {
        var h = JoinFaceAt(w, tol);
        if (h == JoinHover) return;
        JoinHover = h; NotifyRedraw();
    }

    public void JoinClick(V2 w, double tol)
    {
        if (Mode != Mode.Join) return;
        if (JoinFaceAt(w, tol) is not { } f) { Message = "Lì non c'è una faccia da unire: clic su una delle estremità evidenziate."; NotifyAll(); return; }
        JoinHover = null;
        if (JoinFirst is not { } a)
        {
            JoinFirst = f;
            Message = $"Ora clic sulla faccia di {JoinSel.First(x => x != f.e).Name} da collegare.";
            NotifyAll(); return;
        }
        var keep = JoinSel[0]; var gone = JoinSel[1]; string goneName = gone.Name;
        int ke = a.e == keep ? a.end : f.end, ge = a.e == keep ? f.end : a.end;
        if (JoinTracks(keep, ke, gone, ge, out var note) is { } err) { JoinFirst = null; Message = err; NotifyAll(); return; }
        Mode = Mode.Idle; JoinSel.Clear(); JoinFirst = null; GroupSel.Clear();
        Selected = keep; VarSel = -1;
        Message = $"{goneName} unito a {keep.Name}: ora è un unico tracciato.{note}";
        NotifyAll();
    }

    /// <summary>
    /// Unisce gone a keep per i capi indicati (0 inizio, 1 fine): restano nome, tipo, gruppo e verso di keep. Due regolari danno un regolare
    /// (con un variatore nel raccordo se la larghezza cambia), due irregolari un irregolare con le due linee collegate, senza variatori.
    /// Restituisce il motivo se non si può.
    /// </summary>
    string? JoinTracks(Element keep, int ke, Element gone, int ge, out string note)
    {
        note = "";
        // il verso resta quello del primo: se serve si gira l'altro
        bool turn = ke == ge;
        var first = ke == 1 ? keep : gone; var second = ke == 1 ? gone : keep;

        // facce vicine o sovrapposte: il raccordo entra nel secondo tratto, a partire da s0
        var fp = FaceOf(first, ke == 1 ? 1 : ge); var fq = FaceOf(second, ke == 1 ? ge : 0);
        var pe = (fp.a + fp.b) * 0.5; var qs = (fq.a + fq.b) * 0.5;
        double wp = V2.Dist(fp.a, fp.b), wq = V2.Dist(fq.a, fq.b);
        var mid2 = MidOf(second); if (ke == 1 && ge == 1) mid2.Reverse();
        double len2 = PL.Length(mid2); var pr = PL.Project(mid2, pe);
        double s0 = pr.Station > 0.05 && pr.Distance < Math.Min(wp, wq) / 2 ? pr.Station : 0;
        bool near = s0 > 0 || V2.Dist(pe, qs) < 0.5;
        double off = near ? Math.Max(Math.Abs(wp - wq), 2 * pr.Distance) : 0;
        if (len2 - s0 < 1) return $"{keep.Name} e {gone.Name} si sovrappongono quasi per intero: scegli altre due facce.";
        double ramp = near && (off > 0.02 || s0 > 0) ? Math.Min(Math.Max(2, 5 * off), (len2 - s0) / 2) : 0;

        bool regular = keep.Mode == ElementMode.Offset && gone.Mode == ElementMode.Offset;
        var ids = new HashSet<int> { keep.Id, gone.Id };
        var secs = Project.Sections.Where(s => s.ElementId is { } id && ids.Contains(id)).Select(s => (s, s.A, s.B)).ToList();
        OwnLinesOff(ids);
        if (turn) { ReverseTrack(gone); ge = 1 - ge; }
        // un tracciato non può seguire sé stesso; un irregolare non fa da guida a nessuno
        foreach (int id in ids) FreezeLinksTo(id, regular ? ed => ids.Contains(ed.Owner) : null);
        Project.Regenerate();

        if (regular) JoinRegular(keep, first, second, near ? s0 + ramp : 0, near, ref note);
        else JoinIrregular(keep, first, second, ramp, near);

        // intersezioni: la testata libera dell'elemento che sparisce ora è un capo di quello che resta
        foreach (var l in Project.Elements.Where(x => x.IsJunction).SelectMany(x => x.Legs).Where(l => ids.Contains(l.El)))
        {
            bool isFirst = l.El == first.Id;
            if (l.End >= 0) l.End = isFirst && l.End == 0 ? 0 : !isFirst && l.End == 1 ? 1 : -1;
            l.El = keep.Id;
        }
        for (int i = 0; i < 2; i++) Project.Regenerate();
        foreach (var (s, a, b) in secs) { s.A = a; s.B = b; s.MoveTo(keep); }
        Project.Regenerate();
        return null;
    }

    static List<V2> MidOf(Element e) => e.Mode == ElementMode.Offset ? new(e.Guide)
        : Enumerable.Range(0, 101).Select(i => (PL.PointAt(e.Inner, PL.Length(e.Inner) * i / 100) + PL.PointAt(e.Outer, PL.Length(e.Outer) * i / 100)) * 0.5).ToList();

    static EdgeAnchor Free(V2 p) => new() { X = p.X, Y = p.Y };

    /// <summary>La linea di mezzo dell'elemento, sua e usata per intero, con i punti chiave.</summary>
    RoadEdge WholeAxis(Element e)
    {
        if (OwnAxisLine(e) is { } ok && Math.Min(e.Start, e.End) < 0.01 && (e.ToEnd || Math.Max(e.Start, e.End) > PL.Length(ok.Points) - 0.01)) return ok;
        var old = OwnEdge(e.Base, e);
        var ed = OwnLine(e, new(e.Guide), "Linea"); ed.Anchors = e.Guide.Select(Free).ToList();
        e.Base = new EdgeRef(EdgeKind.Road, ed.Id); e.Reverse = false; e.Start = 0; e.End = PL.Length(ed.Points); e.ToEnd = true;
        DropOwnLine(old, e);
        return ed;
    }

    /// <summary>Cambi di larghezza dell'elemento tra c e la fine, tutti nel verso della linea; la larghezza in c è WidthAt(c).</summary>
    static List<SectionVariator> Ramps(Element e, double c)
    {
        double L = PL.Length(e.Guide); var res = new List<SectionVariator>();
        void Add(double lo, double hi, double d, int div)
        {
            if (hi <= c + 1e-6 || lo >= L - 1e-6) return;
            double k = hi - lo;
            if (lo < c) { d *= (hi - c) / k; lo = c; }
            if (hi > L) { d *= (L - lo) / (hi - lo); hi = L; }
            res.Add(new SectionVariator { T1 = lo, T2 = hi, Delta = d, DivDelta = div });
        }
        foreach (var v in e.Variators) { bool fwd = v.T2 >= v.T1; Add(Math.Min(v.T1, v.T2), Math.Max(v.T1, v.T2), fwd ? v.Delta : -v.Delta, fwd ? v.DivDelta : -v.DivDelta); }
        for (int i = 1; i < e.Profile.Count; i++)
            if (Math.Abs(e.Profile[i].W - e.Profile[i - 1].W) > 1e-4) Add(e.Profile[i - 1].T, e.Profile[i].T, e.Profile[i].W - e.Profile[i - 1].W, 0);
        return res;
    }

    static int DivAt(Element e, double t) => e.Variators.Where(v => v.Ramp(t) >= 0.999).Sum(v => v.DivDelta);

    void JoinRegular(Element keep, Element p, Element q, double cut, bool near, ref string note)
    {
        var lp = WholeAxis(p); var lq = WholeAxis(q);
        Project.Regenerate();
        double Lp = PL.Length(p.Guide), Lq = PL.Length(q.Guide);
        if (cut > 0) AddVertebraAt(q, cut);   // il raccordo finisce su una vertebra, che tiene il lato agganciato
        var ap = lp.Anchors!; var aq = lq.Anchors!;
        int from = 0;
        if (cut > 0) from = Enumerable.Range(1, aq.Count - 1).MinBy(i => Math.Abs(StationOf(q, aq[i]) - cut));
        else if (near) from = 1;   // le due facce coincidono: basta una vertebra
        double c = from == 0 ? 0 : cut > 0 ? StationOf(q, aq[from]) : 0;
        var head = lp.Points; var tail = PL.Sub(lq.Points, from == 0 ? 0 : StationOf(q, aq[from]), Lq);
        double w0 = p.WidthAt(0), dw = q.WidthAt(c) - p.WidthAt(Lp);
        int div0 = DivAt(p, 0), ddiv = DivAt(q, c) - DivAt(p, Lp);
        var vp = Ramps(p, 0); var vq = Ramps(q, c);
        var linksQ = Project.Edges.Where(x => x != lp && x != lq && x.Anchors != null).SelectMany(x => x.Anchors!).Where(a => a.El == q.Id).Select(a => (a, a.S)).ToList();
        foreach (var a in Project.Edges.Where(x => x.Anchors != null).SelectMany(x => x.Anchors!).Where(a => a.El == p.Id || a.El == q.Id)) a.El = keep.Id;

        var last = ap[^1]; var next = aq[from];
        last.Follow = ap.Count > 1 && ap[^2].Follow && last.SameHost(next) && last.Vs == next.Vs; last.SmoothNext = false; last.Bg = null;
        int ip = ap.Count - 1;
        var an = ap.Concat(aq.Skip(from)).ToList();
        var line = keep == p ? lp : lq;
        line.Points = PL.Dedup(head.Concat(tail).ToList()); line.Anchors = an;
        var gone = keep == p ? q : p;
        Project.Elements.Remove(gone); Project.Edges.RemoveAll(x => x.Owner == gone.Id && x != line && Project.UsersOfEdge(x.Id).Count == 0);
        keep.Base = new EdgeRef(EdgeKind.Road, line.Id); keep.Other = null; keep.Reverse = false; keep.Start = 0; keep.End = PL.Length(line.Points); keep.ToEnd = true;
        keep.Width = Math.Round(w0, 3); keep.Profile = new();
        if (keep.Dividers >= 0) keep.Dividers = Math.Max(0, keep.Dividers + div0);
        UnhookCycles(keep, line);

        bool step = Math.Abs(dw) > 0.004 || ddiv != 0;
        double tp = Lp, tq = near && cut == 0 ? Lp : Lp + V2.Dist(head[^1], tail[0]);
        for (int i = 0; i < 4; i++)
        {
            // le progressive si spostano un poco quando la linea si ricalcola
            double Q(double t) => t - c + tq;
            SectionVariator V(double t1, double t2, double d, int dv) => new() { T1 = Math.Round(t1, 3), T2 = Math.Round(t2, 3), Delta = Math.Round(d, 4), DivDelta = dv };
            keep.Variators = vp.Select(v => V(Math.Min(v.T1, tp), Math.Min(v.T2, tp), v.Delta, v.DivDelta))
                .Concat(step ? new[] { V(tp, tq, dw, ddiv) } : Array.Empty<SectionVariator>())
                .Concat(vq.Select(v => V(Q(v.T1), Q(v.T2), v.Delta, v.DivDelta))).ToList();
            foreach (var (a, s) in linksQ) a.S = Math.Max(tp, Q(s));
            Project.Regenerate();
            if (keep.Error != null || keep.Guide.Count < 2) return;
            tp = StationOf(keep, an[ip]); if (!(near && cut == 0)) tq = StationOf(keep, an[ip + 1]); else tq = tp;
        }
        if (Math.Abs(dw) > 0.004) note = $" Nel raccordo la larghezza passa da {p2(w0 + vp.Sum(v => v.Delta))} a {p2(w0 + vp.Sum(v => v.Delta) + dw)} m con un variatore.";
        static string p2(double v) => v.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("it-IT"));
    }

    void JoinIrregular(Element keep, Element p, Element q, double ramp, bool near)
    {
        var (pl, pr) = SideKeys(p); var (ql, qr) = SideKeys(q);
        var left = Chain(pl, ql); var right = Chain(pr, qr);
        FollowOff(left); FollowOff(right);
        var ids = new[] { p.Id, q.Id }; var old = Project.Edges.Where(x => ids.Contains(x.Owner)).ToList();
        var gone = keep == p ? q : p;
        Project.Elements.Remove(gone);
        EdgeRef Line(List<EdgeAnchor> an)
        {
            var ed = OwnLine(keep, an.Select(a => new V2(a.X, a.Y)).ToList(), "Linea"); ed.Anchors = an;
            return new EdgeRef(EdgeKind.Road, ed.Id);
        }
        keep.Base = Line(left); keep.Other = Line(right);
        keep.Mode = ElementMode.Fill; keep.TwoLines = true; keep.Centered = false; keep.RefSide = 0; keep.Reverse = false;
        keep.Start = 0; keep.ToEnd = true; keep.Profile = new(); keep.Variators = new();
        foreach (var x in old) if (Project.UsersOfEdge(x.Id).Count == 0) Project.Edges.Remove(x);
        foreach (var r in new[] { keep.Base, keep.Other!.Value }) UnhookCycles(keep, Project.FindEdge(r.Id)!);
        Project.Regenerate();
        keep.End = PL.Length(Project.FindEdge(keep.Base.Id)!.Points);
        NameLines(keep);

        List<EdgeAnchor> Chain(List<EdgeAnchor> a, List<EdgeAnchor> b)
        {
            if (near)
            {
                var pb = b.Select(k => new V2(k.X, k.Y)).ToList(); var end = new V2(a[^1].X, a[^1].Y);
                double s = PL.Project(pb, end).Station + ramp, L = PL.Length(pb);
                if (ramp > 0 || s > 0.05)
                {
                    s = Math.Min(s, L - 0.3); var cut = PL.PointAt(pb, s); var cum = PL.Cumulative(pb);
                    b = b.Where((_, i) => cum[i] > s + 0.05).ToList(); b.Insert(0, Free(cut));
                }
                else b = b.Skip(1).ToList();
            }
            a[^1].Follow = false; a[^1].SmoothNext = false;
            return a.Concat(b).ToList();
        }
        static void FollowOff(List<EdgeAnchor> an) { for (int i = 0; i < an.Count; i++) if (an[i].Follow && (i + 1 == an.Count || !an[i].SameHost(an[i + 1]))) { an[i].Follow = false; an[i].Bg = null; } }
    }

    /// <summary>Bordo sinistro e bordo destro del tracciato, nel suo verso, come punti chiave (i vertici in curva restano punti normali).</summary>
    static (List<EdgeAnchor> left, List<EdgeAnchor> right) SideKeys(Element e)
    {
        var d = e.Inner[1] - e.Inner[0]; var o = e.Outer[0] - e.Inner[0];
        bool outerLeft = d.X * o.Y - d.Y * o.X > 0;
        List<EdgeAnchor> K(List<V2> l) => PL.Dedup(l).Select(Free).ToList();
        return outerLeft ? (K(e.Outer), K(e.Inner)) : (K(e.Inner), K(e.Outer));
    }

    /// <summary>Se un vicino seguito da questa linea segue a sua volta l'elemento, la linea si stacca da lui e resta dov'è.</summary>
    void UnhookCycles(Element e, RoadEdge line)
    {
        bool Follows(int id, HashSet<int> seen)
        {
            if (id == e.Id) return true;
            if (!seen.Add(id)) return false;
            return Project.Edges.Where(x => x.Owner == id && x.Anchors != null).SelectMany(x => x.Anchors!).Select(a => a.El).Where(x => x >= 0).Distinct().ToList().Any(x => Follows(x, seen));
        }
        foreach (int h in line.Anchors?.Select(a => a.El).Where(x => x >= 0).Distinct().ToList() ?? new())
            if (Follows(h, new())) FreezeLinksTo(h, x => x == line);
    }

    /// <summary>Chi usa come linea un lato di questi elementi prende una linea sua, uguale a com'è adesso.</summary>
    void OwnLinesOff(HashSet<int> ids)
    {
        foreach (var x in Project.Elements.Where(x => !ids.Contains(x.Id)).ToList())
        {
            EdgeRef Own(EdgeRef q) => q.Kind != EdgeKind.Road && ids.Contains(q.Id) && Project.GetEdge(q) is { Count: >= 2 } pts ? new EdgeRef(EdgeKind.Road, OwnLine(x, new(pts), "Linea").Id) : q;
            x.Base = Own(x.Base); if (x.Other is { } xo) x.Other = Own(xo);
        }
    }
}
