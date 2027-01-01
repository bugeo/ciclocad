using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>Traversa dello stack: un punto sul bordo sinistro, quello di fronte sul destro, la larghezza vera (misurata
/// perpendicolarmente ai bordi) e la progressiva lungo la mezzeria.</summary>
public readonly record struct StackRung(V2 P, V2 Q, double W, double S);

/// <summary>Tratto in cui gli elementi non riempiono esattamente lo stack. Gap &lt; 0: manca spazio; &gt; 0: ne avanza (il valore peggiore del tratto).</summary>
public sealed record StackIssue(double S0, double S1, double Gap, List<V2> Ring);

/// <summary>Larghezza indicata di un elemento e limiti entro cui può cambiare.</summary>
public readonly record struct StackItem(double W, double Lo, double Hi)
{
    /// <summary>Opzionale: dove manca lo spazio l'elemento viene soppresso.</summary>
    public bool Opt { get; init; }
    /// <summary>Cuscinetto: assorbe per primo le variazioni dello stack, gli altri restano alla larghezza indicata finché basta.</summary>
    public bool Cushion { get; init; }
    /// <summary>Cuscinetto a larghezza costante: non cambia lui, lo spazio che resta è vuoto e sta ai suoi due lati.</summary>
    public bool Padded { get; init; }
    /// <summary>Spazio vuoto accanto a un cuscinetto costante (non è un elemento).</summary>
    public bool Void { get; init; }
    /// <summary>Fa da cuscinetto solo perché un vicino è dritto: oltre il suo Max lo spazio che avanza resta segnalato.</summary>
    public bool Adapt { get; init; }
    /// <summary>Cuscinetto vero: quando è al Max lo spazio che resta è vuoto, metà per lato.</summary>
    public bool Spreads => Cushion && !Adapt;
    /// <summary>La sua linea è il bordo destro, non il sinistro: lungo quella si misurano i variatori.</summary>
    public bool Right { get; init; }
    /// <summary>L'elemento resta dritto: si adattano gli altri.</summary>
    public bool Straight { get; init; }
    /// <summary>Quanto si può scendere sotto il minimo del tipo (o sotto la larghezza indicata, se è già più piccola): 0 = mai.</summary>
    public double Below { get; init; }
    /// <summary>
    /// Larghezza sotto cui si va solo quando non c'è altro da fare: il minimo del tipo, anche se il delta − scritto permette di meno.
    /// Prima si tolgono gli opzionali e si stringono gli altri fino al loro.
    /// </summary>
    public double Soft => Lo + Below;
    /// <summary>Anche con un delta − molto grande un elemento non scende sotto questa larghezza (m).</summary>
    public const double MinFree = 0.10;
    /// <param name="minus">Di quanto può restringersi (null = fino al minimo del tipo, 0 = per niente).</param>
    /// <param name="plus">Di quanto può allargarsi (null = libero, 0 = per niente).</param>
    /// <param name="min">Minimo del tipo: vale solo con il delta − vuoto. Una larghezza indicata più piccola resta quella e non si stringe.</param>
    public static StackItem Of(double w, double? minus, double? plus, bool opt = false, double min = MinFree, bool cushion = false, bool straight = false)
    {
        double lo = minus is { } m ? Math.Max(Math.Min(MinFree, w), w - Math.Max(0, m)) : Math.Min(min, w);
        return new(w, lo, plus is { } p ? w + Math.Max(0, p) : double.PositiveInfinity) { Opt = opt, Cushion = cushion, Straight = straight && !cushion, Padded = cushion && !opt && minus == 0 && plus == 0,
            Below = opt ? 0 : Math.Max(0, Math.Min(min, w) - lo) };   // per l'opzionale vale il suo delta −: oltre, sparisce
    }
}

/// <summary>Larghezze di ogni elemento su ogni traversa, con gli opzionali soppressi dove manca lo spazio.</summary>
public sealed class StackPlan
{
    public double[,] W = new double[0, 0];
    /// <summary>Quanto l'elemento è soppresso: 0 = presente, 1 = soppresso, in mezzo = raccordo alla fine del tratto.</summary>
    public double[,] Cut = new double[0, 0];
    /// <summary>Spazio che avanza (&gt; 0) o manca (&lt; 0).</summary>
    public double[] Gap = Array.Empty<double>();
    /// <summary>Per ogni elemento: larghezza minima e massima dove c'è (raccordi esclusi) e per quanti metri c'è.</summary>
    public (double min, double max, double len)[] Range = Array.Empty<(double, double, double)>();
    /// <summary>Per ogni elemento i punti (traversa, larghezza) in cui la larghezza cambia: sono tutti tracciati regolari.</summary>
    public List<(int j, double w)>?[] Nodes = Array.Empty<List<(int, double)>?>();
    /// <summary>Elementi dritti: la loro larghezza vera (quella misurata sulle traverse è un poco diversa se non sono perpendicolari).</summary>
    public Dictionary<int, double[]> Nominal = new();
    /// <summary>Elementi dritti: quante pieghe hanno dovuto fare (0 = una linea sola, −1 = seguono i vicini).</summary>
    public int[] Bends = Array.Empty<int>();
    /// <summary>Spazio vuoto a sinistra e a destra di ogni elemento su ogni traversa (null = nessuno nello stack).</summary>
    public double[,]? PadL, PadR;
    /// <summary>Spazio vuoto più piccolo e più grande a un lato dell'elemento i (la media dei due lati).</summary>
    public (double min, double max) PadRange(int i)
    {
        if (PadL == null || PadR == null) return (0, 0);
        var v = Enumerable.Range(0, PadL.GetLength(1)).Select(j => (PadL[i, j] + PadR[i, j]) / 2).ToList();
        return (v.Min(), v.Max());
    }
    /// <summary>Larghezza dell'elemento i alla traversa j, da mostrare.</summary>
    public double Shown(int i, int j) => Nominal.TryGetValue(i, out var w) ? w[j] : W[i, j];
    /// <summary>Quanti variatori di sezione ha l'elemento i.</summary>
    public int Changes(int i) => i < Nodes.Length && Nodes[i] is { } l ? l.Zip(l.Skip(1)).Count(q => q.First.j < q.Second.j && Math.Abs(q.First.w - q.Second.w) > 1e-6) : 0;
}

/// <summary>Risultato del calcolo di uno stack (si tiene per il popup, i pulsanti «+» e le segnalazioni).</summary>
public sealed class StackLayout
{
    public List<StackRung> Rungs = new();
    public List<StackIssue> Issues = new();
    public double WMin, WMax, Length;
    /// <summary>Per ogni elemento, il suo bordo interno su ciascuna traversa (lato dello stack, posizione, punti).</summary>
    public List<(int side, int index, List<V2> pts)> Lines = new();
    internal List<V2>? KeyA, KeyB; internal double KeyDist;
    /// <summary>Traverse su cui gli elementi possono cambiare direzione o larghezza (null = tutte).</summary>
    public int[]? Knots;
    /// <summary>Quanta larghezza al massimo si lascia vuota ai bordi per non seguirne le sporgenze (m).</summary>
    public double Trim;
    /// <summary>L'ultimo calcolo e i suoi dati: se non cambia nulla non si rifà.</summary>
    internal StackPlan? Plan; internal List<StackItem>? PlanItems; internal bool PlanOptimized;
}

public partial class Element
{
    public bool IsStack => Type == ElementType.Stack;
    /// <summary>Contengono altri elementi e non sono una superficie da costruire: strada e stack.</summary>
    public bool IsContainer => IsRoad || IsStack;
    /// <summary>Stack a cui l'elemento appartiene (0 = nessuno): i suoi due bordi li calcola lo stack.</summary>
    public int StackId { get; set; }
    public bool InStack => StackId != 0;
    /// <summary>Da quale bordo dello stack è agganciato: 1 = sinistro, −1 = destro.</summary>
    public int StackSide { get; set; } = 1;
    /// <summary>Posizione a partire da quel bordo (0 = appoggiato al bordo).</summary>
    public int StackIndex { get; set; }
    /// <summary>Di quanto l'elemento può allargarsi rispetto alla larghezza indicata (null = quanto serve, 0 = per niente).</summary>
    public double? DeltaPlus { get; set; }
    /// <summary>Di quanto può restringersi (null = quanto serve, 0 = per niente).</summary>
    public double? DeltaMinus { get; set; }
    /// <summary>Stack ottimizzato: le larghezze degli elementi si adattano in ogni punto allo spazio disponibile.</summary>
    public bool Optimized { get; set; }
    /// <summary>Stack: distanza minima tra due punti in cui i suoi elementi cambiano direzione o larghezza (m, 0 = nessun limite).</summary>
    public double NodeDist { get; set; } = StackNodes.MinDist;
    /// <summary>Elemento di uno stack che si può sopprimere nei tratti in cui manca lo spazio.</summary>
    public bool Optional { get; set; }
    /// <summary>Elemento di uno stack che assorbe per primo le variazioni di larghezza.</summary>
    public bool Cushion { get; set; }
    /// <summary>Elemento di uno stack a larghezza costante: non può né stringersi né allargarsi.</summary>
    public bool StackFixed => DeltaMinus == 0 && DeltaPlus == 0;
    /// <summary>Spazio vuoto a ogni lato di un cuscinetto costante o arrivato al Max, dal più piccolo al più grande (calcolato).</summary>
    public (double min, double max) StackPad;
    /// <summary>Elemento di uno stack che resta dritto: si adattano gli altri.</summary>
    public bool Straight { get; set; }
    /// <summary>Dritto nello stack: pieghe che ha dovuto fare (0 = una linea sola, −1 = segue i vicini). Calcolato.</summary>
    public int StackBends;
    /// <summary>Nello stack: larghezza all'inizio della linea, prima dei variatori (calcolata).</summary>
    public double StackStart;
    /// <summary>Tracciato irregolare: due bordi indipendenti, senza una larghezza che si possa descrivere con i variatori.</summary>
    public bool IsIrregular => Mode == ElementMode.Fill;
    /// <summary>Opzionale interrotto: i tratti dopo il primo (il primo è l'elemento stesso). Calcolati, non si salvano.</summary>
    public List<Element>? Parts;
    /// <summary>Per un tratto: l'elemento a cui appartiene.</summary>
    public Element? Whole;
    /// <summary>L'elemento vero: per un tratto è quello a cui appartiene.</summary>
    public Element Real => Whole ?? this;
    /// <summary>Per quanti metri dello stack l'elemento è presente (calcolato).</summary>
    public double StackPresent;

    /// <summary>Tratto a larghezza piena (senza i raccordi) lungo la guida: solo qui vanno stalli e segnaletica. Nullo se non ci sono raccordi.</summary>
    public (double a, double b)? FullSpan { get; private set; }
    List<V2>? _fullLine;
    internal void SetFullSpan(double a, double b)
    {
        double L = PL.Length(Guide);
        a = Math.Clamp(a, 0, L); b = Math.Clamp(b, 0, L);
        if (b - a < 0.05 || a < 1e-6 && b > L - 1e-6) { FullSpan = null; _fullLine = null; return; }
        _fullLine = PL.Sub(Guide, a, b); FullSpan = _fullLine.Count >= 2 ? (a, b) : null;
    }
    /// <summary>L'elemento non è più di uno stack.</summary>
    internal void LeaveStack()
    {
        StackId = 0; StackSide = 1; StackIndex = 0; DeltaMinus = DeltaPlus = null; Optional = Cushion = Straight = false;
        StackW = null; Parts = null; Whole = null; StackPresent = 0; StackPad = (0, 0); ClearFullSpan();
    }
    internal void ClearFullSpan() { FullSpan = null; _fullLine = null; }

    /// <summary>Posti auto di tutti i tratti insieme.</summary>
    public int AllStalls => StallCount + (Parts?.Sum(p => p.StallCount) ?? 0);

    /// <summary>Misure di tutti i tratti insieme.</summary>
    public Metrics AllMetrics
    {
        get
        {
            if (Parts is not { Count: > 0 } ps) return Metrics;
            var all = ps.Select(p => p.Metrics).Prepend(Metrics).ToList(); double L = all.Sum(m => m.Length);
            return new Metrics { Length = L, Area = all.Sum(m => m.Area), WMin = all.Min(m => m.WMin), WMax = all.Max(m => m.WMax),
                WMean = L > 1e-9 ? all.Sum(m => m.WMean * m.Length) / L : Metrics.WMean };
        }
    }

    /// <summary>Larghezza dell'elemento nello stack lungo la sua guida (progressiva, larghezza), calcolata.</summary>
    internal List<(double t, double w)>? StackW;
    /// <summary>Calcolo dello stack (solo per lo stack).</summary>
    public StackLayout? Stack;

    double StackWidthAt(double t)
    {
        var l = StackW!;
        if (t <= l[0].t) return l[0].w;
        int lo = 0, hi = l.Count - 1;
        if (t >= l[hi].t) return l[hi].w;
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (l[m].t <= t) lo = m; else hi = m; }
        double d = l[hi].t - l[lo].t;
        return d < 1e-9 ? l[hi].w : l[lo].w + (l[hi].w - l[lo].w) * (t - l[lo].t) / d;
    }
}

/// <summary>Geometria e larghezze dello stack.</summary>
public static class StackCalc
{
    /// <summary>Più stretto del minimo del tipo (con il mezzo centimetro di tolleranza delle verifiche).</summary>
    public static bool Below(double w, double min) => w > 0 && w < min - 0.005;

    /// <summary>
    /// Come Solve, ma prima cambiano solo i cuscinetti (se più d'uno, in proporzione tra loro), con gli altri alla larghezza
    /// indicata; quando i cuscinetti sono al limite cambiano anche gli altri. Nel passaggio non ci sono scalini: al limite dei
    /// cuscinetti gli altri sono esattamente alla larghezza indicata. Se i cuscinetti sono al Max, quello che avanza è spazio vuoto attorno
    /// a loro: qui è contato nella loro larghezza (vedi StackVariators.Regularize).
    /// </summary>
    public static double Share(double W, IReadOnlyList<StackItem> it, double[] x)
    {
        if (Staged(W, it) is { } st) return Share(W, st, x);
        var c = Enumerable.Range(0, it.Count).Where(i => it[i].Cushion).ToList();
        if (c.Count == 0) return Solve(W, it, x);
        if (c.Count == it.Count) return Fill(W, it, x);
        var o = Enumerable.Range(0, it.Count).Where(i => !it[i].Cushion).ToList();
        var xc = new double[c.Count]; var xo = new double[o.Count];
        double gap = Fill(W - o.Sum(i => it[i].W), c.Select(i => it[i]).ToList(), xc);
        if (gap == 0) for (int q = 0; q < o.Count; q++) xo[q] = it[o[q]].W;
        else gap = Solve(W - xc.Sum(), o.Select(i => it[i]).ToList(), xo);
        for (int q = 0; q < c.Count; q++) x[c[q]] = xc[q];
        for (int q = 0; q < o.Count; q++) x[o[q]] = xo[q];
        return gap;
    }

    /// <summary>Come Solve, per soli cuscinetti: quello che avanza quando sono tutti al Max se lo dividono in proporzione, come spazio vuoto.</summary>
    internal static double Fill(double W, IReadOnlyList<StackItem> it, double[] x)
    {
        double gap = Solve(W, it, x), sum = 0;
        if (gap <= 0) return gap;
        for (int i = 0; i < it.Count; i++) if (it[i].Spreads) sum += it[i].W;
        if (sum <= 0) return gap;
        for (int i = 0; i < it.Count; i++) if (it[i].Spreads) x[i] += gap * it[i].W / sum;
        return 0;
    }

    /// <summary>
    /// Larghezze che riempiono W restando il più vicino possibile (in proporzione) a quelle indicate, dentro i limiti.
    /// Restituisce quanto avanza (&gt; 0) o manca (&lt; 0) quando i limiti non lasciano una soluzione.
    /// </summary>
    public static double Solve(double W, IReadOnlyList<StackItem> it, double[] x)
    {
        if (Staged(W, it) is { } st) return Solve(W, st, x);
        int n = it.Count;
        double sLo = 0, sHi = 0;
        for (int i = 0; i < n; i++) { sLo += it[i].Lo; sHi += it[i].Hi; }
        if (W <= sLo) { for (int i = 0; i < n; i++) x[i] = it[i].Lo; return W - sLo; }
        if (W >= sHi) { for (int i = 0; i < n; i++) x[i] = it[i].Hi; return W - sHi; }
        // x = w·m tagliato nei limiti: la somma cresce con m ed è lineare tra un limite e l'altro
        double Sum(double m) { double s = 0; for (int i = 0; i < n; i++) s += Math.Clamp(it[i].W * m, it[i].Lo, it[i].Hi); return s; }
        var br = new List<double>(2 * n);
        for (int i = 0; i < n; i++) { br.Add(it[i].Lo / it[i].W); if (!double.IsInfinity(it[i].Hi)) br.Add(it[i].Hi / it[i].W); }
        br.Sort();
        double m0 = br[0], s0 = Sum(m0), mm = double.NaN;
        for (int k = 1; k < br.Count; k++)
        {
            double s1 = Sum(br[k]);
            if (s1 >= W) { mm = s1 - s0 < 1e-12 ? br[k] : m0 + (br[k] - m0) * (W - s0) / (s1 - s0); break; }
            m0 = br[k]; s0 = s1;
        }
        if (double.IsNaN(mm))
        {
            double free = 0; for (int i = 0; i < n; i++) if (double.IsInfinity(it[i].Hi)) free += it[i].W;
            mm = m0 + (W - s0) / free;
        }
        for (int i = 0; i < n; i++) x[i] = Math.Clamp(it[i].W * mm, it[i].Lo, it[i].Hi);
        return 0;
    }

    /// <summary>
    /// Nessuno sotto il minimo del tipo finché gli altri hanno ancora margine: se lo spazio basta, il limite di ognuno è quel minimo;
    /// se non basta, si parte tutti da lì e si scende fino a dove permettono i delta − scritti. Null = nessuno può scendere sotto.
    /// </summary>
    static List<StackItem>? Staged(double W, IReadOnlyList<StackItem> it)
    {
        double soft = 0; bool any = false;
        for (int i = 0; i < it.Count; i++) { soft += it[i].Soft; any |= it[i].Below > 0; }
        if (!any) return null;
        return W >= soft ? it.Select(q => q with { Lo = q.Soft, Below = 0 }).ToList() : it.Select(q => q with { W = q.Soft, Hi = q.Soft, Below = 0 }).ToList();
    }

    /// <summary>
    /// Larghezze minima e massima scritte dall'utente (vuoto = il minimo del tipo, quanto serve) come differenze dalla larghezza
    /// indicata. Null = non valgono: il minimo la supera o il massimo è più piccolo.
    /// </summary>
    public static (double? minus, double? plus)? Limits(double w, double? min, double? max, double typeMin)
    {
        const double Tol = 0.006;   // nelle caselle ci sono due decimali
        if (max < w - Tol) return null;
        bool same(double? v) => v is { } x && Math.Abs(x - w) < Tol;
        if (same(min) && same(max)) return (0, 0);
        double? plus = max is { } b ? Math.Round(Math.Max(0, b - w), 4) : null;
        if (min is not { } a || Math.Abs(a - typeMin) < Tol) return (null, plus);
        return a > w + Tol ? null : (Math.Round(Math.Max(0, w - a), 4), plus);
    }

    readonly record struct Smp(V2 P, V2 N1, V2 N2);

    /// <summary>Tutti i vertici della linea più punti intermedi ogni «step», con le normali dei due lati che si incontrano lì.</summary>
    static List<Smp> Sample(List<V2> l, double step)
    {
        var r = new List<Smp>();
        for (int i = 0; i + 1 < l.Count; i++)
        {
            var n = PL.SegNormal(l, i);
            r.Add(new Smp(l[i], i > 0 ? PL.SegNormal(l, i - 1) : n, n));
            int k = Math.Max(1, (int)Math.Ceiling(V2.Dist(l[i], l[i + 1]) / step));
            for (int j = 1; j < k; j++) r.Add(new Smp(l[i] + (l[i + 1] - l[i]) * (j / (double)k), n, n));
        }
        var ne = PL.SegNormal(l, l.Count - 2);
        r.Add(new Smp(l[^1], ne, ne));
        return r;
    }

    /// <summary>
    /// Traverse tra i due bordi. Le coppie di punti si scelgono in modo che le traverse siano più corte possibile e non si
    /// incrocino (programmazione dinamica): così valgono anche in curva, sugli spigoli (a ventaglio) e con i bordi irregolari.
    /// </summary>
    public static List<StackRung> Ladder(List<V2> left, List<V2> right)
    {
        double L = Math.Max(PL.Length(left), PL.Length(right)), step = Math.Max(0.25, L / 900);
        var a = Sample(left, step); var b = Sample(right, step);
        int n = a.Count, m = b.Count;
        var dir = new byte[n * m];
        var prev = new double[m]; var cur = new double[m];
        for (int i = 0; i < n; i++)
        {
            double da = i > 0 ? V2.Dist(a[i - 1].P, a[i].P) : 0;
            for (int j = 0; j < m; j++)
            {
                var d = b[j].P - a[i].P; double d2 = d.X * d.X + d.Y * d.Y;
                double db = j > 0 ? V2.Dist(b[j - 1].P, b[j].P) : 0;
                if (i == 0 && j == 0) { cur[0] = 0; continue; }
                double best = double.MaxValue; byte k = 0;
                if (i > 0 && j > 0) { best = prev[j - 1] + d2 * (da + db); k = 0; }
                if (i > 0 && prev[j] + d2 * da < best) { best = prev[j] + d2 * da; k = 1; }
                if (j > 0 && cur[j - 1] + d2 * db < best) { best = cur[j - 1] + d2 * db; k = 2; }
                cur[j] = best; dir[i * m + j] = k;
            }
            (prev, cur) = (cur, prev);
        }
        var path = new List<(int i, int j)>();
        for (int i = n - 1, j = m - 1; ;)
        {
            path.Add((i, j));
            if (i == 0 && j == 0) break;
            switch (dir[i * m + j]) { case 0: i--; j--; break; case 1: i--; break; default: j--; break; }
        }
        path.Reverse();
        var res = new List<StackRung>(path.Count);
        double s = 0; V2? pm = null;
        foreach (var (i, j) in path)
        {
            var (p, q) = (a[i].P, b[j].P);
            var u = q - p; double len = u.Len, c = 1;
            if (len > 1e-9)
            {
                // larghezza vera: la traversa proiettata sulla perpendicolare al bordo (sugli spigoli la traversa è più lunga)
                u = u * (1 / len);
                c = Math.Max(Math.Max(Math.Abs(V2.Dot(u, a[i].N1)), Math.Abs(V2.Dot(u, a[i].N2))), Math.Max(Math.Abs(V2.Dot(u, b[j].N1)), Math.Abs(V2.Dot(u, b[j].N2))));
            }
            var mid = (p + q) * 0.5;
            if (pm is { } o) s += V2.Dist(o, mid);
            pm = mid;
            res.Add(new StackRung(p, q, len * c, s));
        }
        return res;
    }

    /// <summary>Elementi agganciati a un bordo dello stack, dal bordo verso l'interno.</summary>
    public static List<Element> Items(Project p, Element stack, int side) =>
        p.Elements.Where(e => e.StackId == stack.Id && (e.StackSide >= 0) == (side >= 0)).OrderBy(e => e.StackIndex).ThenBy(e => e.Id).ToList();

    /// <summary>Tutti gli elementi dello stack, da sinistra a destra.</summary>
    public static List<Element> Items(Project p, Element stack) =>
        Items(p, stack, 1).Concat(Enumerable.Reverse(Items(p, stack, -1))).ToList();

    /// <summary>Un tratto presente più corto di così (m, raccordi esclusi) tra due soppressioni non si tiene: niente elementi a singhiozzo.</summary>
    public const double MinPiece = 5;

    /// <summary>
    /// Larghezze lungo tutto lo stack (elementi da sinistra a destra). Gli opzionali si sopprimono solo dove gli elementi non
    /// stanno tutti nel loro spazio minimo (quello del tipo, anche se un delta − permette di meno), dal più largo al più stretto: così se ne toglie sempre il minor numero.
    /// Alla fine di ogni tratto l'opzionale si chiude con un raccordo e gli altri ne prendono man mano il posto.
    /// </summary>
    public static StackPlan Plan(StackLayout lay, IReadOnlyList<StackItem> it, bool optimized, bool variators = true, bool adapt = true)
    {
        if (lay.Knots != null) return StackNodes.Spread(Plan(StackNodes.Coarse(lay), it, optimized, variators, adapt), lay);
        if (optimized && it.Any(q => q.Padded)) return PaddedPlan(lay, it, variators, adapt);
        // con un elemento dritto e nessun cuscinetto fanno da cuscinetto tutti gli altri, se così si riempie almeno quanto senza
        if (adapt && optimized && it.Any(q => q.Straight) && !it.Any(q => q.Cushion))
        {
            var a = Plan(lay, it.Select(q => q.Straight || q.Opt ? q : q with { Cushion = true, Adapt = true }).ToList(), true, variators, false);
            var b = Plan(lay, it, true, variators, false);
            return a.Gap.Sum(Math.Abs) <= b.Gap.Sum(Math.Abs) + 0.005 ? a : b;
        }
        var rungs = lay.Rungs; int n = it.Count, k = rungs.Count;
        var res = new StackPlan { W = new double[n, k], Cut = new double[n, k], Gap = new double[k], Range = new (double, double, double)[n] };
        if (!optimized)
        {
            double tot = it.Sum(q => q.W);
            for (int j = 0; j < k; j++) { for (int i = 0; i < n; i++) res.W[i, j] = it[i].W; res.Gap[j] = Math.Min(0, rungs[j].W - tot); }
            for (int i = 0; i < n; i++) res.Range[i] = (it[i].W, it[i].W, lay.Length);
            return res;
        }
        // ordine di soppressione: prima quello che libera più spazio; a parità, quello più a destra
        var order = Enumerable.Range(0, n).Where(i => it[i].Opt).OrderByDescending(i => it[i].Lo).ThenByDescending(i => i).ToList();
        int m = order.Count;
        var s = new double[m, k];
        double left = it.Sum(q => q.Soft);
        // il raccordo che chiude un opzionale è un variatore anche lui: mai più corto del minimo, neanche sul lato interno di una curva
        double taper = StackVariators.MinRamp * (k < 2 ? 1 : Math.Clamp(lay.Length / Math.Max(0.1, StackVariators.Along(rungs)(0, k - 1)), 1, 1.5));
        for (int t = 0; t < m; t++)
        {
            var cut = new bool[k]; bool any = false;
            for (int j = 0; j < k; j++) any |= cut[j] = rungs[j].W < left - 1e-4;
            left -= it[order[t]].Lo;
            if (!any) break;   // i successivi si toglierebbero solo dopo questo
            for (int j = 0; j < k; j++)
            {
                if (cut[j]) continue;
                int a = j; while (j + 1 < k && !cut[j + 1]) j++;
                double need = MinPiece + (a > 0 ? taper : 0) + (j < k - 1 ? taper : 0);
                if (rungs[j].S - rungs[a].S < need) for (int q = a; q <= j; q++) cut[q] = true;
            }
            double last = double.NegativeInfinity;
            for (int j = 0; j < k; j++) { if (cut[j]) last = rungs[j].S; s[t, j] = cut[j] ? 1 : Math.Max(0, 1 - (rungs[j].S - last) / taper); }
            last = double.PositiveInfinity;
            for (int j = k - 1; j >= 0; j--) { if (cut[j]) last = rungs[j].S; else s[t, j] = Math.Max(s[t, j], 1 - (last - rungs[j].S) / taper); }
        }
        // per ogni numero di soppressi, gli elementi che restano
        var sets = Enumerable.Range(0, m + 1).Select(t =>
        {
            var gone = order.Take(t).ToHashSet(); var idx = Enumerable.Range(0, n).Where(i => !gone.Contains(i)).ToList();
            return (idx, items: idx.Select(i => it[i]).ToList(), x: new double[idx.Count]);
        }).ToList();
        for (int j = 0; j < k; j++)
            for (int t = 0; t <= m; t++)
            {
                double w = (t == 0 ? 1 : s[t - 1, j]) - (t == m ? 0 : s[t, j]);
                if (w <= 1e-12) continue;
                var (idx, items, x) = sets[t];
                res.Gap[j] += w * (idx.Count == 0 ? rungs[j].W : Share(rungs[j].W, items, x));
                for (int q = 0; q < idx.Count; q++) res.W[idx[q], j] += w * x[q];
            }
        for (int t = 0; t < m; t++) for (int j = 0; j < k; j++) res.Cut[order[t], j] = s[t, j];
        var cu = Enumerable.Range(0, n).Where(i => it[i].Cushion && !it[i].Opt).ToList();
        if (variators) StackVariators.Apply(res, rungs, it, cu);
        if (it.Any(q => q.Straight)) StackShape.Apply(res, lay, it);
        if (variators) StackVariators.Regularize(res, rungs, it);
        for (int i = 0; i < n; i++)
        {
            double mn = double.MaxValue, mx = 0, len = 0;
            for (int j = 0; j < k; j++)
            {
                if (res.Cut[i, j] <= 0) { mn = Math.Min(mn, res.Shown(i, j)); mx = Math.Max(mx, res.Shown(i, j)); }
                if (j > 0 && (res.Cut[i, j] < 1 || res.Cut[i, j - 1] < 1)) len += rungs[j].S - rungs[j - 1].S;
            }
            res.Range[i] = mx > 0 ? (mn, mx, len) : (0, 0, 0);
        }
        return res;
    }

    /// <summary>Un cuscinetto a larghezza costante diventa un elemento fisso tra due spazi vuoti uguali, che fanno loro da cuscinetto.</summary>
    static StackPlan PaddedPlan(StackLayout lay, IReadOnlyList<StackItem> it, bool variators, bool adapt)
    {
        int n = it.Count, k = lay.Rungs.Count;
        var full = new List<StackItem>(); var at = new int[n];
        for (int i = 0; i < n; i++)
        {
            var gap = new StackItem(it[i].W / 2, 0, double.PositiveInfinity) { Cushion = true, Void = true };
            if (it[i].Padded) full.Add(gap);
            at[i] = full.Count; full.Add(it[i].Padded ? it[i] with { Cushion = false, Padded = false } : it[i]);
            if (it[i].Padded) full.Add(gap);
        }
        var p = Plan(lay, full, true, variators, adapt);
        var r = new StackPlan { W = new double[n, k], Cut = new double[n, k], PadL = new double[n, k], PadR = new double[n, k], Gap = p.Gap, Range = at.Select(q => p.Range[q]).ToArray(),
            Nodes = p.Nodes.Length == 0 ? p.Nodes : at.Select(q => p.Nodes[q]).ToArray(), Bends = p.Bends.Length == 0 ? p.Bends : at.Select(q => p.Bends[q]).ToArray() };
        for (int i = 0; i < n; i++)
        {
            if (p.Nominal.TryGetValue(at[i], out var nom)) r.Nominal[i] = nom;
            for (int j = 0; j < k; j++)
            {
                r.W[i, j] = p.W[at[i], j]; r.Cut[i, j] = p.Cut[at[i], j];
                r.PadL[i, j] = (p.PadL?[at[i], j] ?? 0) + (it[i].Padded ? p.W[at[i] - 1, j] : 0);
                r.PadR[i, j] = (p.PadR?[at[i], j] ?? 0) + (it[i].Padded ? p.W[at[i] + 1, j] : 0);
            }
        }
        return r;
    }

    /// <summary>Le traverse dello stack e i nodi degli elementi; se bordi e distanza sono quelli di old si riusano.</summary>
    public static StackLayout Frame(List<V2> inner, List<V2> outer, double dist, StackLayout? old = null)
    {
        var lay = new StackLayout { KeyA = inner, KeyB = outer, KeyDist = dist };
        if (old?.KeyA != null && old.KeyDist == dist && old.KeyA.SequenceEqual(inner) && old.KeyB!.SequenceEqual(outer))
        {
            (lay.Rungs, lay.Knots, lay.Trim, lay.WMin, lay.WMax, lay.Length) = (old.Rungs, old.Knots, old.Trim, old.WMin, old.WMax, old.Length);
            return lay;
        }
        var rg = Ladder(inner, outer);
        // il primo bordo dello stack può stare a destra della linea: le traverse vanno sempre da sinistra a destra
        double turn = 0;
        for (int i = 1; i < rg.Count; i++)
            turn += V2.Cross((rg[i].P + rg[i].Q - rg[i - 1].P - rg[i - 1].Q) * 0.5, rg[i].Q - rg[i].P);
        lay.Rungs = turn > 0 ? rg.Select(r => r with { P = r.Q, Q = r.P }).ToList() : rg;
        lay.WMin = lay.Rungs.Min(r => r.W); lay.WMax = lay.Rungs.Max(r => r.W);
        StackNodes.Apply(lay, dist);
        lay.Length = lay.Rungs[^1].S;
        return lay;
    }

    /// <summary>
    /// Ricalcola i bordi di tutti gli elementi dello stack. Non ottimizzato: ogni elemento ha la larghezza indicata, a partire
    /// dal suo bordo. Ottimizzato: in ogni punto le larghezze riempiono lo stack, tra il minimo e il massimo di ognuno.
    /// </summary>
    public static void Layout(Project p, Element stack)
    {
        var L = Items(p, stack, 1); var R = Items(p, stack, -1);
        for (int i = 0; i < L.Count; i++) L[i].StackIndex = i;
        for (int i = 0; i < R.Count; i++) R[i].StackIndex = i;
        var all = L.Concat(Enumerable.Reverse(R)).ToList();   // da sinistra a destra, come nel popup
        foreach (var c in all) c.Group = stack.Group;
        // i cuscinetti ci sono sempre: sono loro che riempiono lo spazio lasciato dagli altri
        foreach (var c in all.Where(c => c.Cushion)) c.Optional = c.Straight = false;
        if (stack.Error != null || stack.Inner.Count < 2 || stack.Outer.Count < 2)
        {
            stack.Stack = null;
            foreach (var c in all) { Clear(c); c.Error = $"{stack.Name} ha un errore"; }
            return;
        }
        var old = stack.Stack;
        var lay = Frame(stack.Inner, stack.Outer, stack.NodeDist, old);
        var rungs = lay.Rungs;
        stack.Stack = lay;
        if (all.Count == 0) return;

        int k = rungs.Count;
        var its = all.Select(c => StackItem.Of(c.Width, c.DeltaMinus, c.DeltaPlus, c.Optional, p.StackMin(c), c.Cushion, c.Straight) with { Right = c.StackSide < 0 }).ToList();
        var plan = old?.Plan is { } op && ReferenceEquals(old.Rungs, rungs) && old.PlanOptimized == stack.Optimized && old.PlanItems!.SequenceEqual(its) ? op : Plan(lay, its, stack.Optimized);
        lay.Plan = plan; lay.PlanItems = its; lay.PlanOptimized = stack.Optimized;
        var w = plan.W;

        void Side(List<Element> g, bool left)
        {
            var cum = new double[k];
            var raw = rungs.Select(r => left ? r.P : r.Q).ToList();
            var line = PL.Dedup(raw);
            for (int i = 0; i < g.Count; i++)
            {
                int me = left ? i : all.Count - 1 - i;
                // i punti sulle traverse dopo aver aggiunto una larghezza (dell'elemento o dello spazio vuoto accanto)
                List<V2> Go(double[,] add)
                {
                    var pts = new List<V2>(k);
                    for (int j = 0; j < k; j++)
                    {
                        cum[j] += add[me, j];
                        var r = rungs[j]; double f = r.W > 1e-6 ? cum[j] / r.W : 0;
                        pts.Add(left ? r.P + (r.Q - r.P) * f : r.Q + (r.P - r.Q) * f);
                    }
                    StackNodes.Straighten(lay, pts);
                    return pts;
                }
                bool pad = plan.PadL != null && plan.PadRange(me).max > 1e-6;
                if (pad) { raw = Go(left ? plan.PadL! : plan.PadR!); line = PL.Simplify(NoLoops(PL.Dedup(raw)), 0.003); }
                g[i].StackPad = pad ? plan.PadRange(me) : (0, 0);
                var next = Go(w);
                // 3 mm: toglie i punti allineati senza spostare i bordi in modo visibile
                var far = PL.Simplify(plan.PadL != null ? NoLoops(PL.Dedup(next)) : PL.Dedup(next), 0.003);
                g[i].StackPresent = plan.Range[me].len; g[i].StackBends = me < plan.Bends.Length ? plan.Bends[me] : 0;
                var nd = me < plan.Nodes.Length ? plan.Nodes[me] : null;
                if (Enumerable.Range(0, k).All(j => plan.Cut[me, j] < 1)) Place(p, g[i], line, far, raw, j => plan.Shown(me, j), null, left, nd);
                else PlacePieces(p, stack, g[i], raw, next, j => plan.Shown(me, j), j => plan.Cut[me, j], left, nd);
                lay.Lines.Add((left ? 1 : -1, i, next));
                raw = next; line = far;
                if (pad) { raw = Go(left ? plan.PadR! : plan.PadL!); line = PL.Simplify(NoLoops(PL.Dedup(raw)), 0.003); }
            }
        }
        // il bordo di partenza ha i vertici dello stack, senza i punti intermedi
        Side(L, true);
        Side(R, false);
        FindIssues(lay, plan.Gap);
    }

    /// <summary>Toglie i piccoli anelli in cui la linea torna sullo stesso punto: capita con lo spazio vuoto, dove le traverse si aprono a ventaglio.</summary>
    static List<V2> NoLoops(List<V2> l)
    {
        for (int i = 0; i < l.Count; i++)
        {
            double d = 0; int back = -1;
            for (int j = i + 1; j < l.Count && (d += V2.Dist(l[j - 1], l[j])) < 1; j++) if (j > i + 1 && V2.Dist(l[i], l[j]) < 0.002) back = j;
            if (back > 0 && l.Count - (back - i) >= 2) l.RemoveRange(i + 1, back - i);
        }
        return l;
    }

    /// <summary>Opzionale soppresso in qualche tratto: un pezzo per ogni tratto in cui c'è, chiuso a punta dove si interrompe.</summary>
    static void PlacePieces(Project p, Element stack, Element c, List<V2> rawNear, List<V2> rawFar, Func<int, double> width, Func<int, double> cut, bool left, List<(int j, double w)>? nodes)
    {
        // le sezioni appoggiate all'elemento passano allo stack: la linea dell'elemento ora è a pezzi
        foreach (var s in p.Sections.Where(s => s.ElementId == c.Id)) s.MoveTo(stack);
        Clear(c);
        int k = rawNear.Count; bool first = true;
        for (int j = 0; j < k; j++)
        {
            if (cut(j) >= 1) continue;
            int a = j; while (j + 1 < k && cut(j + 1) < 1) j++;
            int i0 = Math.Max(0, a - 1), i1 = Math.Min(k - 1, j + 1);
            var near = rawNear.GetRange(i0, i1 - i0 + 1); var far = PL.Simplify(PL.Dedup(rawFar.GetRange(i0, i1 - i0 + 1)), 0.003);
            var e = c;
            if (!first) { e = c.CloneAs(c.Id); e.Whole = c; }
            Place(p, e, PL.Dedup(near), far, near, q => width(i0 + q), q => cut(i0 + q) <= 0, left, nodes?.Where(q => q.j >= a && q.j <= j).Select(q => (q.j - i0, q.w)).ToList());
            if (e.Error != null) continue;
            if (!first) { (c.Parts ??= new()).Add(e); e.Name = $"{c.Name} ({c.Parts.Count + 1})"; }
            first = false;
        }
        if (!first) return;
        c.Error = "Soppresso: nello stack non c'è spazio in nessun punto"; c.Variators = new();
        if (p.FindEdge(c.Base.Id) is { } none) { none.Points = new(); none.Anchors = null; }
    }

    static void Clear(Element c)
    {
        c.Error = null; c.Inner = new(); c.Guide = new(); c.Outer = new(); c.Polygon = new(); c.Metrics = new(); c.StackW = null; c.Parts = null; c.ClearFullSpan();
    }

    static void Place(Project p, Element c, List<V2> near, List<V2> far, List<V2> rawNear, Func<int, double> width, Func<int, bool>? full, bool left, List<(int j, double w)>? nodes)
    {
        if (c.Whole == null) { var ps = c.Parts; Clear(c); c.Parts = ps; if (full == null) c.Parts = null; }
        c.Mode = ElementMode.Offset; c.Centered = false; c.TwoLines = false; c.Other = null; c.RefSide = 0; c.Smooth = 0;
        c.Profile.Clear(); c.Variators.Clear();
        near = PL.Simplify(near, 0.003);
        if (near.Count < 2 || far.Count < 2) { c.Error = "Non c'è spazio nello stack"; return; }
        // larghezze lungo il bordo di partenza (la guida)
        double raw = PL.Length(rawNear), L = PL.Length(near), kk = raw > 1e-9 ? L / raw : 1, t = 0;
        var tw = new List<V2>(rawNear.Count);
        for (int j = 0; j < rawNear.Count; j++)
        {
            if (j > 0) t += V2.Dist(rawNear[j - 1], rawNear[j]);
            tw.Add(new V2(t * kk, width(j)));
        }
        var vn = nodes?.Select(q => (t: tw[q.j].X, q.w)).ToList();
        double sum = 0, len = 0, mn = double.MaxValue, mx = 0;
        for (int j = 0; j < tw.Count; j++)
        {
            if (full == null || full(j)) { mn = Math.Min(mn, tw[j].Y); mx = Math.Max(mx, tw[j].Y); }   // i raccordi non contano
            if (j > 0) { double d = tw[j].X - tw[j - 1].X; sum += d * (tw[j].Y + tw[j - 1].Y) / 2; len += d; }
        }
        tw = PL.Simplify(tw, 0.002);
        c.Side = left ? -1 : 1;
        if (c.Reverse)
        {
            near.Reverse(); far = Enumerable.Reverse(far).ToList(); tw = Enumerable.Reverse(tw).Select(v => new V2(L - v.X, v.Y)).ToList();
            c.Side = -c.Side;
            vn = vn?.Select(q => (L - q.t, q.w)).Reverse().ToList();
        }
        // tutti tracciati regolari: la larghezza è scritta nei variatori
        if (vn is { Count: > 0 }) c.Variators = StackVariators.ToVariators(vn.Select(q => (Math.Round(q.t, 2), q.w)));
        c.StackStart = vn is { Count: > 0 } ? vn[0].w : c.Width;
        c.StackW = tw.Select(v => (v.X, v.Y)).ToList();
        c.Inner = near; c.Guide = near; c.Outer = far;
        c.ClearFullSpan();
        if (full != null)
        {
            double fa = double.MaxValue, fb = 0, at = 0;
            for (int j = 0; j < rawNear.Count; j++)
            {
                if (j > 0) at += V2.Dist(rawNear[j - 1], rawNear[j]);
                if (full(j)) { fa = Math.Min(fa, at * kk); fb = at * kk; }
            }
            if (fa < fb) { if (c.Reverse) (fa, fb) = (L - fb, L - fa); c.SetFullSpan(fa, fb); }
        }
        if (mx <= 0) mn = 0;
        if (c.Whole == null && p.FindEdge(c.Base.Id) is { } ed) { ed.Points = near; ed.Anchors = null; }
        c.Start = 0; c.End = L; c.ToEnd = true;
        var poly = new List<V2>(near); for (int i = far.Count - 1; i >= 0; i--) poly.Add(far[i]);
        c.Polygon = PL.Dedup(poly);
        c.Metrics = new Metrics { Length = L, Area = Math.Abs(PL.RingArea(c.Polygon)), WMin = mn, WMax = mx, WMean = len > 1e-9 ? sum / len : c.Width };
    }

    static void FindIssues(StackLayout lay, double[] gap)
    {
        const double Tol = 0.005;
        var r = lay.Rungs;
        // la striscia tra i due elementi più interni: vuota se avanza spazio, sovrapposta se manca
        var la = lay.Lines.LastOrDefault(l => l.side > 0).pts ?? r.Select(q => q.P).ToList();
        var lb = lay.Lines.LastOrDefault(l => l.side < 0).pts ?? r.Select(q => q.Q).ToList();
        for (int j = 0; j < gap.Length; j++)
        {
            if (Math.Abs(gap[j]) <= Tol) continue;
            int sg = Math.Sign(gap[j]), a = j; double worst = gap[j];
            while (j + 1 < gap.Length && Math.Sign(gap[j + 1]) == sg && Math.Abs(gap[j + 1]) > Tol) { j++; if (Math.Abs(gap[j]) > Math.Abs(worst)) worst = gap[j]; }
            int i0 = Math.Max(0, a - 1), i1 = Math.Min(gap.Length - 1, j + 1);
            var ring = new List<V2>();
            for (int i = i0; i <= i1; i++) ring.Add(la[i]);
            for (int i = i1; i >= i0; i--) ring.Add(lb[i]);
            lay.Issues.Add(new StackIssue(r[a].S, r[j].S, worst, PL.Dedup(ring)));
        }
    }

    /// <summary>I tratti che non tornano, a parole: dove e quanto manca o avanza.</summary>
    public static string Describe(StackIssue i) => FormattableString.Invariant($"da {i.S0:0.0} a {i.S1:0.0} m ").Replace('.', ',')
        + (i.Gap < 0 ? "mancano" : "avanzano") + " fino a " + Math.Abs(i.Gap).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " m";
}
