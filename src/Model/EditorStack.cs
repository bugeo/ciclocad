using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>Stack: aggiunta degli elementi dai bordi verso l'interno, larghezze, delta e ottimizzazione.</summary>
public partial class Editor
{
    /// <summary>Lo stack su cui si sta lavorando: quello selezionato o quello dell'elemento selezionato.</summary>
    public Element? CurrentStack => Selected is { IsStack: true } s ? s : Selected is { InStack: true } c ? Project.Find(c.StackId) : null;

    /// <summary>Tipi che si possono mettere in uno stack: quelli a tracciato con una larghezza (non un altro contenitore né un filare).</summary>
    public static bool StackTypeOk(ElementType t) => t is not (ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria or ElementType.Intersezione
        or ElementType.Indefinito or ElementType.Strada or ElementType.Stack or ElementType.FilareAlberi or ElementType.CorsiaDoppia);

    /// <summary>
    /// Punti in cui stanno i pulsanti «+» sulla traversa indicata: sui due bordi dello stack e sul bordo interno di ogni elemento.
    /// index = posizione che prenderebbe il nuovo elemento contando dal bordo «side».
    /// </summary>
    public static List<(V2 p, int side, int index)> StackPlusPoints(StackLayout lay, int rung)
    {
        var r = lay.Rungs[rung];
        var res = new List<(V2, int, int)> { (r.P, 1, 0), (r.Q, -1, 0) };
        foreach (var (side, index, pts) in lay.Lines) res.Add((pts[rung], side, index + 1));
        return res;
    }

    /// <summary>Aggiunge un elemento allo stack, agganciato al bordo «side» (1 sinistro, −1 destro) nella posizione index.</summary>
    public Element? AddToStack(Element stack, int side, int index, ElementType t)
    {
        if (!stack.IsStack || !StackTypeOk(t) || Mode != Mode.Idle) return null;
        side = side >= 0 ? 1 : -1;
        var items = StackCalc.Items(Project, stack, side);
        index = Math.Clamp(index, 0, items.Count);
        for (int i = index; i < items.Count; i++) items[i].StackIndex = i + 1;
        var e = NewStackItem(stack, side, index, t);
        Project.Regenerate();
        Selected = stack;   // si continua ad aggiungere con gli altri «+»
        Message = $"{e.Name} aggiunto a {stack.Name}. " + (StackProblem(stack) ?? "Aggiungi gli altri elementi con «+», poi premi «Ottimizza».");
        NotifyAll();
        return e;
    }

    Element NewStackItem(Element stack, int side, int index, ElementType t)
    {
        var e = new Element
        {
            Id = Project.NextId++, Type = t, Name = Project.NewName(t), Mode = ElementMode.Offset, Width = Element.DefaultWidth(t),
            StackId = stack.Id, StackSide = side, StackIndex = index, OneWay = t == ElementType.Corsia, ToEnd = true
        };
        var line = Project.AddEdge("Linea di " + e.Name);
        line.Owner = e.Id; e.Base = new EdgeRef(EdgeKind.Road, line.Id);
        Project.Elements.Add(e);
        return e;
    }

    /// <summary>Riga del popup «Ottimizza»: Id 0 = elemento da creare.</summary>
    public readonly record struct StackRow(int Id, ElementType Type, double W, double? Minus, double? Plus, bool Opt, bool Cushion = false, double? Start = null, double? End = null, bool Straight = false);

    /// <summary>Perché un elemento dello stack non si può togliere (null = si può).</summary>
    public string? StackItemBlocker(Element e)
    {
        var d = Project.Elements.Where(x => x != e && Project.DependsOn(x, e.Id)).Select(x => x.Name).ToList();
        return d.Count == 0 ? null : $"Non si può togliere: prima elimina gli elementi agganciati ({string.Join(", ", d)}).";
    }

    /// <summary>
    /// Il contenuto dello stack come nel popup, da sinistra a destra: toglie gli elementi che non ci sono più, crea i nuovi, li
    /// mette in ordine e applica larghezze e delta. Un solo passo da annullare.
    /// </summary>
    /// <param name="mins">Minimi per tipo cambiati nel popup (null = restano quelli del progetto). Valgono per tutti gli stack.</param>
    public void ApplyStackRows(Element stack, IReadOnlyList<StackRow> rows, bool optimize, Dictionary<ElementType, double>? mins = null)
    {
        if (!stack.IsStack || rows.Any(r => r.Id == 0 && !StackTypeOk(r.Type))) return;
        if (mins != null) Project.StackMins = mins.Where(m => Math.Abs(m.Value - Project.DefaultStackMin(m.Key)) > 1e-6).ToDictionary(m => m.Key, m => m.Value);
        foreach (var e in StackCalc.Items(Project, stack).Where(e => rows.All(r => r.Id != e.Id) && StackItemBlocker(e) == null))
        {
            foreach (var s in Project.Sections.Where(s => s.ElementId == e.Id)) s.MoveTo(stack);   // la sezione resta dov'è
            Project.Elements.Remove(e); Project.Edges.RemoveAll(x => x.Owner == e.Id);
        }
        var list = rows.Select(r => (r, e: r.Id == 0 ? null : Project.Find(r.Id))).Where(x => x.r.Id == 0 || x.e?.StackId == stack.Id).ToList();
        // i primi «cut» partono dal bordo sinistro, gli altri dal destro: il taglio che cambia bordo a meno elementi
        int cut = Enumerable.Range(0, list.Count + 1).OrderBy(c => list.Where((x, i) => x.e != null && (x.e.StackSide >= 0) != (i < c)).Count()).ThenByDescending(c => c).First();
        var vals = new List<(int, double, double?, double?, bool)>();
        for (int i = 0; i < list.Count; i++)
        {
            int side = i < cut ? 1 : -1, index = i < cut ? i : list.Count - 1 - i;
            var (r, e) = list[i];
            if (e == null) e = NewStackItem(stack, side, index, r.Type); else { e.StackSide = side; e.StackIndex = index; }
            e.Cushion = r.Cushion; e.Straight = r.Straight && !r.Cushion;
            e.WidthStart = r.Start is { } ws ? Math.Max(0.05, ws) : null; e.WidthEnd = r.End is { } we ? Math.Max(0.05, we) : null;
            vals.Add((e.Id, r.W, r.Minus, r.Plus, r.Opt));
        }
        ApplyStack(stack, vals, optimize && list.Count > 0);
        if (list.Count == 0) { Message = $"{stack.Name} è vuoto (Ctrl+Z per annullare)."; NotifyAll(); }
    }

    /// <summary>Che cosa non torna nelle larghezze dello stack (null = tutto a posto).</summary>
    public static string? StackProblem(Element stack)
    {
        if (stack.Stack is not { Issues.Count: > 0 } l) return null;
        var worst = l.Issues.OrderByDescending(i => Math.Abs(i.Gap)).Take(3).OrderBy(i => i.S0);
        return (stack.Optimized ? "Minimi e massimi non permettono di riempire lo stack: " : "Le larghezze indicate non ci stanno: ")
            + string.Join("; ", worst.Select(StackCalc.Describe)) + (l.Issues.Count > 3 ? $" (e altri {l.Issues.Count - 3} tratti)" : "") + "."
            + (stack.Optimized && l.PlanItems?.Any(x => x.Cushion && !x.Padded) == true && l.Issues.Any(i => i.Gap > 0) ? " " + CushionHint : "");
    }

    /// <summary>Spazio che avanza con un cuscinetto: è lui che non può allargarsi abbastanza.</summary>
    public const string CushionHint = "I cuscinetti non possono allargarsi abbastanza: aumenta il loro Max o lascialo vuoto.";

    /// <summary>Imposta larghezze e delta di tutti gli elementi dello stack e lo ottimizza (o torna alle larghezze indicate).</summary>
    public void ApplyStack(Element stack, IEnumerable<(int id, double w, double? minus, double? plus)> values, bool optimize) =>
        ApplyStack(stack, values.Select(v => (v.id, v.w, v.minus, v.plus, Project.Find(v.id)?.Optional ?? false)), optimize);

    public void ApplyStack(Element stack, IEnumerable<(int id, double w, double? minus, double? plus, bool optional)> values, bool optimize)
    {
        foreach (var (id, w, minus, plus, optional) in values.ToList())
            if (Project.Find(id) is { } c && c.StackId == stack.Id)
            {
                c.Width = Math.Max(0.05, w); c.Optional = optional;
                c.DeltaMinus = minus is { } a ? Math.Max(0, a) : null; c.DeltaPlus = plus is { } b ? Math.Max(0, b) : null;
            }
        stack.Optimized = optimize;
        Project.Regenerate();
        Selected = stack;
        Message = StackProblem(stack) is { } why ? $"{stack.Name}: {why}"
            : optimize && StackCalc.Items(Project, stack).Any(e => e.StackPad.max > 0.005) ? $"{stack.Name} ottimizzato, con spazio vuoto attorno ai cuscinetti a larghezza costante."
            : optimize ? $"{stack.Name} ottimizzato: gli elementi riempiono tutta la larghezza." : $"{stack.Name}: elementi alla larghezza indicata.";
        NotifyAll();
    }

    /// <summary>Delta dell'elemento selezionato (null = libero, 0 = bloccato in quella direzione).</summary>
    public void SetSelectedDeltas(double? minus, double? plus)
    {
        if (Selected is not { InStack: true } e) return;
        minus = minus is { } a ? Math.Max(0, a) : null; plus = plus is { } b ? Math.Max(0, b) : null;
        if (e.DeltaMinus == minus && e.DeltaPlus == plus) return;
        e.DeltaMinus = minus; e.DeltaPlus = plus;
        Project.Regenerate();
        Message = CurrentStack is { } s && StackProblem(s) is { } why ? $"{s.Name}: {why}" : "";
        NotifyAll();
    }

    public void SetSelectedOptional(bool on)
    {
        if (Selected is not { InStack: true } e || e.Optional == on) return;
        e.Optional = on; if (on) e.Cushion = false;
        Project.Regenerate();
        Message = CurrentStack is { } s && StackProblem(s) is { } why ? $"{s.Name}: {why}" : "";
        NotifyAll();
    }

    public void SetSelectedCushion(bool on)
    {
        if (Selected is not { InStack: true } e || e.Cushion == on) return;
        // non può essere anche opzionale
        if (on) e.Optional = e.Straight = false;
        e.Cushion = on;
        Project.Regenerate();
        Message = CurrentStack is { } s && StackProblem(s) is { } why ? $"{s.Name}: {why}" : "";
        NotifyAll();
    }

    /// <summary>Larghezze esatte volute all'inizio e alla fine dello stack (null = quella che viene).</summary>
    public void SetSelectedEnds(double? start, double? end)
    {
        if (Selected is not { InStack: true } e) return;
        start = start is { } a ? Math.Clamp(a, 0.05, 200) : null; end = end is { } b ? Math.Clamp(b, 0.05, 200) : null;
        if (e.WidthStart == start && e.WidthEnd == end) return;
        e.WidthStart = start; e.WidthEnd = end;
        Project.Regenerate();
        Message = CurrentStack is { } s && StackProblem(s) is { } why ? $"{s.Name}: {why}" : "";
        NotifyAll();
    }

    /// <summary>«Dritto»: l'elemento non segue le irregolarità dello stack, si adattano gli altri.</summary>
    public void SetSelectedStraight(bool on)
    {
        if (Selected is not { InStack: true } e || e.Straight == on) return;
        e.Straight = on; if (on) e.Cushion = false;
        Project.Regenerate();
        Message = CurrentStack is { } s && StackProblem(s) is { } why ? $"{s.Name}: {why}" : "";
        NotifyAll();
    }

    /// <summary>Il gruppo vale per tutto lo stack: elementi e contenitore stanno sempre insieme.</summary>
    void SetGroup(Element e, int id)
    {
        var s = e.InStack ? Project.Find(e.StackId) ?? e : e;
        s.Group = id;
        if (s.IsStack) foreach (var c in Project.Elements.Where(x => x.StackId == s.Id)) c.Group = id;
        e.Group = id;
    }

    /// <summary>Elimina uno stack con il suo contenuto, o un elemento dallo stack (gli altri si richiudono). false = non riguarda uno stack.</summary>
    bool DeleteStackPart(Element e)
    {
        if (!e.IsStack && !e.InStack) return false;
        var gone = e.IsStack ? Project.Elements.Where(x => x.StackId == e.Id).Append(e).ToList() : new List<Element> { e };
        var deps = Project.Elements.Where(x => !gone.Contains(x) && gone.Any(g => Project.DependsOn(x, g.Id))).ToList();
        if (deps.Count > 0)
        {
            Message = $"Non posso eliminare {e.Name}: prima elimina gli elementi agganciati ({string.Join(", ", deps.Select(d => d.Name))}).";
            NotifyAll(); return true;
        }
        var stack = e.InStack ? Project.Find(e.StackId) : null;
        foreach (var g in gone) { Project.Elements.Remove(g); Project.Edges.RemoveAll(x => x.Owner == g.Id); }
        Selected = stack; Project.Regenerate();
        Message = e.IsStack && gone.Count > 1 ? $"{e.Name} eliminato con i suoi {gone.Count - 1} elementi (Ctrl+Z per annullare)." : $"{e.Name} eliminato.";
        NotifyAll();
        return true;
    }

    /// <summary>Perché su questo elemento non si può fare un'operazione che ne cambia la forma da solo (null = si può).</summary>
    public static string? StackBlocker(Element e) => e.InStack ? $"{e.Name} fa parte di uno stack: la sua forma la decide lo stack."
        : e.IsStack ? $"{e.Name} è uno stack: può essere solo un tracciato." : null;
}
