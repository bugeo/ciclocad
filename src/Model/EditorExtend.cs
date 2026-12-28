using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Disegno e prolungamento di un tracciato, e calamite: i tratti della linea che seguono il contorno di un altro elemento
/// o una linea della mappa.
/// </summary>
public partial class Editor
{
    /// <summary>Tracciato a un bordo di cui si sta modificando la linea, o null.</summary>
    public Element? TrackEditElement =>
        Mode == Mode.EditLine && EditEdgeId2 < 0 && EditEdge is { Owner: >= 0 } ed && Project.Find(ed.Owner) is
            { Mode: ElementMode.Offset, Error: null } e && e.Guide.Count >= 2 ? e : null;

    // ───────────── «Prosegui tracciato» ─────────────

    /// <summary>Dopo «Prosegui tracciato»: si sceglie il punto da cui proseguire.</summary>
    public bool ExtendPicking;
    /// <summary>Scelta del punto da cui proseguire limitata a un capo (−1 inizio, 1 fine; 0 entrambi).</summary>
    public int ExtendPickEnd;

    /// <summary>Clic sulla freccia di un capo: si prosegue da lì.</summary>
    public void StartExtendPickEnd(int end)
    {
        if (Mode != Mode.EditLine || EditIsPolygon) return;
        EditExtend = 0; EditSel = -1; ExtendPicking = true; ExtendPickEnd = end;
        var c = ExtendCandidates();
        if (c.Count == 1) { PickExtendFrom(c[0].p, 1); return; }
        ExtendPicking = false; ExtendPickEnd = 0;
        NotifyAll();
    }

    /// <summary>Punti da cui si può proseguire: capo (−1 inizio, 1 fine) e posizione.</summary>
    public List<(int end, V2 p)> ExtendCandidates()
    {
        var res = new List<(int, V2)>();
        if (EditEdge?.Anchors is not { Count: > 0 } an) return res;
        int first = an.FindIndex(a => !a.Auto), last = an.FindLastIndex(a => !a.Auto);
        if (first < 0) return res;
        res.Add((-1, new V2(an[first].X, an[first].Y)));
        res.Add((1, new V2(an[last].X, an[last].Y)));
        if (ExtendPicking && ExtendPickEnd != 0) res.RemoveAll(c => c.Item1 != ExtendPickEnd);
        return res;
    }

    public bool PickExtendFrom(V2 w, double tol)
    {
        if (!ExtendPicking) return false;
        (int end, V2 p)? best = null; double bd = Math.Max(tol, 0.01) * 1.5;
        foreach (var c in ExtendCandidates()) { double d = V2.Dist(c.p, w); if (d < bd) { bd = d; best = c; } }
        // un clic altrove: si torna alla modifica della linea
        if (best is not { } b) { ExtendPicking = false; ExtendPickEnd = 0; Message = "Modifica la linea."; NotifyAll(); return true; }
        ExtendPicking = false; ExtendPickEnd = 0; EditExtend = b.end; EditSel = -1;
        // prolungare un tracciato è come crearlo: stessa modalità «creazione tracciato» (solo i nodi cliccati e la testa)
        DrawSession = true; _drawFromEdit = true;
        Message = ExtendMessage();
        NotifyAll();
        return true;
    }

    /// <summary>Punto da cui parte il tratto in anteprima (il capo scelto).</summary>
    public V2? ExtendAnchorPoint()
    {
        if (EditExtend == 0) return null;
        foreach (var c in ExtendCandidates()) if (c.end == EditExtend) return c.p;
        return null;
    }

    /// <summary>Doppio clic durante «Prosegui tracciato»: fine del proseguimento (si resta in modifica della linea).</summary>
    public void FinishExtend()
    {
        if (Mode != Mode.EditLine || EditExtend == 0) return;
        EditExtend = 0; ExtendPicking = false;
        if (DrawSession && _drawFromEdit) { DrawToEditLine(); return; }   // prolungamento: si torna a «Modifica linea»
        if (DrawSession) { DrawSession = false; FinishEditLine(); if (Selected is { } se) Message = $"{se.Name} disegnato: {se.Metrics.Length:0.00} m, {se.Metrics.Area:0.00} m²."; NotifyAll(); return; }
        Message = EditEdge is { } ed ? $"Tracciato proseguito: {PL.Length(ed.Points):0.00} m." : "Fine del proseguimento.";
        NotifyAll();
    }

    /// <summary>
    /// «Creazione tracciato»: disegno di un nuovo tracciato (dopo il secondo punto) o prolungamento di uno esistente.
    /// Si vedono solo i punti cliccati; un clic su uno di quelli già messi passa a «Modifica linea».
    /// </summary>
    public bool DrawSession;
    /// <summary>La creazione è partita da «Modifica linea» (prolungamento): finita, si torna lì.</summary>
    bool _drawFromEdit;

    /// <summary>Fine del disegno del tracciato restando in «Modifica linea» (tutti i punti, calamite, pulsanti S/I).</summary>
    public void DrawToEditLine()
    {
        if (Mode != Mode.EditLine || !DrawSession) return;
        EditExtend = 0; ExtendPicking = false; DrawSession = false; _drawFromEdit = false; EditSel = -1;
        Message = "Modifica linea: trascina i punti; «Fine modifica» per finire.";
        NotifyAll();
    }

    void ContinueAsElement()
    {
        TraceFinish();
        if (Mode != Mode.Idle || Selected is not { Mode: ElementMode.Offset } e) { NotifyAll(); return; }
        StartEditLine();
        if (Mode != Mode.EditLine) return;
        EditExtend = 1; DrawSession = true; _drawFromEdit = false;
        Message = ExtendMessage();
        NotifyAll();
    }

    string ExtendMessage() =>
        $"Prosegui dall'{(EditExtend < 0 ? "inizio" : "ultimo punto")} della linea: clic per ogni punto; doppio clic, Invio o Esc per finire.";

    /// <summary>«Creazione tracciato»: clic su un punto già disegnato, tranne quello di testa. Restituisce l'indice, o −1.</summary>
    public int HitDrawnNode(V2 w, double tol)
    {
        if (!DrawSession || EditExtend == 0 || EditEdge?.Anchors is not { } an) return -1;
        var keys = Enumerable.Range(0, an.Count).Where(k => !an[k].Auto).ToList();
        if (keys.Count == 0) return -1;
        int head = EditExtend < 0 ? keys[0] : keys[^1];
        int best = -1; double bd = tol * 1.3;
        foreach (int k in keys)
        {
            if (k == head) continue;
            double d = V2.Dist(new V2(an[k].X, an[k].Y), w);
            if (d < bd) { bd = d; best = k; }
        }
        return best;
    }

    /// <summary>«Creazione tracciato»: si può togliere l'ultimo punto (ne restano almeno due).</summary>
    public bool CanDrawUndo => Mode == Mode.EditLine && DrawSession && EditExtend != 0 && EditEdge?.Anchors is { } an && an.Count(a => !a.Auto) > 2;

    /// <summary>«Elimina ultimo punto» in «creazione tracciato»: toglie il punto di testa (e i vertici automatici fino al precedente).</summary>
    public void DrawUndo()
    {
        if (!CanDrawUndo || EditEdge?.Anchors is not { } an) return;
        if (EditExtend > 0)
        {
            int last = an.FindLastIndex(a => !a.Auto);
            an.RemoveRange(last, an.Count - last);
            while (an.Count > 0 && an[^1].Auto) an.RemoveAt(an.Count - 1);
            if (an.Count > 0) { an[^1].Follow = false; an[^1].Bg = null; }
        }
        else
        {
            int first = an.FindIndex(a => !a.Auto);
            an.RemoveRange(0, first + 1);
            while (an.Count > 0 && an[0].Auto) an.RemoveAt(0);
        }
        EditSel = -1;
        ApplyLineEdit();
        Message = ExtendMessage();
        NotifyAll();
    }

    /// <summary>Passa da «creazione tracciato» a «Modifica linea» con il punto i selezionato.</summary>
    public void DrawToEditLineAt(int i)
    {
        DrawToEditLine();
        if (Mode == Mode.EditLine && i >= 0) SelectKeyPoint(i);
    }

    /// <summary>
    /// «Disegno tracciato»: il clic cade sull'elemento che si sta disegnando (dentro o sui bordi), lontano
    /// dalla testa da cui si prosegue. Allora il disegno finisce e si passa a «Modifica linea».
    /// </summary>
    public bool HitsDrawnElement(V2 w, double tol)
    {
        if (!DrawSession || EditExtend == 0 || (TrackEditElement ?? Selected) is not { } e || e.Guide.Count < 2) return false;
        var head = EditExtend > 0 ? e.Guide[^1] : e.Guide[0];
        if (V2.Dist(w, head) <= (e.Centered ? e.MaxProfileWidth / 2 : e.MaxProfileWidth) + 2 * tol) return false;   // vicino alla testa: si prosegue
        if (e.Polygon.Count >= 3 && PL.PointInRing(e.Polygon, w)) return true;
        foreach (var l in new[] { e.Inner, e.Outer, e.Guide })
            if (l.Count >= 2 && PL.Project(l, w).Distance <= tol) return true;
        return false;
    }

    // ───────────── «Segui» (calamita) ─────────────

    /// <summary>
    /// Linea o poligono in modifica: due punti consecutivi (nel poligono anche l'ultimo e il primo) agganciati allo stesso
    /// bordo dello stesso elemento, o alla stessa linea della mappa, possono seguirne il contorno (calamita) o andare dritti
    /// (calamita barrata). Per ogni tratto: indice del primo punto, dove mettere l'icona e se segue già.
    /// </summary>
    public List<(int i, V2 at, bool on)> FollowIcons()
    {
        var res = new List<(int, V2, bool)>();
        if (EditEdge is not { Anchors: { Count: >= 2 } an } eg) return res;
        bool closed = EditIsPolygon;
        var outline = new List<V2>(eg.Points); if (closed && outline.Count >= 2) outline.Add(outline[0]);
        for (int i = 0; i < an.Count; i++)
        {
            int j = i + 1 < an.Count ? i + 1 : 0;
            if (j == 0 && (!closed || an.Count < 3)) break;
            if (!HostPair(an[i], an[j]) && !BgPair(an[i], an[j])) continue;
            V2 at;
            if (closed || outline.Count < 2)
            {
                var mid = (new V2(an[i].X, an[i].Y) + new V2(an[j].X, an[j].Y)) * 0.5;
                at = outline.Count >= 2 ? PL.Project(outline, mid).Point : mid;
            }
            else
            {
                double s0 = PL.Project(outline, new V2(an[i].X, an[i].Y)).Station, s1 = PL.Project(outline, new V2(an[j].X, an[j].Y)).Station;
                at = PL.PointAt(outline, (s0 + s1) / 2);
            }
            res.Add((i, at, an[i].Follow));
        }
        return res;
    }

    /// <summary>Due punti consecutivi agganciati allo stesso bordo dello stesso elemento.</summary>
    bool HostPair(EdgeAnchor a, EdgeAnchor b) =>
        !a.Auto && !b.Auto && a.Vs == 0 && b.Vs == 0 && !a.Curve && !b.Curve && a.SameHost(b)
        && Project.Find(a.El) is { Error: null };

    /// <summary>Clic sulla calamita: il tratto segue il bordo dell'altro elemento; clic sulla calamita barrata: torna dritto.</summary>
    public void ToggleFollowSide(int i)
    {
        if (EditEdge?.Anchors is not { } an || i < 0 || i >= an.Count) return;
        var a = an[i];
        a.Follow = !a.Follow;
        if (a.Follow) a.SmoothNext = false;
        ApplyLineEdit();
        Message = a.Follow ? $"Il lato segue {(a.El < 0 ? "la linea della mappa" : "il contorno di " + Project.Find(a.El)?.Name)} tra i due punti (calamita barrata per sganciarlo)."
                           : "Lato sganciato: tra i due punti torna dritto.";
        NotifyAll();
    }

    /// <summary>
    /// Due punti consecutivi agganciati allo stesso bordo dello stesso elemento, o alla stessa linea della mappa: di regola
    /// il tratto lo segue (calamita attiva). Si applica ai tratti accanto al punto i appena messo.
    /// </summary>
    void AutoFollow(List<EdgeAnchor> an, int i)
    {
        void Pair(int k)
        {
            if (k < 0 || k + 1 >= an.Count || !HostPair(an[k], an[k + 1]) && !BgPair(an[k], an[k + 1])) return;
            an[k].Follow = true; an[k].SmoothNext = false;
        }
        Pair(i - 1); Pair(i);
    }

    // ───────────── calamita sulle linee dello sfondo (muri, marciapiedi, recinzioni… dei dati) ─────────────

    /// <summary>
    /// Tutte le linee dello sfondo che passano per il punto (uno spigolo può stare su più linee: il muro, il marciapiede,
    /// la strada…), ciascuna con la posizione del punto su di lei.
    /// </summary>
    List<SnapInfo> BgLinesAt(double x, double y)
    {
        var res = new List<SnapInfo>();
        if (Data == null) return res;
        var w = new V2(x, y); const double tol = 0.02;
        foreach (var (layer, idx, r) in Data.RingsWithRole(CicloCAD.IO.LayerRole.Muri, CicloCAD.IO.LayerRole.Marciapiedi, CicloCAD.IO.LayerRole.Sfondo, CicloCAD.IO.LayerRole.Edifici3D, CicloCAD.IO.LayerRole.Recinzioni))
        {
            if (!layer.Snap || !layer.Visible) continue;   // «Aggancia bordi» spento, o livello nascosto alla vista
            if (!r.Box.Contains(w, tol)) continue;
            var pts = r.Pts; int n = pts.Count, segs = r.Closed ? n : n - 1;
            double acc = 0; SnapInfo? best = null; double bd = tol;
            for (int i = 0; i < segs; i++)
            {
                var p0 = pts[i]; var p1 = pts[(i + 1) % n]; var ab = p1 - p0; double l2 = V2.Dot(ab, ab), len = Math.Sqrt(l2);
                double t = l2 > 1e-12 ? Math.Clamp(V2.Dot(w - p0, ab) / l2, 0, 1) : 0;
                var q = p0 + ab * t; double d = V2.Dist(q, w);
                if (d <= bd) { bd = d; best = new SnapInfo(q, layer, idx, acc + t * len, t < 1e-6 || t > 1 - 1e-6); }
                acc += len;
            }
            if (best != null) res.Add(best);
        }
        return res;
    }

    /// <summary>
    /// Una linea dello sfondo su cui stanno tutti e due i punti (null = nessuna in comune). Se sono più d'una, quella con il
    /// percorso più corto tra i due; un percorso molto più lungo della distanza in linea d'aria (la linea fa un giro o una
    /// punta, come il contorno di un'area stradale) non conta: lì il bordo resta dritto.
    /// </summary>
    (SnapInfo a, SnapInfo b)? BgCommon(EdgeAnchor a, EdgeAnchor b) => BgCommon(new V2(a.X, a.Y), new V2(b.X, b.Y));

    (SnapInfo a, SnapInfo b)? BgCommon(V2 pa, V2 pb)
    {
        var la = BgLinesAt(pa.X, pa.Y);
        if (la.Count == 0) return null;
        var lb = BgLinesAt(pb.X, pb.Y);
        // nei dati regionali le linee si sovrappongono spesso (edifici e loro volumi, marciapiedi e aree stradali):
        // vince il livello con il ruolo più adatto, a parità il percorso più corto
        double chord = V2.Dist(pa, pb);
        (SnapInfo, SnapInfo)? best = null; int bp = int.MaxValue; double bl = double.MaxValue;
        foreach (var sa in la)
            foreach (var sb in lb)
            {
                if (!sa.SameLine(sb)) continue;
                var path = new List<V2> { sa.P }; path.AddRange(FollowPath(sa, sb)); path.Add(sb.P);
                double len = PL.Length(path);
                if (len > 1.5 * chord + 2) continue;   // giro o punta: non vale
                int pr = BgPriority(sa.Layer);
                if (pr < bp || pr == bp && len < bl) { bp = pr; bl = len; best = (sa, sb); }
            }
        return best;
    }

    /// <summary>Ordine di preferenza tra linee sovrapposte: muri, marciapiedi, recinzioni, sfondo, volumi 3D.</summary>
    static int BgPriority(CicloCAD.IO.GpkgLayer? l) => (CicloCAD.IO.LayerRole?)l?.Role switch
    {
        CicloCAD.IO.LayerRole.Muri => 0,
        CicloCAD.IO.LayerRole.Marciapiedi => 1,
        CicloCAD.IO.LayerRole.Recinzioni => 2,
        CicloCAD.IO.LayerRole.Sfondo => 3,
        _ => 4
    };

    /// <summary>Due punti consecutivi fermi sulla mappa, sulla stessa linea dello sfondo.</summary>
    internal bool BgPair(EdgeAnchor a, EdgeAnchor b)
        => !a.Auto && !b.Auto && a.Vs == 0 && b.Vs == 0 && !a.Curve && !b.Curve && a.El < 0 && b.El < 0 && BgCommon(a, b) != null;

    /// <summary>Ricalcola i vertici della linea dello sfondo per ogni tratto con la calamita; senza più la coppia, si sgancia.</summary>
    internal void TestRefreshBg(List<EdgeAnchor> an) => RefreshBgFollow(an);

    /// <summary>Per un poligono vale anche il tratto di chiusura (dall'ultimo punto al primo).</summary>
    void RefreshBgFollow(List<EdgeAnchor> an, bool polygon = false)
    {
        for (int i = 0; i < an.Count; i++)
        {
            var a = an[i];
            if (a.Vs != 0) continue;
            if (!(a.Follow && a.El < 0)) { a.Bg = null; continue; }
            var b = i + 1 < an.Count ? an[i + 1] : polygon && an.Count >= 3 ? an[0] : null;
            if (b != null && BgPair(a, b) && BgCommon(a, b) is { } c)
                a.Bg = FollowPath(c.a, c.b).SelectMany(v => new[] { v.X, v.Y }).ToList();
            else { a.Follow = false; a.Bg = null; }
        }
    }
}
