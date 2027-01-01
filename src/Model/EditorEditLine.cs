using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD.Model;

/// <summary>Modifica della linea: punti chiave, vertebre, curve, calamita.</summary>
public partial class Editor
{
    // ───────────────────────── Modifica della linea ─────────────────────────

    /// <summary>Linea modificabile ora: quella appena disegnata (in anteprima) o quella dell'elemento selezionato.</summary>
    public RoadEdge? EditableLine()
    {
        if (Selected is { InStack: true }) return null;   // i bordi li calcola lo stack: si modifica la sua linea
        if (Mode == Mode.Idle && Selected is { IsPoint: true } or { IsJunction: true }) return null;   // albero e rotatoria si spostano con le maniglie, la giunzione cambia le testate
        if (Mode == Mode.SetWidth && DraftBase is { Kind: EdgeKind.Road } db && Project.FindEdge(db.Id) is { Owner: -2 } d) return d;
        if (Mode == Mode.Idle && EditOtherLine && Selected is { TwoLines: true, Other: { Kind: EdgeKind.Road } o2 } s2 && Project.FindEdge(o2.Id) is { } e2 && e2.Owner == s2.Id) return e2;
        if (Mode == Mode.Idle && Selected is { } s && s.Base.Kind == EdgeKind.Road && Project.FindEdge(s.Base.Id) is { } e && e.Owner == s.Id) return e;
        // due bordi con la prima linea presa da un altro elemento: si modifica la seconda
        if (Mode == Mode.Idle && Selected is { TwoLines: true, Other: { Kind: EdgeKind.Road } o3 } s3 && Project.FindEdge(o3.Id) is { } e3 && e3.Owner == s3.Id) return e3;
        return null;
    }

    /// <summary>«Due bordi»: la prossima modifica della linea riguarda la linea a sinistra.</summary>
    public bool EditOtherLine;

    public void StartEditLine()
    {
        var edge = EditableLine();
        if (edge == null) { Message = "Seleziona un elemento disegnato sulla mappa (o disegnane uno) per modificarne la linea."; NotifyAll(); return; }
        // linea senza punti chiave memorizzati: i suoi vertici diventano i punti chiave
        edge.Anchors ??= edge.Points.Select(p => new EdgeAnchor { X = p.X, Y = p.Y }).ToList();
        DrawSession = false;   // «Modifica la linea»: tutte le vertebre (il disegno di un tracciato la riaccende dopo)
        _editReturn = Mode;
        EditEdgeId = edge.Id; EditSel = -1; EditExtend = 0; EditEdgeId2 = -1; ExtendPicking = false; ExtendSide = 0;
        // elemento a due bordi: si modificano tutte e due le linee insieme
        if (!EditOtherLine && Mode == Mode.Idle && Selected is { TwoLines: true, Other: { Kind: EdgeKind.Road } o2 } s2
            && Project.FindEdge(o2.Id) is { } e2 && e2.Owner == s2.Id && e2.Id != edge.Id)
        {
            e2.Anchors ??= e2.Points.Select(p => new EdgeAnchor { X = p.X, Y = p.Y }).ToList();
            EditEdgeId2 = e2.Id;
        }
        Mode = Mode.EditLine;
        Message = EditIsPolygon
            ? "Modifica il poligono: trascina un punto per spostarlo, Canc per eliminarlo, doppio clic sul contorno per inserirne uno, doppio clic su un punto per farlo curvo."
            : "Modifica la linea: trascina un punto per spostarlo, Canc per eliminarlo, doppio clic sulla linea per inserirne uno, doppio clic su un punto per farlo curvo, «Prosegui» per aggiungerne all'inizio o alla fine.";
        if (AxisEditElement != null) Message += " Sui bordi, i rombi: trascinane uno per spostare tutta la vertebra.";
        // calamite sulle linee della mappa: si ricontrollano (un percorso salvato non più valido torna dritto)
        if (edge.Anchors.Any(a => a.Follow && a.El < 0)) ApplyLineEdit();
        NotifyAll();
    }

    public void FinishEditLine()
    {
        if (Mode != Mode.EditLine) return;
        // finito il disegno (in qualunque modo: Fine, Invio, ✕, Annulla) si torna a vedere tutte le vertebre
        EditExtend = 0; EditSel = -1; ExtendPicking = false; ExtendSide = 0; DrawSession = false; _drawFromEdit = false;
        Mode = _editReturn;
        var edge = EditEdge; EditEdgeId = -1; EditEdgeId2 = -1;
        if (Mode == Mode.SetWidth) BuildPreview();
        Message = edge != null ? $"Linea modificata: {PL.Length(edge.Points):0.00} m." : "Modifica terminata.";
        NotifyAll();
    }

    /// <summary>Punto chiave che sta in p (con aggancio a un elemento se cade sul suo contorno).</summary>
    EdgeAnchor MakeAnchor(V2 p, int edgeId)
    {
        var a = new EdgeAnchor { X = p.X, Y = p.Y };
        if (OuterHost(p, edgeId) is { } h && !(Project.FindEdge(edgeId) is { Owner: >= 0 } oe && oe.Owner == h.e.Id))
        { a.El = h.e.Id; a.Sd = h.sd; a.S = PL.Project(h.e.Guide, p).Station; }
        return a;
    }

    /// <summary>Dopo ogni modifica: i punti della linea si ricalcolano dai punti chiave, poi l'elemento.</summary>
    void ApplyLineEdit()
    {
        var edge = EditEdge; if (edge?.Anchors == null) return;
        var an = edge.Anchors;
        // segue il contorno solo tra due punti consecutivi agganciati allo stesso elemento e lato
        for (int i = 0; i < an.Count; i++)
            if (an[i].Follow && an[i].El < 0) continue;   // calamita su una linea dello sfondo: vedi RefreshBgFollow
            else if (an[i].Follow)
            {
                // il tratto verso il punto dopo (per un poligono, dall'ultimo al primo) deve avere i due punti sullo stesso bordo
                var nx = i + 1 < an.Count ? an[i + 1] : EditIsPolygon && an.Count >= 3 ? an[0] : null;
                if (!(nx != null && an[i].SameHost(nx))) an[i].Follow = false;
            }
        RefreshBgFollow(an, EditIsPolygon);
        Project.UpdateLinkedEdges();
        if (an.All(a => a.El < 0) && !an.Any(a => a.Curve || a.SmoothNext || a.Follow)) edge.Points = PL.Dedup(an.Select(a => new V2(a.X, a.Y)).ToList());
        if (edge.Owner >= 0 && Project.Find(edge.Owner) is { } own)
        {
            own.Start = 0; own.End = PL.Length(edge.Points); own.ToEnd = true;
        }
        Project.Regenerate();
        if (_editReturn == Mode.SetWidth) { DraftStart = 0; DraftEnd = PL.Length(edge.Points); BuildPreview(); }
    }

    public int HitKeyPoint(V2 w, double tol) => OnEitherLine(() => HitKeyPoint1(w, tol), i => i >= 0);

    int HitKeyPoint1(V2 w, double tol)
    {
        var an = EditEdge?.Anchors; if (an == null) return -1;
        int best = -1; double bd = tol;
        for (int i = 0; i < an.Count; i++) { if (an[i].Auto) continue; double d = V2.Dist(new V2(an[i].X, an[i].Y), w); if (d < bd) { bd = d; best = i; } }
        return best;
    }

    /// <summary>
    /// Ricalcola i tratti che seguono un muro attorno al punto chiave k: via i vertici automatici tra k e i punti chiave
    /// vicini, poi, se i due punti stanno sullo stesso muro (e «segui il contorno» è attivo), si rimettono quelli del percorso.
    /// Restituisce il nuovo indice di k.
    /// </summary>
    int Refollow(List<EdgeAnchor> an, int k, bool follow)
    {
        if (k < 0 || k >= an.Count) return k;
        int p = k - 1; while (p >= 0 && an[p].Auto) p--;
        int n = k + 1; while (n < an.Count && an[n].Auto) n++;
        // vertici automatici tra p e k, e tra k e n
        if (n - k - 1 > 0) an.RemoveRange(k + 1, n - k - 1);
        if (k - p - 1 > 0) { an.RemoveRange(p + 1, k - p - 1); k = p + 1; }
        if (!follow) return k;
        List<EdgeAnchor> Path(EdgeAnchor a, EdgeAnchor b)
        {
            if (a.Curve || b.Curve) return new();   // accanto a un punto in curva il tratto resta curvo
            if (a.El >= 0 && b.El >= 0) return new();   // tra elementi: lo segue già l'aggancio
            var sa = FindSnap(new V2(a.X, a.Y), 0.02); var sb = FindSnap(new V2(b.X, b.Y), 0.02);
            if (sa == null || sb == null || !sa.SameLine(sb) || sa.Key != null) return new();
            return FollowPath(sa, sb).Select(v => new EdgeAnchor { X = v.X, Y = v.Y, Auto = true }).ToList();
        }
        if (k + 1 < an.Count) an.InsertRange(k + 1, Path(an[k], an[k + 1]));
        if (k - 1 >= 0) { var pre = Path(an[k - 1], an[k]); an.InsertRange(k, pre); k += pre.Count; }
        return k;
    }

    public void SelectKeyPoint(int i) { EditSel = i; NotifyAll(); }

    /// <summary>La linea in modifica è il contorno di un poligono (chiuso: niente inizio e fine).</summary>
    public bool EditIsPolygon => EditEdge is { } e && (e.Owner >= 0 && Project.Find(e.Owner) is { Mode: ElementMode.Polygon } || (e.Owner == -2 && DraftPolygon));

    /// <summary>Punti chiave non automatici prima e dopo i (nel poligono si gira attorno).</summary>
    (EdgeAnchor? prev, EdgeAnchor? next) KeyNeighbours(List<EdgeAnchor> an, int i)
    {
        bool closed = EditIsPolygon; int n = an.Count;
        EdgeAnchor? Walk(int d)
        {
            for (int k = 1; k < n; k++)
            {
                int j = i + d * k;
                if (closed) j = ((j % n) + n) % n; else if (j < 0 || j >= n) return null;
                if (!an[j].Auto) return an[j];
            }
            return null;
        }
        return (Walk(-1), Walk(1));
    }

    /// <summary>Doppio clic su un punto della linea o del poligono: diventa un punto in curva (Bézier) o torna spigolo.</summary>
    public void ToggleCurve(int i)
    {
        var an = EditEdge?.Anchors; if (an == null || i < 0 || i >= an.Count || an[i].Auto) return;
        var a = an[i];
        if (a.Curve) { a.Curve = false; a.Hx = a.Hy = 0; }
        else
        {
            var (pv, nx) = KeyNeighbours(an, i);
            var P = new V2(a.X, a.Y);
            var pp = pv != null ? new V2(pv.X, pv.Y) : P; var np = nx != null ? new V2(nx.X, nx.Y) : P;
            // tangente parallela alla congiungente dei vicini, lunga un terzo del lato più corto (niente cappi)
            var dir = (np - pp).Norm();
            double dp = pv != null ? V2.Dist(P, pp) : double.MaxValue, dn = nx != null ? V2.Dist(P, np) : double.MaxValue;
            double len = Math.Min(dp, dn); if (double.IsInfinity(len) || len > 1e9) len = Math.Max(V2.Dist(P, pp), V2.Dist(P, np));
            if (dir.Len < 1e-9) dir = new V2(1, 0);
            var h = dir * Math.Max(0.05, len / 3);
            a.Curve = true; a.Hx = h.X; a.Hy = h.Y;
            // i due lati del punto non seguono più muri o elementi: diventano curvi
            i = Refollow(an, i, false);
            a.Follow = false;
            for (int k = i - 1; k >= 0; k--) if (!an[k].Auto) { an[k].Follow = false; break; }
            if (EditIsPolygon && an.Count > 0) an[^1].Follow = an[^1] == a ? false : an[^1].Follow;
        }
        EditSel = i;
        ApplyLineEdit();
        Message = a.Curve ? "Punto in curva: trascina le maniglie per cambiare la curva; doppio clic per tornare allo spigolo." : "";
        NotifyAll();
    }

    /// <summary>Maniglia di una curva sotto il punto: (indice del punto, +1 = verso il successivo, −1 = verso il precedente).</summary>
    public (int i, int sign)? HitCurveHandle(V2 w, double tol) => OnEitherLine(() => HitCurveHandle1(w, tol), h => h != null);

    (int i, int sign)? HitCurveHandle1(V2 w, double tol)
    {
        var an = EditEdge?.Anchors; if (an == null) return null;
        for (int i = 0; i < an.Count; i++)
        {
            if (!an[i].Curve) continue;
            var P = new V2(an[i].X, an[i].Y); var H = new V2(an[i].Hx, an[i].Hy);
            if (V2.Dist(P + H, w) < tol) return (i, 1);
            if (V2.Dist(P - H, w) < tol) return (i, -1);
        }
        return null;
    }

    public void MoveCurveHandle(int i, int sign, V2 w, bool final)
    {
        var an = EditEdge?.Anchors; if (an == null || i < 0 || i >= an.Count) return;
        var a = an[i]; var h = (w - new V2(a.X, a.Y)) * sign;
        a.Hx = h.X; a.Hy = h.Y;
        EditSel = i;
        ApplyLineEdit();
        if (final) NotifyAll(); else NotifyRedraw();
    }

    /// <summary>Trascinamento: il punto segue il mouse (agganciandosi); al rilascio si decide l'aggancio all'elemento.</summary>
    public void MoveKeyPoint(int i, V2 w, double tol, bool final)
    {
        var edge = EditEdge; var an = edge?.Anchors; if (an == null || i < 0 || i >= an.Count) return;
        var p = FindSnap(w, tol)?.P ?? w;
        // interasse con le larghezze sui punti: restano attaccate ai loro punti
        var axisEl = AxisEditElement is { Profile.Count: > 0 } ae ? ae : null;
        var before = axisEl != null ? KeyStations(axisEl) : null;
        var na = final ? MakeAnchor(p, edge!.Id) : new EdgeAnchor { X = p.X, Y = p.Y };
        na.Follow = an[i].Follow && na.El >= 0;
        na.Curve = an[i].Curve; na.Hx = an[i].Hx; na.Hy = an[i].Hy; na.SmoothNext = an[i].SmoothNext;
        an[i] = na;
        EditSel = Refollow(an, i, final && FollowOn);
        ApplyLineEdit();
        if (axisEl != null && before != null) { RemapProfile(axisEl, before, KeyStations(axisEl)); Project.Regenerate(); }
        if (final) NotifyAll(); else NotifyRedraw();
    }

    public void DeleteKeyPoint()
    {
        var edge = EditEdge; var an = edge?.Anchors; if (an == null || EditSel < 0 || EditSel >= an.Count) return;
        bool poly = edge!.Owner >= 0 && Project.Find(edge.Owner) is { Mode: ElementMode.Polygon } || (edge.Owner == -2 && DraftPolygon);
        if (an.Count(a => !a.Auto) <= (poly ? 3 : 2)) { Message = poly ? "Un poligono deve avere almeno tre punti." : "La linea deve avere almeno due punti."; NotifyAll(); return; }
        int k = Refollow(an, EditSel, false);   // via anche i vertici automatici attorno
        an.RemoveAt(k);
        // il tratto tra i due vicini: se stanno sullo stesso muro torna a seguirlo
        int nk = Math.Min(k, an.Count - 1); while (nk > 0 && an[nk].Auto) nk--;
        if (FollowOn && nk >= 0) Refollow(an, nk, true);
        EditSel = -1;
        ApplyLineEdit();
        Message = $"Punto eliminato: la linea ora ha {an.Count(a => !a.Auto)} punti chiave.";
        NotifyAll();
    }

    /// <summary>
    /// Tracciato su interasse in «Modifica linea»: un pulsante a metà di ogni tratto dell'interasse, «S» se il tratto è dritto
    /// (lo rende curva dolce), «I» se è in curva (lo rifà dritto). Non sui tratti che seguono un bordo (calamita).
    /// </summary>
    public List<(int i, V2 at, bool on)> SmoothIcons()
    {
        var res = new List<(int, V2, bool)>();
        if (Mode != Mode.EditLine || AxisEditElement is not { Guide.Count: >= 2 } e || EditEdge?.Anchors is not { } an) return res;
        for (int i = 0; i + 1 < an.Count; i++)
        {
            if (an[i].Auto || an[i + 1].Auto || an[i].Follow) continue;
            double s0 = PL.Project(e.Guide, new V2(an[i].X, an[i].Y)).Station, s1 = PL.Project(e.Guide, new V2(an[i + 1].X, an[i + 1].Y)).Station;
            res.Add((i, PL.PointAt(e.Guide, (s0 + s1) / 2), an[i].SmoothNext));
        }
        return res;
    }

    /// <summary>Clic sul pulsante S/I: il tratto dopo il punto i diventa curva dolce, o torna dritto.</summary>
    public void ToggleSmoothAt(int i)
    {
        if (EditEdge?.Anchors is not { } an || i < 0 || i + 1 >= an.Count) return;
        var a = an[i];
        a.SmoothNext = !a.SmoothNext;
        if (a.SmoothNext) a.Follow = false;
        ApplyLineEdit();
        Project.Regenerate();
        Message = a.SmoothNext ? "Tratto in curva dolce tra le due vertebre (pulsante «I» per rifarlo dritto)." : "Tratto di nuovo dritto (pulsante «S» per la curva dolce).";
        NotifyAll();
    }

    public bool InsertKeyPoint(V2 w, double tol)
    {
        // sulla linea più vicina al punto
        if (EditEdge2 is { Points.Count: >= 2 } e2 && EditEdge is { Points.Count: >= 2 } e1 && PL.Project(e2.Points, w).Distance < PL.Project(e1.Points, w).Distance)
        { (EditEdgeId, EditEdgeId2) = (EditEdgeId2, EditEdgeId); EditSel = -1; }
        // tracciato su interasse: un doppio clic su uno dei due bordi mette la vertebra nel punto dell'interasse di fronte
        if (AxisEditElement is { } ae && EditEdge is { Points.Count: >= 2 } ax && PL.Project(ax.Points, w).Distance > tol
            && ((ae.Inner.Count >= 2 && PL.Project(ae.Inner, w).Distance <= tol) || (ae.Outer.Count >= 2 && PL.Project(ae.Outer, w).Distance <= tol)))
            w = PL.Project(ax.Points, w).Point;
        return InsertKeyPoint1(w, tol);
    }

    bool InsertKeyPoint1(V2 w, double tol)
    {
        var edge = EditEdge; var an = edge?.Anchors; if (an == null || edge!.Points.Count < 2) return false;
        // poligono: anche il lato di chiusura (dall'ultimo punto al primo)
        var line = edge.Points;
        if (EditIsPolygon && an.Count >= 3 && V2.Dist(line[0], line[^1]) > 1e-6) line = line.Append(line[0]).ToList();
        var pr = PL.Project(line, w);
        if (pr.Distance > tol) return false;
        int at = an.Count;
        for (int i = 0; i < an.Count; i++)
            if (PL.Project(line, new V2(an[i].X, an[i].Y)).Station > pr.Station) { at = i; break; }
        if (at == 0) at = 1;
        var na = MakeAnchor(pr.Point, edge.Id);
        if (an[at - 1].Follow && an[at - 1].El == na.El) na.Follow = at < an.Count && an[at].El == na.El;
        na.SmoothNext = an[at - 1].SmoothNext;
        an.Insert(at, na);
        EditSel = at;
        if (na.El < 0) EditSel = Refollow(an, at, FollowOn);
        ApplyLineEdit();
        Message = "Punto inserito: trascinalo dove serve.";
        NotifyAll();
        return true;
    }

    public void StartExtend(int end)
    {
        if (Mode != Mode.EditLine) return;
        if (end == 0 && DrawSession) { FinishExtend(); return; }
        EditExtend = end; EditSel = -1; ExtendPicking = false;
        if (end != 0) { DrawSession = true; _drawFromEdit = true; }   // prolungamento: «creazione tracciato»
        if (end == 0) ExtendSide = 0;
        Message = end > 0 ? "Clic sulla mappa per aggiungere punti alla fine della linea; Esc per smettere."
                          : "Clic sulla mappa per aggiungere punti all'inizio della linea; Esc per smettere.";
        NotifyAll();
    }

    /// <summary>Punto aggiunto in testa o in coda, con «segui il contorno» verso il punto vicino.</summary>
    public void ExtendClick(V2 w, double tol)
    {
        var edge = EditEdge; var an = edge?.Anchors; if (an == null || EditExtend == 0) return;
        if (ExtendSide != 0 && AxisEditElement is { } ae) { ExtendFromSide(ae, w, tol); return; }
        var axisEl = AxisEditElement is { Profile.Count: > 0 } pe ? pe : null;
        var keysBefore = axisEl != null ? KeyStations(axisEl) : null;
        var s = FindSnap(w, tol);
        var p = s?.P ?? w;
        var na = MakeAnchor(p, edge!.Id);
        var nb = EditExtend > 0 ? an[^1] : an[0];
        var nbP = new V2(nb.X, nb.Y);
        var extra = new List<EdgeAnchor>();
        if (FollowOn)
        {
            if (na.SameHost(nb)) { if (EditExtend > 0) nb.Follow = true; else na.Follow = true; }
            else if (s != null && FindSnap(nbP, 0.02) is { } sb && sb.SameLine(s))
                extra.AddRange((EditExtend > 0 ? FollowPath(sb, s) : FollowPath(s, sb)).Select(v => new EdgeAnchor { X = v.X, Y = v.Y, Auto = true }));
        }
        if (EditExtend > 0) { an.AddRange(extra); an.Add(na); EditSel = an.Count - 1; }
        else { an.InsertRange(0, extra); an.Insert(0, na); EditSel = 0; }
        ApplyLineEdit();
        if (axisEl != null && keysBefore != null) KeepProfileAfterExtend(axisEl, keysBefore);
        NotifyAll();
    }

    /// <summary>Cambia l'elemento che si sta aggiungendo (durante il disegno o con l'anteprima già visibile).</summary>
    public void SetDraftType(ElementType t)
    {
        if (DraftType == t) return;
        var old = DraftType;
        DraftType = t;
        // la larghezza segue il nuovo elemento, se non era stata cambiata a mano
        if (Math.Abs(DraftWidth - Element.DefaultWidth(old)) < 1e-9) DraftWidth = Element.DefaultWidth(t);
        if (Mode == Mode.SetWidth) BuildPreview();
        Message = $"Elemento cambiato in «{Element.TypeLabel(t)}»" + (Mode == Mode.SetWidth ? $", larghezza {DraftWidth:0.00} m." : ".");
        NotifyAll();
    }

    /// <summary>Linea del nuovo elemento pronta: si passa alla larghezza con l'anteprima.</summary>
    void DropTwoFirst()
    {
        if (TwoFirst is { Owner: -2 } f) Project.Edges.Remove(f);
        TwoFirst = null;
    }

    void EnterWidthStep(RoadEdge edge)
    {
        if (DraftTwoLines && !DraftPolygon)
        {
            if (TwoFirst == null)
            {
                // finita la linea a destra: si disegna subito quella a sinistra
                TwoFirst = edge;
                TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear();
                int n = 1; while (Project.Edges.Any(x => x.Name == $"Linea {n}")) n++;
                var e2 = Project.AddEdge($"Linea {n}"); e2.Owner = -2;
                StartTrace(e2.Id);
                DrawingElement = true;
                Message = StackFrom is { } sf ? $"Prosegui {Project.Find(sf.id)?.Name}: ora il bordo SINISTRO, doppio clic o Invio per finire. Il contenuto si ripete da solo."
                    : $"Ora disegna la linea di demarcazione a SINISTRA (linea a destra: {PL.Length(edge.Points):0.00} m), doppio clic o Invio per finire.";
                NotifyAll();
                return;
            }
            // finita anche la sinistra: l'elemento sta tra le due linee
            DrawingElement = false;
            Project.Regenerate();
            TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear();
            var first = TwoFirst;
            DraftMode = ElementMode.Fill; DraftBase = new EdgeRef(EdgeKind.Road, first.Id); DraftOther = new EdgeRef(EdgeKind.Road, edge.Id);
            DraftStart = 0; DraftEnd = PL.Length(first.Points); DraftSmooth = 0;
            Mode = Mode.SetWidth;
            BuildPreview();
            Message = $"Tracciato irregolare: {Preview?.Metrics.Area ?? 0:0.00} m². Premi «Salva».";
            if (AutoCommit && Preview is { Error: null }) { Commit(); return; }
            NotifyAll();
            return;
        }
        DrawingElement = false;
        Project.Regenerate();
        TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear();
        DraftMode = DraftPolygon ? ElementMode.Polygon : ElementMode.Offset; DraftOther = null;
        DraftBase = new EdgeRef(EdgeKind.Road, edge.Id);
        DraftStart = 0; DraftEnd = PL.Length(edge.Points);
        // si segue la linea esatta: lo smussamento dei gradini si attiva a mano («Ignora irregolarità»)
        DraftSmooth = 0;
        Mode = Mode.SetWidth;
        DraftSide = DraftCentered ? 1 : DraftForcedSide != 0 ? DraftForcedSide : SuggestSide();
        BuildPreview();
        Message = DraftPolygon
            ? $"Poligono di {Preview?.Metrics.Area ?? 0:0.00} m² (perimetro {Preview?.Metrics.Length ?? 0:0.00} m). Premi «Salva» per confermarlo."
            : DraftCentered
            ? $"Linea di {PL.Length(edge.Points):0.00} m. Imposta la larghezza (metà per parte) e premi «Salva»."
            : $"Bordo di {PL.Length(edge.Points):0.00} m. Imposta la larghezza, controlla da che parte va («Inverti lato») e premi «Salva».";
        if (AutoCommit && Preview is { Error: null }) { Commit(); return; }
        NotifyAll();
    }

    /// <summary>Mentre si disegna un tracciato: l'elemento sul cui contorno è agganciato il primo punto (se c'è).</summary>
    public (Element e, int sd)? FirstPointHost =>
        Mode == Mode.Trace && DrawingElement && !DraftPolygon && TracePts.Count >= 1 && TraceSnaps.Count >= 1 && TraceSnaps[0]?.Key?.StartsWith("el:") == true
            ? OuterHost(TracePts[0], TraceEdgeId) : null;

    /// <summary>
    /// «Lungo come …»: la linea del nuovo elemento diventa tutto il contorno (lato esterno) dell'elemento a cui è agganciato
    /// il primo punto, da un capo all'altro (o tutto il giro, se è attorno a un edificio), e lo segue quando cambia.
    /// </summary>
    public void MatchFirstHostLength()
    {
        if (FirstPointHost is not { } h) return;
        var edge = Project.FindEdge(TraceEdgeId); if (edge == null) return;
        var e = h.e; double L = PL.Length(e.Guide);
        bool closed = e.Guide.Count >= 4 && V2.Dist(e.Guide[0], e.Guide[^1]) < 1e-6;
        // per un contorno chiuso si mettono più punti, così ogni tratto segue il lato giusto
        var stations = closed ? new[] { 0, L / 4, L / 2, 3 * L / 4, L } : new[] { 0, L };
        var an = new List<EdgeAnchor>();
        foreach (var st in stations)
        {
            var p = Project.AnchorPoint(e, st, h.sd) ?? PL.PointAt(e.Guide, st);
            an.Add(new EdgeAnchor { X = p.X, Y = p.Y, El = e.Id, S = st, Sd = h.sd, Follow = true });
        }
        an[^1].Follow = false;
        edge.Anchors = an;
        edge.Points = an.Select(a => new V2(a.X, a.Y)).ToList();
        Project.UpdateLinkedEdges();
        EnterWidthStep(edge);
        Message = $"Linea lunga come {e.Name} ({PL.Length(edge.Points):0.00} m), agganciata al suo contorno. " + Message;
        NotifyAll();
    }

    /// <summary>Si può affiancare un nuovo elemento all'elemento selezionato (solo elementi tracciati con larghezza).</summary>
    public bool CanAddAlongside => Mode == Mode.Idle && Selected is { Mode: ElementMode.Offset, Error: null, IsStack: false, InStack: false } s && s.Guide.Count >= 2 && s.Outer.Count >= 2;

    /// <summary>
    /// «Aggiungi a destra / a sinistra»: nuovo elemento tracciato, lungo quanto quello selezionato, appoggiato al suo contorno
    /// dal lato scelto (destra e sinistra secondo il verso in cui è stata disegnata la linea, dall'inizio alla fine).
    /// La linea del nuovo elemento resta agganciata al contorno e lo segue se l'elemento cambia.
    /// </summary>
    public void AddAlongside(bool left, ElementType? type = null)
    {
        if (!CanAddAlongside || Selected is not { } e) return;
        int dir = left ? 1 : -1;
        // contorno dal lato scelto: per un elemento a interasse Inner sta a sinistra e Outer a destra;
        // per uno disegnato dal bordo Outer sta dal lato dell'elemento, Inner (la linea disegnata) dall'altro
        int sd = e.Centered ? (left ? -1 : 1) : (dir == e.Side ? 1 : -1);
        double L = PL.Length(e.Guide);
        bool closed = e.Guide.Count >= 4 && V2.Dist(e.Guide[0], e.Guide[^1]) < 1e-6;
        var stations = closed ? new[] { 0, L / 4, L / 2, 3 * L / 4, L } : new[] { 0, L };
        var an = new List<EdgeAnchor>();
        foreach (var st in stations)
        {
            var p = Project.AnchorPoint(e, st, sd) ?? PL.PointAt(e.Guide, st);
            an.Add(new EdgeAnchor { X = p.X, Y = p.Y, El = e.Id, S = st, Sd = sd, Follow = true });
        }
        an[^1].Follow = false;
        var edge = Project.AddEdge("Linea");
        edge.Anchors = an;
        edge.Points = an.Select(a => new V2(a.X, a.Y)).ToList();
        Project.UpdateLinkedEdges();
        var t = type ?? e.Type;   // il tipo scelto (o lo stesso): larghezza predefinita di quel tipo
        var ne = new Element
        {
            Type = t, Mode = ElementMode.Offset, Base = new EdgeRef(EdgeKind.Road, edge.Id),
            Start = 0, End = PL.Length(edge.Points), ToEnd = true, Side = dir,
            Width = Element.DefaultWidth(t), Smooth = 0, Name = Project.NewName(t), OneWay = t == ElementType.Corsia
        };
        ne.Id = Project.NextId++;
        edge.Owner = ne.Id; edge.Name = "Linea di " + ne.Name;
        ne.Group = e.Group;
        Project.Elements.Add(ne);
        Project.Regenerate();
        Selected = ne;
        if (ne.Error == null) ConvertToAxis(ne);   // anche l'elemento affiancato diventa un tracciato su interasse
        // avviso se dal lato scelto c'era già un altro elemento
        var over = new List<string>();
        if (ne.Error == null && Project.ToNts(ne.Polygon) is { IsValid: true } pn)
            foreach (var o in Project.Elements)
                if (o != ne && o != e && o.Error == null && Project.ToNts(o.Polygon) is { IsValid: true } po && pn.Intersection(po).Area > 0.05 * Math.Max(0.01, Math.Min(pn.Area, po.Area)))
                    over.Add(o.Name);
        Message = ne.Error != null
            ? $"{ne.Name} aggiunto a {(left ? "sinistra" : "destra")} di {e.Name}, ma: {ne.Error}"
            : $"{ne.Name} aggiunto a {(left ? "sinistra" : "destra")} di {e.Name} ({ne.Metrics.Length:0.00} m, {ne.Metrics.Area:0.00} m²). Cambia larghezza o linea qui sotto."
              + (over.Count > 0 ? $" Attenzione: si sovrappone a {string.Join(", ", over)} (da quel lato c'era già un elemento: puoi eliminarlo o usare l'altro lato)." : "");
        NotifyAll();
    }

    public void TraceCancel()
    {
        SideChoosing = false;
        if (DrawingElement)
        {
            DrawingElement = false;
            var tmp = Project.FindEdge(TraceEdgeId);
            if (tmp is { Owner: -2 }) Project.Edges.Remove(tmp);
            DropTwoFirst(); StackFrom = null;
        }
        Mode = Mode.Idle; TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear(); Message = "Tracciamento annullato.";
        NotifyAll();
    }

    public SnapInfo? FindSnap(V2 w, double tol, bool bgOnly = false)
    {
        if ((!SnapOn && !bgOnly) || Data == null) return null;
        SnapInfo? bestV = null; double dv = tol;
        SnapInfo? bestS = null; double ds = tol * 0.8;
        // linee su cui agganciarsi: muri e livelli dei dati, poi i contorni degli elementi disegnati e gli altri bordi
        var sources = Data.RingsWithRole(LayerRole.Muri, LayerRole.Marciapiedi, LayerRole.Sfondo, LayerRole.Strada, LayerRole.Edifici3D, LayerRole.Recinzioni)
            .Where(x => x.layer.Snap && x.layer.Visible)   // «Aggancia bordi» del livello (un livello che non si vede non aggancia)
            .Select(x => (x.layer, x.idx, x.ring, key: (string?)null))
            .Concat((bgOnly ? Enumerable.Empty<(Ring ring, string key)>() : ProjectSnapLines()).Select(x => ((GpkgLayer?)null, -1, x.ring, key: (string?)x.key)));
        foreach (var (layer, idx, r, key) in sources)
        {
            if (!r.Box.Contains(w, tol)) continue;
            var pts = r.Pts; int n = pts.Count;
            double acc = 0;
            int segs = r.Closed ? n : n - 1;
            for (int i = 0; i < n; i++)
            {
                double d = V2.Dist(pts[i], w);
                if (d < dv) { dv = d; bestV = new SnapInfo(pts[i], layer, idx, acc, true, key != null ? r : null, key); }
                if (i < segs)
                {
                    var a = pts[i]; var b = pts[(i + 1) % n]; var ab = b - a;
                    double l2 = V2.Dot(ab, ab), len = Math.Sqrt(l2);
                    if (l2 > 1e-12)
                    {
                        double t = Math.Clamp(V2.Dot(w - a, ab) / l2, 0, 1);
                        var q = a + ab * t;
                        double dq = V2.Dist(q, w);
                        if (dq < ds) { ds = dq; bestS = new SnapInfo(q, layer, idx, acc + t * len, false, key != null ? r : null, key); }
                    }
                    acc += len;
                }
            }
        }
        // un vertice vince sul lato su cui si trova; ma se il clic cade su un'altra linea più vicina
        // (es. il bordo esterno di un marciapiede a pochi metri dallo spigolo del muro) vince quella
        if (bestV != null && bestS != null && !bestV.SameLine(bestS) && ds < dv * 0.5) return bestS;
        return bestV ?? bestS;
    }

    /// <summary>Contorni degli elementi (es. il bordo esterno di un marciapiede attorno a un edificio) e bordi già tracciati.</summary>
    IEnumerable<(Ring ring, string key)> ProjectSnapLines()
    {
        int busy = Mode == Mode.Trace ? TraceEdgeId : Mode == Mode.EditLine ? EditEdgeId : -999;
        // modificando la linea di uno stack non ci si aggancia ai suoi elementi: si muovono con lui
        int busyStack = Project.FindEdge(busy) is { Owner: >= 0 } bo && Project.Find(bo.Owner) is { IsStack: true } bs ? bs.Id : -1;
        foreach (var el in Project.Shown)
            if (el.StackId != busyStack && el.Whole == null && el.Error == null && el.Polygon.Count >= 3 && !(el.Base.Kind == EdgeKind.Road && el.Base.Id == busy))
                yield return (new Ring { Pts = el.Polygon, Closed = true, Box = BBox.Of(el.Polygon) }, "el:" + el.Id);
        foreach (var e in Project.Edges)
        {
            if (e.Points.Count < 2 || e.Id == busy || busyStack > 0 && e.Owner >= 0 && Project.Find(e.Owner)?.StackId == busyStack) continue;
            bool closed = e.Points.Count >= 3 && V2.Dist(e.Points[0], e.Points[^1]) < 0.01;
            var pts = closed ? e.Points.Take(e.Points.Count - 1).ToList() : e.Points;
            yield return (new Ring { Pts = pts, Closed = closed, Box = BBox.Of(pts) }, "edge:" + e.Id);
        }
    }

    static double Mod(double a, double m) => ((a % m) + m) % m;

    /// <summary>Vertici della facciata tra due punti agganciati allo stesso edificio (percorso più breve).</summary>
    public static List<V2> FollowPath(SnapInfo a, SnapInfo b)
    {
        var res = new List<V2>();
        if (!a.SameLine(b) || a.Geom is not { } r) return res;
        var pts = r.Pts; int n = pts.Count;
        var cum = new double[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + V2.Dist(pts[i - 1], pts[i]);
        const double eps = 1e-6;
        if (!r.Closed)
        {
            var idx = Enumerable.Range(0, n).Where(i => cum[i] > Math.Min(a.RingStation, b.RingStation) + eps
                                                     && cum[i] < Math.Max(a.RingStation, b.RingStation) - eps);
            idx = a.RingStation < b.RingStation ? idx.OrderBy(i => cum[i]) : idx.OrderByDescending(i => cum[i]);
            res.AddRange(idx.Select(i => pts[i]));
            return res;
        }
        double P = cum[n - 1] + V2.Dist(pts[n - 1], pts[0]);
        double fwd = Mod(b.RingStation - a.RingStation, P), bwd = P - fwd;
        if (Math.Min(fwd, bwd) > 300) return res;
        if (fwd <= bwd)
            res.AddRange(Enumerable.Range(0, n).Select(i => (i, m: Mod(cum[i] - a.RingStation, P)))
                .Where(x => x.m > eps && x.m < fwd - eps).OrderBy(x => x.m).Select(x => pts[x.i]));
        else
            res.AddRange(Enumerable.Range(0, n).Select(i => (i, m: Mod(a.RingStation - cum[i], P)))
                .Where(x => x.m > eps && x.m < bwd - eps).OrderBy(x => x.m).Select(x => pts[x.i]));
        return res;
    }

    public void AddRoadEdge()
    {
        if (Mode != Mode.Idle) CancelDraft(false);
        var e = Project.AddEdge();
        StartTrace(e.Id);
    }

    public void RenameEdge(int id, string name)
    {
        if (Project.FindEdge(id) is { } e && !string.IsNullOrWhiteSpace(name) && e.Name != name.Trim())
        {
            e.Name = name.Trim(); NotifyAll();
        }
    }

    public bool DeleteEdge(int id)
    {
        var e = Project.FindEdge(id);
        if (e == null) return false;
        var users = Project.UsersOfEdge(id);
        if (users.Count > 0)
        {
            Message = $"«{e.Name}» non si può eliminare: è il bordo di aggancio di {string.Join(", ", users.Select(u => u.Name))}. Elimina prima quegli elementi.";
            NotifyAll(); return false;
        }
        if (Mode == Mode.Trace && TraceEdgeId == id) TraceCancel();
        Project.Edges.Remove(e);
        Message = $"«{e.Name}» eliminato.";
        NotifyAll();
        return true;
    }
}
