using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD.Model;

/// <summary>Tracciatura di una linea (bordi strada e linee degli elementi).</summary>
public partial class Editor
{
    // ───────────────────────── Bordi strada ─────────────────────────

    public void StartTrace(int edgeId)
    {
        CancelDraft(false);
        Mode = Mode.Trace; TraceEdgeId = edgeId; TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear(); Selected = null;
        var name = Project.FindEdge(edgeId)?.Name ?? "bordo";
        Message = $"Traccia «{name}»: clic sui vertici delle case, doppio clic o Invio per terminare.";
        NotifyAll();
    }

    public void TraceClick(V2 w, double tol)
    {
        if (SideChoosing) return;   // si sta scegliendo con le frecce dove mettere l'elemento
        var s = FindSnap(w, tol);
        var p = s?.P ?? w;
        if (TracePts.Count > 0 && V2.Dist(TracePts[^1], p) < 1e-6) return;
        // poligono: un clic sul primo punto lo chiude (con «Segui il contorno» anche il lato di chiusura segue l'edificio)
        if (NearFirst(w, tol))
        {
            if (FollowOn && TraceSnaps.Count > 0 && TraceSnaps[^1] is { } last && TraceSnaps[0] is { } first)
                foreach (var v in FollowPath(last, first)) { TracePts.Add(v); TraceSnaps.Add(null); TraceAuto.Add(true); }
            TraceFinish();
            return;
        }
        if (FollowOn && s != null && TraceSnaps.Count > 0 && TraceSnaps[^1] is { } prev)
        {
            foreach (var v in FollowPath(prev, s))
            {
                TracePts.Add(v); TraceSnaps.Add(null); TraceAuto.Add(true);
            }
        }
        TracePts.Add(p); TraceSnaps.Add(s); TraceAuto.Add(false);
        // nuovo tracciato: al secondo punto l'elemento c'è già (interasse e vertebre) e si prosegue dall'ultima vertebra
        if (DrawingElement && AutoCommit && !DraftPolygon && !DraftTwoLines && DraftType != ElementType.FilareAlberi
            && TraceAuto.Count(a => !a) == 2)
        {
            // «Disegna tracciato regolare»: con il secondo punto si sceglie, con le frecce, se l'elemento sta a sinistra, al centro o a destra
            if (DraftChooseSide)
            {
                SideChoosing = true;
                Message = "Scegli con le frecce se l'elemento sta a sinistra, al centro o a destra della linea.";
                NotifyAll(); return;
            }
            ContinueAsElement(); return;
        }
        NotifyAll();
    }

    /// <summary>Poligono in disegno: il punto è vicino al primo (con un margine largo, per chiuderlo facilmente).</summary>
    public bool NearFirst(V2 w, double tol) =>
        Mode == Mode.Trace && DrawingElement && DraftPolygon && TracePts.Count > 0 && TraceAuto.Count(a => !a) >= 3 && V2.Dist(TracePts[0], w) <= tol * 2.5;

    public void TraceUndo()
    {
        if (TracePts.Count == 0) return;
        SideChoosing = false;
        void Pop() { TracePts.RemoveAt(TracePts.Count - 1); TraceSnaps.RemoveAt(TraceSnaps.Count - 1); TraceAuto.RemoveAt(TraceAuto.Count - 1); }
        Pop();
        // rimuove anche i vertici inseriti automaticamente dal "segui facciata"
        while (TraceAuto.Count > 0 && TraceAuto[^1]) Pop();
        NotifyAll();
    }

    public void TraceFinish()
    {
        if (Mode != Mode.Trace || SideChoosing) return;
        var pts = PL.Dedup(TracePts);
        bool polyLine = (DrawingElement && DraftPolygon) || (Project.FindEdge(TraceEdgeId) is { Owner: >= 0 } oe && Project.Find(oe.Owner) is { Mode: ElementMode.Polygon });
        if (polyLine && pts.Count >= 2 && V2.Dist(pts[0], pts[^1]) < 1e-6) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < (polyLine ? 3 : 2)) { Message = polyLine ? "Servono almeno tre punti per un poligono." : "Servono almeno due punti per una linea."; NotifyAll(); return; }
        var edge = Project.FindEdge(TraceEdgeId);
        if (edge == null) { TraceCancel(); return; }
        edge.Points = pts;
        edge.Anchors = BuildAnchors(edge.Id);
        if (DrawingElement)
        {
            bool poly = DraftPolygon;
            EnterWidthStep(edge);
            // un poligono chiuso si salva subito (il tipo si cambia poi da «Elemento selezionato»)
            if (poly && Mode == Mode.SetWidth && Preview is { Error: null }) Commit();
            return;
        }
        // linea di un elemento ridisegnata: l'elemento la segue per intero
        if (edge.Owner >= 0 && Project.Find(edge.Owner) is { } owner)
        {
            owner.Start = 0; owner.End = PL.Length(edge.Points); owner.ToEnd = true; owner.Profile.Clear(); owner.Variators.Clear();
        }
        Project.Regenerate();
        Mode = Mode.Idle; TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear();
        if (edge.Owner >= 0 && Project.Find(edge.Owner) is { } own2)
        {
            Selected = own2;
            Message = $"Linea di {own2.Name} ridisegnata: {PL.Length(edge.Points):0.00} m.";
            NotifyAll();
            return;
        }
        Message = $"{edge.Name}: {PL.Length(pts):0.00} m. " + (Project.Edges.All(e => e.Points.Count >= 2)
            ? (Project.Elements.Count == 0 ? "Ora crea il primo elemento: scegli il tipo e il bordo di aggancio." : "Ora puoi agganciarvi nuovi elementi.")
            : $"Traccia anche {string.Join(", ", Project.Edges.Where(e => e.Points.Count < 2).Select(e => "«" + e.Name + "»"))}.");
        NotifyAll();
    }

    /// <summary>
    /// Punti del bordo appena tracciato: quelli cliccati sul bordo esterno di un elemento restano agganciati a lui,
    /// e il tratto seguito lungo il suo contorno si ricalcolerà quando l'elemento cambia.
    /// </summary>
    List<EdgeAnchor>? BuildAnchors(int edgeId)
    {
        var res = new List<EdgeAnchor>();
        for (int i = 0; i < TracePts.Count; i++)
        {
            var p = TracePts[i];
            // l'aggancio si decide dalla posizione: il punto sta sul bordo esterno di un elemento?
            var host = OuterHost(p, edgeId);
            if (TraceAuto[i])
            {
                // vertice aggiunto da «segui la facciata»: se segue il contorno dell'elemento a cui sono agganciati
                // il clic prima e quello dopo, si ricalcola con lui; altrimenti resta fisso
                int nextClick = i + 1; while (nextClick < TracePts.Count && TraceAuto[nextClick]) nextClick++;
                if (host is { } h && res.LastOrDefault() is { El: >= 0 } last && last.El == h.e.Id && last.Sd == h.sd
                    && nextClick < TracePts.Count && OuterHost(TracePts[nextClick], edgeId) is { } hn && hn.e.Id == h.e.Id && hn.sd == h.sd)
                {
                    last.Follow = true; continue;
                }
                host = null;
            }
            int el = -1, sdv = 1; double s = 0;
            if (host is { } hh) { el = hh.e.Id; sdv = hh.sd; s = PL.Project(hh.e.Guide, p).Station; }
            res.Add(new EdgeAnchor { X = p.X, Y = p.Y, El = el, S = s, Sd = sdv, Auto = TraceAuto[i] && el < 0 });
        }
        // due clic consecutivi sullo stesso elemento con «segui la facciata» attivo: il tratto segue il contorno anche se dritto
        for (int i = 0; i + 1 < res.Count; i++)
            if (FollowOn && res[i].SameHost(res[i + 1])) res[i].Follow = true;
        bool poly = (DrawingElement && DraftPolygon) || (Project.FindEdge(edgeId) is { Owner: >= 0 } pe && Project.Find(pe.Owner) is { Mode: ElementMode.Polygon });
        if (poly && FollowOn)
        {
            if (res.Count >= 3 && res[^1].SameHost(res[0])) res[^1].Follow = true;
            // poligono: tra due clic sulla stessa linea della mappa, niente vertici in più ma la calamita (come nei tracciati)
            var keys = res.Where(a => !a.Auto).ToList();
            for (int k = 0; k < keys.Count; k++)
            {
                var a = keys[k]; var b = k + 1 < keys.Count ? keys[k + 1] : keys.Count >= 3 ? keys[0] : null;
                if (b != null && PlainBgPair(a, b)) a.Follow = true;
            }
            var kept = new List<EdgeAnchor>(); EdgeAnchor? lastKey = null;
            foreach (var a in res)
            {
                if (a.Auto && a.El < 0 && lastKey is { Follow: true, El: < 0 }) continue;
                if (!a.Auto) lastKey = a;
                kept.Add(a);
            }
            res = kept;
            RefreshBgFollow(res, true);
        }
        return res;
    }

    /// <summary>Elemento (a larghezza fissa) sul cui contorno sta il punto (bordo esterno, o uno dei due lati se è a interasse).</summary>
    (Element e, int sd)? OuterHost(V2 p, int edgeId)
    {
        (Element, int)? best = null; double bd = 0.05;
        foreach (var e in Project.Shown)
        {
            if (e.Error != null || e.Whole != null || e.Mode != ElementMode.Offset || e.Outer.Count < 2) continue;
            foreach (int sd in e.Centered ? new[] { 1, -1 } : new[] { 1 })
            {
                var line = Project.SideLine(e, sd);
                if (line.Count < 2) continue;
                double d = PL.Project(line, p).Distance;
                if (d < bd && !Project.ElementDependsOnEdge(e, edgeId)) { bd = d; best = (e, sd); }
            }
        }
        return best;
    }
}
