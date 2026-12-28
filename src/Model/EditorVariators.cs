using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD.Model;

/// <summary>Variatori di sezione e sezioni trasversali.</summary>
public partial class Editor
{
    // ───────────────────────── Variatori di sezione ─────────────────────────

    /// <summary>Durante la scelta del variatore: progressiva dell'inizio già cliccato (null = si sceglie l'inizio).</summary>
    public double? VarStart;
    /// <summary>Variatore da evidenziare (l'ultimo aggiunto o modificato).</summary>
    public int VarSel = -1;


    public bool CanAddVariator => Mode == Mode.Idle && Selected is { Mode: ElementMode.Offset, Error: null, InStack: false } s && s.Guide.Count >= 2;

    public void StartVariator()
    {
        if (!CanAddVariator) return;
        Mode = Mode.PickVar; VarStart = null;
        Message = "Variatore di sezione: clic sull'elemento nel punto in cui inizia il cambio di larghezza (Esc annulla).";
        NotifyAll();
    }

    /// <summary>Progressiva sulla linea guida dell'elemento selezionato più vicina a w.</summary>
    public double? StationOnSelected(V2 w) =>
        Selected is { Mode: ElementMode.Offset } e && e.Guide.Count >= 2 ? PL.Project(e.Guide, w).Station : null;

    public void ClickVar(V2 w)
    {
        if (Mode != Mode.PickVar || Selected is not { } e || StationOnSelected(w) is not { } t) return;
        if (VarStart is not { } t1)
        {
            VarStart = t;
            Message = $"Inizio a {t:0.00} m. Ora clic nel punto in cui finisce il cambio di larghezza (oltre quel punto vale la nuova larghezza).";
            NotifyAll();
            return;
        }
        if (Math.Abs(t - t1) < 0.2) { Message = "Il tratto del variatore è troppo corto: clic un po' più lontano dall'inizio."; NotifyAll(); return; }
        e.Variators.Add(new SectionVariator { T1 = t1, T2 = t, Delta = 0 });
        VarSel = e.Variators.Count - 1;
        Mode = Mode.Idle; VarStart = null;
        Project.Regenerate();
        Message = $"Variatore {VarSel + 1} di {e.Name}: da {t1:0.00} a {t:0.00} m. Usa + e − per allargare o restringere il tratto in uscita di 10 cm alla volta.";
        NotifyAll();
    }

    /// <summary>Maniglia del variatore: a metà della linea trasversale di inizio (end = false) o di fine (end = true).</summary>
    public V2 VarHandle(Element e, int i, bool end)
    {
        var (a, b) = CrossLine(e, end ? e.Variators[i].T2 : e.Variators[i].T1);
        return (a + b) * 0.5;
    }

    public (int i, bool end)? HitVarHandle(V2 w, double tol)
    {
        if (Mode != Mode.Idle || Selected is not { Mode: ElementMode.Offset, Error: null } e || e.Guide.Count < 2) return null;
        (int, bool)? best = null; double bd = tol * 1.3;
        for (int i = 0; i < e.Variators.Count; i++)
            foreach (var end in new[] { false, true })
            {
                double d = V2.Dist(VarHandle(e, i, end), w);
                if (d < bd) { bd = d; best = (i, end); }
            }
        return best;
    }

    /// <summary>Sposta l'inizio o la fine di un variatore lungo la linea (trascinando la maniglia sulla mappa).</summary>
    public void MoveVarHandle(int i, bool end, V2 w, bool final)
    {
        if (Selected is not { } e || i < 0 || i >= e.Variators.Count || StationOnSelected(w) is not { } t) return;
        var v = e.Variators[i];
        double other = end ? v.T1 : v.T2;
        // l'inizio e la fine restano ad almeno 20 cm e dalla stessa parte di prima
        double dir = Math.Sign(v.T2 - v.T1); if (dir == 0) dir = 1;
        if (end) t = dir > 0 ? Math.Max(t, other + 0.2) : Math.Min(t, other - 0.2);
        else t = dir > 0 ? Math.Min(t, other - 0.2) : Math.Max(t, other + 0.2);
        t = Math.Clamp(t, 0, PL.Length(e.Guide));
        if (end) v.T2 = Math.Round(t, 2); else v.T1 = Math.Round(t, 2);
        VarSel = i;
        Project.Regenerate();
        if (final)
        {
            Message = $"Variatore {i + 1}: da {v.T1:0.00} a {v.T2:0.00} m (tratto di {Math.Abs(v.T2 - v.T1):0.00} m).";
            NotifyAll();
        }
        else NotifyRedraw();
    }

    public void CancelVariator()
    {
        if (Mode != Mode.PickVar) return;
        Mode = Mode.Idle; VarStart = null;
        Message = "Variatore annullato.";
        NotifyAll();
    }

    /// <summary>Larghezza prima e dopo il variatore i dell'elemento selezionato.</summary>
    public (double before, double after) VariatorWidths(Element e, int i)
    {
        var v = e.Variators[i];
        double eps = 0.01 * Math.Sign(v.T2 - v.T1 == 0 ? 1 : v.T2 - v.T1);
        return (e.WidthAt(v.T1 - eps), e.WidthAt(v.T2 + eps));
    }

    public void ChangeVariator(int i, double delta)
    {
        if (Selected is not { } e || i < 0 || i >= e.Variators.Count) return;
        var v = e.Variators[i];
        double nd = Math.Round((v.Delta + delta) * 100) / 100;
        // la larghezza in uscita non scende sotto 10 cm
        var (before, _) = VariatorWidths(e, i);
        if (before + nd < 0.10 - 1e-9) { Message = "Il tratto in uscita non può essere più stretto di 10 cm."; NotifyAll(); return; }
        v.Delta = nd; VarSel = i;
        Project.Regenerate();
        var (b2, a2) = VariatorWidths(e, i);
        Message = $"Variatore {i + 1}: da {b2:0.00} m a {a2:0.00} m ({(nd >= 0 ? "+" : "")}{nd:0.00} m).";
        NotifyAll();
    }

    /// <summary>Numero di linee di mezzeria da questo variatore in avanti.</summary>
    public int DividersAfter(Element e, int i)
    {
        var order = e.Variators.Select((v, k) => (v, k)).OrderBy(x => Math.Min(x.v.T1, x.v.T2)).ToList();
        int n = e.EffectiveDividers;
        foreach (var (v, k) in order) { n += v.DivDelta; if (k == i) break; }
        return Math.Max(0, n);
    }

    /// <summary>Una linea di mezzeria in più (+1) o in meno (−1) da questo variatore in avanti.</summary>
    public void ChangeVariatorDividers(int i, int d)
    {
        if (Selected is not { } e || i < 0 || i >= e.Variators.Count) return;
        int after = DividersAfter(e, i) + d;
        if (after < 0 || after > 8) return;
        e.Variators[i].DivDelta += d; VarSel = i;
        Project.Regenerate();
        Message = $"Variatore {i + 1}: da qui {after} linee di mezzeria.";
        NotifyAll();
    }

    public void RemoveVariator(int i)
    {
        if (Selected is not { } e || i < 0 || i >= e.Variators.Count) return;
        e.Variators.RemoveAt(i); VarSel = -1;
        Project.Regenerate();
        Message = $"Variatore {i + 1} eliminato.";
        NotifyAll();
    }

    public void SetSelectedRange(double from, double to)
    {
        if (Selected is not { } e) return;
        var b = Project.GetEdge(e.Base); if (b == null) return;
        double L = PL.Length(b);
        e.Start = Math.Clamp(Math.Min(from, to), 0, L); e.End = Math.Clamp(Math.Max(from, to), 0, L);
        e.ToEnd = e.End >= L - 0.01;
        Project.Regenerate(); NotifyAll();
    }

    // ───────────────────────── Sezioni ─────────────────────────

    /// <summary>Sezione aperta (si vede il disegno in sezione e si possono trascinare A e B).</summary>
    public CrossSection? SelectedSection;
    /// <summary>Sezione fissata con la puntina: il suo riquadro resta aperto anche selezionando o modificando gli elementi.</summary>
    public CrossSection? PinnedSection;
    /// <summary>Sezione mostrata nel riquadro: quella aperta, altrimenti quella fissata con la puntina.</summary>
    public CrossSection? ShownSection => SelectedSection ?? (PinnedSection != null && Project.Sections.Contains(PinnedSection) ? PinnedSection : null);
    /// <summary>Mentre si traccia una sezione: il punto A già cliccato.</summary>
    public V2? SectionA;

    /// <summary>Sezione che si sta spostando con «Sposta» (il prossimo clic su un elemento la rimette lì).</summary>
    public CrossSection? MovingSection;

    public void StartMoveSection()
    {
        if (ShownSection is not { } s || Data == null) return;
        if (Mode == Mode.Trace) TraceCancel(); else if (Mode != Mode.Idle) CancelDraft(false);
        MovingSection = s; SectionA = null;
        Mode = Mode.PickSection;
        Message = $"Sposta {s.Name}: clic su un elemento tracciato nel punto dove metterla. Esc annulla.";
        NotifyAll();
    }

    public void StartSection()
    {
        if (Data == null) return;
        if (Mode == Mode.Trace) TraceCancel(); else if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SectionA = null; MovingSection = null;
        Mode = Mode.PickSection;
        Message = "Nuova sezione: clic su un elemento tracciato (non sui poligoni): la sezione gli sarà perpendicolare. Esc annulla.";
        NotifyAll();
    }

    /// <summary>Elemento tracciato (non poligono) sotto il punto: su questo si può appoggiare una sezione.</summary>
    public Element? SectionElementAt(V2 w) =>
        Project.Shown.Where(e => e.Mode != ElementMode.Polygon && e.Error == null && e.Guide.Count >= 2 && e.Polygon.Count >= 3 && PL.PointInRing(e.Polygon, w))
            .OrderByDescending(e => e.Under).ThenBy(e => e.Metrics.Area).FirstOrDefault();

    /// <summary>Distanze (con segno) dal punto w ai bordi del poligono lungo la direzione n: la più vicina indietro e quella avanti.</summary>
    static (double lo, double hi)? RingCut(IReadOnlyList<V2> ring, V2 w, V2 n)
    {
        double lo = double.NegativeInfinity, hi = double.PositiveInfinity;
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Count]; var d = b - a;
            double den = n.X * d.Y - n.Y * d.X;   // w + n·s = a + d·u
            if (Math.Abs(den) < 1e-12) continue;
            var q = a - w;
            double s = (q.X * d.Y - q.Y * d.X) / den, u = (q.X * n.Y - q.Y * n.X) / den;
            if (u < 0 || u > 1) continue;
            if (s < 0 && s > lo) lo = s; else if (s >= 0 && s < hi) hi = s;
        }
        return double.IsInfinity(lo) || double.IsInfinity(hi) ? null : (lo, hi);
    }

    /// <summary>La sezione che nascerebbe con un clic in w (anche per l'anteprima sotto il puntatore).</summary>
    public (Element el, double t, double offA, double offB, V2 a, V2 b)? SectionAt(V2 w)
    {
        if (SectionElementAt(w) is not { } el) return null;
        // dentro uno stack la sezione si appoggia allo stack: i suoi elementi cambiano linea quando cambiano le larghezze
        if (el.InStack && Project.Find(el.StackId) is { Error: null, Guide.Count: >= 2 } host) el = host;
        var pr = PL.Project(el.Guide, w);
        var n0 = PL.TangentAt(el.Guide, pr.Station).LeftNormal;
        // estremi: i bordi della carreggiata sotto il punto, altrimenti quelli dell'elemento cliccato
        var road = Project.Shown.Where(e => e.Type == ElementType.Carreggiata && e.Polygon.Count >= 3 && PL.PointInRing(e.Polygon, w))
            .OrderBy(e => e.Metrics.Area).FirstOrDefault() ?? Project.RoadAt(w) ?? el;
        if (el.IsStack && el.Polygon.Count >= 3) road = el;   // si misura tutto lo stack
        double offW = V2.Dot(w - pr.Point, n0);
        var cut = RingCut(road.Polygon, w, n0) ?? RingCut(el.Polygon, w, n0) ?? (-el.Width / 2, el.Width / 2);
        double offA = offW + cut.lo, offB = offW + cut.hi;
        if (offB - offA < 0.5) { offA -= 1; offB += 1; }
        return (el, pr.Station, offA, offB, pr.Point + n0 * offA, pr.Point + n0 * offB);
    }

    public void ClickSection(V2 w, double tol)
    {
        if (Mode != Mode.PickSection) return;
        if (SectionAt(w) is not { } sa)
        {
            Message = "Clic dentro un elemento tracciato (carreggiata, marciapiede, ciclabile…): sui poligoni la sezione non si appoggia.";
            NotifyAll(); return;
        }
        var (el, t, offA, offB, _, _) = sa;
        if (MovingSection is { } ms)
        {
            ms.ElementId = el.Id; ms.T = t; ms.OffA = offA; ms.OffB = offB; ms.Sync(Project);
            Mode = Mode.Idle; MovingSection = null; Selected = null; SelectedSection = ms;
            Message = $"{ms.Name} spostata: {ms.Length:0.00} m.";
            NotifyAll(); return;
        }
        int n = 1; while (Project.Sections.Any(s => s.Name == $"Sezione {n}")) n++;
        var sec = new CrossSection { Id = Project.NextId++, Name = $"Sezione {n}", ElementId = el.Id, T = t, OffA = offA, OffB = offB };
        sec.Sync(Project);
        Project.Sections.Add(sec);
        Mode = Mode.Idle; SectionA = null; Selected = null; SelectedSection = sec;
        var r = SectionCalc.Compute(sec, Project, Data);
        Message = $"{sec.Name}: {r.Pieces.Count} tratti di elementi, larghezza complessiva {r.ElementsWidth:0.00} m. Trascina A e B per allungarla o accorciarla; «Inverti verso» cambia il lato da cui la guardi.";
        NotifyAll();
    }

    public void SelectSection(CrossSection? s) { SelectedSection = s; if (s != null && PinnedSection != null) PinnedSection = s; if (s != null) { Selected = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; } NotifyAll(); }

    public void FlipSection()
    {
        if (ShownSection is not { } s) return;
        s.Flip = !s.Flip; Message = $"{s.Name}: ora la guardi dall'altro lato."; NotifyAll();
    }

    public void DeleteSection(CrossSection s)
    {
        Project.Sections.Remove(s);
        if (SelectedSection == s) SelectedSection = null;
        if (PinnedSection == s) PinnedSection = null;
        Message = $"{s.Name} eliminata."; NotifyAll();
    }

    /// <summary>Sezione la cui linea passa vicino a w.</summary>
    public CrossSection? HitSection(V2 w, double tol) =>
        Project.Sections.Select(s => (s, d: PL.Project(new List<V2> { s.A, s.B }, w).Distance)).Where(x => x.d < tol).OrderBy(x => x.d).Select(x => x.s).FirstOrDefault();

    /// <summary>Estremo (A = 0, B = 1) della sezione aperta vicino a w.</summary>
    public int HitSectionEnd(V2 w, double tol)
    {
        if (SelectedSection is not { } s) return -1;
        double da = V2.Dist(s.A, w), db = V2.Dist(s.B, w);
        if (Math.Min(da, db) > tol * 1.3) return -1;
        return da <= db ? 0 : 1;
    }

    public void MoveSectionEnd(int end, V2 w, double tol, bool final)
    {
        if (SelectedSection is not { } s) return;
        var p = FindSnap(w, tol)?.P ?? w;
        if (s.Frame(Project) is { } f)
        {
            // sezione appoggiata a un elemento: A e B scorrono sulla perpendicolare
            double off = V2.Dot(p - f.p, f.n), oth = end == 0 ? s.OffB : s.OffA;
            if (Math.Abs(off - oth) < 0.5) return;
            if (end == 0) s.OffA = off; else s.OffB = off;
            s.Sync(Project);
        }
        else
        {
            var other = end == 0 ? s.B : s.A;
            if (V2.Dist(p, other) < 0.5) return;
            if (end == 0) s.A = p; else s.B = p;
        }
        if (final) { Message = $"{s.Name}: {s.Length:0.00} m."; NotifyAll(); } else NotifyRedraw();
    }
}
