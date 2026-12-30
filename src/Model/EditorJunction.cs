using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Intersezione: si sceglie il tipo, poi un clic sulla testata di ogni elemento da unire, tutti dello stesso tipo (un altro clic la toglie);
/// Invio, doppio clic o «Crea intersezione» la creano. Selezionata, «Cambia le testate» riapre la scelta.
/// «Congiungi» (più tracciati dello stesso tipo scelti con Maiusc+clic) propone già le testate più vicine tra loro: basta confermare.
/// </summary>
public partial class Editor
{
    /// <summary>Testate scelte finora.</summary>
    public List<JunctionLeg> JunctionLegs = new();
    /// <summary>Intersezione di cui si stanno cambiando le testate (null = nuova).</summary>
    public Element? JunctionTarget;
    /// <summary>Testata sotto il puntatore (anteprima).</summary>
    public JunctionLeg? JunctionHover;

    /// <summary>«Congiungi»: i tracciati scelti, con le testate evidenziate (vuoto = intersezione dal riquadro Aggiungi).</summary>
    public List<Element> JunctionFrom = new();
    /// <summary>Tipo degli elementi da unire: quello dei tracciati scelti o della prima testata (null = ancora libero).</summary>
    public ElementType? JunctionLegType => JunctionFrom.Count > 0 ? JunctionFrom[0].Type : JunctionLegs.Count > 0 ? Project.Find(JunctionLegs[0].El)?.Type : null;

    /// <summary>Scelti più tracciati dello stesso tipo: si possono congiungere.</summary>
    public bool CanConnectSel => GroupSel.Count >= 2 && GroupSel.All(e => e.Type == GroupSel[0].Type && e.Mode != ElementMode.Polygon && e.Whole == null && Junction.CanJoin(e));

    public void StartConnect()
    {
        if (!CanConnectSel) return;
        var from = GroupSel.ToList();
        StartJunction();
        JunctionFrom = from; JunctionLegs = Junction.Nearest(from);
        JunctionMessage(); NotifyAll();
    }

    public bool PickingJunction => Mode == Mode.PlacePoint && PointType == ElementType.Intersezione;

    public void StartJunction(Element? existing = null)
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.PlacePoint; PointType = ElementType.Intersezione; PointCenter = null;
        JunctionTarget = existing; JunctionFrom = new();
        JunctionLegs = existing?.Legs.Select(l => new JunctionLeg { El = l.El, End = l.End, X = l.X, Y = l.Y }).ToList() ?? new();
        JunctionHover = null;
        JunctionMessage();
        NotifyAll();
    }

    void JunctionMessage()
    {
        int n = JunctionLegs.Count;
        Message = n == 0 ? "Intersezione: clic sulla testata di ogni elemento da unire, tutti dello stesso tipo (un altro clic la toglie). Esc annulla."
            : MixedLegs ? "Intersezione: " + MixedText
            : n == 1 ? $"Intersezione: 1 testata scelta. Clic sulle testate degli altri elementi di tipo «{Element.TypeLabel(JunctionLegType!.Value)}»."
            : Junction.Ring(Project, JunctionLegs, out var err) == null ? $"Intersezione: {n} testate scelte. {err}."
            : JunctionFrom.Count > 0 ? $"Intersezione proposta tra le {n} testate più vicine: Invio o «Conferma intersezione» per crearla. Clic su una testata per toglierla o aggiungerla, Esc annulla."
            : $"Intersezione: {n} testate scelte. Invio, doppio clic o «Crea intersezione» per crearla; clic su altre testate per aggiungerle.";
    }

    /// <summary>Testate di tipi diversi (un'intersezione di prima, o un tipo cambiato dopo).</summary>
    bool MixedLegs => JunctionLegs.Count > 1 && Junction.CommonType(Project, JunctionLegs) == null;
    const string MixedText = "le testate sono di elementi di tipo diverso. Si uniscono solo elementi dello stesso tipo: togli le altre con un clic.";

    /// <summary>
    /// Testata sotto il punto: tra tutti gli elementi vicini quella più vicina al clic (così una carreggiata che passa
    /// sotto alle corsie non nasconde le loro testate); a pari distanza l'elemento più piccolo.
    /// </summary>
    public JunctionLeg? JunctionLegAt(V2 w, double tol, bool anyType = false)
    {
        // solo elementi dello stesso tipo (e le testate già scelte, per toglierle)
        var type = anyType ? null : JunctionLegType;
        JunctionLeg? best = null; double bd = double.MaxValue, ba = double.MaxValue;
        foreach (var e in Project.Shown.Where(Junction.CanJoin).Where(e => e.Whole == null && !ReferenceEquals(e, JunctionTarget)
            && (type == null || e.Type == type || JunctionLegs.Any(l => l.El == e.Id))))
        {
            if (Junction.PickLeg(e, w, tol) is not { } l || Junction.CapOf(Project, l) is not { } c) continue;
            double d = PL.Project(new List<V2> { c.A, c.B }, w).Distance;
            if (d < bd - 0.05 || Math.Abs(d - bd) <= 0.05 && e.Metrics.Area < ba) { best = l; bd = d; ba = e.Metrics.Area; }
        }
        return best;
    }

    static bool SameLeg(JunctionLeg a, JunctionLeg b) =>
        a.El == b.El && (a.End >= 0 ? a.End == b.End : V2.Dist(new V2(a.X, a.Y), new V2(b.X, b.Y)) < 0.3);

    public void JunctionClick(V2 w, double tol, bool dbl)
    {
        if (!PickingJunction) return;
        if (dbl) { FinishJunction(); return; }
        if (JunctionLegAt(w, tol) is not { } l)
        {
            Message = JunctionLegType is { } jt && JunctionLegAt(w, tol, true) is { } o && Project.Find(o.El) is { } oe
                ? $"{oe.Name} è di tipo «{Element.TypeLabel(oe.Type)}»: si uniscono solo elementi dello stesso tipo, qui «{Element.TypeLabel(jt)}»."
                : "Lì non c'è una testata: porta il puntatore sul bordo dove finisce un elemento (si illumina), poi clic.";
            NotifyAll(); return;
        }
        int i = JunctionLegs.FindIndex(x => SameLeg(x, l));
        if (i >= 0) JunctionLegs.RemoveAt(i); else JunctionLegs.Add(l);
        JunctionMessage();
        NotifyAll();
    }

    public void JunctionHoverAt(V2 w, double tol)
    {
        var h = JunctionLegAt(w, tol);
        if (h == null && JunctionHover == null) return;
        if (h != null && JunctionHover != null && SameLeg(h, JunctionHover)) return;
        JunctionHover = h;
        NotifyRedraw();
    }

    public void FinishJunction()
    {
        if (!PickingJunction) return;
        if (JunctionLegs.Count < 2) { Message = "Intersezione: servono almeno due testate."; NotifyAll(); return; }
        if (Junction.CommonType(Project, JunctionLegs) is not { } legType) { Message = "Intersezione: " + MixedText; NotifyAll(); return; }
        if (Junction.Ring(Project, JunctionLegs, out var err) == null) { Message = "Intersezione: " + err + "."; NotifyAll(); return; }
        var e = JunctionTarget;
        if (e != null && Project.Elements.Contains(e)) e.Legs = JunctionLegs;
        else
        {
            e = new Element { Id = Project.NextId++, Type = Junction.AreaType(legType), Name = Project.NewName(ElementType.Intersezione), Width = 0 };
            // altezza e opzioni come il primo elemento collegato
            if (Project.Find(JunctionLegs[0].El) is { } l0) { e.Height = l0.Height; e.KeepTrees = l0.KeepTrees; }
            Adopt(e);
            e.Mode = ElementMode.Polygon; e.Base = new EdgeRef(EdgeKind.Road, -1);
            e.Start = 0; e.End = 0; e.ToEnd = true; e.Side = 1;
            e.Legs = JunctionLegs;
            Project.Elements.Add(e);
        }
        Project.Regenerate();
        Mode = Mode.Idle; JunctionLegs = new(); JunctionFrom = new(); JunctionTarget = null; JunctionHover = null;
        Selected = e; LastCreated = e;
        Message = e.Error == null ? $"{e.Name}: unisce {e.Legs.Count} testate di tipo «{Element.TypeLabel(legType)}», {e.Metrics.Area:0.0} m². Se gli elementi cambiano, l'intersezione li segue." : $"{e.Name}: {e.Error}";
        NotifyAll();
    }

    /// <summary>Testate collegate (per l'anteprima e l'elemento selezionato): i due capi di ognuna.</summary>
    public List<(V2 a, V2 b)> JunctionCaps(IEnumerable<JunctionLeg> legs) =>
        legs.Select(l => Junction.CapOf(Project, l)).Where(c => c != null).Select(c => (c!.Value.A, c.Value.B)).ToList();
}
