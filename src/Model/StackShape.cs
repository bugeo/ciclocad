using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Stack: larghezze esatte volute all'inizio e alla fine, ed elementi che devono restare dritti. Parte dal piano già calcolato e lo
/// corregge: a ogni traversa la somma resta quella di prima, quindi non si aprono vuoti.
/// </summary>
public static class StackShape
{
    const double MinRamp = 2;

    public static void Apply(StackPlan plan, StackLayout lay, IReadOnlyList<StackItem> it)
    {
        var r = lay.Rungs; int n = it.Count, k = r.Count; if (k < 2) return;
        var lo = new double[n, k]; var hi = new double[n, k];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < k; j++)
            {
                double w = plan.W[i, j];
                (lo[i, j], hi[i, j]) = plan.Cut[i, j] > 0 ? (w, w) : (Math.Min(it[i].Soft, w), Math.Max(it[i].Hi, w));
            }
        Steady(plan, it);
        End(plan, lay, it, lo, hi, true); End(plan, lay, it, lo, hi, false);
        if (it.Any(q => q.Straight)) Straighten(plan, lay, it, lo, hi);
        // un regolare che ha dovuto cambiare larghezza senza variatori segue i vicini
        for (int i = 0; i < n; i++)
            if (plan.Nodes[i] is { Count: > 0 } nd && !it[i].Straight)
            {
                var s = r.Select(q => q.S).ToList();
                for (int j = 0; j < k; j++) if (plan.Cut[i, j] <= 0 && Math.Abs(StackVariators.At(nd, s, j) - plan.W[i, j]) > 0.003) { plan.Nodes[i] = null; break; }
            }
    }

    /// <summary>Chi ha la stessa larghezza dappertutto è regolare anche senza cuscinetti: i suoi cambi alle estremità sono variatori.</summary>
    static void Steady(StackPlan plan, IReadOnlyList<StackItem> it)
    {
        int n = it.Count, k = plan.Gap.Length;
        if (plan.Nodes.Length != n) plan.Nodes = new List<(int, double)>?[n];
        for (int i = 0; i < n; i++)
            if (plan.Nodes[i] == null && !it[i].Cushion && Enumerable.Range(0, k).All(j => plan.Cut[i, j] <= 0 && Math.Abs(plan.W[i, j] - plan.W[i, 0]) < 0.001))
                plan.Nodes[i] = new() { (0, plan.W[i, 0]) };
    }

    /// <summary>
    /// Larghezze che sommate danno total, partendo da quelle volute e restando nei limiti: la differenza la prendono prima i
    /// cuscinetti, poi gli altri. Restituisce quello che avanza (&gt; 0) o manca (&lt; 0).
    /// </summary>
    static double Settle(double total, double[] x, IReadOnlyList<int> idx, Func<int, double> lo, Func<int, double> hi, IReadOnlyList<StackItem> it)
    {
        double rest = total;
        foreach (int i in idx) { x[i] = Math.Clamp(x[i], lo(i), hi(i)); rest -= x[i]; }
        foreach (bool cushion in new[] { true, false })
        {
            var g = idx.Where(i => it[i].Cushion == cushion).ToList();
            if (g.Count == 0 || Math.Abs(rest) < 1e-9) continue;
            var free = rest > 0 ? g.Where(i => double.IsInfinity(hi(i))).ToList() : new();
            if (free.Count > 0)
            {
                double sum = free.Sum(i => it[i].W);
                foreach (int i in free) x[i] += rest * it[i].W / sum;
                return 0;
            }
            double room = g.Sum(i => rest > 0 ? hi(i) - x[i] : x[i] - lo(i)); if (room < 1e-9) continue;
            double q = Math.Min(1, Math.Abs(rest) / room) * Math.Sign(rest), used = 0;
            foreach (int i in g) { double d = q * (rest > 0 ? hi(i) - x[i] : x[i] - lo(i)); x[i] += d; used += d; }
            rest -= used;
        }
        return Math.Abs(rest) < 1e-9 ? 0 : rest;
    }

    /// <summary>
    /// Un'estremità con le larghezze volute: chi non ne ha una prende il resto (prima i cuscinetti). Il cambio si esaurisce
    /// verso l'interno con un raccordo, lungo quanto quelli dei variatori.
    /// </summary>
    static void End(StackPlan plan, StackLayout lay, IReadOnlyList<StackItem> it, double[,] lo, double[,] hi, bool start)
    {
        var r = lay.Rungs; int n = it.Count, k = r.Count, e = start ? 0 : k - 1;
        double? Want(int i) => plan.Cut[i, e] > 0 ? null : start ? it[i].Start : it[i].End;
        var set = Enumerable.Range(0, n).Where(i => Want(i) != null).ToList(); if (set.Count == 0) return;
        var x = Enumerable.Range(0, n).Select(i => Want(i) ?? plan.W[i, e]).ToArray();
        Settle(r[e].W - set.Sum(i => x[i]), x, Enumerable.Range(0, n).Except(set).ToList(), i => lo[i, e], i => hi[i, e], it);
        var d = Enumerable.Range(0, n).Select(i => x[i] - plan.W[i, e]).ToArray();

        // l'altra estremità ha diritto alla sua metà
        bool both = it.Any(q => (start ? q.End : q.Start) != null);
        double len = Math.Min(Math.Max(MinRamp, StackVariators.Taper * d.Max(Math.Abs)), lay.Length * (both ? 0.5 : 1));
        double At(int j) => start ? r[j].S : lay.Length - r[j].S;
        int step = start ? 1 : -1, f = e; while (f + step >= 0 && f + step < k && At(f) < len - 1e-9) f += step;
        if (f == e) f = e + step;
        len = At(f);
        double Fade(int j) => len < 1e-9 ? j == e ? 1 : 0 : Math.Max(0, 1 - At(j) / len);
        for (int j = e; j != f + step && j >= 0 && j < k; j += step)
        {
            double q = Fade(j); if (q <= 0) continue;
            var w = Enumerable.Range(0, n).Select(i => plan.Cut[i, j] > 0 ? plan.W[i, j] : plan.W[i, j] + d[i] * q).ToArray();
            for (int i = 0; i < n; i++) if (plan.Cut[i, j] <= 0) { lo[i, j] = Math.Min(lo[i, j], x[i]); hi[i, j] = Math.Max(hi[i, j], x[i]); }
            if (j == e) foreach (int i in set) lo[i, j] = hi[i, j] = x[i];
            plan.Gap[j] = Settle(r[j].W, w, Enumerable.Range(0, n).ToList(), i => lo[i, j], i => hi[i, j], it);
            if (Math.Abs(plan.Gap[j]) < 1e-6) plan.Gap[j] = 0;
            for (int i = 0; i < n; i++) plan.W[i, j] = w[i];
        }
        var s = r.Select(q => q.S).ToList();
        for (int i = 0; i < n; i++)
        {
            if (plan.Nodes[i] is not { Count: > 0 } nd || Math.Abs(d[i]) < 1e-6) continue;
            var at = nd.Select(q => q.j).Append(e).Append(f).Distinct().OrderBy(j => j).ToList();
            plan.Nodes[i] = at.Select(j => (j, Math.Round(StackVariators.At(nd, s, j) + d[i] * Fade(j), 4))).ToList();
        }
    }

    // ───────────── elementi dritti ─────────────

    /// <summary>
    /// Ogni gruppo di elementi dritti vicini diventa una linea sola, da un capo all'altro dello stack, se lo spazio lo permette; se no
    /// una spezzata con meno pieghe possibile. Si adattano gli altri: prima i cuscinetti, poi (se serve) chi ha margine nei delta.
    /// </summary>
    static void Straighten(StackPlan plan, StackLayout lay, IReadOnlyList<StackItem> it, double[,] lo, double[,] hi)
    {
        var r = lay.Rungs; int n = it.Count, k = r.Count;
        var ok = Enumerable.Range(0, k).Select(j => Math.Abs(plan.Gap[j]) < 0.005 && r[j].W > 0.05 && V2.Dist(r[j].P, r[j].Q) > 0.05).ToArray();
        var nominal = (double[,])plan.W.Clone();
        plan.Bends = Enumerable.Repeat(-1, n).ToArray();
        for (int i = 0; i < n; i++) if (it[i].Straight) plan.Nominal[i] = Enumerable.Range(0, k).Select(j => nominal[i, j]).ToArray();
        var edge = new double[k];   // dove finisce, da sinistra, quello che è già sistemato
        int from = 0;
        for (int a = 0; a < n; a++)
        {
            if (!it[a].Straight) continue;
            int b = a; while (b + 1 < n && it[b + 1].Straight) b++;
            var left = Enumerable.Range(from, a - from).ToList(); var right = Enumerable.Range(b + 1, n - b - 1).ToList();
            // il punto del gruppo che corre dritto: il centro del più largo che c'è dappertutto; per un opzionale il bordo più esterno
            int anchor = Enumerable.Range(a, b - a + 1).Where(i => !it[i].Opt).OrderByDescending(i => it[i].W).Append(-1).First();
            double Wide(int j) { double w = 0; for (int i = a; i <= b; i++) w += nominal[i, j]; return w; }
            double Ref(int j)
            {
                if (anchor < 0) return a + b < n ? 0 : Wide(j);
                double w = nominal[anchor, j] / 2; for (int i = a; i < anchor; i++) w += nominal[i, j]; return w;
            }
            // dove può stare: con gli altri regolari fermi (solo i cuscinetti si adattano) oppure nei limiti di tutti
            (double lo, double hi) Room(int j, bool all)
            {
                double ll = 0, lh = 0, rl = 0, rh = 0;
                foreach (int i in left) { bool f = all || it[i].Cushion; ll += f ? lo[i, j] : nominal[i, j]; lh += f ? hi[i, j] : nominal[i, j]; }
                foreach (int i in right) { bool f = !it[i].Straight && (all || it[i].Cushion); rl += f ? lo[i, j] : nominal[i, j]; rh += f ? hi[i, j] : nominal[i, j]; }
                double w = Wide(j), end = r[j].W;
                return (Math.Max(edge[j] + ll, end - w - rh), Math.Min(edge[j] + lh, end - w - rl));
            }
            var wish = new double[k]; for (int j = 0; j < k; j++) { double p = edge[j]; foreach (int i in left) p += nominal[i, j]; wish[j] = p; }
            List<Gate>? Gates(bool all)
            {
                var g = new List<Gate>();
                for (int j = 0; j < k; j++)
                {
                    if (!ok[j] || Wide(j) < 1e-6) continue;
                    var (p, q) = Room(j, all); if (p > q + 0.002) return null;
                    if (p > q) p = q = (p + q) / 2;
                    double f = Ref(j); V2 X(double t) => r[j].P + (r[j].Q - r[j].P) * ((t + f) / r[j].W);
                    g.Add(new Gate(j, X(p), X(q), X(Math.Clamp(wish[j], p, q))));
                }
                return g.Count >= 2 ? g : null;
            }
            var g0 = Gates(false); var g1 = Gates(true);
            var line = Line(g0) ?? Line(g1);
            if (line == null)
            {
                var p0 = Path(g0); var p1 = Path(g1);
                line = p0 == null || p1 != null && p1.Count - 2 < (p0.Count - 2) / 2.0 ? p1 : p0;
            }
            if (line != null) for (int i = a; i <= b; i++) plan.Bends[i] = line.Count - 2;

            int seg = 0;
            for (int j = 0; j < k; j++)
            {
                double start = wish[j], scale = 1, wide = Wide(j);
                if (line != null && ok[j])
                {
                    while (seg < line.Count - 2 && line[seg + 1].j < j) seg++;
                    V2 A = line[seg].p, u = (line[seg + 1].p - A).Norm(), v = r[j].Q - r[j].P;
                    double cr = V2.Cross(u, v), sin = Math.Abs(cr) / v.Len;
                    if (sin > 0.3)
                    {
                        // larghezza misurata sulla traversa: un poco di più se la linea non le è perpendicolare
                        scale = r[j].W / v.Len / sin;
                        start = V2.Cross(A - r[j].P, u) / V2.Cross(v, u) * r[j].W - Ref(j) * scale;
                    }
                }
                var (p, q) = Room(j, true); double extra = wide * (scale - 1); q -= Math.Max(0, extra);
                if (!ok[j] || p > q + 0.01) { start = wish[j]; scale = 1; } else start = Math.Clamp(start, Math.Min(p, q), Math.Max(p, q));
                var x = Enumerable.Range(0, n).Select(i => plan.W[i, j]).ToArray();
                if (ok[j] && left.Count > 0) start += -Settle(start - edge[j], x, left, i => lo[i, j], i => hi[i, j], it);
                else if (left.Count == 0) start = edge[j];
                foreach (int i in left) plan.W[i, j] = x[i];
                double e = start;
                for (int i = a; i <= b; i++) { plan.W[i, j] = nominal[i, j] * scale; e += plan.W[i, j]; }
                edge[j] = e;
            }
            from = b + 1; a = b;
        }
        // dopo l'ultimo: gli altri prendono quello che resta
        var tail = Enumerable.Range(from, n - from).ToList(); int last = from - 1;
        for (int j = 0; j < k; j++)
        {
            if (!ok[j]) { for (int i = 0; i < n; i++) plan.W[i, j] = nominal[i, j]; continue; }
            var x = Enumerable.Range(0, n).Select(i => plan.W[i, j]).ToArray();
            double rest = Settle(r[j].W - edge[j], x, tail, i => lo[i, j], i => hi[i, j], it);
            foreach (int i in tail) plan.W[i, j] = x[i];
            plan.W[last, j] = Math.Max(0, plan.W[last, j] + rest);   // pochi millimetri
        }
    }

    /// <summary>Passaggio su una traversa: tra L (a sinistra) e R, di preferenza in C.</summary>
    readonly record struct Gate(int J, V2 L, V2 R, V2 C);

    /// <summary>La retta che passa in tutti i passaggi e si scosta meno dalla posizione preferita; null se non c'è.</summary>
    static List<(int j, V2 p)>? Line(List<Gate>? g)
    {
        if (g == null) return null;
        var o = g[0].C; var u = (g[^1].C - o).Norm(); if (u.Len < 0.5) return null; var v = u.LeftNormal;
        double X(V2 p) => V2.Dot(p - o, u); double Y(V2 p) => V2.Dot(p - o, v);
        int k = g.Count; var xl = new double[k]; var yl = new double[k]; var xr = new double[k]; var yr = new double[k]; var xc = new double[k]; var yc = new double[k];
        for (int i = 0; i < k; i++)
        {
            (xl[i], yl[i], xr[i], yr[i], xc[i], yc[i]) = (X(g[i].L), Y(g[i].L), X(g[i].R), Y(g[i].R), X(g[i].C), Y(g[i].C));
            if (yl[i] < yr[i] - 1e-6) return null;   // lo stack gira troppo per una retta
        }
        // retta y = m·x + b: sotto tutti i punti di sinistra e sopra tutti quelli di destra
        double Up(double m) { double b = double.MaxValue; for (int i = 0; i < k; i++) b = Math.Min(b, yl[i] - m * xl[i]); return b; }
        double Dn(double m) { double b = double.MinValue; for (int i = 0; i < k; i++) b = Math.Max(b, yr[i] - m * xr[i]); return b; }
        double Seek(Func<double, double> f, double a, double b) { for (int q = 0; q < 90; q++) { double c = a + (b - a) / 3, d = b - (b - a) / 3; if (f(c) <= f(d)) b = d; else a = c; } return (a + b) / 2; }
        double top = Seek(m => Dn(m) - Up(m), -2, 2), room = Up(top) - Dn(top);
        if (room < -0.004) return null;
        double tol = Math.Min(0, room) - 1e-7;
        double Bound(double far) { double a = top, b = far; for (int q = 0; q < 60; q++) { double c = (a + b) / 2; if (Up(c) - Dn(c) >= tol) a = c; else b = c; } return a; }
        double Best(double m)
        {
            double sum = 0, len = 0; for (int i = 0; i < k; i++) { double w = Step(i); sum += w * (yc[i] - m * xc[i]); len += w; }
            double b0 = Dn(m), b1 = Up(m); return b0 > b1 ? (b0 + b1) / 2 : Math.Clamp(sum / Math.Max(1e-9, len), b0, b1);
        }
        double Step(int i) => 1e-6 + (i > 0 ? Math.Abs(xc[i] - xc[i - 1]) : 0);
        double Cost(double m) { double b = Best(m), c = 0; for (int i = 0; i < k; i++) { double e = m * xc[i] + b - yc[i]; c += Step(i) * e * e; } return c; }
        double mm = Seek(Cost, Bound(-2), Bound(2)), bb = Best(mm);
        V2 At(double x) => o + u * x + v * (mm * x + bb);
        return new() { (g[0].J, At(xc[0])), (g[^1].J, At(xc[^1])) };
    }

    /// <summary>La spezzata con meno vertici che passa in tutti i passaggi (vertici sulle traverse); null se non c'è.</summary>
    static List<(int j, V2 p)>? Path(List<Gate>? g)
    {
        if (g == null) return null;
        int k = g.Count, every = Math.Max(1, k / 80); const int C = 5;
        V2 P(int i, int c) => c == 0 ? g[i].C : g[i].L + (g[i].R - g[i].L) * ((2 * c - 1) / 8.0);
        bool Node(int i) => i % every == 0 || i == k - 1;
        var links = new int[k, C]; var off = new double[k, C]; var prev = new (int i, int c)[k, C];
        for (int i = 1; i < k; i++) for (int c = 0; c < C; c++) links[i, c] = int.MaxValue;
        for (int c = 0; c < C; c++) off[0, c] = V2.Dist(P(0, c), g[0].C);
        for (int i = 0; i < k - 1; i++)
        {
            if (!Node(i)) continue;
            for (int c = 0; c < C; c++)
            {
                if (links[i, c] == int.MaxValue) continue;
                var o = P(i, c); V2? l = null, rr = null;
                for (int q = i + 1; q < k; q++)
                {
                    if (Node(q))
                        for (int d = 0; d < C; d++)
                        {
                            var t = P(q, d) - o; if (t.Len < 0.2 || l is { } l0 && V2.Cross(l0, t) > 1e-6 || rr is { } r0 && V2.Cross(r0, t) < -1e-6) continue;
                            double f = off[i, c] + V2.Dist(P(q, d), g[q].C);
                            if (links[i, c] + 1 < links[q, d] || links[i, c] + 1 == links[q, d] && f < off[q, d]) { links[q, d] = links[i, c] + 1; off[q, d] = f; prev[q, d] = (i, c); }
                        }
                    // il cono delle direzioni che passano in tutte le traverse fin qui
                    var a = g[q].L - o; var b = g[q].R - o;
                    if (a.Len > 1e-3 && (l is not { } l1 || V2.Cross(l1, a) < 0)) l = a;
                    if (b.Len > 1e-3 && (rr is not { } r1 || V2.Cross(r1, b) > 0)) rr = b;
                    if (l is { } l2 && rr is { } r2 && V2.Cross(r2, l2) < -1e-6) break;
                }
            }
        }
        int e = Enumerable.Range(0, C).OrderBy(c => links[k - 1, c]).ThenBy(c => off[k - 1, c]).First(); if (links[k - 1, e] == int.MaxValue) return null;
        var res = new List<(int, V2)>();
        for (var (i, c) = (k - 1, e); ;) { res.Add((g[i].J, P(i, c))); if (i == 0) break; (i, c) = prev[i, c]; }
        res.Reverse(); return res;
    }
}
