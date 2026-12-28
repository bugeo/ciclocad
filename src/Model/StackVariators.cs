namespace CicloCAD.Model;

/// <summary>
/// Stack con uno o più cuscinetti: gli altri elementi sono tracciati regolari. Dove devono cambiare larghezza lo fanno con pochi
/// variatori di sezione (tratti a larghezza costante e raccordi), e il cuscinetto prende quello che resta.
/// </summary>
public static class StackVariators
{
    /// <summary>Le larghezze dei tratti costanti sono multipli di questo passo (m), oltre a quella indicata e ai limiti dei delta.</summary>
    public const double Step = 0.05;
    /// <summary>Un variatore in più si mette solo se avvicina l'elemento alla larghezza ideale di almeno questa superficie (m²).</summary>
    public const double Worth = 4.0;
    /// <summary>Raccordo: lungo di norma almeno tante volte il cambio di larghezza (più corto solo dove la strada si stringe di colpo).</summary>
    public const double Taper = 5;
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

    /// <summary>I punti (progressiva, larghezza) come variatori, a partire dalla larghezza indicata.</summary>
    public static List<SectionVariator> ToVariators(IEnumerable<(double t, double w)> nodes, double width)
    {
        var res = new List<SectionVariator>(); double t0 = 0, w0 = width; bool first = true;
        foreach (var (t, w) in nodes)
        {
            // già all'inizio una larghezza diversa da quella indicata: variatore senza raccordo
            if (Math.Abs(w - w0) > 1e-6) res.Add(new SectionVariator { T1 = first ? 0 : t0, T2 = first ? 0 : t, Delta = Math.Round(w - w0, 4) });
            t0 = t; w0 = w; first = false;
        }
        return res;
    }

    /// <summary>
    /// Dalle larghezze ideali del piano a quelle con i variatori. Il cuscinetto riempie quello che resta, nei suoi limiti; se non
    /// basta, lo spazio che manca o avanza resta segnalato.
    /// </summary>
    public static void Apply(StackPlan plan, IReadOnlyList<StackRung> rungs, IReadOnlyList<StackItem> it, IReadOnlyList<int> cushions)
    {
        int n = it.Count, k = rungs.Count; if (k < 2 || cushions.Count == 0 || cushions.Count >= n) return;   // tutti cuscinetti: nessuno ha bisogno di variatori
        var s = rungs.Select(r => r.S).ToList();
        var isC = new bool[n]; foreach (int i in cushions) isC[i] = true;
        var c = cushions.Select(i => it[i]).ToList(); double cLo = c.Sum(x => x.Soft), cHi = c.Sum(x => x.Hi), others = n - c.Count; var xc = new double[c.Count];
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
                    var f = Fit(s, a, j, q => id[q], q => Math.Clamp(id[q] - down[q], x.Lo, x.Hi), q => Math.Clamp(id[q] + up[q], x.Lo, x.Hi), q => tight[q] ? 2 : 100, x, round < 2 ? MaxLevels : 2 * MaxLevels);
                    for (int q = a; q <= j; q++) w[i, q] = At(f, s, q) * (1 - plan.Cut[i, q]);
                    all.AddRange(f);
                }
            }
            double worst = 0;
            double Extra(int j) => gap[j] > 0 && tight[j] ? 0 : Math.Abs(gap[j]) - Math.Abs(gap0[j]);
            for (int j = 0; j < k; j++)
            {
                double left = rungs[j].W; for (int i = 0; i < n; i++) if (!isC[i]) left -= w[i, j];
                // più cuscinetti si dividono lo spazio in proporzione alle larghezze indicate, ognuno nei suoi limiti
                gap[j] = StackCalc.Solve(left, c, xc); for (int q = 0; q < c.Count; q++) w[cushions[q], j] = xc[q];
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
