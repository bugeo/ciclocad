using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove dello stack: larghezze lungo il percorso, delta, salvataggio, modifiche, sezioni ed esportazioni.</summary>
public static partial class Regression
{
    static void RunStack(Action<string, Action> run, Action<string> log)
    {
        string F(double v) => v.ToString("0.000");
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        Editor New(params (double x, double y)[] right) => new() { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
        void Trace(Editor ed, params (double x, double y)[] p) { foreach (var q in p) ed.TraceClick(new V2(q.x, q.y), 0.01); ed.TraceFinish(); }
        Element Two(Editor ed, (double, double)[] right, (double, double)[] left)
        {
            ed.StartTwoLines(ElementType.Stack); Trace(ed, right); Trace(ed, left);
            return ed.Project.Elements.Last();
        }
        Element Axis(Editor ed, double w, params (double x, double y)[] p)
        {
            ed.StartDrawElement(ElementType.Stack, true);
            ed.TraceClick(new V2(p[0].x, p[0].y), 0.01); ed.TraceClick(new V2(p[1].x, p[1].y), 0.01);
            foreach (var q in p.Skip(2)) ed.ExtendClick(new V2(q.x, q.y), 0.01);
            ed.FinishExtend();
            var s = ed.Project.Elements.Last(); ed.Selected = s; ed.SetSelectedWidth(w);
            return s;
        }
        List<Element> Kids(Editor ed, Element s) => StackCalc.Items(ed.Project, s);
        string Desc(Editor ed, Element s) => string.Join(" | ", Kids(ed, s).Select(e => $"{e.Name} {F(e.Metrics.WMin)}-{F(e.Metrics.WMax)} A={F(e.Metrics.Area)} lato={e.Side} err={e.Error ?? "-"}"));
        var gf = new NetTopologySuite.Geometries.GeometryFactory();
        NetTopologySuite.Geometries.Geometry G(List<V2> r) => gf.CreatePolygon(r.Append(r[0]).Select(v => new NetTopologySuite.Geometries.Coordinate(v.X, v.Y)).ToArray());
        // riempie lo stack senza buchi, sovrapposizioni né uscite
        void Full(Editor ed, Element s, string what)
        {
            var ks = Kids(ed, s); var sg = G(s.Polygon);
            double sum = 0, over = 0; bool valid = true;
            NetTopologySuite.Geometries.Geometry? un = null;
            foreach (var k in ks)
            {
                if (k.Error != null || k.Polygon.Count < 3) { valid = false; continue; }
                var g = G(k.Polygon); if (!g.IsValid) { valid = false; g = g.Buffer(0); }
                sum += g.Area; if (un != null) over += un.Intersection(g).Area; un = un == null ? g : un.Union(g);
            }
            double miss = un == null ? sg.Area : sg.Difference(un).Area, outside = un?.Difference(sg).Area ?? 0, tol = 0.004 * s.Metrics.Length + 0.02;
            Ok(valid && over < tol && miss < tol && outside < tol, $"{what}: pieno, sovrapposto {F(over)} scoperto {F(miss)} fuori {F(outside)} poligoni validi {valid}");
        }
        void Deltas(Editor ed, Element s, string what) =>
            Ok(Kids(ed, s).All(e => (e.DeltaMinus is not { } m || e.Metrics.WMin >= e.Width - m - 1e-6) && (e.DeltaPlus is not { } p || e.Metrics.WMax <= e.Width + p + 1e-6)), $"{what}: delta rispettati");
        void Set(Editor ed, Element s, params (double w, double? m, double? p)[] v) => ed.ApplyStack(s, Kids(ed, s).Zip(v, (e, x) => (e.Id, x.w, x.m, x.p)), true);

        run("stack: soluzione", () =>
        {
            log("stack: soluzione");
            var x = new double[3];
            var it = new[] { StackItem.Of(2, 0, null), StackItem.Of(6, null, null), StackItem.Of(2, null, 0.5) };
            double g = StackCalc.Solve(12, it, x); Ok(g == 0 && Math.Abs(x.Sum() - 12) < 1e-9 && x[2] <= 2.5 + 1e-9, $"12 m: {string.Join(" ", x.Select(F))}");
            g = StackCalc.Solve(8, it, x); Ok(g == 0 && Math.Abs(x.Sum() - 8) < 1e-9 && x[0] == 2, $"8 m, il primo bloccato: {string.Join(" ", x.Select(F))}");
            var fix = new[] { StackItem.Of(2, 0, 0), StackItem.Of(3, 0.2, 0.3) };
            var y = new double[2];
            g = StackCalc.Solve(4, fix, y); Ok(Math.Abs(g + 0.8) < 1e-9, $"4 m: mancano {F(-g)}");
            g = StackCalc.Solve(6, fix, y); Ok(Math.Abs(g - 0.7) < 1e-9, $"6 m: avanzano {F(g)}");
            // casuali: somma giusta e limiti rispettati
            var rnd = new Random(5); bool all = true;
            for (int k = 0; k < 3000; k++)
            {
                int n = rnd.Next(1, 7); double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => rnd.NextDouble() * 2 };
                var a = Enumerable.Range(0, n).Select(_ => StackItem.Of(0.05 + rnd.NextDouble() * 6, D(), D())).ToList(); var z = new double[n];
                double W = rnd.NextDouble() * 25, r = StackCalc.Solve(W, a, z);
                all &= Math.Abs(z.Sum() + r - W) < 1e-6 && z.Zip(a).All(q => q.First >= q.Second.Lo - 1e-9 && q.First <= q.Second.Hi + 1e-9);
            }
            Ok(all, "3000 casi casuali");
        });
        run("stack: due bordi irregolari", () =>
        {
            var ed = New();
            var s = Two(ed, new[] { (0.0, 0.0), (30, 0), (60, -2) }, new[] { (0.0, 9.0), (20, 9), (40, 13), (60, 11) });
            log($"stack due bordi: {s.Type} {s.Mode} err={s.Error ?? "-"} largo {F(s.Stack!.WMin)}-{F(s.Stack.WMax)}");
            ed.AddToStack(s, 1, 0, ElementType.Marciapiede); ed.AddToStack(s, -1, 0, ElementType.Marciapiede);
            ed.AddToStack(s, 1, 1, ElementType.Ciclabile); ed.AddToStack(s, -1, 1, ElementType.Carreggiata);
            log("  indicate: " + Desc(ed, s));
            Set(ed, s, (1.5, 0, null), (2.5, 0, 0), (6, null, null), (1.5, 0, null));
            log("  ottimizzate: " + Desc(ed, s)); Full(ed, s, "irregolare"); Deltas(ed, s, "irregolare");
            Ok(s.Stack!.Issues.Count == 0 && Editor.StackProblem(s) == null, "nessun tratto da segnalare");
            // la larghezza cambia davvero lungo il percorso
            var c = Kids(ed, s)[2]; Ok(c.Metrics.WMax - c.Metrics.WMin > 2, $"carreggiata variabile {F(c.WidthAt(2))} {F(c.WidthAt(30))} {F(c.WidthAt(55))}");
            // tutti bloccati: avanza spazio in alcuni tratti e ne manca in altri
            Set(ed, s, (1.5, 0, 0), (2.5, 0, 0), (6, 0, 0), (1.5, 0, 0)); Deltas(ed, s, "bloccati");
            Ok(s.Stack!.Issues.Any(i => i.Gap < 0) && s.Stack.Issues.Any(i => i.Gap > 0), "segnalati: " + Editor.StackProblem(s));

            // salvataggio: null e 0 restano distinti
            Set(ed, s, (1.5, 0, null), (2.5, 0, 0), (6, null, null), (1.5, 0.2, 1));
            string before = Desc(ed, s), json = ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data);
            var p2 = ProjectFile.ToProject(ProjectFile.FromJson(json), new V2(0, 0)); p2.Regenerate();
            var e2 = new Editor { Data = new GpkgData(), Project = p2 }; var s2 = p2.Elements.Single(e => e.IsStack);
            Ok(Desc(e2, s2) == before, "riaperto uguale"); 
            Ok(Kids(e2, s2).Select(e => (e.DeltaMinus, e.DeltaPlus)).SequenceEqual(new (double?, double?)[] { (0, null), (0, 0), (null, null), (0.2, 1) }) && s2.Optimized, "delta vuoti e 0 conservati");
            Ok(ProjectFile.ToJson("x.ciclo", p2, ed.Data) == json, "salvato di nuovo: identico");

            // con le coordinate vere (origine lontana) riaprire non cambia nulla: se no «Ripeti» si perde
            var far = new GpkgData { Origin = new V2(640612.337, 5000626.891) };
            string j1 = ProjectFile.ToJson("x.ciclo", ed.Project, far); var p3 = ProjectFile.ToProject(ProjectFile.FromJson(j1), far.Origin); p3.Regenerate();
            Ok(ProjectFile.ToJson("x.ciclo", p3, far) == j1, "coordinate reali: riaperto e salvato identico");
            var e3 = new Editor { Data = far, Project = p3 }; e3.ConvertLegacyTracks(); p3.Regenerate();
            Ok(ProjectFile.ToJson("x.ciclo", p3, far) == j1, "apertura: gli elementi dello stack non si trasformano in interasse");

            // sezione, 3D, DXF, CSV
            var sec = new CrossSection { A = new V2(35, -8), B = new V2(35, 20) };
            var r = SectionCalc.Compute(sec, ed.Project, ed.Data);
            log("  sezione: " + string.Join(" ", r.Pieces.Select(q => $"{q.Element?.Name ?? "?"}={F(q.Width)}")));
            Ok(r.Pieces.Count(q => q.Element != null) == 4 && r.Pieces.All(q => q.Element is not { IsStack: true }), "sezione: i quattro elementi, senza lo stack");
            var dxf = Path.GetTempFileName(); DxfWriter.Write(dxf, ed.Project, ed.Data, false, true); var csv = Path.GetTempFileName(); CsvWriter.Write(csv, ed.Project);
            Ok(!File.ReadAllText(dxf).Contains("Stack") && File.ReadAllText(dxf).Contains("CD_PISTA_CICLABILE") && File.ReadAllText(dxf).Contains("Pista ciclabile"), "DXF con gli elementi, senza lo stack");
            File.Delete(dxf); File.Delete(csv);
            Export3D.BuildScene(ed.Project, ed.Data, new Export3DOptions(), out int n3, out _, out _); Ok(n3 == 4, $"3D: {n3} elementi, senza lo stack");
            Ok(ed.Project.Overlaps.Count == 0, $"nessuno sconfinamento tra gli elementi ({ed.Project.Overlaps.Count})");

            // verso della linea: il contenuto resta dov'è
            var ks = Kids(ed, s); var ctr = ks.Select(e => (e.Name, G(e.Polygon).Centroid.Coordinate)).ToList(); int n0 = ks.Count;
            ed.Selected = s; ed.ReverseSelected();
            Ok(Kids(ed, s).Count == n0 && ctr.All(c0 => { var q = G(ed.Project.Elements.First(e => e.Name == c0.Name).Polygon).Centroid.Coordinate; return q.Distance(c0.Item2) < 0.05; }), "verso invertito, contenuto fermo");
            // verso di un solo elemento
            var ci = ed.Project.Elements.First(e => e.Type == ElementType.Ciclabile); var g0 = ci.Guide[0]; ed.Selected = ci; ed.ReverseSelected();
            Ok(V2.Dist(ci.Guide[^1], g0) < 0.01, "verso di un elemento"); Full(ed, s, "dopo l'inversione");

            // togliere un elemento, poi lo stack
            ed.Selected = ci; ed.DeleteSelected(); Ok(Kids(ed, s).Count == 3 && ed.Selected == s, "elemento tolto"); Full(ed, s, "dopo aver tolto un elemento");
            ed.Selected = s; ed.DeleteSelected(); Ok(ed.Project.Elements.Count == 0 && ed.Project.Edges.Count == 0, "stack eliminato con il contenuto");
        });
        run("stack: interasse con spigoli e curve", () =>
        {
            foreach (bool curve in new[] { false, true })
            {
                var ed = New(); var s = Axis(ed, 14, (0, 0), (40, 0), (60, 25), (100, 25));
                if (curve) { ed.Selected = s; ed.StartEditLine(); ed.ToggleSmoothAt(1); ed.ToggleSmoothAt(2); ed.FinishEditLine(); }
                log($"stack interasse curva={curve}: {s.Mode} largo {F(s.Stack!.WMin)}-{F(s.Stack.WMax)} traverse {s.Stack.Rungs.Count}");
                // con la curva dolce i due bordi sono smussati ognuno per conto suo: lo stack in curva è davvero un po' più largo
                double dv = s.Stack.Rungs.Max(r => Math.Max(PL.Project(s.Inner, r.P).Distance, PL.Project(s.Inner, r.Q).Distance));
                Ok(Math.Abs(s.Stack.WMin - 14) < 0.01 && s.Stack.WMax <= (curve ? dv : 14) + 0.01, "larghezza giusta anche in curva e sugli spigoli");
                foreach (var t in new[] { ElementType.Marciapiede, ElementType.Parcheggio, ElementType.Carreggiata, ElementType.CorsiaCiclabile, ElementType.SostaBus }) ed.AddToStack(s, 1, 99, t);
                ed.ApplyStack(s, Kids(ed, s).Select(e => (e.Id, e.Width, (double?)(e.Type == ElementType.Parcheggio ? 0 : null), (double?)(e.Type == ElementType.Parcheggio ? 0 : null))), true);
                log("  " + Desc(ed, s)); Full(ed, s, "interasse"); Deltas(ed, s, "interasse");
                int before = Kids(ed, s).Count;
                ed.Selected = s; ed.SetSelectedWidth(16); Full(ed, s, "stack allargato"); Ok(Kids(ed, s).Count == before, "elementi conservati");
                ed.Selected = s; ed.StartEditLine(); ed.FinishEditLine();
                ed.Selected = Kids(ed, s)[1]; Ok(!ed.CanAddAlongside && ed.EditableLine() == null && !Editor.CanCut(ed.Selected) && !ed.CanAddVariator, "elemento dello stack: niente taglio, affianca, linea");
                _ = Kids(ed, s).Sum(e => e.StallMarkings().Count + e.BusMarkings().Count);
            }
        });
        run("stack: aggiunte e gruppi", () =>
        {
            var ed = New(); var s = Axis(ed, 10, (0, 0), (50, 0)); log("stack: aggiunte e gruppi");
            var a = ed.AddToStack(s, 1, 0, ElementType.Marciapiede)!; var b = ed.AddToStack(s, 1, 0, ElementType.Aiuola)!; var c = ed.AddToStack(s, 1, 2, ElementType.Corsia)!;
            Ok(Kids(ed, s).SequenceEqual(new[] { b, a, c }), "ordine: aggiunto al bordo e in mezzo");
            Ok(Editor.StackPlusPoints(s.Stack!, 0).Count == 5, "cinque pulsanti + con tre elementi");
            Ok(ed.AddToStack(s, 1, 0, ElementType.Stack) == null && ed.AddToStack(s, 1, 0, ElementType.FilareAlberi) == null, "niente stack né filari dentro uno stack");
            ed.GroupSel.Clear(); ed.GroupSel.Add(a); ed.ClearPick(); ed.GroupSel.Add(a); ed.GroupFromSelection();
            Ok(ed.Project.Elements.All(e => e.Group == ed.Project.Groups[0].Id), "gruppo: tutto lo stack");
            ed.DuplicateGroup(ed.Project.Groups[0]);
            var ns = ed.Project.Elements.Last(e => e.IsStack);
            Ok(ns != s && Kids(ed, ns).Count == 3 && Kids(ed, s).Count == 3 && Kids(ed, ns).All(e => e.Error == null), "gruppo duplicato: stack con i suoi elementi");
        });
        run("stack: tempi", () =>
        {
            var ed = New(); var pts = Enumerable.Range(0, 60).Select(i => (i * 12.0, 25 * Math.Sin(i * 0.3))).ToArray();
            var s = Two(ed, pts, pts.Select((q, i) => (q.Item1, q.Item2 + 14 + 2 * Math.Cos(i))).ToArray());
            for (int i = 0; i < 6; i++) ed.AddToStack(s, i % 2 == 0 ? 1 : -1, 99, i < 2 ? ElementType.Marciapiede : i < 4 ? ElementType.Ciclabile : ElementType.Corsia);
            ed.ApplyStack(s, Array.Empty<(int, double, double?, double?)>(), true); Full(ed, s, "720 m");
            double Ms(Action a) { a(); var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 3; i++) a(); return w.ElapsedMilliseconds / 3.0; }
            double t1 = Ms(() => ed.Project.Regenerate()), t2 = Ms(() => { s.Stack = null; ed.Project.Regenerate(); });
            Ok(t1 < 300 && t2 < 600, "tempi di ricalcolo accettabili");

            Console.WriteLine($"  (ricalcolo {t1:0} ms, con traverse nuove {t2:0} ms)");
        });
    }
}
