using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove dello stack: elementi dritti.</summary>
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
        Editor.StackRow Row(ElementType t, double w, bool cus = false, bool dritto = false, bool opt = false) => new(0, t, w, null, null, opt, cus, dritto);
        // riempie lo stack, e quanto i bordi si scostano da una retta
        void Full(Element s, List<Element> ks, string what)
        {
            var sg = Project.ToNts(s.Polygon)!; NetTopologySuite.Geometries.Geometry? un = null; double sum = 0; bool valid = true;
            foreach (var e in ks.SelectMany(e => (e.Parts ?? new()).Prepend(e))) { var g = Project.ToNts(e.Polygon); if (g is not { IsValid: true }) { valid = false; continue; } sum += g.Area; un = un == null ? g : NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Union(new[] { un, g }); valid &= !e.IsIrregular && e.Variators.All(v => Math.Abs(v.T2 - v.T1) >= 5 - 1e-9); }
            double miss = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(sg, un!, NetTopologySuite.Operation.Overlay.SpatialFunction.Difference).Area, over = sum - un!.Area, tol = 0.004 * s.Metrics.Length + 0.05;
            Ok(valid && miss < 0.25 * s.Metrics.Length && over < tol && s.Stack!.Issues.Count == 0, $"{what}: pieno (scoperto {F(miss)}, sovrapposto {F(over)}, validi {valid}, avvisi {s.Stack!.Issues.Count})");
        }
        double Bow(List<V2> l) => l.Max(q => PL.Project(new List<V2> { l[0], l[^1] }, q).Distance);
        // facciate irregolari
        var wobbly = (new[] { (0.0, 0.0), (15.0, 0.8), (30.0, -0.5), (48.0, 0.9), (60.0, 0.0), (80.0, 0.5) }, new[] { (0.0, 12.0), (20.0, 11.0), (35.0, 12.5), (50.0, 11.2), (80.0, 12.3) });
        run("stack: dritto", () =>
        {
            log("stack: dritto");
            {
                var (ed, s) = Make(wobbly.Item1, wobbly.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.Marciapiede, 2, true));
                Ok(k[1].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[1].Outer) < 0.01 && Bow(k[2].Inner) < 0.01 && Bow(k[2].Outer) < 0.01, $"due corsie dritte tra due marciapiedi cuscinetto: scarto {F(Bow(k[1].Inner))} {F(Bow(k[2].Inner))}, marciapiedi {F(k[0].Metrics.WMin)}-{F(k[0].Metrics.WMax)} {F(k[3].Metrics.WMin)}-{F(k[3].Metrics.WMax)}");
                Ok(!k[1].IsIrregular && k[1].Variators.Count == 0 && Math.Abs(k[1].Metrics.WMax - 3) < 1e-6, "la corsia dritta è larga 3 dappertutto"); Full(s, k, "dritte");
                ed.Selected = k[1]; ed.SetSelectedStraight(false); ed.Selected = k[2]; ed.SetSelectedStraight(false); Ok(Bow(k[1].Inner) > 0.05, "tolto «dritto» torna a seguire i vicini");
                ed.SetSelectedStraight(true); ed.SetSelectedCushion(true); Ok(!k[2].Straight, "cuscinetto e dritto si escludono");
            }
            {
                var (ed, s) = Make(wobbly.Item1, wobbly.Item2);
                var k = Fill(ed, s, Row(ElementType.Marciapiede, 2), Row(ElementType.Carreggiata, 6, dritto: true), Row(ElementType.ParcheggioInLinea, 2));
                Ok(k[1].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[1].Outer) < 0.01 && k[0].Variators.Count > 0 && k[2].Variators.Count > 0, "senza cuscinetti si adattano gli altri"); Full(s, k, "senza cuscinetti");
                (ed, s) = Make(wobbly.Item1, wobbly.Item2.Select(q => (q.Item1, q.Item2 + 3)).ToArray());
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.CiclabileBidirezionale, 2.5), Row(ElementType.Corsia, 2.8, dritto: true), Row(ElementType.Marciapiede, 2, true));
                Ok(k[1].StackBends == 0 && k[3].StackBends == 0 && Bow(k[1].Inner) < 0.01 && Bow(k[3].Outer) < 0.01, $"due dritti staccati: ciclabile in mezzo {F(k[2].Metrics.WMin)}-{F(k[2].Metrics.WMax)}"); Full(s, k, "due dritti staccati");
                k = Fill(ed, s, Row(ElementType.Marciapiede, 2, true), Row(ElementType.Corsia, 3, dritto: true), Row(ElementType.ParcheggioInLinea, 2, dritto: true, opt: true), Row(ElementType.Marciapiede, 4, true));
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
