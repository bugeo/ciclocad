using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Conversione di un tracciato da una modalità all'altra: da regolare a irregolare (due linee).
/// L'elemento resta dov'è e con la stessa forma;
/// il bordo interno (Inner) e quello esterno (Outer) restano dalla stessa parte, così gli elementi agganciati non si spostano.
/// </summary>
public partial class Editor
{
    public enum TrackKind { None, OneBorder, TwoBorders, Axis, Fill }

    public static TrackKind KindOf(Element e) => e.Mode switch
    {
        ElementMode.Polygon => TrackKind.None,
        ElementMode.Fill => e.TwoLines ? TrackKind.TwoBorders : TrackKind.Fill,
        _ => e.Centered ? TrackKind.Axis : TrackKind.OneBorder
    };

    /// <summary>Nuova linea dell'elemento, con i punti dati (senza agganci).</summary>
    RoadEdge OwnLine(Element e, List<V2> pts, string name)
    {
        var ed = Project.AddEdge(name + " di " + e.Name);
        ed.Owner = e.Id; ed.Points = PL.Dedup(pts); ed.Anchors = null;
        return ed;
    }

    RoadEdge? OwnEdge(EdgeRef? r, Element e) => r is { Kind: EdgeKind.Road } rr && Project.FindEdge(rr.Id) is { } x && x.Owner == e.Id ? x : null;

    /// <summary>Toglie una linea dell'elemento se non la usa nessun altro.</summary>
    void DropOwnLine(RoadEdge? ed, Element e)
    {
        if (ed == null || ed.Owner != e.Id) return;
        if (Project.Elements.Any(x => x != e && Project.UsersOfEdge(ed.Id).Contains(x))) { ed.Owner = -1; return; }
        Project.Edges.Remove(ed);
    }

    /// <summary>Da tracciato regolare a irregolare: i due bordi diventano due linee, l'elemento resta dov'è.</summary>
    public void ConvertSelectedToIrregular()
    {
        if (Selected is not { Error: null, InStack: false } e) return;
        var from = KindOf(e);
        if (from is not (TrackKind.OneBorder or TrackKind.Axis) || e.IsTree || e.Inner.Count < 2 || e.Outer.Count < 2) return;
        var inner = new List<V2>(e.Inner); var outer = new List<V2>(e.Outer);
        // chi era agganciato al suo bordo resta dov'è (un tracciato irregolare non fa da guida)
        var linked = LinkedToSelected();
        FreezeLinksTo(e.Id);
        var baseOwn = OwnEdge(e.Base, e); var otherOwn = OwnEdge(e.Other, e);
        // la linea del bordo interno: si tiene quella che c'è (anche se è il bordo di un altro elemento, così resta agganciata);
        // la linea di mezzo invece lascia il posto al bordo interno
        if (from == TrackKind.Axis)
        {
            var nb = OwnLine(e, inner, "Linea");
            e.Base = new EdgeRef(EdgeKind.Road, nb.Id); e.Start = 0; e.End = PL.Length(nb.Points); e.ToEnd = true; e.Reverse = false;
            DropOwnLine(baseOwn, e);
        }
        var no = OwnLine(e, outer, "Linea");
        DropOwnLine(otherOwn, e);
        e.Other = new EdgeRef(EdgeKind.Road, no.Id);
        e.Mode = ElementMode.Fill; e.TwoLines = true; e.Centered = false; e.RefSide = 0;
        e.Profile = new(); e.Variators = new();
        Project.Regenerate();
        NameLines(e);
        Message = $"{e.Name} ora è un tracciato irregolare: modifica la linea a destra o quella a sinistra."
                  + (linked.Count > 0 ? $" {string.Join(", ", linked.Select(x => x.Name))}: resta dov'è, ma non segue più il suo bordo." : "");
        Project.Regenerate();
        NotifyAll();
    }

    /// <summary>
    /// Tracciato regolare appena disegnato da un bordo: la nuova linea passa a metà dell'elemento, che resta dov'è. Se la larghezza
    /// non è costante, ogni vertebra (punto della nuova linea) prende la larghezza che l'elemento ha lì. Gli elementi
    /// agganciati ai suoi lati restano sullo stesso contorno.
    /// </summary>
    /// <param name="autoFollow">false: i tratti agganciati allo stesso bordo non seguono da soli (elemento appena disegnato con «Segui il contorno» spento)</param>
    void ConvertToAxis(Element e, bool autoFollow = true)
    {
        if (KindOf(e) != TrackKind.OneBorder || e.Inner.Count < 2 || e.Outer.Count < 2) return;
        var inner = new List<V2>(e.Inner); var outer = new List<V2>(e.Outer);
        var mid = e.MidLine();
        if (mid.Count < 2) { Message = "Non riesco a trovare la linea a metà dell'elemento."; NotifyAll(); return; }
        // verso: lo stesso della linea dell'elemento; vertici essenziali (le curve restano curve)
        mid = PL.Simplify(PL.Dedup(mid), 0.03);
        // dove la larghezza cambia (variatori, punti di larghezza) serve un punto: lì nasce una vertebra con la sua larghezza
        if (e.Guide.Count >= 2)
            foreach (var bt in e.WidthBreaks.Distinct().OrderBy(t => t))
            {
                double sm = PL.Project(mid, PL.PointAt(e.Guide, bt)).Station;
                if (mid.Count < 2 || sm <= 0.05 || sm >= PL.Length(mid) - 0.05) continue;
                double acc0 = 0; int ins = -1;
                for (int i = 1; i < mid.Count; i++)
                {
                    double l = V2.Dist(mid[i - 1], mid[i]);
                    if (sm < acc0 + l) { if (sm - acc0 > 0.05 && acc0 + l - sm > 0.05) ins = i; break; }
                    acc0 += l;
                }
                if (ins > 0) mid.Insert(ins, PL.PointAt(mid, sm));
            }
        // larghezza in un punto della linea di mezzo: il doppio della distanza dal lato più vicino (sugli spigoli il lato
        // all'interno della curva sta più lontano, lungo la bisettrice)
        double W(V2 p) => 2 * Math.Min(PL.Project(inner, p).Distance, PL.Project(outer, p).Distance);
        var widths = mid.Select(W).ToList();
        bool constant = widths.Max() - widths.Min() < 0.03;
        double Lm = PL.Length(mid);
        var mm = PL.PointAt(mid, Lm / 2); var nn = PL.TangentAt(mid, Lm / 2).LeftNormal;
        bool innerLeft = V2.Dot(PL.Project(inner, mm).Point - mm, nn) >= 0;   // con l'interasse «Inner» è il lato sinistro

        // punti agganciati a questo elemento (anche i nodi di bordo delle vertebre di altri elementi): dove stanno ora
        var linked = new List<(EdgeAnchor a, V2 q)>();
        foreach (var ed0 in Project.Edges)
            foreach (var k0 in ed0.Anchors ?? new())
                if (k0.El == e.Id) linked.Add((k0, Project.AnchorPoint(e, k0.S, k0.Sd) ?? new V2(k0.X, k0.Y)));
        // da un bordo: quel bordo resta il riferimento; ogni vertebra è agganciata col nodo che sta su di lui
        int refSide = -e.Side;
        var refLine = new List<V2>(e.Guide);

        var baseOwn = OwnEdge(e.Base, e); var otherOwn = OwnEdge(e.Other, e);
        var origAnchors = baseOwn?.Anchors?.Select(k => (p: new V2(k.X, k.Y), k.El, k.Sd, k.Follow, k.Auto)).ToList();
        var nb = OwnLine(e, mid, "Linea");
        DropOwnLine(baseOwn, e); DropOwnLine(otherOwn, e);
        e.Base = new EdgeRef(EdgeKind.Road, nb.Id); e.Start = 0; e.End = Lm; e.ToEnd = true; e.Reverse = false;
        e.Other = null; e.Mode = ElementMode.Offset; e.Centered = true; e.TwoLines = false; e.Side = 1; e.RefSide = refSide;
        e.Variators = new(); e.Smooth = 0;
        e.Profile = new();
        if (constant) e.Width = Math.Round(widths.Average(), 2);
        else
        {
            double acc = 0;
            for (int i = 0; i < mid.Count; i++)
            {
                if (i > 0) acc += V2.Dist(mid[i - 1], mid[i]);
                e.Profile.Add(new WidthPoint { T = Math.Round(acc, 4), W = Math.Round(widths[i], 3) });
            }
            e.Width = Math.Round(widths.Average(), 2);
        }
        // chi è agganciato ai suoi lati: se il lato interno è finito a destra, i due lati si scambiano i nomi
        if (!innerLeft)
        {
            EdgeRef Swap(EdgeRef r) => r.Id == e.Id && r.Kind is EdgeKind.Inner or EdgeKind.Outer ? new EdgeRef(r.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, r.Id) : r;
            foreach (var o in Project.Elements.Where(x => x != e))
            {
                o.Base = Swap(o.Base);
                if (o.Other is { } oo) o.Other = Swap(oo);
            }
            foreach (var ed in Project.Edges)
                foreach (var k in ed.Anchors ?? new())
                    if (k.El == e.Id) k.Sd = -k.Sd;
        }
        if (refLine.Count >= 2)
        {
            nb.Anchors = VertebraAnchors(e, nb, mid, widths, refLine, refSide);
            // dove la linea disegnata seguiva il bordo di un altro elemento («segui il contorno», «Aggiungi a sinistra/destra»):
            // restano solo le vertebre dei punti disegnati, e il tratto tra loro segue quel bordo (calamita attiva)
            if (origAnchors != null) FollowRuns(nb.Anchors, origAnchors);
            if (autoFollow) for (int k = 0; k < nb.Anchors.Count; k++) AutoFollow(nb.Anchors, k);   // di regola i tratti agganciati allo stesso bordo lo seguono
            if (FollowOn) for (int k = 0; k < nb.Anchors.Count; k++) AutoFollowBg(nb.Anchors, k);   // e quelli sulla stessa linea della mappa
            RefreshBgFollow(nb.Anchors);   // tratti che seguono una linea della mappa (muro, marciapiede…): i suoi vertici
        }
        Project.Regenerate();
        // i punti agganciati: progressiva ricalcolata sulla nuova linea (restano dove sono)
        foreach (var (k, q) in linked)
            if (e.Guide.Count >= 2) k.S = PL.Project(e.Guide, q).Station;
        Project.Regenerate();
        Message = constant
            ? $"{e.Name} è largo {e.Width:0.00} m."
            : $"{e.Name} : ogni punto della linea tiene la larghezza che aveva l'elemento (vertebre in «Modifica la linea»).";
        NotifyAll();
    }

    /// <summary>
    /// Vertebre dell'interasse nato da un bordo: per ogni punto della linea di mezzo il nodo sul bordo di riferimento è quello
    /// di aggancio. Se quel punto sta sul contorno di un altro elemento resta agganciato a lui (e lo segue), altrimenti resta
    /// fermo dov'è (sulla mappa): cambiando la larghezza il bordo disegnato non si sposta.
    /// </summary>
    List<EdgeAnchor> VertebraAnchors(Element e, RoadEdge nb, List<V2> mid, List<double> widths, List<V2> refLine, int refSide)
    {
        var res = new List<EdgeAnchor>();
        double L = PL.Length(mid);
        double acc = 0;
        for (int j = 0; j < mid.Count; j++)
        {
            if (j > 0) acc += V2.Dist(mid[j - 1], mid[j]);
            var n1 = PL.TangentAt(mid, Math.Max(0, acc - 0.02)).LeftNormal;
            var n2 = PL.TangentAt(mid, Math.Min(L, acc + 0.02)).LeftNormal;
            var m = n1 + n2; m = m.Len < 1e-6 ? n1 : m * (1 / m.Len);
            double c = V2.Dot(m, n1), k = c < 0.34 ? 3 : 1 / c;
            var pred = mid[j] + m * (refSide * widths[j] / 2 * k);
            // il punto del bordo disegnato: il suo vertice più vicino, se c'è, altrimenti il punto più vicino della linea
            var q = refLine.OrderBy(v => V2.Dist(v, pred)).First();
            if (V2.Dist(q, pred) > 0.1) q = PL.Project(refLine, pred).Point;
            var a = new EdgeAnchor { X = mid[j].X, Y = mid[j].Y, Vs = refSide };
            a.Fx = q.X; a.Fy = q.Y;   // dove sta il nodo di bordo (con un elemento sotto conta l'aggancio)
            if (OuterHost(q, nb.Id) is { } h && h.e.Id != e.Id) { a.El = h.e.Id; a.Sd = h.sd; a.S = PL.Project(h.e.Guide, q).Station; }
            else a.El = -1;
            res.Add(a);
        }
        return res;
    }

    void FollowRuns(List<EdgeAnchor> vs, List<(V2 p, int El, int Sd, bool Follow, bool Auto)> orig)
    {
        var keyIdx = Enumerable.Range(0, orig.Count).Where(i => !orig[i].Auto).ToList();
        var keys = keyIdx.Select(i => orig[i]).ToList();
        for (int k = 0; k + 1 < keys.Count; k++)
        {
            var a = keys[k]; var b = keys[k + 1];
            // «segui il contorno» lungo una linea della mappa: tra i due clic c'erano i vertici aggiunti dal programma;
            // restano solo le due vertebre dei clic e il tratto segue la linea (calamita), senza nodi in più
            if (a.El < 0 && b.El < 0 && keyIdx[k + 1] - keyIdx[k] > 1)
            {
                int ja = Nearest(vs, a.p), jb = Nearest(vs, b.p);
                if (ja < 0 || jb <= ja || !BgPair(vs[ja], vs[jb])) continue;
                if (jb - ja > 1) vs.RemoveRange(ja + 1, jb - ja - 1);
                vs[ja].Follow = true;
                continue;
            }
            if (!a.Follow || a.El < 0 || b.El != a.El || b.Sd != a.Sd) continue;
            int ia = Nearest(vs, a.p), ib = Nearest(vs, b.p);
            if (ia < 0 || ib <= ia) continue;
            if (vs[ia].El != a.El || vs[ib].El != a.El) continue;
            if (ib - ia > 1) vs.RemoveRange(ia + 1, ib - ia - 1);
            vs[ia].Follow = true;
        }
        static int Nearest(List<EdgeAnchor> vs, V2 p)
        {
            int best = -1; double bd = 0.3;
            for (int i = 0; i < vs.Count; i++) { double d = V2.Dist(new V2(vs[i].Fx, vs[i].Fy), p); if (d < bd) { bd = d; best = i; } }
            return best;
        }
    }

    /// <summary>All'apertura di un progetto: tutti i tracciati a un bordo diventano tracciati su interasse.</summary>
    public int ConvertLegacyTracks()
    {
        int n = 0;
        var sel = Selected;
        foreach (var e in Project.Elements.ToList())
        {
            if (KindOf(e) != TrackKind.OneBorder || e.Error != null || e.IsTree || e.IsPoint || e.InStack) continue;   // i bordi degli elementi di uno stack li calcola lo stack
            Selected = e;
            ConvertToAxis(e);
            if (e.Centered) n++;
        }
        Selected = sel != null && Project.Elements.Contains(sel) ? sel : null;
        return n;
    }

    /// <summary>Nomi delle due linee secondo la loro posizione: «destra» quella con l'altra alla sua sinistra.</summary>
    void NameLines(Element e)
    {
        var a = OwnEdge(e.Base, e); var b = OwnEdge(e.Other, e);
        if (a == null || b == null) return;
        bool baseRight = BaseIsRight(e) ?? true;
        a.Name = (baseRight ? "Linea destra di " : "Linea sinistra di ") + e.Name;
        b.Name = (baseRight ? "Linea sinistra di " : "Linea destra di ") + e.Name;
    }

    /// <summary>Per un elemento a due bordi: la linea Base sta a destra (l'altra alla sua sinistra)?</summary>
    public bool? BaseIsRight(Element e) => BaseIsRight(Project, e);
    public static bool? BaseIsRight(Project p, Element e)
    {
        if (!e.TwoLines || p.GetEdge(e.Base) is not { Count: >= 2 } g || e.Other is not { } o || p.GetEdge(o) is not { Count: >= 2 } og) return null;
        double L = PL.Length(g); var mid = PL.PointAt(g, L / 2); var n = PL.TangentAt(g, L / 2).LeftNormal;
        return V2.Dot(PL.Project(og, mid).Point - mid, n) >= 0;
    }
}
