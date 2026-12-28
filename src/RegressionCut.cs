using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove del taglio di un tracciato irregolare.</summary>
public static partial class Regression
{
    static void RunCutIrregular(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        string F(double v) => v.ToString("0.000");
        Element Irr(Editor ed, (double, double)[] r, (double, double)[] l)
        {
            ed.StartTwoLines(ElementType.Aiuola);
            foreach (var s in new[] { r, l }) { foreach (var (x, y) in s) ed.TraceClick(new V2(x, y), 0.01); ed.TraceFinish(); }
            return ed.Project.Elements.Last();
        }
        run("taglio irregolare", () =>
        {
            log("taglio irregolare");
            void Cut(string what, Action<Editor, Element>? before, V2 a, V2 b, bool flipLeft = false)
            {
                var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; var p = ed.Project;
                var left = new[] { (0.0, 4.0), (20.0, 6.0), (50.0, 5.0), (80.0, 9.0) }; if (flipLeft) Array.Reverse(left);
                var e = Irr(ed, new[] { (0.0, 0.0), (30.0, -2.0), (80.0, 0.0) }, left); before?.Invoke(ed, e); p.Regenerate();
                int n = p.Elements.Count; var poly = Project.ToNts(e.Polygon)!; var first = e.Inner[0];
                ed.Selected = e; ed.StartCut(); ed.CutClick(a); ed.CutClick(b);
                var c = ed.Selected!; string js = ProjectFile.ToJson("x.ciclo", p, ed.Data!);
                Ok(p.Elements.Count == n + 1 && c != e && new[] { e, c }.All(x => x is { Error: null, TwoLines: true, Mode: ElementMode.Fill }), $"{what}: due tracciati irregolari");
                if (c == e || c.Error != null) return;
                var g1 = Project.ToNts(e.Polygon)!; var g2 = Project.ToNts(c.Polygon)!;
                double diff = g1.Union(g2).SymmetricDifference(poly).Area, over = g1.Intersection(g2).Area;
                Ok(g1.IsValid && g2.IsValid && diff < 0.02 && over < 0.02, $"{what}: stessa forma, scarto {F(diff)} sovrapposto {F(over)}");
                Ok(V2.Dist(e.Inner[0], first) < 0.001 && V2.Dist(e.Inner[^1], c.Inner[0]) < 0.01 && V2.Dist(e.Outer[^1], c.Outer[0]) < 0.01, $"{what}: stesso verso, i due pezzi si toccano");
                Ok(p.Edges.Count(q => q.Owner == e.Id) == 2 && p.Edges.Count(q => q.Owner == c.Id) == 2 && p.Edges.All(q => q.Owner < 0 || p.Find(q.Owner) != null), $"{what}: due linee per pezzo");
                var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                Ok(p.Elements.All(x => Math.Abs(p2.Find(x.Id)!.Metrics.Area - x.Metrics.Area) < 0.01), $"{what}: riaperto uguale");
                ed.GroupSel.Clear(); ed.GroupSel.Add(e); ed.GroupSel.Add(c); ed.StartJoin();
                ed.JoinClick((e.Inner[^1] + e.Outer[^1]) * 0.5, 0.1); ed.JoinClick((c.Inner[0] + c.Outer[0]) * 0.5, 0.1);
                Ok(p.Elements.Count == n && Project.ToNts(e.Polygon)!.SymmetricDifference(poly).Area < 0.05, $"{what}: «Unisci» lo riporta com'era");
            }
            var u = new V2(40, -5); var d = new V2(42, 12);
            Cut("dritto", null, u, d); Cut("dal basso all'alto", null, d, u); Cut("linee in versi opposti", null, u, d, true);
            Cut("invertito", (ed, e) => { ed.Selected = e; ed.ReverseSelected(); }, u, d);
            Cut("con una curva", (ed, e) => { var an = ed.Project.FindEdge(e.Base.Id)!.Anchors!; an[1].Curve = true; an[1].Hx = 8; an[1].Hy = 1; }, u, d);
            Cut("convertito da regolare", (ed, e) =>
            {
                ed.Project.Elements.Remove(e); ed.Project.Edges.RemoveAll(x => x.Owner == e.Id); e.Id = ed.Project.NextId++;
                ed.Project.Elements.Add(e); var r = new RoadEdge(); foreach (var q in new[] { new List<V2> { new(0, 0), new(80, 0) }, new() { new(0, 5), new(80, 5) } }) { r = ed.Project.AddEdge("x"); r.Owner = e.Id; r.Points = q; if (q[0].Y == 0) e.Base = new EdgeRef(EdgeKind.Road, r.Id); else e.Other = new EdgeRef(EdgeKind.Road, r.Id); }
            }, u, d);
            {
                var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
                var e = Irr(ed, new[] { (0.0, 0.0), (80.0, 0.0) }, new[] { (0.0, 4.0), (80.0, 5.0) });
                ed.Selected = e; ed.StartCut(); ed.CutClick(new V2(40, -5)); ed.CutClick(new V2(40, 2));
                Ok(ed.Project.Elements.Count == 1 && e.TwoLines && ed.Message.Contains("tutti e due i bordi"), "taglio a metà: non succede niente e lo dice");
            }
        });
    }
}
