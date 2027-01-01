using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove delle frecce che proseguono uno stack.</summary>
public static partial class Regression
{
    static void RunStackContinue(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        var T = new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Separatore, ElementType.Corsia, ElementType.Marciapiede };
        Editor.StackRow Row(ElementType t, double w, double? m = null, double? p = null, bool opt = false, bool cus = false) => new(0, t, w, m, p, opt, cus);
        void Trace(Editor ed, IEnumerable<V2> l) { foreach (var q in l) ed.TraceClick(q, 0.01); ed.TraceFinish(); }
        Editor New(out Element s, bool narrowEnd = false)
        {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; ed.StartTwoLines(ElementType.Stack);
            Trace(ed, new V2[] { new(0, 0), new(40, 0) }); Trace(ed, new V2[] { new(0, 12), new(40, narrowEnd ? 8.5 : 12) });
            s = ed.Project.Elements.Last(); return ed;
        }
        void Fill(Editor ed, Element s) => ed.ApplyStackRows(s, new[] { Row(T[0], 2, 0, null), Row(T[1], 2.5, 0, 0), Row(T[2], 0.5, 0, 0), Row(T[3], 3.5, null, 1), Row(T[4], 3, null, null, cus: true) }, true);
        // disegna il nuovo stack; back = bordi tracciati verso lo stack di partenza
        Element Go(Editor ed, Element s, int end, V2[] right, V2[] left, bool back)
        {
            ed.Selected = s; ed.StartContinueStack(s, end);
            if (back) { Trace(ed, left.Reverse()); Trace(ed, right.Reverse()); } else { Trace(ed, right); Trace(ed, left); }
            return ed.Project.Elements.Last(e => e.IsStack);
        }
        List<Element> Js(Editor ed) => ed.Project.Elements.Where(e => e.IsJunction).ToList();

        run("stack: prosegui", () =>
        {
            log("stack: prosegui");
            foreach (int end in new[] { 1, 0 })
                foreach (bool back in new[] { false, true })
                    foreach (int shape in new[] { 0, 1, 2 })
                        foreach (bool rev in new[] { false, true })
                        {
                            var ed = New(out var s); Fill(ed, s);
                            if (rev) { ed.Selected = s; ed.ReverseSelected(); }
                            // a destra di x=40 (fine) o a sinistra di x=0 (inizio); staccato, in curva, o con uno spigolo in comune
                            V2[] r = shape switch { 0 => new V2[] { new(46, 0), new(80, 0) }, 1 => new V2[] { new(55, -8), new(75, -30) }, _ => new V2[] { new(40, 0), new(60, -20) } };
                            V2[] l = shape switch { 0 => new V2[] { new(46, 12), new(80, 13) }, 1 => new V2[] { new(64, 1), new(84, -21) }, _ => new V2[] { new(48.5, 8.5), new(68.5, -11.5) } };
                            if (end == 0) { V2 M(V2 v) => new(40 - v.X, 12 - v.Y); r = r.Select(M).ToArray(); l = l.Select(M).ToArray(); }
                            string what = $"{(end == 1 ? "fine" : "inizio")}, forma {shape}{(back ? ", verso opposto" : "")}{(rev ? ", stack invertito" : "")}";
                            var n = Go(ed, s, rev ? 1 - end : end, r, l, back); var p = ed.Project;
                            var a = StackCalc.Items(p, s); var b = StackCalc.Items(p, n); var js = Js(ed);
                            bool same = a.Count == 5 && b.Count == 5 && js.Count == 5 && n.Optimized && ed.Selected == n && ed.Mode == Mode.Idle;
                            foreach (var j in js)
                            {
                                var x = p.Find(j.Legs[0].El)!; var y = p.Find(j.Legs[1].El)!;
                                same &= x.StackId == s.Id && y.StackId == n.Id && x.Type == y.Type && x.Width == y.Width && x.DeltaMinus == y.DeltaMinus && x.DeltaPlus == y.DeltaPlus && x.Cushion == y.Cushion
                                    && j.Error == null && j.Metrics.Area is > 0.05 and < 150;
                                // le testate sono quelle che si guardano, e il verso di marcia continua
                                var cx = Junction.CapOf(p, j.Legs[0])!.Value.Mid; var cy = Junction.CapOf(p, j.Legs[1])!.Value.Mid;
                                same &= Math.Abs(cx.X - (end == 1 ? 40 : 0)) < 0.01 && V2.Dist(cx, cy) < 30 && j.Legs[0].End != j.Legs[1].End;
                            }
                            // il gemello è quello di fronte: lo stesso ordine da un bordo all'altro, quindi le giunzioni non si incrociano
                            double sum = 0; NetTopologySuite.Geometries.Geometry? un = null;
                            foreach (var j in js) { var g = Project.ToNts(j.Polygon)!; sum += g.Area; un = un == null ? g : un.Union(g); }
                            Ok(same && p.Overlaps.Count == 0 && un != null && sum - un.Area < 0.3, $"{what}: 5 elementi, 5 giunzioni, sovrapposte {sum - (un?.Area ?? 0):0.000}, sconfinamenti {p.Overlaps.Count}");
                            string js1 = ProjectFile.ToJson("x.ciclo", p, ed.Data!); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js1), new V2(0, 0)); p2.Regenerate();
                            if (ProjectFile.ToJson("x.ciclo", p2, ed.Data!) != js1 || p2.Elements.Any(e => e.Error != null)) Ok(false, what + ": riaperto diverso");
                        }
            {
                var ed = New(out var s); Fill(ed, s); int n0 = ed.Project.Elements.Count, e0 = ed.Project.Edges.Count;
                ed.StartContinueStack(s, 1); Trace(ed, new V2[] { new(46, 0), new(80, 0) }); ed.TraceCancel();
                Ok(ed.StackFrom == null && ed.Project.Elements.Count == n0 && ed.Project.Edges.Count == e0, "annullato a metà: non resta niente");
                ed.StartTwoLines(ElementType.Stack); Trace(ed, new V2[] { new(46, 0), new(80, 0) }); Trace(ed, new V2[] { new(46, 12), new(80, 12) });
                Ok(ed.Project.Elements.Count == n0 + 1, "dopo, uno stack normale resta vuoto"); ed.DeleteSelected();
                var n = Go(ed, s, 1, new V2[] { new(46, 0), new(80, 0) }, new V2[] { new(46, 12), new(80, 12) }, false);
                double w = Js(ed)[0].Metrics.Area; var k = StackCalc.Items(ed.Project, n)[0]; ed.Selected = k; ed.SetSelectedWidth(3);
                Ok(Js(ed).All(j => j.Error == null) && Math.Abs(Js(ed)[0].Metrics.Area - w) > 0.5 && StackCalc.Items(ed.Project, s)[0].Width == 2, "cambiato un elemento: la giunzione segue, l'altro stack no");
                ed.Selected = k; ed.DeleteSelected(); Ok(Js(ed).Count == 4 && Js(ed).All(j => j.Error == null), "tolto un elemento: via la sua giunzione");
                ed.Selected = n; ed.SplitStack(n); Ok(Js(ed).Count == 4 && Js(ed).All(j => j.Error == null), "scomposto: le giunzioni restano");
                ed.Selected = s; ed.DeleteSelected(); Ok(Js(ed).Count == 0 && ed.Project.Elements.All(e => e.Error == null), "eliminato lo stack di partenza: via le giunzioni");
            }
            {
                var ed = New(out var s); Fill(ed, s);
                Go(ed, s, 1, new V2[] { new(40, 0), new(80, 0) }, new V2[] { new(40, 12), new(80, 12) }, false);
                Ok(Js(ed).Count == 0 && ed.Message.Contains("a contatto") && ed.Project.Elements.Count(e => e.InStack) == 10, "stack a contatto: composizione ripetuta, nessuna giunzione vuota");
                ed = New(out s); Go(ed, s, 1, new V2[] { new(46, 0), new(80, 0) }, new V2[] { new(46, 12), new(80, 12) }, false);
                Ok(ed.Project.Elements.Count == 2 && ed.Message.Contains("vuoto"), "stack vuoto: solo il nuovo stack");
            }
            foreach (bool rev in new[] { false, true })
            {
                // parcheggio opzionale: interrotto in mezzo, oppure assente al capo da proseguire
                var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; ed.StartTwoLines(ElementType.Stack);
                Trace(ed, new V2[] { new(0, 0), new(100, 0) }); Trace(ed, new V2[] { new(0, 9), new(30, 9), new(40, 6), new(60, 6), new(70, 9), new(100, 9) }); var s = ed.Project.Elements.Last();
                ed.ApplyStackRows(s, new[] { Row(ElementType.Marciapiede, 2, 0), Row(ElementType.ParcheggioInLinea, 2, 0, 0, true), Row(ElementType.Carreggiata, 5) }, true);
                var park = StackCalc.Items(ed.Project, s)[1]; if (rev) { ed.Selected = park; ed.ReverseSelected(); }
                Go(ed, s, 1, new V2[] { new(106, 0), new(140, 0) }, new V2[] { new(106, 9), new(140, 9) }, false);
                var pj = Js(ed).FirstOrDefault(j => j.Legs[0].El == park.Id);
                Ok(park.Parts?.Count == 1 && Js(ed).Count == 3 && pj is { Error: null } && pj.Polygon.Min(v => v.X) > 99.9, "opzionale interrotto: unito all'ultimo tratto");
                ed.Selected = s; ed.SplitStack(s); Ok(Js(ed).Count == 3 && Js(ed).All(j => j.Error == null && j.Polygon.Min(v => v.X) > 99), "scomposto: la giunzione resta sull'ultimo tratto");
            }
            {
                var ed = New(out var s, true); ed.ApplyStackRows(s, new[] { Row(ElementType.Marciapiede, 2, 0), Row(ElementType.ParcheggioInLinea, 2, 0, 0, true), Row(ElementType.Carreggiata, 7, 0) }, true);
                Go(ed, s, 1, new V2[] { new(46, 0), new(80, 0) }, new V2[] { new(46, 12), new(80, 12) }, false);
                Ok(Js(ed).Count == 2 && Js(ed).All(j => j.Error == null) && ed.Message.Contains("Non uniti"), "opzionale assente a quel capo: gli altri due uniti");
            }
        });
    }
}
