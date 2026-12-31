using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Frecce ai capi dello stack: si disegnano i due bordi di un nuovo stack, che nasce con la stessa composizione di quello di partenza;
/// ogni elemento è unito al suo gemello da un'intersezione.
/// </summary>
public partial class Editor
{
    /// <summary>Stack che si sta proseguendo e il suo capo (0 = inizio, 1 = fine); null = disegno normale.</summary>
    public (int id, int end)? StackFrom;

    /// <summary>Clic sulla freccia: parte il normale disegno di uno stack (bordo destro, poi sinistro).</summary>
    public void StartContinueStack(Element stack, int end)
    {
        if (!stack.IsStack || stack.Stack == null || Mode != Mode.Idle) return;
        StartTwoLines(ElementType.Stack);
        StackFrom = (stack.Id, end);
        Message = $"Prosegui {stack.Name} {(end == 1 ? "dalla fine" : "dall'inizio")}: disegna il bordo DESTRO del nuovo stack, doppio clic o Invio per finire. Poi il sinistro.";
        NotifyAll();
    }

    /// <summary>Riempie lo stack appena disegnato come quello di partenza e unisce gli elementi. Restituisce il messaggio.</summary>
    string? ContinueStack(Element ns, (int id, int end) from)
    {
        if (Project.Find(from.id) is not { IsStack: true, Stack: { } a } src || ns.Stack is not { } b) return null;
        // il capo del nuovo stack più vicino: non conta in che verso sono stati disegnati i bordi
        static V2 Mid(StackRung r) => (r.P + r.Q) * 0.5;
        var at = Mid(from.end == 1 ? a.Rungs[^1] : a.Rungs[0]);
        int end = V2.Dist(Mid(b.Rungs[^1]), at) < V2.Dist(Mid(b.Rungs[0]), at) ? 1 : 0;
        bool flip = end == from.end;   // i due stack vanno in versi opposti: sinistra e destra si scambiano

        ns.Optimized = src.Optimized; ns.NodeDist = src.NodeDist;
        if (ns.Group == 0) ns.Group = src.Group;
        var pairs = new List<(Element from, Element to)>();
        foreach (var k in StackCalc.Items(Project, src))
        {
            var c = k.CloneAs(Project.NextId++);
            c.Name = Project.NewName(k.Type);
            c.StackId = ns.Id; c.StackSide = flip ? -k.StackSide : k.StackSide; c.Reverse = k.Reverse != flip;
            var line = Project.AddEdge("Linea di " + c.Name);
            line.Owner = c.Id; c.Base = new EdgeRef(EdgeKind.Road, line.Id);
            Project.Elements.Add(c); pairs.Add((k, c));
        }
        if (pairs.Count == 0) return $"{ns.Name} disegnato. {src.Name} è vuoto: non c'è niente da ripetere.";
        Project.Regenerate();

        int made = 0; var apart = new List<string>(); var touching = new List<string>();
        int pos = Project.Elements.IndexOf(ns);
        foreach (var (k, c) in pairs)
        {
            var legs = new List<JunctionLeg> { StackLeg(k, from.end), StackLeg(c, end) };
            // un opzionale può non esserci proprio dove i due stack si incontrano
            var caps = legs.Select(l => Junction.CapOf(Project, l)).ToList();
            if (caps.Any(q => q is not { } cap || V2.Dist(cap.A, cap.B) < 0.1)) { apart.Add(c.Name); continue; }
            foreach (var (l, q) in legs.Zip(caps)) { l.X = q!.Value.Mid.X; l.Y = q.Value.Mid.Y; }
            if (Junction.Ring(Project, legs, out _) == null) { touching.Add(c.Name); continue; }
            Project.Elements.Insert(pos++, new Element
            {
                Id = Project.NextId++, Type = Junction.AreaType(k.Type), Name = Project.NewName(ElementType.Intersezione), Width = 0,
                Mode = ElementMode.Polygon, Base = new EdgeRef(EdgeKind.Road, -1), ToEnd = true,
                Height = k.Height, KeepTrees = k.KeepTrees, Group = ns.Group, Legs = legs
            });
            made++;
        }
        Project.Regenerate();
        return $"{ns.Name} prosegue {src.Name}: {pairs.Count} element{(pairs.Count == 1 ? "o" : "i")}, {made} intersezion{(made == 1 ? "e" : "i")}."
            + (touching.Count > 0 ? $" Già a contatto, senza un'area da unire: {string.Join(", ", touching)}." : "")
            + (apart.Count > 0 ? $" Non uniti perché lì non c'è spazio per loro: {string.Join(", ", apart)}." : "")
            + (StackProblem(ns) is { } why ? " " + why : "");
    }

    /// <summary>Testata di un elemento dello stack al capo indicato dello stack (l'elemento può percorrerlo al contrario).</summary>
    static JunctionLeg StackLeg(Element e, int stackEnd) => new() { El = e.Id, End = e.Reverse ? 1 - stackEnd : stackEnd };

    /// <summary>Elementi eliminati: le intersezioni che li univano perdono quella testata, e se ne resta una sola spariscono.</summary>
    void DropLegsTo(IEnumerable<int> gone)
    {
        var ids = gone.ToHashSet();
        foreach (var j in Project.Elements.Where(x => x.Legs.Any(l => ids.Contains(l.El))).ToList())
        {
            var rest = j.Legs.Where(l => !ids.Contains(l.El)).ToList();
            if (rest.Count >= 2) j.Legs = rest; else Project.Elements.Remove(j);
        }
    }
}
