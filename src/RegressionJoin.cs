using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove di «Unisci».</summary>
public static partial class Regression
{
    static void RunJoin(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        string F(double v) => v.ToString("0.000");
        Editor New() => new() { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
        Element Track(Editor ed, ElementType t, double w, int side, params (double x, double y)[] p)
        {
            ed.StartDrawElement(t, true);
            ed.TraceClick(new V2(p[0].x, p[0].y), 0.01); ed.TraceClick(new V2(p[1].x, p[1].y), 0.01);
            foreach (var q in p.Skip(2)) ed.ExtendClick(new V2(q.x, q.y), 0.01);
            ed.FinishExtend();
            var e = ed.Project.Elements.Last(); ed.Selected = e; ed.SetSelectedWidth(w); return e;
        }
        Element Irr(Editor ed, ElementType t, (double, double)[] r, (double, double)[] l)
        {
            ed.StartTwoLines(t);
            foreach (var s in new[] { r, l }) { foreach (var (x, y) in s) ed.TraceClick(new V2(x, y), 0.01); ed.TraceFinish(); }
            return ed.Project.Elements.Last();
        }
        V2 Mid(Element e, int end) { var (a, b) = Editor.FaceOf(e, end); return (a + b) * 0.5; }
        void Pick(Editor ed, Element a, Element b) { ed.Selected = null; ed.GroupSel.Clear(); ed.GroupSel.Add(a); ed.GroupSel.Add(b); }
        void Join(Editor ed, Element a, int ea, Element b, int eb) { Pick(ed, a, b); ed.StartJoin(); ed.JoinClick(Mid(a, ea), 0.5); ed.JoinClick(Mid(b, eb), 0.5); }
        void Check(Editor ed, Element e, double area, string what)
        {
            var p = ed.Project; var js = ProjectFile.ToJson("x.ciclo", p, ed.Data!);
            var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
            var g = Project.ToNts(e.Polygon);
            Ok(e.Error == null && g is { IsValid: true } && Math.Abs(e.Metrics.Area - area) < 0.02 * area, $"{what}: area {F(e.Metrics.Area)} (attesa circa {F(area)}), lungo {F(PL.Length(e.Guide))}, variatori {string.Join(" ", e.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)}:{F(v.Delta)}"))}");
            Ok(p2.Find(e.Id) is { } r && Math.Abs(r.Metrics.Area - e.Metrics.Area) < 0.01 && p.Edges.All(q => q.Owner < 0 || p.Find(q.Owner) != null), $"{what}: riaperto uguale, nessuna linea orfana");
        }
        run("unisci", () =>
        {
            log("unisci");
            foreach (int ea in new[] { 0, 1 }) foreach (int eb in new[] { 0, 1 })
            {
                var ed = New();
                // a va verso il vuoto tra i due se ea = 1, b parte da lì se eb = 0
                var a = ea == 1 ? Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)) : Track(ed, ElementType.Corsia, 3, 0, (30, 0), (0, 0));
                var b = eb == 0 ? Track(ed, ElementType.Corsia, 4, 0, (40, 0), (60, 0), (80, 10)) : Track(ed, ElementType.Corsia, 4, 0, (80, 10), (60, 0), (40, 0));
                var dir = a.Guide[^1] - a.Guide[0]; string name = a.Name;
                Join(ed, a, ea, b, eb);
                Ok(ed.Project.Elements.Count == 1 && ed.Selected == a && a.Name == name && ed.Mode == Mode.Idle && V2.Dot(a.Guide[^1] - a.Guide[0], dir) > 0, $"facce {ea}-{eb}: un solo elemento, nome e verso del primo");
                Ok(a.Variators.Count == 1 && Math.Abs(Math.Abs(a.Variators[0].Delta) - 1) < 1e-6 && Math.Abs(a.Variators[0].T2 - a.Variators[0].T1 - 10) < 0.05, "variatore di 1 m lungo tutto il raccordo di 10 m");
                Check(ed, a, 90 + 35 + 4 * (20 + Math.Sqrt(500)), $"facce {ea}-{eb}");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.Corsia, 3, 0, (40, 5), (80, 5));
                Join(ed, a, 1, b, 0); Ok(a.Variators.Count == 0, "stessa larghezza: nessun variatore"); Check(ed, a, 3 * (70 + Math.Sqrt(125)), "stessa larghezza");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.Corsia, 4, 0, (30, 0), (80, 0));
                Join(ed, a, 1, b, 0); Ok(a.Variators is [{ Delta: 1 } v] && Math.Abs(v.T1 - 30) < 0.05 && Math.Abs(v.T2 - 35) < 0.05, "facce a contatto: il variatore occupa i primi 5 m del secondo"); Check(ed, a, 90 + 17.5 + 180, "facce a contatto");
                ed.Selected = a; ed.SetSelectedWidth(3.5); Ok(Math.Abs(a.WidthAt(60) - 4.5) < 0.001 && ed.CanAddVariator, "larghezza ancora modificabile");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.Corsia, 3, 0, (30, 0), (80, 0));
                Join(ed, a, 1, b, 0); Ok(a.Variators.Count == 0, "a contatto e larghi uguale: nessun variatore"); Check(ed, a, 240, "a contatto e larghi uguale");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.Corsia, 3.5, 0, (25, 0.2), (80, 0.2));
                Join(ed, a, 1, b, 0); Check(ed, a, 90 + 50 * 3.5 - 1, "un po' sovrapposti");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (50, 0)); var b = Track(ed, ElementType.Corsia, 4, 0, (60, 0), (100, 0));
                a.Variators.Add(new SectionVariator { T1 = 10, T2 = 20, Delta = 0.5 }); b.Variators.Add(new SectionVariator { T1 = 30, T2 = 20, Delta = -1 }); ed.Project.Regenerate();
                double area = a.Metrics.Area + b.Metrics.Area; double wa = a.WidthAt(50), wb = b.WidthAt(0);
                Join(ed, a, 1, b, 0); Ok(a.Variators.Count == 3 && Math.Abs(a.WidthAt(0) - 3) < 0.001 && Math.Abs(a.WidthAt(100) - 4) < 0.001 && Math.Abs(a.WidthAt(61) - 3) < 0.01, "i variatori che c'erano restano al loro posto"); Check(ed, a, area + 10 * (wa + wb) / 2, "con altri variatori");
            }
            {
                var ed = New(); var a = Irr(ed, ElementType.Aiuola, new[] { (0.0, 0.0), (30.0, 0.0) }, new[] { (0.0, 3.0), (15.0, 4.0), (30.0, 3.0) });
                var b = Irr(ed, ElementType.Aiuola, new[] { (80.0, 0.0), (40.0, 0.0) }, new[] { (80.0, 6.0), (40.0, 5.0) });
                double sum = a.Metrics.Area + b.Metrics.Area + 40; Join(ed, a, 1, b, 1);
                Ok(ed.Project.Elements.Count == 1 && a.TwoLines && a.Variators.Count == 0, "due irregolari: irregolare, senza variatore"); Check(ed, a, sum, "due irregolari");
            }
            {
                var ed = New(); var a = Irr(ed, ElementType.Aiuola, new[] { (0.0, 0.0), (30.0, 0.0) }, new[] { (0.0, 3.0), (30.0, 3.0) });
                var b = Irr(ed, ElementType.Aiuola, new[] { (30.0, 0.0), (80.0, 0.0) }, new[] { (30.0, 3.0), (80.0, 5.0) });
                double sum = a.Metrics.Area + b.Metrics.Area; Join(ed, a, 1, b, 0); Check(ed, a, sum, "irregolari a contatto");
            }
            {
                var ed = New(); var a = Irr(ed, ElementType.Corsia, new[] { (0.0, 0.0), (30.0, 0.0) }, new[] { (0.0, 3.0), (30.0, 3.0) }); var b = Track(ed, ElementType.Corsia, 3, 0, (40, 0), (80, 0));
                Pick(ed, a, b); Ok(ed.CanJoinSel && ed.JoinBlocker() is { } w && w.Contains(b.Name) && w.Contains("irregolare"), "irregolare e regolare: errore con la proposta");
                ed.StartJoin(); Ok(ed.Mode == Mode.Idle && ed.Project.Elements.Count == 2, "e non succede niente");
                ed.GroupSel.Clear(); ed.Selected = b; ed.ConvertSelectedToIrregular(); Join(ed, a, 1, b, 0); Ok(ed.Project.Elements.Count == 1 && a.TwoLines, "trasformato in irregolare, si uniscono");
            }
            {
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.CiclabileBidirezionale, 3, 0, (40, 0), (80, 0)); Pick(ed, a, b);
                Ok(!ed.CanJoinSel, "tipi diversi: niente pulsante");
            }
            {
                // elementi di uno stack: il pulsante non c'è, né tra loro né con uno fuori; dopo «Scomponi» torna
                var ed = New(); var s = Track(ed, ElementType.Stack, 9, 0, (0, 0), (30, 0)); var f = Track(ed, ElementType.Corsia, 3, 0, (0, 30), (30, 30));
                ed.AddToStack(s, 1, 0, ElementType.Corsia); ed.AddToStack(s, 1, 1, ElementType.Corsia);
                var k = ed.Project.Elements.Where(e => e.InStack).ToList(); Ok(k.Count == 2, "due corsie nello stack");
                Pick(ed, k[0], k[1]); Ok(!ed.CanJoinSel && ed.MergeRing() == null, "due elementi dello stack: niente pulsante");
                Pick(ed, f, k[0]); Ok(!ed.CanJoinSel && ed.MergeRing() == null, "uno solo dei due nello stack: niente pulsante");
                ed.StartJoin(); Ok(ed.Mode == Mode.Idle, "e l'unione non parte");
                ed.GroupSel.Clear(); ed.Selected = s; ed.SplitStack(s); Pick(ed, f, ed.Project.Elements.First(e => e != f && e.Type == ElementType.Corsia)); Ok(ed.CanJoinSel, "scomposto lo stack il pulsante torna");
            }
            {
                // due corsie affiancate a due piste, agganciate in versi opposti: unendo tutto nessuna segue sé stessa
                var ed = New(); var a = Track(ed, ElementType.Corsia, 3, 0, (0, 0), (30, 0)); var b = Track(ed, ElementType.Corsia, 3, 0, (40, 0), (80, 0));
                var c = Track(ed, ElementType.Marciapiede, 2, 0, (0, 10), (80, 10));
                var line = ed.Project.FindEdge(c.Base.Id)!; line.Anchors = new() { new() { El = b.Id, S = 5, Sd = -1 }, new() { El = b.Id, S = 35, Sd = -1 } }; ed.Project.Regenerate();
                var c0 = c.Guide[0]; var c1 = c.Guide[^1];
                Join(ed, a, 1, b, 0); Ok(V2.Dist(c.Guide[0], c0) < 0.02 && V2.Dist(c.Guide[^1], c1) < 0.02 && line.Anchors!.All(k => k.El == a.Id), "chi era agganciato resta fermo e segue il tracciato unito");
                Pick(ed, a, c); Ok(!ed.CanJoinSel, "corsia e marciapiede: niente pulsante");
                ed.StartJoin();
            }
        });
    }
}
