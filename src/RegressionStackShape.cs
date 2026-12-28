using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove dello stack: larghezze esatte all'inizio e alla fine, elementi dritti.</summary>
public static partial class Regression
{
    static void RunStackShape(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        string F(double v) => v.ToString("0.00");
        (Editor ed, Element s) Make((double, double)[] right, (double, double)[] left)
        {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; ed.StartTwoLines(ElementType.Stack);
            foreach (var l in new[] { right, left }) { foreach (var (x, y) in l) ed.TraceClick(new V2(x, y), 0.01); ed.TraceFinish(); }
            return (ed, ed.Project.Elements.Last());
        }
        List<Element> Fill(Editor ed, Element s, params Editor.StackRow[] rows) { ed.ApplyStackRows(s, rows, true); return StackCalc.Items(ed.Project, s); }
        Editor.StackRow Row(ElementType t, double w, bool cus = false, double? a = null, double? b = null, bool dritto = false, bool opt = false) => new(0, t, w, null, null, opt, cus, a, b, dritto);
        double WAt(Element s, Element e, int j) => s.Stack!.Plan!.Shown(Idx(s, e), j);
        int Idx(Element s, Element e) => e.StackSide >= 0 ? e.StackIndex : s.Stack!.Plan!.W.GetLength(0) - 1 - e.StackIndex;
        // riempie lo stack, e quanto i bordi si scostano da una retta
        void Full(Element s, List<Element> ks, string what)
        {
            var sg = Project.ToNts(s.Polygon)!; NetTopologySuite.Geometries.Geometry? un = null; double sum = 0; bool valid = true;
            foreach (var e in ks.SelectMany(e => (e.Parts ?? new()).Prepend(e))) { var g = Project.ToNts(e.Polygon); if (g is not { IsValid: true }) { valid = false; continue; } sum += g.Area; un = un == null ? g : un.Union(g); }
            double miss = sg.Difference(un!).Area, over = sum - un!.Area, tol = 0.004 * s.Metrics.Length + 0.05;
            Ok(valid && miss < tol && over < tol && s.Stack!.Issues.Count == 0, $"{what}: pieno (scoperto {F(miss)}, sovrapposto {F(over)}, validi {valid}, avvisi {s.Stack!.Issues.Count})");
        }
        double Bow(List<V2> l) => l.Max(q => PL.Project(new List<V2> { l[0], l[^1] }, q).Distance);
        var straight = (new[] { (0.0, 0.0), (80.0, 0.0) }, new[] { (0.0, 12.0), (80.0, 12.0) });
        // facciate irregolari
        var wobbly = (new[] { (0.0, 0.0), (15.0, 0.8), (30.0, -0.5), (48.0, 0.9), (60.0, 0.0), (80.0, 0.5) }, new[] { (0.0, 12.0), (20.0, 11.0), (35.0, 12.5), (50.0, 11.2), (80.0, 12.3) });
        run("stack: estremità", () =>
        {
            log("stack: estremità");
            foreach (var (shape, nome) in new[] { (straight, "dritto"), (wobbly, "irregolare") })
            {
                var (ed, s) = Make(shape.Item1, shape.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true, 1.6), Row(ElementType.Corsia, 3), Row(ElementType.Corsia, 3, false, 3.5, 2.8), Row(ElementType.Marciapiede, 2, true, null, 3));
                int z = s.Stack!.Rungs.Count - 1;
                Ok(Math.Abs(WAt(s, k[0], 0) - 1.6) < 1e-6 && Math.Abs(WAt(s, k[2], 0) - 3.5) < 1e-6 && Math.Abs(WAt(s, k[2], z) - 2.8) < 1e-6 && Math.Abs(WAt(s, k[3], z) - 3) < 1e-6,
                    $"{nome}: inizio {string.Join(" ", k.Select(e => F(WAt(s, e, 0))))} · metà {string.Join(" ", k.Select(e => F(WAt(s, e, z / 2))))} · fine {string.Join(" ", k.Select(e => F(WAt(s, e, z))))}");
                Ok(Math.Abs(WAt(s, k[1], z / 2) - 3) < 1e-6 && Math.Abs(WAt(s, k[2], z / 2) - 3) < 1e-6 && !k[1].IsIrregular && !k[2].IsIrregular && k[2].Variators.Count == 3, $"{nome}: le corsie restano regolari, variatori {string.Join(" ", k[2].Variators.Select(v => $"{F(v.T1)}-{F(v.T2)}:{F(v.Delta)}"))}");
                Full(s, k, nome);
                string js = ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data!); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                Ok(k.All(e => Math.Abs(p2.Find(e.Id)!.Metrics.Area - e.Metrics.Area) < 0.05) && js.Contains("WidthStart") == true, $"{nome}: riaperto uguale");
                double a0 = k[0].Metrics.Area; ed.Selected = s; ed.ReverseSelected();
                Ok(k[0].WidthEnd == 1.6 && Math.Abs(k[0].Metrics.Area - a0) < 0.3, $"{nome}: invertito lo stack, le estremità restano dove sono ({F(a0)} → {F(k[0].Metrics.Area)})");
            }
            {
                var (ed, s) = Make(straight.Item1, straight.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2, false, 1.6, 1.6), Row(ElementType.Corsia, 8));
                Ok(Math.Abs(WAt(s, k[0], 0) - 1.6) < 1e-6 && !k[0].IsIrregular, $"senza cuscinetti: {string.Join(" ", k.Select(e => $"{F(WAt(s, e, 0))}…{F(WAt(s, e, 30))}"))}"); Full(s, k, "senza cuscinetti");
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2, false, 2), Row(ElementType.Corsia, 8, false, 8));
                Ok(s.Stack!.Issues.Count == 1 && s.Stack.Issues[0].Gap > 1.99, "tutte le larghezze volute e non bastano: segnalato " + Editor.StackProblem(s));
                ed.Selected = k[0]; ed.SetSelectedEnds(4, null); Ok(s.Stack!.Issues.Count == 0 && k[0].WidthStart == 4, "corretto dal riquadro dell'elemento");
            }
        });
        run("stack: dritto", () =>
        {
            log("stack: dritto");
            {
                var (ed, s) = Make(wobbly.Item1, wobbly.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true, 2.6), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Marciapiede, 2, true));
                Ok(k[1].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[1].Outer) < 0.01 && Bow(k[2].Inner) < 0.01 && Bow(k[2].Outer) < 0.01, $"due corsie dritte tra due marciapiedi cuscinetto: scarto {F(Bow(k[1].Inner))} {F(Bow(k[2].Inner))}, marciapiedi {F(k[0].Metrics.WMin)}-{F(k[0].Metrics.WMax)} {F(k[3].Metrics.WMin)}-{F(k[3].Metrics.WMax)}");
                Ok(Math.Abs(WAt(s, k[0], 0) - 2.6) < 0.005 && !k[1].IsIrregular && k[1].Variators.Count == 0 && Math.Abs(k[1].Metrics.WMax - 3) < 1e-6, "il marciapiede parte da 2,60 e la corsia è larga 3 dappertutto"); Full(s, k, "dritte");
                ed.Selected = k[0]; ed.SetSelectedEnds(1.6, null); Ok(k[1].StackBends is 1 or 2 && Math.Abs(WAt(s, k[0], 0) - 1.6) < 0.005, $"partendo da 1,60 il marciapiede scenderebbe sotto il minimo: {k[1].StackBends} pieghe"); Full(s, k, "con una piega");
                ed.Selected = k[1]; ed.SetSelectedStraight(false); ed.Selected = k[2]; ed.SetSelectedStraight(false); Ok(Bow(k[1].Inner) > 0.05, "tolto «dritto» torna a seguire i vicini");
                ed.SetSelectedStraight(true); ed.SetSelectedCushion(true); Ok(!k[2].Straight, "cuscinetto e dritto si escludono");
            }
            {
                var (ed, s) = Make(wobbly.Item1, wobbly.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2), Row(ElementType.Carreggiata, 6, dritto: true), Row(ElementType.Parcheggio, 2));
                Ok(k[1].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[1].Outer) < 0.01 && k[0].IsIrregular && k[2].IsIrregular, "senza cuscinetti si adattano gli altri"); Full(s, k, "senza cuscinetti");
                (ed, s) = Make(wobbly.Item1, wobbly.Item2.Select(q => (q.Item1, q.Item2 + 3)).ToArray());
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Ciclabile, 2.5), Row(ElementType.Corsia, 2.8, dritto: true), Row(ElementType.Marciapiede, 2, true));
                Ok(k[1].StackBends == 0 && k[3].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[3].Outer) < 0.01, $"due dritti staccati: ciclabile in mezzo {F(k[2].Metrics.WMin)}-{F(k[2].Metrics.WMax)}"); Full(s, k, "due dritti staccati");
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Parcheggio, 2, dritto: true, opt: true), Row(ElementType.Marciapiede, 4, true));
                Ok(k[1].StackBends == 0 && Bow(k[1].Inner) < 0.01, "con un opzionale dritto accanto"); Full(s, k, "con un opzionale dritto accanto");
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2) with { Minus = 0, Plus = 0 }, Row(ElementType.Carreggiata, 6, dritto: true), Row(ElementType.Marciapiede, 2) with { Minus = 0, Plus = 0 });
                Ok(k[1].StackBends != 0, "marciapiedi bloccati: la carreggiata non può stare dritta"); Full(s, k, "marciapiedi bloccati");
                k = Fill(ed, s, Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Marciapiede, 2, true)); Full(s, k, "dritto contro il bordo: non può");
                Ok(k[0].StackBends != 0, $"dritto contro un bordo irregolare: {k[0].StackBends} pieghe");
            }
            {
                // strada in curva: una linea sola non ci sta, poche pieghe sì
                var c = Enumerable.Range(0, 31).Select(i => i * 3.0 * Math.PI / 180).ToList();
                var (ed, s) = Make(c.Select(a => (60 * Math.Sin(a), -60 * Math.Cos(a))).ToArray(), c.Select(a => (48 * Math.Sin(a), -48 * Math.Cos(a))).ToArray());
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Carreggiata, 7, dritto: true), Row(ElementType.Marciapiede, 2, true));
                Ok(k[1].StackBends is > 0 and < 12, $"in curva: {k[1].StackBends} pieghe"); Full(s, k, "in curva"); log($"  curva in {sw.ElapsedMilliseconds} ms");
                ed.Selected = s; ed.SplitStack(s); Ok(ed.Project.Elements.Count == 3 && ed.Project.Elements.All(e => e.Error == null && !e.Straight), "scomposto");
            }
        });
    }
}
