using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove dello stack: distanza minima tra i nodi degli elementi.</summary>
public static partial class Regression
{
    static void RunStackNodes(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        string F(double v) => v.ToString("0.00");
        (Editor ed, Element s) Make((double, double)[] right, (double, double)[] left, params ElementType[] types)
        {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; ed.StartTwoLines(ElementType.Stack);
            foreach (var l in new[] { right, left }) { foreach (var (x, y) in l) ed.TraceClick(new V2(x, y), 0.01); ed.TraceFinish(); }
            var s = ed.Project.Elements.Last();
            ed.ApplyStackRows(s, types.Select(t => new Editor.StackRow(0, t, Element.DefaultWidth(t), null, null, false, t == ElementType.Marciapiede)).ToList(), true); return (ed, s);
        }
        // i nodi: punti dove uno dei due bordi dell'elemento gira di più di mezzo grado, portati sull'interasse; quelli di fronte contano uno
        double Closest(Element e)
        {
            var st = new List<double>(); var mid = new List<V2>();
            foreach (var l in new[] { e.Inner, e.Outer })
                for (int i = 1; i + 1 < l.Count; i++)
                {
                    var (a, b) = (l[i] - l[i - 1], l[i + 1] - l[i]); if (Math.Abs(Math.Atan2(V2.Cross(a, b), V2.Dot(a, b))) * 180 / Math.PI < 0.5) continue;
                    var other = ReferenceEquals(l, e.Inner) ? e.Outer : e.Inner; var q = PL.Project(other, l[i]); st.Add(PL.Project(e.Inner, (l[i] + q.Point) * 0.5).Station);
                }
            st.Sort(); double min = double.MaxValue; double first = double.NaN;
            foreach (double t in st) { if (double.IsNaN(first)) { first = t; continue; } if (t - first < 0.9) continue; min = Math.Min(min, t - first); first = t; }
            return min;
        }
        // superficie degli elementi fuori dallo stack e sovrapposta tra loro, e quanta ne resta vuota
        (double outside, double over, double free) Areas(Editor ed, Element s)
        {
            var sg = Project.ToNts(s.Polygon)!; double sum = 0, outside = 0; NetTopologySuite.Geometries.Geometry? un = null;
            foreach (var e in StackCalc.Items(ed.Project, s)) { var g = Project.ToNts(e.Polygon)!.Buffer(0); sum += g.Area; outside += g.Difference(sg).Area; un = un == null ? g : un.Union(g); }
            return (outside, sum - un!.Area, sg.Area - un.Area);
        }
        var types = new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Corsia, ElementType.Marciapiede };
        run("stack: distanza minima tra i nodi", () =>
        {
            log("stack: distanza minima tra i nodi");
            // facciate con sporgenze di mezzo metro lunghe 1-2 m
            var right = new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 0.5), (12.0, 0.5), (12.0, 0.0), (25.0, 0.0), (26.0, 0.6), (27.0, 0.0), (60.0, 0.0) };
            var left = new[] { (0.0, 11.0), (18.0, 11.0), (18.5, 10.4), (20.0, 10.4), (20.5, 11.0), (40.0, 11.0), (40.0, 11.8), (41.5, 11.8), (41.5, 11.0), (60.0, 11.0) };
            var (ed, s) = Make(right, left, types); var ks = StackCalc.Items(ed.Project, s);
            void Check(double d, string what)
            {
                double c = ks.Min(Closest); var (o, v, f) = Areas(ed, s);
                Ok(c >= d * 0.97 && o < 0.1 && v < 0.1 && s.Stack!.Issues.Count == 0 && ks.All(e => e.Variators.All(q => Math.Abs(q.T2 - q.T1) >= 5 - 1e-9)), $"{what}: nodi ad almeno {F(c)} m, vuoto {F(f)} m², fuori {F(o)}, sovrapposti {F(v)}, bordo fino a {F(s.Stack!.Trim)}");
            }
            Ok(s.NodeDist == 5, "di partenza 5 m"); Check(5, "5 m");
            Ok(!ProjectFile.ToJson("x", ed.Project, ed.Data).Contains("\"distanza_nodi\""), "5 m non si scrive nel file");
            var rows = ks.Select(e => new Editor.StackRow(e.Id, e.Type, e.Width, e.DeltaMinus, e.DeltaPlus, e.Optional, e.Cushion)).ToList();
            foreach (double d in new[] { 3.0, 8, 15 }) { ed.ApplyStackRows(s, rows, true, null, d); Check(d, $"{d} m"); }
            var p2 = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("x", ed.Project, ed.Data)), new V2(0, 0)); p2.Regenerate();
            Ok(p2.Find(s.Id)!.NodeDist == 15 && ks.All(e => Math.Abs(p2.Find(e.Id)!.Metrics.Area - e.Metrics.Area) < 0.01), "salvato e riaperto uguale");
            ed.ApplyStackRows(s, rows, true, null, 0); Ok(s.Stack!.Knots == null && ks.Min(Closest) < 3, $"0 = nessun limite: nodi a {F(ks.Min(Closest))} m");
            // bordi a caso, con vertici fitti
            var rnd = new Random(5); double worst = 9, fuori = 0, sopra = 0, ms = 0; int bad = 0;
            for (int n = 0; n < 40; n++)
            {
                (double, double)[] Rough(double y) { var l = new List<(double, double)>(); double x = 0; while (x < 70) { l.Add((x, y + rnd.NextDouble() * 0.7 + 4 * Math.Sin(x / 25))); x += 0.7 + rnd.NextDouble() * 6; } l.Add((70, y + 4 * Math.Sin(2.8))); return l.ToArray(); }
                var sw = System.Diagnostics.Stopwatch.StartNew(); var (e2, s2) = Make(Rough(0), Rough(12), types); ms = Math.Max(ms, sw.Elapsed.TotalMilliseconds);
                var k2 = StackCalc.Items(e2.Project, s2); var (o, v, _) = Areas(e2, s2); fuori = Math.Max(fuori, o); sopra = Math.Max(sopra, v);
                double c = k2.Min(Closest); worst = Math.Min(worst, c); if (c < 4.8 || k2.Any(e => e.Error != null)) bad++;
            }
            Ok(bad == 0 && fuori < 0.3 && sopra < 0.3, $"40 stack a caso: nodi ad almeno {F(worst)} m, fuori {F(fuori)}, sovrapposti {F(sopra)}, al massimo {ms:0} ms");
        });
    }
}
