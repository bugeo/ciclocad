using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Niente cambi repentini di direzione negli elementi di uno stack: cambiano direzione e larghezza tutti sulle stesse traverse (i nodi),
/// distanti almeno <see cref="Element.NodeDist"/>, e tra un nodo e l'altro sono dritti. Dove i bordi dello stack hanno sporgenze più corte gli
/// elementi tagliano dritto stando dentro, e lì accanto al bordo resta un po' di vuoto. Le curve dolci restano curve.
/// </summary>
public static class StackNodes
{
    /// <summary>Distanza minima tra due nodi dell'interasse di un elemento (m), se nello stack non se ne sceglie un'altra (0 = nessun limite).</summary>
    public const double MinDist = 5;
    public const double MaxDist = 100;
    /// <summary>In una curva dolce i vertici possono essere più vicini: ognuno gira meno di così (gradi), sempre dalla stessa parte.</summary>
    public const double ArcTurn = 12;
    /// <summary>Una curva ha almeno tanti vertici in un tratto lungo quanto la distanza minima: con meno è una spezzata.</summary>
    const int ArcPoints = 4;
    const double Tol = 0.003;
    static readonly double[] Insets = { 0, 0.04, 0.12, 0.31, 0.6, 1, 1.6, 2.4, 3.6 };

    /// <summary>Sposta le traverse sui bordi semplificati e segna i nodi. Le traverse restano tante quante prima.</summary>
    public static void Apply(StackLayout lay, double dist)
    {
        var r = lay.Rungs; int k = r.Count; if (k < 2 || dist < 0.1) return;
        var side = new[] { r.Select(q => q.P).ToArray(), r.Select(q => q.Q).ToArray() };
        var cum = side.Select(p => PL.Cumulative(p)).ToArray();
        // prima solo tratti abbastanza lunghi; se così si esce dallo stack (è corto, o gira troppo stretto) valgono anche più corti
        var (kn, arc, off, bad) = Path(r, side, cum, dist, false);
        if (bad) (kn, arc, off, _) = Path(r, side, cum, dist, true);
        Tighten(r, side, kn, arc, off);

        int m = kn.Length; V2 In(int s, int i) { int j = kn[i]; var u = (side[1 - s][j] - side[s][j]).Norm(); return side[s][j] + u * off[s][i]; }
        var p2 = new V2[k]; var q2 = new V2[k]; var w2 = new double[k];
        for (int i = 0; i < m; i++) (p2[kn[i]], q2[kn[i]]) = (In(0, i), In(1, i));
        for (int i = 0; i < m; i++)
        {
            // larghezza vera: perpendicolare ai tratti che si incontrano nel nodo
            int j = kn[i]; var u = q2[j] - p2[j]; double len = u.Len, c = 0; if (len < 1e-9) continue;
            void Dir(int a, int b) { foreach (var x in new[] { p2, q2 }) { var d = x[b] - x[a]; if (d.Len > 0.05) c = Math.Max(c, Math.Abs(V2.Cross(d.Norm(), u)) / len); } }
            if (i > 0 && !arc[i - 1]) Dir(kn[i - 1], j);
            if (i + 1 < m && !arc[i]) Dir(j, kn[i + 1]);
            if (i > 0 && arc[i - 1] || i + 1 < m && arc[i]) c = Math.Max(c, r[j].W / Math.Max(1e-9, V2.Dist(r[j].P, r[j].Q)));
            w2[j] = len * (c > 0 ? c : 1);
        }
        for (int i = 0; i + 1 < m; i++)
            for (int j = kn[i] + 1; j < kn[i + 1]; j++)
            {
                if (arc[i]) { (p2[j], q2[j], w2[j]) = (r[j].P, r[j].Q, r[j].W); continue; }
                double t = At(r, kn[i], kn[i + 1], j); w2[j] = w2[kn[i]] + (w2[kn[i + 1]] - w2[kn[i]]) * t;
                p2[j] = Lerp(p2[kn[i]], p2[kn[i + 1]], t); q2[j] = Lerp(q2[kn[i]], q2[kn[i + 1]], t);
            }
        var res = new List<StackRung>(k); double st = 0;
        for (int j = 0; j < k; j++)
        {
            if (j > 0) st += V2.Dist(Lerp(p2[j - 1], q2[j - 1], 0.5), Lerp(p2[j], q2[j], 0.5));
            res.Add(new StackRung(p2[j], q2[j], w2[j], st));
        }
        lay.Trim = Enumerable.Range(0, k).Max(j => r[j].W - w2[j]);
        lay.Rungs = res;
        // in una curva dolce valgono tutte le traverse
        lay.Knots = Enumerable.Range(0, m).SelectMany(i => i + 1 < m && arc[i] ? Enumerable.Range(kn[i], kn[i + 1] - kn[i]) : new[] { kn[i] }).ToArray();
    }

    internal static V2 Lerp(V2 a, V2 b, double t) => a + (b - a) * t;
    static double At(IReadOnlyList<StackRung> r, int a, int b, int j) { double d = r[b].S - r[a].S; return d < 1e-9 ? 0 : (r[j].S - r[a].S) / d; }

    /// <summary>Di quanto il bordo sta fuori dal segmento A-B (negativo = il segmento esce dallo stack).</summary>
    static double Out(V2 a, V2 n, V2 p, int s) => s == 0 ? V2.Dot(p - a, n) : -V2.Dot(p - a, n);

    /// <summary>I nodi e quanto stanno dentro i bordi: meno vuoto possibile (programmazione dinamica).</summary>
    static (int[] kn, bool[] arc, double[][] off, bool bad) Path(IReadOnlyList<StackRung> r, V2[][] side, double[][] cum, double dist, bool allowShort)
    {
        // un margine: l'interasse di un elemento è più corto dei bordi, all'interno di una curva
        double Want = dist * 1.02 + 0.05, Far = Want * 1.7, cell = Math.Max(0.5, dist / 10);
        int k = r.Count, L = Insets.Length; const double Leave = 10000, Narrow = 200;
        // quanto si può perdere da un lato senza rendere lo stack più stretto del suo punto più stretto lì attorno
        var slack = new double[k];
        for (int j = 0; j < k; j++)
        {
            double low = r[j].W;
            for (int q = j; q >= 0 && r[j].S - r[q].S <= Far; q--) low = Math.Min(low, r[q].W);
            for (int q = j; q < k && r[q].S - r[j].S <= Far; q++) low = Math.Min(low, r[q].W);
            slack[j] = (r[j].W - low) / 2 + 0.01;
        }
        // i vertici dei bordi e punti a passo costante
        bool[][] turn = side.Select(p => Turns(p).Select(t => Math.Abs(t) > 0.05).ToArray()).ToArray();
        var g = new List<int> { 0 };
        for (int j = 1; j < k - 1; j++) if (turn[0][j] || turn[1][j] || r[j].S - r[g[^1]].S >= cell) g.Add(j);
        g.Add(k - 1); int n = g.Count;
        // dove il bordo attorno è dritto non serve starne dentro
        var lev = new int[2, n];
        for (int s = 0; s < 2; s++)
        {
            var at = Enumerable.Range(0, k).Where(j => turn[s][j]).Select(j => cum[s][j]).ToList();
            for (int i = 0; i < n; i++)
            {
                double c = cum[s][g[i]], room = V2.Dist(side[0][g[i]], side[1][g[i]]) * 0.45; int q = at.BinarySearch(c); if (q < 0) q = ~q;
                bool near = q < at.Count && at[q] - c < Far + 1 || q > 0 && c - at[q - 1] < Far + 1;
                lev[s, i] = near ? Math.Max(1, Insets.Count(x => x <= room)) : 1;
            }
        }
        V2 In(int s, int i, int l) { int j = g[i]; return l == 0 ? side[s][j] : side[s][j] + (side[1 - s][j] - side[s][j]).Norm() * Insets[l]; }
        var gentle = side.Select(Turns).ToArray();
        var best = new double[n, L, L]; var from = new (int i, int a, int b, bool arc)[n, L, L];
        for (int i = 0; i < n; i++) for (int a = 0; a < L; a++) for (int b = 0; b < L; b++) best[i, a, b] = i == 0 && a < lev[0, 0] && b < lev[1, 0] ? 0.01 * (a + b) : double.MaxValue;
        var c0 = new double[L, L]; var c1 = new double[L, L]; var tmp = new double[L, L]; var arg = new int[L, L];
        for (int i = 0; i < n; i++)
        {
            bool alive = false; for (int a = 0; a < L; a++) for (int b = 0; b < L; b++) alive |= best[i, a, b] < double.MaxValue;
            if (!alive) continue;
            for (int h = i + 1; h < n; h++)
            {
                double d = Math.Min(cum[0][g[h]] - cum[0][g[i]], cum[1][g[h]] - cum[1][g[i]]);
                if (d > Far && h > i + 1) break;
                double len = 0.0005 * d * d;   // a parità, nodi più fitti: larghezze che seguono meglio
                // nella curva dolce non si perde niente (all'interno può essere più corta); dove è dritto resta un tratto solo
                if (best[i, 0, 0] < double.MaxValue && best[i, 0, 0] + len + 0.02 < best[h, 0, 0] && Math.Max(cum[0][g[h]] - cum[0][g[i]], cum[1][g[h]] - cum[1][g[i]]) >= Want && Arc(g[i], g[h]))
                { best[h, 0, 0] = best[i, 0, 0] + len + 0.02; from[h, 0, 0] = (i, 0, 0, true); }
                if (d < Want && !allowShort) continue;
                Cost(0, i, h, c0); Cost(1, i, h, c1);
                for (int a = 0; a < lev[0, h]; a++)
                    for (int b = 0; b < lev[1, i]; b++)
                    {
                        tmp[a, b] = double.MaxValue;
                        for (int q = 0; q < lev[0, i]; q++) if (best[i, q, b] < double.MaxValue && best[i, q, b] + c0[q, a] is var x && x < tmp[a, b]) { tmp[a, b] = x; arg[a, b] = q; }
                    }
                for (int a = 0; a < lev[0, h]; a++)
                    for (int b = 0; b < lev[1, h]; b++)
                        for (int q = 0; q < lev[1, i]; q++)
                            if (tmp[a, q] < double.MaxValue && tmp[a, q] + c1[q, b] + len is var x && x < best[h, a, b]) { best[h, a, b] = x; from[h, a, b] = (i, arg[a, q], q, false); }
            }
        }
        var (ea, eb, min) = (0, 0, double.MaxValue);
        for (int a = 0; a < L; a++) for (int b = 0; b < L; b++) if (best[n - 1, a, b] < min) (ea, eb, min) = (a, b, best[n - 1, a, b]);
        if (min == double.MaxValue) return (new[] { 0, k - 1 }, new[] { false }, new[] { new double[2], new double[2] }, true);
        var kn = new List<int>(); var arc = new List<bool>(); var o0 = new List<double>(); var o1 = new List<double>();
        for (var (i, a, b) = (n - 1, ea, eb); ;)
        {
            kn.Add(g[i]); o0.Add(Insets[a]); o1.Add(Insets[b]); if (i == 0) break;
            var f = from[i, a, b]; arc.Add(f.arc); (i, a, b) = (f.i, f.a, f.b);
        }
        kn.Reverse(); arc.Reverse(); o0.Reverse(); o1.Reverse();
        var off = new[] { o0.ToArray(), o1.ToArray() }; bool bad = false;
        for (int i = 0; i + 1 < kn.Count; i++) if (!arc[i]) for (int s = 0; s < 2; s++) bad |= !Inside(r, side, kn[i], kn[i + 1], off[s][i], off[s][i + 1], s, 0.02);
        return (kn.ToArray(), arc.ToArray(), off, bad);

        // superficie persa lungo un bordo per ogni coppia di rientri; uscire dallo stack costa moltissimo
        void Cost(int s, int i, int h, double[,] c)
        {
            for (int a = 0; a < lev[s, i]; a++)
                for (int b = 0; b < lev[s, h]; b++)
                {
                    V2 A = In(s, i, a), B = In(s, h, b); var d = B - A; double len = d.Len, sum = 0;
                    if (len < Want - 0.05) sum = allowShort ? 200 + 200 * (Want - len) : 1e6;
                    if (len > 1e-6)
                    {
                        var nrm = d.Norm().LeftNormal; double prev = Insets[a];
                        for (int j = g[i] + 1; j <= g[h]; j++)
                        {
                            double t = j == g[h] ? Insets[b] : Out(A, nrm, side[s][j], s), ds = cum[s][j] - cum[s][j - 1];
                            sum += (Math.Max(0, t) + Math.Max(0, prev)) / 2 * ds + Narrow * Math.Max(0, t - slack[j]) * (ds + 0.05); prev = t;
                            if (t < -Tol) sum += Leave * -t * (ds + 0.05);
                        }
                    }
                    c[a, b] = sum;
                }
        }

        // tra le traverse a e b lo stack è una curva dolce (lo spigolo di un ventaglio che comincia o finisce lì è il nodo stesso)
        bool Arc(int a, int b)
        {
            int most = 0;
            for (int s = 0; s < 2; s++)
            {
                double sg = 0, last = -1; int many = 0;
                for (int j = a + 1; j < b; j++) { double t = gentle[s][j]; if (Math.Abs(t) < 0.05 || cum[s][j] - cum[s][a] < 1e-3 || cum[s][b] - cum[s][j] < 1e-3) continue; if (Math.Abs(t) > ArcTurn || sg * t < 0) return false; sg = t; if (cum[s][j] - last > 1e-3) many++; last = cum[s][j]; }
                most = Math.Max(most, many);
            }
            return most >= ArcPoints;
        }
    }

    /// <summary>Di quanti gradi gira la linea in ogni punto (i punti ripetuti contano una volta sola).</summary>
    static double[] Turns(V2[] p)
    {
        var res = new double[p.Length]; V2? d0 = null; int at = 0;
        for (int j = 1; j < p.Length; j++)
        {
            var d = p[j] - p[at]; if (d.Len < 1e-3) continue;
            // un vertice ripetuto (traverse a ventaglio) gira su ognuna delle sue traverse
            if (d0 is { } o) { double t = Math.Atan2(V2.Cross(o, d), V2.Dot(o, d)) * 180 / Math.PI; for (int q = at; q < j; q++) res[q] = t; }
            d0 = d; at = j;
        }
        return res;
    }

    static bool Inside(IReadOnlyList<StackRung> r, V2[][] side, int a, int b, double oa, double ob, int s, double tol)
    {
        V2 In(int j, double o) => side[s][j] + (side[1 - s][j] - side[s][j]).Norm() * o;
        V2 A = In(a, oa), d = In(b, ob) - A; if (d.Len < 1e-6) return true; var n = d.Norm().LeftNormal;
        for (int j = a + 1; j < b; j++) if (Out(A, n, side[s][j], s) < -tol) return false;
        return true;
    }

    /// <summary>I rientri calcolati sono a scatti: ognuno torna verso il bordo finché i due tratti accanto restano dentro lo stack.</summary>
    static void Tighten(IReadOnlyList<StackRung> r, V2[][] side, int[] kn, bool[] arc, double[][] off)
    {
        for (int s = 0; s < 2; s++)
            for (int round = 0; round < 4; round++)
                for (int i = 0; i < kn.Length; i++)
                {
                    if (off[s][i] <= 0) continue;
                    bool Ok(double x) => (i == 0 || arc[i - 1] || Inside(r, side, kn[i - 1], kn[i], off[s][i - 1], x, s, Tol))
                        && (i + 1 == kn.Length || arc[i] || Inside(r, side, kn[i], kn[i + 1], x, off[s][i + 1], s, Tol));
                    if (!Ok(off[s][i])) continue;
                    if (Ok(0)) { off[s][i] = 0; continue; }
                    double lo = 0, hi = off[s][i]; for (int q = 0; q < 14; q++) { double c = (lo + hi) / 2; if (Ok(c)) hi = c; else lo = c; }
                    off[s][i] = hi;
                }
    }

    /// <summary>Lo stack visto solo nei suoi nodi: qui si calcolano le larghezze.</summary>
    internal static StackLayout Coarse(StackLayout lay) => new() { Rungs = lay.Knots!.Select(j => lay.Rungs[j]).ToList(), Length = lay.Length, WMin = lay.WMin, WMax = lay.WMax };

    /// <summary>Le larghezze calcolate nei nodi, riportate su tutte le traverse.</summary>
    internal static StackPlan Spread(StackPlan p, StackLayout lay)
    {
        var kn = lay.Knots!; var r = lay.Rungs; int k = r.Count, n = p.W.GetLength(0);
        var seg = new (int i, double t)[k];
        for (int i = 0; i + 1 < kn.Length; i++) for (int j = kn[i]; j <= kn[i + 1]; j++) seg[j] = (i, j == kn[i + 1] ? 1 : At(r, kn[i], kn[i + 1], j));
        double Mix(double a, double b, double t) => t <= 0 ? a : t >= 1 ? b : a + (b - a) * t;
        double[] Line(double[] v) => seg.Select(q => Mix(v[q.i], v[q.i + 1], q.t)).ToArray();
        double[,]? Grid(double[,]? v)
        {
            if (v == null) return null;
            var o = new double[n, k]; for (int i = 0; i < n; i++) for (int j = 0; j < k; j++) o[i, j] = Mix(v[i, seg[j].i], v[i, seg[j].i + 1], seg[j].t);
            return o;
        }
        return new StackPlan
        {
            W = Grid(p.W)!, Cut = Grid(p.Cut)!, Gap = Line(p.Gap), Range = p.Range, Bends = p.Bends, PadL = Grid(p.PadL), PadR = Grid(p.PadR),
            Nodes = p.Nodes.Select(l => l?.Select(q => (kn[q.j], q.w)).ToList()).ToArray(), Nominal = p.Nominal.ToDictionary(q => q.Key, q => Line(q.Value))
        };
    }

    /// <summary>Un bordo calcolato sulle traverse: tra due nodi è dritto.</summary>
    internal static void Straighten(StackLayout lay, List<V2> pts)
    {
        if (lay.Knots is not { } kn) return;
        for (int i = 0; i + 1 < kn.Length; i++)
            for (int j = kn[i] + 1; j < kn[i + 1]; j++) pts[j] = Lerp(pts[kn[i]], pts[kn[i + 1]], At(lay.Rungs, kn[i], kn[i + 1], j));
    }
}
