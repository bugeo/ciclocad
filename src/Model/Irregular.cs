using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>Un tratto di bordo in cui l'elemento è più stretto del minimo.</summary>
public record NarrowRun(List<V2> Line, double Length);

/// <summary>Controllo della larghezza minima: il punto più stretto (i due punti sui bordi) e i tratti sotto il minimo.</summary>
public record WidthCheck(double Min, double Narrowest, V2 A, V2 B, List<NarrowRun> Right, List<NarrowRun> Left)
{
    public bool Ok => !StackCalc.Below(Narrowest, Min) && Narrowest > 0;
    /// <summary>Metri sotto il minimo, lungo il bordo dove sono di più.</summary>
    public double BadLength => Math.Max(Right.Sum(r => r.Length), Left.Sum(r => r.Length));
}

/// <summary>Tracciati irregolari: linea mediana e larghezza minima garantita.</summary>
public partial class Element
{
    /// <summary>Tracciato irregolare: larghezza minima da rispettare (m). null = quella del tipo, 0 = nessun controllo.</summary>
    public double? MinWidthSet { get; set; }
    /// <summary>La larghezza minima si imposta qui (nello stack ci sono i minimi per tipo e i delta).</summary>
    public bool HasMinWidth => Mode == ElementMode.Fill && !InStack && !IsStack;
    bool TwoSides => Error == null && Inner.Count >= 2 && Outer.Count >= 2;

    List<V2>? _median, _medIn, _medOut;
    /// <summary>Linea mediana: in ogni punto alla stessa distanza dai due bordi. Nulla se non è un tracciato irregolare.</summary>
    public List<V2>? Median
    {
        get
        {
            if (!IsIrregular || IsStack || !TwoSides) return null;
            if (_median == null || !Inner.SequenceEqual(_medIn!) || !Outer.SequenceEqual(_medOut!))
            {
                _medIn = Inner.ToList(); _medOut = Outer.ToList();
                _median = MedianOf(Inner, Outer);
            }
            return _median;
        }
    }

    WidthCheck? _check; List<V2>? _chkIn, _chkOut;
    /// <summary>Controlla la larghezza minima. Nullo se non c'è un minimo da rispettare.</summary>
    public WidthCheck? CheckWidth(double? min)
    {
        if (!HasMinWidth || !TwoSides || min is not > 0) return null;
        if (_check == null || _check.Min != min || !Inner.SequenceEqual(_chkIn!) || !Outer.SequenceEqual(_chkOut!))
        {
            _chkIn = Inner.ToList(); _chkOut = Outer.ToList();
            _check = Check(Inner, Outer, min.Value);
        }
        return _check;
    }

    static WidthCheck Check(List<V2> a, List<V2> b, double min)
    {
        double best = double.MaxValue; V2 pa = a[0], pb = b[0];
        List<NarrowRun> Side(List<V2> p, List<V2> q, bool first)
        {
            var runs = new List<NarrowRun>(); List<V2>? cur = null;
            double lq = PL.Length(q), l = PL.Length(p), step = Math.Max(0.1, l / 4000);
            void Close() { if (cur is { Count: >= 2 }) runs.Add(new(PL.Simplify(cur, 0.005), PL.Length(cur))); cur = null; }
            var st = PL.Cumulative(p).ToList(); for (double s = step; s < l; s += step) st.Add(s);
            st.Sort();
            foreach (double s in st)
            {
                var v = PL.PointAt(p, s); var pr = PL.Project(q, v);
                // oltre la fine dell'altro bordo non c'è una larghezza da misurare
                bool past = s > 1e-6 && s < l - 1e-6 && (pr.Station < 1e-6 || pr.Station > lq - 1e-6);
                if (past) { Close(); continue; }
                if (pr.Distance < best - 1e-9) { best = pr.Distance; (pa, pb) = first ? (v, pr.Point) : (pr.Point, v); }
                if (pr.Distance < min - 0.005) (cur ??= new()).Add(v); else Close();
            }
            Close();
            return runs;
        }
        var r = Side(a, b, true); var f = Side(b, a, false);
        return new(min, best, pa, pb, r, f);
    }

    /// <summary>Accoppia i punti dei due bordi andando avanti su tutti e due insieme, poi porta ogni punto di mezzo alla stessa distanza dai due.</summary>
    static List<V2> MedianOf(List<V2> a, List<V2> b)
    {
        double la = PL.Length(a), lb = PL.Length(b);
        int n = (int)Math.Clamp(Math.Max(la, lb) / 0.5, 8, 300);
        V2[] Pts(List<V2> p, double l) => Enumerable.Range(0, n + 1).Select(i => PL.PointAt(p, l * i / n)).ToArray();
        var pa = Pts(a, la); var pb = Pts(b, lb);
        var c = new double[n + 1, n + 1];
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= n; j++)
            {
                var d = pa[i] - pb[j];
                double w = i == 0 && j == 0 ? 0 : Math.Min(i > 0 && j > 0 ? c[i - 1, j - 1] : double.MaxValue, Math.Min(i > 0 ? c[i - 1, j] : double.MaxValue, j > 0 ? c[i, j - 1] : double.MaxValue));
                c[i, j] = w + V2.Dot(d, d);
            }
        var res = new List<V2>();
        for (int i = n, j = n; ;)
        {
            var m = (pa[i] + pb[j]) * 0.5;
            if (i > 0 && j > 0 && (i < n || j < n))   // i due capi restano a metà della testata
                for (int k = 0; k < 4; k++)
                {
                    var qa = PL.Project(a, m); var qb = PL.Project(b, m); var u = qb.Point - qa.Point; double l = V2.Dist(qa.Point, qb.Point);
                    if (l < 1e-6 || Math.Abs(qb.Distance - qa.Distance) < 0.002) break;
                    m += u * ((qb.Distance - qa.Distance) / 2 / l);
                }
            res.Add(m);
            if (i == 0 && j == 0) break;
            double dg = i > 0 && j > 0 ? c[i - 1, j - 1] : double.MaxValue, up = i > 0 ? c[i - 1, j] : double.MaxValue, lf = j > 0 ? c[i, j - 1] : double.MaxValue;
            if (dg <= up && dg <= lf) { i--; j--; } else if (up <= lf) i--; else j--;
        }
        res.Reverse();
        // via i passetti all'indietro dove più punti finiscono quasi nello stesso posto
        var o = new List<V2> { res[0] };
        for (int k = 1; k < res.Count - 1; k++)
        {
            if (V2.Dist(o[^1], res[k]) < 0.05 || V2.Dot(res[k] - o[^1], res[k + 1] - res[k - 1]) <= 0) continue;
            o.Add(res[k]);
        }
        o.Add(res[^1]);
        return PL.Simplify(o, 0.01);
    }
}

public partial class Project
{
    /// <summary>Larghezza minima da rispettare: quella scritta nell'elemento, altrimenti quella del suo tipo. null = nessun controllo.</summary>
    public double? MinWidthOf(Element e)
    {
        if (e.MinWidthSet is { } v) return v > 0 ? v : null;
        return TypeMinWidth(e);
    }
    /// <summary>Minimo del tipo (con i cambiamenti fatti in «Ottimizza»); null per i tipi senza un minimo.</summary>
    public double? TypeMinWidth(Element e) => Element.MinWidth(e.Type) != null || StackMins.ContainsKey(e.Type) ? StackMin(e) : null;
    public WidthCheck? CheckWidth(Element e) => e.CheckWidth(MinWidthOf(e));
}

public partial class Editor
{
    /// <summary>Larghezza minima del tracciato irregolare selezionato (null = quella del tipo, 0 = nessun controllo).</summary>
    public void SetSelectedMinWidth(double? w)
    {
        if (Selected is not { HasMinWidth: true } e || e.MinWidthSet == w) return;
        e.MinWidthSet = w;
        NotifyAll();
    }
}
