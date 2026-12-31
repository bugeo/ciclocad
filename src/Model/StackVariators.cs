using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Gli elementi di uno stack sono tutti tracciati regolari: dove devono cambiare larghezza lo fanno con pochi variatori di sezione
/// (tratti a larghezza costante e raccordi), mai più corti di <see cref="MinLength"/>. Con uno o più cuscinetti gli altri cambiano il meno
/// possibile e il cuscinetto prende quello che resta; quello che un variatore non può seguire è spazio vuoto, metà per lato.
/// </summary>
public static class StackVariators
{
    /// <summary>Le larghezze dei tratti costanti sono multipli di questo passo (m), oltre a quella indicata e ai limiti dei delta.</summary>
    public const double Step = 0.05;
    /// <summary>Un variatore in più si mette solo se avvicina l'elemento alla larghezza ideale di almeno questa superficie (m²).</summary>
    public const double Worth = 4.0;
    /// <summary>Raccordo: lungo di norma almeno tante volte il cambio di larghezza (più corto solo dove la strada si stringe di colpo).</summary>
    public const double Taper = 5;
    /// <summary>Un variatore nello stack non è mai più corto di così (m).</summary>
    public const double MinLength = 5;
    /// <summary>Con un margine: la lunghezza si misura poi sul bordo dell'elemento, semplificato e arrotondato.</summary>
    internal const double MinRamp = MinLength + 0.05;
    /// <summary>Per chi riempie lo spazio: un variatore in più solo se toglie almeno questa superficie vuota (m²).</summary>
    const double WorthVoid = 1.0;
    const int MaxLevels = 12, MaxCells = 150;

    /// <summary>
    /// Larghezza dell'elemento lungo il tratto a..b delle traverse: punti (traversa, larghezza), costante prima del primo e dopo
    /// l'ultimo, lineare in mezzo. Restare sotto min costa spare (spazio che avanza), superare max costa moltissimo (spazio che manca).
    /// Sta tra min e max (lo spazio che il cuscinetto può dare o prendere) ed è vicina a ideal.
    /// </summary>
    public static List<(int j, double w)> Fit(IReadOnlyList<double> s, int a, int b, Func<int, double> ideal, Func<int, double> min, Func<int, double> max, Func<int, double> spare, StackItem it, int levels = MaxLevels)
    {
        double lo = double.MaxValue, hi = 0;
        for (int j = a; j <= b; j++) { double f = ideal(j); lo = Math.Min(lo, f); hi = Math.Max(hi, f); }
        if (Math.Abs(lo - it.W) < 1e-6 && Math.Abs(hi - it.W) < 1e-6) return new() { (a, it.W) };

        // larghezze possibili
        double l0 = lo >= it.W - 1e-9 ? it.W : Math.Max(lo >= it.Soft - 1e-6 ? it.Soft : it.Lo, Math.Floor((lo + 1e-6) / Step) * Step);
        double l1 = hi <= it.W + 1e-9 ? it.W : Math.Min(it.Hi, Math.Ceiling((hi - 1e-6) / Step) * Step);
        double st = Step * Math.Max(1, Math.Ceiling((l1 - l0) / Step / levels));
        var lev = new List<double> { l0, l1, it.W };
        if (it.Soft > l0 && it.Soft < l1) lev.Add(it.Soft);
        for (double v = Math.Ceiling(l0 / st) * st; v < l1; v += st) lev.Add(Math.Round(v, 4));
        // tutto più stretto o più largo di quanto indicato: anche la larghezza più vicina all'altro estremo
        lev.Add(Math.Clamp(Math.Floor((hi + 1e-6) / Step) * Step, l0, l1)); lev.Add(Math.Clamp(Math.Ceiling((lo - 1e-6) / Step) * Step, l0, l1));
        lev = lev.OrderBy(v => v).Aggregate(new List<double>(), (l, v) => { if (l.Count == 0 || v - l[^1] > 1e-6) l.Add(v); return l; });
        int m = lev.Count;

        // posizioni possibili dei capi dei variatori
        double len = s[b] - s[a], cell = Math.Max(1, len / MaxCells);
        var g = new List<int> { a };
        for (int j = a + 1; j < b; j++) if (s[j] - s[g[^1]] >= cell - 1e-9 && s[b] - s[j] >= cell / 2) g.Add(j);
        if (b > a) g.Add(b);
        int n = g.Count;

        // scostamento dall'ideale lungo un tratto; uscire dai limiti costa moltissimo, ma una soluzione c'è sempre
        double Cost(int j0, int j1, double w0, double w1, double stop)
        {
            double c = 0, d = s[j1] - s[j0];
            for (int j = j0 + 1; j <= j1 && c < stop; j++)
            {
                double w = d < 1e-9 ? w1 : w0 + (w1 - w0) * (s[j] - s[j0]) / d, ds = s[j] - s[j - 1];
                c += Math.Abs(w - ideal(j)) * ds + (spare(j) * Math.Max(0, min(j) - w - 1e-6) + 1000 * Math.Max(0, w - max(j) - 1e-6)) * (ds + 0.05);
            }
            return c;
        }
        var best = new double[n, m]; var from = new (int g, int l)[n, m];
        for (int i = 0; i < n; i++) for (int l = 0; l < m; l++) best[i, l] = double.MaxValue;
        for (int l = 0; l < m; l++) best[0, l] = (Math.Abs(lev[l] - it.W) > 1e-6 ? Worth : 0) + (spare(a) * Math.Max(0, min(a) - lev[l] - 1e-6) + 1000 * Math.Max(0, lev[l] - max(a) - 1e-6)) * 0.05;
        int[] spans = { 1, 2, 3, 5, 8, 13, 21, 34 };
        for (int i = 1; i < n; i++)
            for (int l = 0; l < m; l++)
            {
                double c0 = best[i - 1, l] + Cost(g[i - 1], g[i], lev[l], lev[l], best[i, l] - best[i - 1, l]);
                if (c0 < best[i, l]) { best[i, l] = c0; from[i, l] = (i - 1, l); }
                for (int q = 0; q < m; q++)
                {
                    if (q == l) continue;
                    double need = Taper * Math.Abs(lev[l] - lev[q]);
                    foreach (int h in spans)
                    {
                        int p = i - h; if (p < 0) break;
                        if (s[g[i]] - s[g[p]] < MinRamp) continue;
                        double d = s[g[i]] - s[g[p]], fix = Worth + (d < need ? Worth * (need / Math.Max(d, 0.1) - 1) : 0);
                        double room = best[i, l] - best[p, q] - fix; if (room <= 0) continue;
                        double c = Cost(g[p], g[i], lev[q], lev[l], room);
                        if (c < room) { best[i, l] = best[p, q] + fix + c; from[i, l] = (p, q); }
                    }
                }
            }
        int e = 0; for (int l = 1; l < m; l++) if (best[n - 1, l] < best[n - 1, e]) e = l;
        var res = new List<(int j, double w)>();
        for (int i = n - 1, l = e; ;)
        {
            res.Add((g[i], lev[l]));
            if (i == 0) break;
            (i, l) = from[i, l];
        }
        res.Reverse();
        // i punti in mezzo a un tratto costante non servono
        for (int i = res.Count - 1; i >= 0; i--)
            if ((i == 0 || res[i - 1].w == res[i].w) && (i == res.Count - 1 || res[i + 1].w == res[i].w) && res.Count > 1) res.RemoveAt(i);
        return res;
    }

    /// <summary>Larghezza alla traversa j.</summary>
    public static double At(List<(int j, double w)> nodes, IReadOnlyList<double> s, int j)
    {
        if (j <= nodes[0].j) return nodes[0].w;
        for (int i = 1; i < nodes.Count; i++)
            if (j <= nodes[i].j)
            {
                var (p, q) = (nodes[i - 1], nodes[i]); double d = s[q.j] - s[p.j];
                return d < 1e-9 ? q.w : p.w + (q.w - p.w) * (s[j] - s[p.j]) / d;
            }
        return nodes[^1].w;
    }

    /// <summary>I punti (progressiva, larghezza) come variatori, a partire dalla larghezza del primo.</summary>
    public static List<SectionVariator> ToVariators(IEnumerable<(double t, double w)> nodes)
    {
        var res = new List<SectionVariator>(); double t0 = 0, w0 = double.NaN;
        foreach (var (t, w) in nodes)
        {
            if (Math.Abs(w - w0) > 1e-6) res.Add(new SectionVariator { T1 = t0, T2 = t, Delta = Math.Round(w - w0, 4) });
            t0 = t; w0 = w;
        }
        return res;
    }

    /// <summary>Quanto è lungo lo stack tra due traverse, sul più corto dei suoi due bordi: gli elementi stanno in mezzo.</summary>
    public static Func<int, int, double> Along(IReadOnlyList<StackRung> r)
    {
        var p = new double[r.Count]; var q = new double[r.Count];
        for (int j = 1; j < r.Count; j++) { p[j] = p[j - 1] + V2.Dist(r[j - 1].P, r[j].P); q[j] = q[j - 1] + V2.Dist(r[j - 1].Q, r[j].Q); }
        return (a, b) => Math.Min(p[b] - p[a], q[b] - q[a]);
    }

    /// <summary>Progressive lungo la linea dell'elemento i (il suo bordo dalla parte in cui è agganciato): su quella si misurano i variatori.</summary>
    static double[] Stations(StackPlan plan, IReadOnlyList<StackRung> r, IReadOnlyList<StackItem> it, int i)
    {
        var s = new double[r.Count]; V2 prev = default; bool right = it[i].Right;
        for (int j = 0; j < s.Length; j++)
        {
            double e = 0; double Pad(double[,]? p, int q) => p?[q, j] ?? 0;
            // dal bordo dello stack fino all'elemento, spazi vuoti compresi
            if (right) { for (int q = it.Count - 1; q > i; q--) e += plan.W[q, j] + Pad(plan.PadL, q) + Pad(plan.PadR, q); e += Pad(plan.PadR, i); }
            else { for (int q = 0; q < i; q++) e += plan.W[q, j] + Pad(plan.PadL, q) + Pad(plan.PadR, q); e += Pad(plan.PadL, i); }
            double f = r[j].W > 1e-6 ? e / r[j].W : 0; var p = right ? r[j].Q + (r[j].P - r[j].Q) * f : r[j].P + (r[j].Q - r[j].P) * f;
            s[j] = j == 0 ? 0 : s[j - 1] + V2.Dist(prev, p); prev = p;
        }
        return s;
    }

    /// <summary>I variatori calcolati valgono ancora lungo la linea dell'elemento, che si può essere spostata con i vicini.</summary>
    static bool Holds(StackPlan plan, List<(int j, double w)> nodes, double[] s, int i)
    {
        for (int q = 1; q < nodes.Count; q++)
            if (Math.Abs(nodes[q].w - nodes[q - 1].w) > 1e-6 && plan.Cut[i, nodes[q].j] < 1 && s[nodes[q].j] - s[nodes[q - 1].j] < MinRamp - 0.02) return false;
        for (int j = 0; j < s.Length; j++) if (plan.Cut[i, j] <= 0 && Math.Abs(At(nodes, s, j) - plan.Shown(i, j)) > 0.01) return false;
        return true;
    }

    /// <summary>
    /// Dopo il calcolo delle larghezze: chi segue ancora lo stack punto per punto (i cuscinetti, e tutti se di cuscinetti non ce ne sono)
    /// diventa regolare. Resta dentro il suo posto e il suo Max; quello che avanza è spazio vuoto, uguale ai suoi due lati.
    /// </summary>
    public static void Regularize(StackPlan plan, IReadOnlyList<StackRung> rungs, IReadOnlyList<StackItem> it)
    {
        int n = it.Count, k = rungs.Count; if (k < 2) return;
        if (plan.Nodes.Length != n) plan.Nodes = new List<(int, double)>?[n];
        for (int i = 0; i < n; i++)
        {
            if (it[i].Void) continue;
            var s = Stations(plan, rungs, it, i);
            if (plan.Nodes[i] is { } old && Holds(plan, old, s, i)) continue;
            // con molto spazio vuoto accanto la linea si sposta, e in curva cambia lunghezza: si rifà con quella vera
            var slot = Enumerable.Range(0, k).Select(j => (w: plan.W[i, j], shown: plan.Shown(i, j))).ToArray();
            for (int pass = 0; pass < 3; pass++)
            {
                One(i, s);
                var s2 = Stations(plan, rungs, it, i);
                if (pass == 2 || Holds(plan, plan.Nodes[i]!, s2, i) || plan.PadL == null) break;
                s = s2;
                for (int j = 0; j < k; j++) { plan.W[i, j] = slot[j].w; plan.PadL[i, j] = plan.PadR![i, j] = 0; if (plan.Nominal.TryGetValue(i, out var nom)) nom[j] = slot[j].shown; }
            }
        }
        void One(int i, double[] s)
        {
            var nodes = plan.Nodes[i] = new(); var fit = new double[k];
            for (int j = 0; j < k; j++)
            {
                if (plan.Cut[i, j] >= 1) continue;
                int a = j; while (j + 1 < k && plan.Cut[i, j + 1] < 1) j++;
                // il posto a disposizione, senza i raccordi di un opzionale (in punta non si può misurare: vale quello accanto)
                var cap = new double[j - a + 1]; double last = double.NaN;
                for (int q = a; q <= j; q++) { if (plan.Cut[i, q] < 1 - 1e-6) last = Math.Min(it[i].Hi, plan.Shown(i, q) / (1 - plan.Cut[i, q])); cap[q - a] = last; }
                for (int q = cap.Length - 1; q >= 0; q--) if (double.IsNaN(cap[q])) cap[q] = last; else last = cap[q];
                if (double.IsNaN(cap[0])) continue;
                var f = FitUnder(s, a, cap);
                for (int q = a; q <= j; q++) fit[q] = Math.Min(At(f, s, q), cap[q - a]) * (1 - plan.Cut[i, q]);
                nodes.AddRange(f);
            }
            double Left(int j) { double full = plan.Shown(i, j); return full > 1e-9 ? plan.W[i, j] * (1 - fit[j] / full) : 0; }
            // pochi millimetri: i bordi restano in comune con i vicini
            if (Enumerable.Range(0, k).All(j => Left(j) < 0.005)) return;
            plan.PadL ??= new double[n, k]; plan.PadR ??= new double[n, k];
            for (int j = 0; j < k; j++)
            {
                double d = Left(j); plan.W[i, j] -= d; plan.PadL[i, j] = plan.PadR[i, j] = d / 2;
                if (plan.Nominal.TryGetValue(i, out var nom)) nom[j] = fit[j];
            }
        }
    }

    /// <summary>
    /// La larghezza a tratti (costanti, o raccordi lunghi almeno MinLength) che sta sempre sotto cap e lascia meno vuoto possibile, con un
    /// variatore in più solo se ne vale la pena. cap parte dalla traversa a. Una soluzione c'è sempre: la larghezza minima dappertutto.
    /// </summary>
    static List<(int j, double w)> FitUnder(IReadOnlyList<double> s, int a, double[] cap)
    {
        int k = cap.Length; double lo = cap.Min(), hi = cap.Max(); const double Tol = 0.002;
        if (hi - lo < Tol || s[a + k - 1] - s[a] < MinRamp) return new() { (a, lo) };
        // dove può cominciare o finire un raccordo: gli spigoli della larghezza disponibile e punti a passo costante
        var line = PL.Simplify(Enumerable.Range(0, k).Select(j => new V2(s[a + j], cap[j])).ToList(), 0.01);
        double len = s[a + k - 1] - s[a], cell = Math.Max(1, len / 100);
        var set = new SortedSet<int> { 0, k - 1 };
        for (int j = 1, p = 0; j < k; j++) if (s[a + j] - s[a + p] >= cell) { set.Add(j); p = j; }
        if (line.Count <= 160) { int j = 0; foreach (var v in line) { while (j < k - 1 && s[a + j] < v.X - 1e-9) j++; set.Add(j); } }
        var g = set.ToArray(); int n = g.Length;
        // larghezze possibili: quella disponibile lì, la più piccola nei dintorni, e alcune uguali per tutti (per i tratti costanti)
        var common = new List<double> { lo }; double st = StackVariators.Step * Math.Max(1, Math.Ceiling((hi - lo) / StackVariators.Step / 8));
        for (double v = Math.Ceiling(lo / st) * st; v < hi; v += st) common.Add(v);
        common.AddRange(Enumerable.Range(1, Math.Max(0, line.Count - 2)).Where(q => line[q].Y <= line[q - 1].Y && line[q].Y <= line[q + 1].Y).Select(q => line[q].Y).OrderBy(v => v).Take(8));
        var w = new double[n][];
        for (int i = 0; i < n; i++)
        {
            var c = common.Append(cap[g[i]]).ToList();
            // con pochi nodi non ci sono punti in mezzo: anche appena meno di quella disponibile, così basta un raccordo solo
            if (n <= 60) foreach (double less in new[] { 0.01, 0.03, 0.06, 0.1 }) c.Add(cap[g[i]] - less);
            foreach (double r in new[] { 2.5, 5, 10 })
            {
                double m = cap[g[i]];
                for (int j = g[i]; j >= 0 && s[a + g[i]] - s[a + j] <= r; j--) m = Math.Min(m, cap[j]);
                for (int j = g[i]; j < k && s[a + j] - s[a + g[i]] <= r; j++) m = Math.Min(m, cap[j]);
                c.Add(m);
            }
            // al millimetro: così due tratti uguali hanno proprio la stessa larghezza
            w[i] = c.Select(v => Math.Max(lo, Math.Floor(v * 1000 + 1e-6) / 1000)).Where(v => v <= cap[g[i]] + 1e-9).OrderBy(v => v).Aggregate(new List<double>(), (l, v) => { if (l.Count == 0 || v - l[^1] > 1e-9) l.Add(v); return l; }).ToArray();
        }
        var best = new double[n][]; var from = new (int i, int c)[n][];
        for (int i = 0; i < n; i++) { best[i] = Enumerable.Repeat(i == 0 ? 0 : double.MaxValue, w[i].Length).ToArray(); from[i] = new (int, int)[w[i].Length]; }
        // costo = superficie persa: basta contare quella coperta, con il segno meno
        for (int p = 0; p < n - 1; p++)
            for (int c = 0; c < w[p].Length; c++)
            {
                double b0 = best[p][c], w0 = w[p][c]; if (b0 == double.MaxValue) continue;
                double x0 = s[a + g[p]], top = double.MaxValue; int j = g[p];   // top: la pendenza più grande che resta sotto cap fin qui
                for (int q = p + 1; q < n; q++)
                {
                    for (; j < g[q]; j++) { double d = s[a + j + 1] - x0, r = cap[j + 1] + Tol - w0; if (d > 1e-9) top = Math.Min(top, r / d); else if (r < 0) top = double.MinValue; }
                    double dx = s[a + g[q]] - x0; bool ramp = dx >= MinRamp;
                    if (w0 + top * dx < lo - 1e-9) break;   // da qui in poi non si può più arrivare
                    for (int e = 0; e < w[q].Length; e++)
                    {
                        double w1 = w[q][e]; bool flat = Math.Abs(w1 - w0) < 1e-9;
                        if (!flat && !ramp || w1 - w0 > top * dx + 1e-9) continue;
                        double cost = b0 - (w0 + w1) / 2 * dx + (flat ? 0 : WorthVoid);
                        if (cost < best[q][e] - 1e-9) { best[q][e] = cost; from[q][e] = (p, c); }
                    }
                }
            }
        int z = 0; for (int c = 1; c < w[n - 1].Length; c++) if (best[n - 1][c] < best[n - 1][z]) z = c;
        var res = new List<(int j, double w)>();
        for (int i = n - 1, c = z; ;) { res.Add((a + g[i], w[i][c])); if (i == 0) break; (i, c) = from[i][c]; }
        res.Reverse();
        for (int i = res.Count - 2; i > 0; i--) if (res[i - 1].w == res[i].w && res[i + 1].w == res[i].w) res.RemoveAt(i);
        if (res.Count == 2 && res[0].w == res[1].w) res.RemoveAt(1);
        return res;
    }

    /// <summary>
    /// Dalle larghezze ideali del piano a quelle con i variatori. Il cuscinetto riempie quello che resta, nei suoi limiti; se non
    /// basta, lo spazio che manca o avanza resta segnalato.
    /// </summary>
    public static void Apply(StackPlan plan, IReadOnlyList<StackRung> rungs, IReadOnlyList<StackItem> it, IReadOnlyList<int> cushions)
    {
        int n = it.Count, k = rungs.Count; if (k < 2 || cushions.Count == 0 || cushions.Count >= n) return;   // tutti cuscinetti: nessuno ha bisogno di variatori
        var s = rungs.Select(r => r.S).ToList(); var own = Enumerable.Range(0, n).Select(i => Stations(plan, rungs, it, i)).ToArray();
        var isC = new bool[n]; foreach (int i in cushions) isC[i] = true;
        var c = cushions.Select(i => it[i]).ToList(); double cLo = c.Sum(x => x.Soft), cHi = c.Any(x => x.Spreads) ? double.PositiveInfinity : c.Sum(x => x.Hi), others = n - c.Count; var xc = new double[c.Count];
        // quanto ogni elemento può allargarsi o stringersi in più, a spese del cuscinetto
        var up = new double[k]; var down = new double[k];
        for (int j = 0; j < k; j++) { double w = cushions.Sum(i => plan.W[i, j]); up[j] = Math.Max(0, w - cLo) / others; down[j] = Math.Max(0, cHi - w) / others; }
        // con cuscinetti che non possono cedere nulla, pochi variatori non bastano a riempire tutto: meglio un po' di spazio che avanza
        var tight = Enumerable.Range(0, k).Select(j => up[j] * others < 0.1).ToArray();
        var upNew = (double[])up.Clone(); var downNew = (double[])down.Clone();
        double Full(int i, int j) => plan.Cut[i, j] < 1 - 1e-9 ? plan.W[i, j] / (1 - plan.Cut[i, j]) : it[i].W;
        var ideal = Enumerable.Range(0, n).Select(i => Enumerable.Range(0, k).Select(j => Full(i, j)).ToArray()).ToArray();
        var gap0 = (double[])plan.Gap.Clone();

        double best = double.MaxValue; double[,] bw = plan.W; double[] bg = gap0; var bn = new List<(int, double)>?[n];
        for (int round = 0; round < 5; round++)
        {
            var w = new double[n, k]; var gap = new double[k]; var nodes = new List<(int, double)>?[n];
            for (int i = 0; i < n; i++)
            {
                if (isC[i]) continue;
                var all = nodes[i] = new(); var id = ideal[i]; var x = it[i];
                for (int j = 0; j < k; j++)
                {
                    if (plan.Cut[i, j] >= 1) continue;
                    int a = j; while (j + 1 < k && plan.Cut[i, j + 1] < 1) j++;
                    var f = Fit(own[i], a, j, q => id[q], q => Math.Clamp(id[q] - down[q], x.Lo, x.Hi), q => Math.Clamp(id[q] + up[q], x.Lo, x.Hi), q => tight[q] ? 2 : 100, x, round < 2 ? MaxLevels : 2 * MaxLevels);
                    for (int q = a; q <= j; q++) w[i, q] = At(f, own[i], q) * (1 - plan.Cut[i, q]);
                    all.AddRange(f);
                }
            }
            double worst = 0;
            double Extra(int j) => gap[j] > 0 && tight[j] ? 0 : Math.Abs(gap[j]) - Math.Abs(gap0[j]);
            for (int j = 0; j < k; j++)
            {
                double left = rungs[j].W; for (int i = 0; i < n; i++) if (!isC[i]) left -= w[i, j];
                // più cuscinetti si dividono lo spazio in proporzione alle larghezze indicate, ognuno nei suoi limiti
                gap[j] = StackCalc.Fill(left, c, xc); for (int q = 0; q < c.Count; q++) w[cushions[q], j] = xc[q];
                if (Math.Abs(gap[j]) < 1e-9) gap[j] = 0;
                worst = Math.Max(worst, Extra(j));
            }
            if (worst < best - 1e-9) { best = worst; bw = w; bg = gap; bn = nodes; }
            if (worst < 0.004) break;
            // dove i tratti dritti non seguono abbastanza lo stack si riprova lasciando un po' più di margine lì attorno
            for (int j = 0; j < k; j++)
            {
                double more = Extra(j); if (more < 0.004) continue;
                for (int q = j; q >= 0 && s[j] - s[q] <= 1.5; q--) Tight(q);
                for (int q = j + 1; q < k && s[q] - s[j] <= 1.5; q++) Tight(q);
                void Tight(int q) { if (gap[j] < 0) upNew[q] = Math.Min(upNew[q], up[q] - more); else downNew[q] = Math.Min(downNew[q], down[q] - more); }
            }
            Array.Copy(upNew, up, k); Array.Copy(downNew, down, k);
        }
        plan.W = bw; plan.Gap = bg; plan.Nodes = bn;
    }
}
