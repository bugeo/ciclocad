using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;
using NetTopologySuite.Operation.Overlay;

namespace CicloCAD;

/// <summary>Prove dello stack: larghezze lungo il percorso, delta, salvataggio, modifiche, sezioni ed esportazioni.</summary>
public static partial class Regression
{
    static void RunStack(Action<string, Action> run, Action<string> log)
    {
        // con coordinate reali il file perde le ultime cifre: gli stack a caso, dai bordi irregolari e stretti, devono uscire uguali lo stesso
        run("stack: riaperto uguale", () =>
        {
            log("stack: riaperto uguale");
            var rnd = new Random(7); int bad = 0, n = 0; string? first = null;
            for (int k = 0; k < 150; k++)
            {
                var ed = new Editor { Data = new GpkgData { Origin = new V2(686000, 4929000) }, AutoCommit = true, SnapOn = false };
                List<V2> Side(double y) { var l = new List<V2>(); for (double x = 0; x <= 60; x += 4 + rnd.NextDouble() * 9) l.Add(new V2(x + rnd.NextDouble(), y + rnd.NextDouble() * 3)); return l; }
                ed.StartTwoLines(ElementType.Stack);
                foreach (var side in new[] { Side(0), Side(9) }) { foreach (var q in side) ed.TraceClick(q, 0.01); ed.TraceFinish(); }
                var s = ed.Project.Elements.Last();
                foreach (var (sd, t) in new[] { (1, ElementType.Marciapiede), (-1, ElementType.Marciapiede), (1, ElementType.Corsia), (-1, ElementType.CiclabileBidirezionale) }) ed.AddToStack(s, sd, 9, t);
                foreach (var e in StackCalc.Items(ed.Project, s)) { e.Width *= 0.8 + rnd.NextDouble() * 0.5; if (rnd.Next(2) == 0) e.DeltaMinus = rnd.NextDouble(); if (rnd.Next(2) == 0) e.DeltaPlus = rnd.NextDouble(); e.Optional = rnd.Next(4) == 0; e.Cushion = rnd.Next(4) == 0; }
                s.Optimized = true; ed.Project.Regenerate();
                var js = ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data); var p = ProjectFile.ToProject(ProjectFile.FromJson(js), ed.Data.Origin); n++;
                bool same = ProjectFile.ToJson("x.ciclo", p, ed.Data) == js && ed.Project.Elements.All(e => p.Find(e.Id) is { } f && e.Error == f.Error && e.Inner.SequenceEqual(f.Inner) && e.Outer.SequenceEqual(f.Outer));
                if (!same) { bad++; first ??= $"n. {k}: {Differences(ed.Project, p)}"; }
            }
            log($"  {(bad == 0 ? "ok" : "ECCEZIONE prova fallita:")} {n} stack a caso con coordinate reali: {bad} cambiano alla riapertura {first}");
        });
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
        // tracciati regolari: i variatori, lunghi almeno 5 m, descrivono tutta la larghezza (fuori dai raccordi degli opzionali)
        bool Regular(IEnumerable<Element> ks) => ks.All(e =>
        {
            if (e.Error != null) return true;
            bool ok = !e.IsIrregular && e.Variators.All(v => Math.Abs(v.T2 - v.T1) >= StackVariators.MinLength - 1e-9); double L = PL.Length(e.Guide);
            for (double t = 0; t < L; t += 0.5) if (e.FullSpan is not { } fs || t > fs.a + 0.3 && t < fs.b - 0.3) ok &= Math.Abs(e.WidthAt(t) - e.StackStart - e.Variators.Sum(v => v.Delta * v.Ramp(t))) < 0.03;
            return ok;
        });
        double Empty(Element s)
        {
            if (s.Stack is not { } y) return 0;
            // ai bordi, dove gli elementi non seguono le sporgenze
            double a = Math.Max(0, s.Metrics.Area - Math.Abs(PL.RingArea(y.Rungs.Select(q => q.P).Concat(y.Rungs.Select(q => q.Q).Reverse()).ToList())));
            if (y.Plan is not { PadL: { } l, PadR: { } r } p) return a;
            for (int j = 1; j < p.Gap.Length; j++) for (int i = 0; i < l.GetLength(0); i++) a += (l[i, j] + r[i, j] + l[i, j - 1] + r[i, j - 1]) / 2 * (s.Stack.Rungs[j].S - s.Stack.Rungs[j - 1].S);
            return a;
        }
        NetTopologySuite.Geometries.Geometry Ov(NetTopologySuite.Geometries.Geometry a, NetTopologySuite.Geometries.Geometry b, SpatialFunction f) => NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(a, b, f);
        var gf = new NetTopologySuite.Geometries.GeometryFactory();
        NetTopologySuite.Geometries.Geometry G(List<V2> r) => gf.CreatePolygon(r.Append(r[0]).Select(v => new NetTopologySuite.Geometries.Coordinate(v.X, v.Y)).ToArray());
        // riempie lo stack senza sovrapposizioni né uscite; scoperto resta solo lo spazio vuoto dichiarato, poco, e gli elementi sono tutti regolari
        void Full(Editor ed, Element s, string what)
        {
            var ks = Kids(ed, s).Where(e => !(e.Optional && e.Error != null)).SelectMany(e => (e.Parts ?? new()).Prepend(e)).ToList(); var sg = G(s.Polygon);
            double sum = 0, over = 0; bool valid = true;
            NetTopologySuite.Geometries.Geometry? un = null;
            foreach (var k in ks)
            {
                if (k.Error != null || k.Polygon.Count < 3) { valid = false; continue; }
                var g = G(k.Polygon); if (!g.IsValid) { valid = false; log($"  non valido {k.Name}: {new NetTopologySuite.Operation.Valid.IsValidOp(g).ValidationError} vuoto {F(k.StackPad.min)}-{F(k.StackPad.max)} {string.Join(" ", k.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)} {F(v.Delta)}"))}"); g = g.Buffer(0); }
                sum += g.Area; if (un != null) over += Ov(un, g, SpatialFunction.Intersection).Area; un = un == null ? g : Ov(un, g, SpatialFunction.Union);
            }
            double miss = un == null ? sg.Area : Ov(sg, un, SpatialFunction.Difference).Area, outside = un == null ? 0 : Ov(un, sg, SpatialFunction.Difference).Area, tol = 0.004 * s.Metrics.Length + 0.02, empty = Empty(s);
            Ok(valid && over < tol && miss < tol + empty * 1.1 && empty < 0.3 * s.Metrics.Length && outside < tol, $"{what}: sovrapposto {F(over)} scoperto {F(miss)} (vuoto {F(empty)}) fuori {F(outside)} poligoni validi {valid}");
            if (s.Optimized && !Regular(ks)) Ok(false, $"{what}: tutti regolari, variatori di almeno 5 m: " + string.Join(" | ", ks.Select(e => $"{e.Name} {string.Join(", ", e.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)}"))}")));
        }
        void Deltas(Editor ed, Element s, string what) =>
            Ok(Kids(ed, s).All(e => (e.DeltaMinus is not { } m || e.Metrics.WMin >= e.Width - m - 1e-6) && (e.DeltaPlus is not { } p || e.Metrics.WMax <= e.Width + p + 1e-6)), $"{what}: delta rispettati");
        void Set(Editor ed, Element s, params (double w, double? m, double? p)[] v) => ed.ApplyStack(s, Kids(ed, s).Zip(v, (e, x) => (e.Id, x.w, x.m, x.p)), true);

        // prove della geometria in stack più stretti dei minimi dei loro elementi: minimi tolti
        void NoMins(Editor ed) { foreach (var t in Enum.GetValues<ElementType>()) ed.Project.StackMins[t] = StackItem.MinFree; }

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
            var ed = New(); NoMins(ed);
            var s = Two(ed, new[] { (0.0, 0.0), (30, 0), (60, -2) }, new[] { (0.0, 9.0), (20, 9), (40, 13), (60, 11) });
            log($"stack due bordi: {s.Type} {s.Mode} err={s.Error ?? "-"} largo {F(s.Stack!.WMin)}-{F(s.Stack.WMax)}");
            ed.AddToStack(s, 1, 0, ElementType.Marciapiede); ed.AddToStack(s, -1, 0, ElementType.Marciapiede);
            ed.AddToStack(s, 1, 1, ElementType.CiclabileBidirezionale); ed.AddToStack(s, -1, 1, ElementType.Carreggiata);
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
            var ci = ed.Project.Elements.First(e => e.Type == ElementType.CiclabileBidirezionale); var g0 = ci.Guide[0]; ed.Selected = ci; ed.ReverseSelected();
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
                double dv = StackCalc.Frame(s.Inner, s.Outer, 0).Rungs.Max(r => Math.Max(PL.Project(s.Inner, r.P).Distance, PL.Project(s.Inner, r.Q).Distance));
                Ok(Math.Abs(s.Stack.WMin - 14) < 0.01 && s.Stack.WMax <= (curve ? dv : 14) + 0.01, "larghezza giusta anche in curva e sugli spigoli");
                foreach (var t in new[] { ElementType.Marciapiede, ElementType.ParcheggioInLinea, ElementType.Carreggiata, ElementType.CorsiaCiclabile, ElementType.SostaBus }) ed.AddToStack(s, 1, 99, t);
                ed.ApplyStack(s, Kids(ed, s).Select(e => (e.Id, e.Width, (double?)(e.Type == ElementType.ParcheggioInLinea ? 0 : null), (double?)(e.Type == ElementType.ParcheggioInLinea ? 0 : null))), true);
                log("  " + Desc(ed, s)); Full(ed, s, "interasse"); Deltas(ed, s, "interasse");
                int before = Kids(ed, s).Count;
                ed.Selected = s; ed.SetSelectedWidth(16); Full(ed, s, "stack allargato"); Ok(Kids(ed, s).Count == before, "elementi conservati");
                ed.Selected = s; ed.StartEditLine(); ed.FinishEditLine();
                ed.Selected = Kids(ed, s)[1]; Ok(!ed.CanAddAlongside && ed.EditableLine() == null && !Editor.CanCut(ed.Selected) && !ed.CanAddVariator, "elemento dello stack: niente taglio, affianca, linea");
                _ = Kids(ed, s).Sum(e => e.StallMarkings().Count + e.BusMarkings().Count);
            }
        });
        run("stack: opzionali, calcolo", () =>
        {
            log("stack: opzionali, calcolo");
            StackLayout Lay(params (double s, double w)[] p)
            {
                var l = new StackLayout();
                for (int i = 0; i + 1 < p.Length; i++)
                    for (double s = p[i].s; s < p[i + 1].s - 1e-9; s += 0.25) { double w = p[i].w + (p[i + 1].w - p[i].w) * (s - p[i].s) / (p[i + 1].s - p[i].s); l.Rungs.Add(new StackRung(new V2(s, 0), new V2(s, w), w, s)); }
                var e = p[^1]; l.Rungs.Add(new StackRung(new V2(e.s, 0), new V2(e.s, e.w), e.w, e.s)); return l;
            }
            string Runs(StackPlan p, int i) { var o = new List<string>(); int k = p.Gap.Length; for (int j = 0; j < k; j++) if (p.Cut[i, j] >= 1) { int a = j; while (j + 1 < k && p.Cut[i, j + 1] >= 1) j++; o.Add($"{a * 0.25:0.0}-{j * 0.25:0.0}"); } return o.Count == 0 ? "mai" : string.Join(",", o); }
            // strettoia tra 40 e 60: con il delta − vuoto si scende fino al minimo del tipo (qui uguale alla larghezza)
            var it = new[] { StackItem.Of(2, null, null, min: 2), StackItem.Of(2, null, null, true, 3), StackItem.Of(6, null, null, min: 6) };
            var pl = StackCalc.Plan(Lay((0, 11), (30, 11), (40, 9), (60, 9), (70, 11), (100, 11)), it, true);
            log($"  strettoia: soppresso {Runs(pl, 1)}"); Ok(Runs(pl, 1) == "35.3-64.8" && pl.Gap.All(g => Math.Abs(g) < 1e-9), "soppresso solo dove manca spazio, senza vuoti");
            Ok(pl.Range[1].min >= 2 - 1e-9 && pl.Range[0].len > 99.9 && pl.Range[1].len is > 69 and < 72, "dove c'è è largo almeno quanto indicato");
            // con il delta − si stringe fin dove può, poi sparisce
            var pd = StackCalc.Plan(Lay((0, 11), (30, 11), (40, 8), (60, 8), (70, 11), (100, 11)), new[] { StackItem.Of(2, 0, null), StackItem.Of(2, 0.5, null, true), StackItem.Of(6, 0.5, null) }, true);
            Ok(pd.Range[1].min >= 1.5 - 1e-9 && Runs(pd, 1) != "mai" && pd.Gap.All(g => Math.Abs(g) < 1e-9), "delta − rispettato prima di sopprimere");
            // larghezza che oscilla attorno al limite: un solo tratto
            var osc = StackCalc.Plan(Lay(Enumerable.Range(0, 60).Select(i => (20 + i * 1.0, i % 2 == 0 ? 9.9 : 10.1)).Prepend((0.0, 11.0)).Append((100.0, 11.0)).ToArray()), it, true);
            log($"  oscillante: soppresso {Runs(osc, 1)}"); Ok(!Runs(osc, 1).Contains(',') && Runs(osc, 1) != "mai", "larghezza oscillante: un solo tratto");
            // due opzionali: prima il più largo; tutti e due solo se serve
            var two = new[] { StackItem.Of(1, 0, null, true), StackItem.Of(6, 0, null), StackItem.Of(2, 0, null, true) };
            var p2 = StackCalc.Plan(Lay((0, 10), (20, 10), (30, 7.5), (50, 7.5), (60, 6.2), (90, 6.2), (110, 10), (130, 10)), two, true);
            log($"  due opzionali: da 1 m {Runs(p2, 0)}, da 2 m {Runs(p2, 2)}"); Ok(p2.Gap.All(g => Math.Abs(g) < 1e-9) && p2.Range[0].len > p2.Range[2].len, "prima il più largo, l'altro solo se serve");
            var p3 = StackCalc.Plan(Lay((0, 10), (30, 5), (60, 10)), two, true); Ok(Math.Abs(p3.Gap.Min() + 1) < 1e-6, "manca spazio anche senza opzionali: segnalato");
            Ok(Runs(StackCalc.Plan(Lay((0, 5), (50, 5)), it, false), 1) == "mai", "senza «Ottimizza» non si sopprime");
            var rnd = new Random(9); bool all = true;
            for (int q = 0; q < 300; q++)
            {
                int n = rnd.Next(1, 6); double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => rnd.NextDouble() * 2 };
                var a = Enumerable.Range(0, n).Select(_ => StackItem.Of(0.3 + rnd.NextDouble() * 5, D(), D(), rnd.Next(2) == 0)).ToList(); double S = a.Sum(z => z.W);
                var ly = Lay(Enumerable.Range(0, 9).Select(i => (i * 12.0, S * (0.4 + rnd.NextDouble()))).ToArray()); var r = StackCalc.Plan(ly, a, true);
                for (int j = 0; j < r.Gap.Length; j++)
                {
                    double sum = 0; for (int i = 0; i < n; i++) { sum += r.W[i, j] + (r.PadL?[i, j] + r.PadR?[i, j] ?? 0); all &= r.W[i, j] >= -1e-9 && (r.Cut[i, j] < 1 || r.W[i, j] < 1e-9) && (r.Cut[i, j] > 0 || r.W[i, j] >= a[i].Lo - 1e-6); }
                    all &= Math.Abs(sum + r.Gap[j] - ly.Rungs[j].W) < 1e-6;
                }
            }
            Ok(all, "300 stack casuali: somma, minimi e soppressioni coerenti");
        });
        run("stack: opzionali, disegno", () =>
        {
            foreach (bool curve in new[] { false, true })
            {
                log($"stack: opzionali, disegno, curva={curve}");
                double Y(double x) => curve ? 15 * Math.Sin(x / 40) : 0; double Wd(double x) => 15 - 5 * Math.Exp(-Math.Pow((x - 60) / 12, 2));
                var xs = Enumerable.Range(0, 41).Select(i => i * 3.0).ToArray();
                var ed = New(); var s = Two(ed, xs.Select(x => (x, Y(x))).ToArray(), xs.Select(x => (x, Y(x) + Wd(x))).ToArray());
                foreach (var t in new[] { ElementType.Marciapiede, ElementType.Carreggiata, ElementType.Aiuola }) ed.AddToStack(s, 1, 99, t);
                ed.AddToStack(s, -1, 0, ElementType.Marciapiede); ed.AddToStack(s, -1, 1, ElementType.ParcheggioInLinea);
                foreach (var e in Kids(ed, s)) { e.Width = e.Type switch { ElementType.Carreggiata => 6, ElementType.Aiuola => 1.5, _ => 2 }; }
                var pk = Kids(ed, s).First(e => e.IsParking); var au = Kids(ed, s).First(e => e.Type == ElementType.Aiuola);
                ed.ApplyStack(s, Kids(ed, s).Select(e => (e.Id, e.Width, (double?)(e.Type == ElementType.Aiuola ? null : 0.2), (double?)null, e == pk || e == au)), true);
                log($"  parcheggio in {1 + (pk.Parts?.Count ?? 0)} tratti, presente {F(pk.StackPresent)} su {F(s.Stack!.Length)}, posti {pk.AllStalls}; aiuola in {1 + (au.Parts?.Count ?? 0)} tratti {F(au.StackPresent)}");
                Full(ed, s, "interrotto"); Ok(pk.Parts?.Count == 1 && au.StackPresent >= pk.StackPresent && s.Stack.Issues.Count == 0, "parcheggio interrotto in due, l'aiuola resta di più, nessun segnale");
                Ok(pk.Metrics.WMin >= 1.8 - 1e-6 && pk.Parts![0].Metrics.WMin >= 1.8 - 1e-6, "larghezza minima rispettata nei due tratti");
                double Out(Element e) { var g = G(e.Polygon); return e.StallMarkings().SelectMany(l => l).Max(v => g.Distance(new NetTopologySuite.Geometries.Point(v.X, v.Y))); }
                log($"  stalli fuori dal contorno: {F(Out(pk))} {F(Out(pk.Parts![0]))}");
                Ok(pk.AllStalls > 8 && Math.Max(Out(pk), Out(pk.Parts![0])) < (curve ? 0.72 : 0.12) && pk.StallMarkings().Count > 2, "stalli solo dove il parcheggio c'è a larghezza piena");
                // (nel caso curvo le testate sono oblique: gli stalli sporgono di 0,7 m anche con l'elemento intero)
                // dentro la strettoia: clic, sezione
                var mid = new V2(60, Y(60) + 8); Ok(ed.ElementAt(mid) is { } em && em != pk && em.InStack, "clic nella strettoia");
                var c1 = G(pk.Parts![0].Polygon).InteriorPoint; Ok(ed.ElementAt(new V2(c1.X, c1.Y)) == pk, "clic sul secondo tratto: è lo stesso elemento");
                ed.Mode = Mode.PickSection; ed.ClickSection(new V2(c1.X, c1.Y), 0.1); var se = ed.Project.Sections[^1];
                var rc = SectionCalc.Compute(se, ed.Project, ed.Data); Ok(se.ElementId == s.Id && rc.Pieces.Any(q => q.Element?.Real == pk), "sezione sul secondo tratto: il parcheggio c'è");
                ed.ClickSection(mid, 0.1); ed.Mode = Mode.PickSection; ed.ClickSection(mid, 0.1); var sm = ed.Project.Sections[^1];
                rc = SectionCalc.Compute(sm, ed.Project, ed.Data); Ok(rc.Pieces.All(q => q.Element?.Real != pk) && Math.Abs(rc.ElementsWidth - sm.Length) < (curve ? 0.1 : 0.05), $"sezione nella strettoia: il parcheggio non c'è e non restano vuoti ({F(rc.ElementsWidth)} su {F(sm.Length)})");
                // salvataggio: il flag resta, i tratti si ricalcolano
                string js = ProjectFile.ToJson("x", ed.Project, ed.Data); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                var pk2 = p2.Find(pk.Id)!; Ok(pk2.Optional && pk2.Parts?.Count == 1 && Math.Abs(pk2.AllMetrics.Area - pk.AllMetrics.Area) < 0.01 && ProjectFile.ToJson("x", p2, ed.Data) == js, "salvato e riaperto uguale");
                Ok(js.Split("\"opzionale\": true").Length == 3 && !js.Contains("\"opzionale\": false"), "il flag si scrive solo se acceso");
                // esportazioni
                string tmp = Path.GetTempFileName();
                CsvWriter.Write(tmp, ed.Project); var csv = File.ReadAllLines(tmp); Ok(csv.Count(l => l.StartsWith(pk.Name)) == 2, "CSV: una riga per tratto"); File.Delete(tmp);
                Export3D.BuildScene(ed.Project, null, new Export3DOptions(), out int nE, out _, out _); Ok(nE >= ed.Project.Built.Count() - 1, $"3D: {nE} volumi");
                // spento il flag torna intero (e lo spazio manca)
                ed.Selected = pk; ed.SetSelectedOptional(false); ed.Selected = au; ed.SetSelectedOptional(false); log($"  stalli fuori, elemento intero: {F(Out(pk))}");
                Ok(pk.Parts == null && pk.FullSpan == null && Math.Abs(pk.StackPresent - s.Stack!.Length) < 0.01 && s.Stack.Issues.Any(q => q.Gap < 0), "flag spento: elemento intero, spazio mancante segnalato");
                // opzionale che non ci sta mai, poi torna
                ed.Selected = pk; ed.SetSelectedOptional(true); double w0 = pk.Width; ed.SetSelectedWidth(9); ed.SetSelectedDeltas(0.2, null); Ok(pk.Error != null && pk.Polygon.Count == 0, "mai abbastanza spazio: soppresso ovunque"); Full(ed, s, "soppresso ovunque");
                ed.Selected = pk; ed.SetSelectedWidth(w0); ed.SetSelectedDeltas(0.2, null); Ok(pk.Error == null && pk.Polygon.Count > 3, "torna quando c'è spazio"); Full(ed, s, "tornato");
            }
        });
        run("stack: contenuto dal popup", () =>
        {
            log("stack: contenuto dal popup");
            foreach (bool opt in new[] { true, false })
            {
                var ed = New(); var s = Axis(ed, 12, (0, 0), (40, 0), (70, 20));
                var a = ed.AddToStack(s, 1, 0, ElementType.Marciapiede)!; var b = ed.AddToStack(s, 1, 1, ElementType.CiclabileBidirezionale)!; var c = ed.AddToStack(s, -1, 0, ElementType.Marciapiede)!; var d = ed.AddToStack(s, -1, 1, ElementType.Corsia)!;
                Editor.StackRow R(Element e, double? m = null, double? p = null, bool o = false) => new(e.Id, e.Type, e.Width, m, p, o);
                Editor.StackRow N(ElementType t, double w) => new(0, t, w, null, null, false);
                void Order(string what, params Element[] want) { Ok(Kids(ed, s).SequenceEqual(want), $"{what}: ordine {string.Join(", ", Kids(ed, s).Select(e => e.Name))}"); if (opt) Full(ed, s, what); else Ok(Kids(ed, s).All(e => e.Error == null && Math.Abs(e.Metrics.WMax - e.Width) < 1e-6), what + ": larghezze indicate"); }
                s.Optimized = opt; ed.Project.Regenerate(); Order("partenza", a, b, d, c);
                ed.ApplyStackRows(s, new[] { R(a), R(b), R(d), R(c) }, opt); Order("senza cambiare", a, b, d, c); Ok(a.StackSide == 1 && b.StackSide == 1 && c.StackSide < 0 && d.StackSide < 0, "i bordi di partenza restano");
                ed.ApplyStackRows(s, new[] { R(c, 0.3, 0.4), R(a), R(b, null, null, true), R(d) }, opt); Order("ultimo in testa", c, a, b, d); Ok(c.DeltaMinus == 0.3 && c.DeltaPlus == 0.4 && b.Optional && !c.Optional, "delta e opzionale seguono l'elemento");
                int nE = ed.Project.Elements.Count, nL = ed.Project.Edges.Count;
                ed.ApplyStackRows(s, new[] { N(ElementType.Aiuola, 1), R(c), N(ElementType.Aiuola, 1.2), R(a), R(d), N(ElementType.Separatore, 0.5) }, opt);
                var k = Kids(ed, s); Ok(k.Count == 6 && k[1] == c && k[3] == a && k[4] == d && k[0].Width == 1 && k[2].Width == 1.2 && k[0].Name != k[2].Name && ed.Project.Elements.Count == nE + 2 && ed.Project.Edges.Count == nL + 2, "tre aggiunti e uno tolto, senza resti");
                if (opt) Full(ed, s, "aggiunti e tolti");
                string js = ProjectFile.ToJson("x", ed.Project, ed.Data); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate(); Ok(StackCalc.Items(p2, p2.Find(s.Id)!).Select(e => e.Id).SequenceEqual(k.Select(e => e.Id)), "ordine salvato");
                ed.ApplyStackRows(s, Array.Empty<Editor.StackRow>(), opt); Ok(Kids(ed, s).Count == 0 && !s.Optimized && s.Error == null && ed.Project.Edges.All(e => e.Owner <= 0 || ed.Project.Find(e.Owner) != null), "svuotato");
                ed.ApplyStackRows(s, new[] { N(ElementType.Carreggiata, 6), N(ElementType.Marciapiede, 2) }, true); Ok(Kids(ed, s).Count == 2, "riempito da vuoto"); Full(ed, s, "riempito da vuoto");
            }
        });
        run("stack: minimo, massimo e spazi vuoti", () =>
        {
            log("stack: minimo, massimo e spazi vuoti");
            Ok(StackCalc.Limits(3, null, null, 2.5) == (null, null) && StackCalc.Limits(3, 2.5, null, 2.5) == (null, null), "vuoto o uguale al minimo del tipo: segue quel minimo");
            Ok(StackCalc.Limits(3, 2, 4, 2.5) == (1, 1) && StackCalc.Limits(3, 3, 3, 2.5) == (0, 0) && StackCalc.Limits(2.5, 2.5, 2.5, 2.5) == (0, 0), "minimo e massimo scritti; uguali alla larghezza = costante");
            Ok(StackCalc.Limits(3, 3.2, null, 2.5) == null && StackCalc.Limits(3, null, 2.8, 2.5) == null && StackCalc.Limits(2, 2.5, null, 2.5) == (null, null), "minimo sopra la larghezza o massimo sotto: rifiutati");
            foreach (bool bent in new[] { false, true })
                foreach (int pos in new[] { 0, 1, 2 })
                {
                    var ed = New(); var s = bent ? Two(ed, new[] { (0.0, 0.0), (40.0, 0.0), (80.0, 15.0) }, new[] { (0.0, 12.0), (30.0, 10.0), (75.0, 28.0) }) : Two(ed, new[] { (0.0, 0.0), (60.0, 0.0) }, new[] { (0.0, 12.0), (30.0, 10.0), (60.0, 13.0) });
                    foreach (var t in new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Corsia }) ed.AddToStack(s, pos == 2 ? -1 : 1, 99, t);
                    var k = Kids(ed, s); k[pos].Cushion = true; Set(ed, s, (2, 0, 0), (2.5, 0, 0), (3.5, 0, 0));
                    var c = k[pos]; var gs = k.Select(e => G(e.Polygon)).ToList(); string what = $"{(bent ? "curva" : "dritto")}, {c.Name}";
                    double over = gs[0].Intersection(gs[1]).Area + gs[1].Intersection(gs[2]).Area, empty = G(s.Polygon).Area - gs.Sum(q => q.Area);
                    Ok(k.All(e => e.Error == null && !e.IsIrregular && Math.Abs(e.Metrics.WMax - e.Width) < 1e-6 && Math.Abs(e.Metrics.WMin - e.Width) < 1e-6) && gs.All(q => q.IsValid) && over < 0.1 && s.Stack!.Issues.Count == 0, $"{what}: larghezze costanti, niente da segnalare, sovrapposto {F(over)}");
                    var pl = s.Stack!.Plan!; double worst = Enumerable.Range(0, pl.Gap.Length).Max(j => Math.Abs(pl.PadL![pos, j] + pl.PadR![pos, j] + 8 - s.Stack.Rungs[j].W) + Math.Abs(pl.PadL[pos, j] - pl.PadR[pos, j]));
                    Ok(worst < 1e-6 && empty > 50 && c.StackPad.min > 0.5 && c.StackPad.max > c.StackPad.min, $"{what}: vuoto uguale ai due lati, da {F(c.StackPad.min)} a {F(c.StackPad.max)}, {F(empty)} m²");
                    if (pos == 1) Ok(gs[1].Distance(gs[0]) > 0.4 && gs[1].Distance(gs[2]) > 0.4, $"{what}: staccato dai vicini ({F(gs[1].Distance(gs[0]))}, {F(gs[1].Distance(gs[2]))})");
                    else Ok(gs[1].Distance(gs[2 - pos]) < 0.01 && gs[1].Distance(gs[pos]) > 0.4, $"{what}: gli altri due restano attaccati");
                    var js = ProjectFile.ToJson("x", ed.Project, ed.Data); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                    Ok(k.All(e => Math.Abs(p2.Find(e.Id)!.Metrics.Area - e.Metrics.Area) < 0.01) && p2.Find(c.Id)!.Cushion && p2.Find(c.Id)!.StackFixed, $"{what}: riaperto uguale");
                }
            {
                var ed = New(); var s = Two(ed, new[] { (0.0, 0.0), (60.0, 0.0) }, new[] { (0.0, 12.0), (30.0, 7.0), (60.0, 12.0) });
                foreach (var t in new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Corsia }) ed.AddToStack(s, 1, 99, t);
                var k = Kids(ed, s); k[1].Cushion = true; Set(ed, s, (2, 0.5, 0), (2.5, 0, 0), (3.5, 0.75, 0));
                Ok(k[1].StackPad.min < 0.05 && k[0].Metrics.WMin < 1.9 && s.Stack!.Issues.Count == 0 && k[1].Metrics.WMin == 2.5, $"dove il vuoto finisce si stringono gli altri: {F(k[0].Metrics.WMin)} {F(k[2].Metrics.WMin)}, vuoto {F(k[1].StackPad.min)}, {k[1].Metrics.WMin} {Editor.StackProblem(s)}");
                Set(ed, s, (2, 0, 0), (2.5, 0, 0), (3.5, 0, 0)); Ok(s.Stack!.Issues.Count > 0 && s.Stack.Issues.All(i => i.Gap < 0), "tutti costanti: manca spazio solo nella strettoia, " + Editor.StackProblem(s));
                Set(ed, s, (2, 0, 0), (2.5, null, null), (3.5, 0, 0)); Ok(!k[1].IsIrregular && k[1].Variators.Count is 2 or 3 && k[1].StackPad.max < 0.25, $"cuscinetto variabile: riempie con pochi variatori, quasi senza vuoti ({string.Join(", ", k[1].Variators.Select(v => $"{F(v.T1)}-{F(v.T2)} {F(v.Delta)}"))}; {F(k[1].StackPad.min)}-{F(k[1].StackPad.max)})");
                Set(ed, s, (2, 0.5, 1), (2.5, 0, 0), (3.5, 0, 0)); ed.Selected = k[0]; ed.SetSelectedWidth(2.2);
                Ok(Math.Abs(k[0].Width - k[0].DeltaMinus!.Value - 1.5) < 1e-6 && Math.Abs(k[0].Width + k[0].DeltaPlus!.Value - 3) < 1e-6, "cambiata la larghezza, minimo e massimo restano quelli scritti");
                ed.Selected = k[1]; ed.SetSelectedWidth(2); Ok(k[1].StackFixed, "un elemento costante resta costante");
            }
        });
        run("stack: minimi e cuscinetto", () =>
        {
            log("stack: minimi e cuscinetto");
            Ok(StackItem.Of(2.5, null, null, false, 2.5).Lo == 2.5 && StackItem.Of(4, null, null, false, 2.5).Lo == 2.5 && StackItem.Of(2, null, null, false, 2.5).Lo == 2 && StackItem.Of(3, 1, null, false, 2.5).Lo == 2, "minimo del tipo solo con il delta − vuoto");
            StackItem I(double w, double? m, double? p, double min, bool c = false) => StackItem.Of(w, m, p, false, min, c);
            // cuscinetto tra 0,5 e 3 m: gli altri fermi finché basta, poi in proporzione
            var it = new[] { I(2, null, null, 1.5), I(1, null, 2, 0.5, true), I(6, null, null, 5.5) }; var x = new double[3];
            double g = StackCalc.Share(10.4, it, x); Ok(g == 0 && x[0] == 2 && x[2] == 6 && Math.Abs(x[1] - 2.4) < 1e-9, "allargamento: cambia solo il cuscinetto");
            StackCalc.Share(8.7, it, x); Ok(x[0] == 2 && x[2] == 6 && Math.Abs(x[1] - 0.7) < 1e-9, "restringimento: cambia solo il cuscinetto");
            g = StackCalc.Share(13, it, x); Ok(g == 0 && x[0] == 2 && x[2] == 6 && Math.Abs(x[1] - 5) < 1e-9, "cuscinetto al massimo: gli altri fermi, il resto è vuoto attorno a lui");
            g = StackCalc.Share(7, it, x); Ok(Math.Abs(g + 0.5) < 1e-9 && x[0] == 1.5 && x[1] == 0.5 && x[2] == 5.5, "tutti al minimo: mancano 0,50 m");
            // continuità, somma e limiti con numeri a caso, anche con più cuscinetti e opzionali
            var rnd = new Random(21); bool cont = true, sum = true, plan = true;
            for (int q = 0; q < 400; q++)
            {
                int n = rnd.Next(1, 7); double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => rnd.NextDouble() * 2 };
                var a = Enumerable.Range(0, n).Select(_ => StackItem.Of(0.3 + rnd.NextDouble() * 5, D(), D(), rnd.Next(3) == 0, 0.3 + rnd.NextDouble() * 3, rnd.Next(3) == 0)).ToList();
                double S = a.Sum(z => z.W); var y = new double[n]; var y0 = new double[n]; const double h = 0.002;
                for (double W = S * 0.2; W < S * 2; W += h * 5)
                {
                    double r0 = StackCalc.Share(W, a, y0), r1 = StackCalc.Share(W + h, a, y);
                    cont &= y.Zip(y0).All(z => z.First >= z.Second - 1e-9 && z.First - z.Second <= h + 1e-9);   // mai scalini, mai nel verso sbagliato
                    sum &= Math.Abs(y.Sum() + r1 - W - h) < 1e-6 && y.Zip(a).All(z => z.First >= z.Second.Lo - 1e-9 && (z.Second.Cushion || z.First <= z.Second.Hi + 1e-9));
                }
                var rg = Enumerable.Range(0, 200).Select(i => { double w = S * (0.9 + 0.4 * Math.Sin(i * 0.05 + q)); return new StackRung(new V2(i * 0.5, 0), new V2(i * 0.5, w), w, i * 0.5); }).ToList();
                var ly = new StackLayout { Length = 99.5 }; ly.Rungs.AddRange(rg); var pl = StackCalc.Plan(ly, a, true);
                for (int j = 0; j < rg.Count; j++) { double t = 0; for (int i = 0; i < n; i++) { t += pl.W[i, j] + (pl.PadL?[i, j] + pl.PadR?[i, j] ?? 0); plan &= pl.Cut[i, j] > 0 || pl.W[i, j] >= a[i].Lo - 1e-6; } plan &= Math.Abs(t + pl.Gap[j] - rg[j].W) < 1e-6; }
            }
            Ok(cont, "larghezze continue, senza scalini"); Ok(sum, "somma e limiti rispettati"); Ok(plan, "con opzionali e più cuscinetti");
            // nel progetto
            var ed = New(); var xs = Enumerable.Range(0, 41).Select(i => i * 3.0).ToArray();
            var s = Two(ed, xs.Select(v => (v, 0.0)).ToArray(), xs.Select(v => (v, 13 + 2 * Math.Sin(v / 12))).ToArray());
            var k0 = new[] { ElementType.Marciapiede, ElementType.CiclabileMono, ElementType.Aiuola, ElementType.Carreggiata, ElementType.Marciapiede }.Select(t => ed.AddToStack(s, 1, 99, t)!).ToList();
            foreach (var e in k0) e.Width = e.Type switch { ElementType.Carreggiata => 6, ElementType.Aiuola => 2, ElementType.CiclabileMono => 2, _ => 1.6 };
            Editor.StackRow R(Element e, bool c = false, double? m = null) => new(e.Id, e.Type, e.Width, m, null, false, c);
            ed.ApplyStackRows(s, k0.Select(e => R(e)).ToList(), true); Full(ed, s, "senza cuscinetto");
            Ok(k0.All(e => e.Metrics.WMin >= ed.Project.StackMin(e) - 1e-6), "nessuno sotto il minimo del tipo: " + string.Join(" ", k0.Select(e => F(e.Metrics.WMin)))); Ok(k0[1].Metrics.WMax - k0[1].Metrics.WMin > 0.2, "senza cuscinetto variano tutti");
            ed.ApplyStackRows(s, k0.Select(e => R(e, e == k0[2])).ToList(), true); Full(ed, s, "con cuscinetto");
            log("  " + Desc(ed, s)); Ok(k0.Where(e => e != k0[2]).All(e => e.Metrics.WMax < e.Width + 1e-6), "con il cuscinetto gli altri non si allargano");
            var mins = new Dictionary<ElementType, double> { [ElementType.CiclabileMono] = 1.8, [ElementType.Marciapiede] = 1.5 };
            ed.ApplyStackRows(s, k0.Select(e => R(e, e == k0[2])).ToList(), true, mins); Ok(ed.Project.StackMins.Count == 1 && ed.Project.StackMin(k0[1]) == 1.8 && k0[1].Metrics.WMin >= 1.8 - 1e-6, "minimo cambiato, i predefiniti non si salvano");
            string js = ProjectFile.ToJson("x", ed.Project, ed.Data); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
            Ok(p2.StackMin(p2.Find(k0[1].Id)!) == 1.8 && p2.Find(k0[2].Id)!.Cushion && ProjectFile.ToJson("x", p2, ed.Data) == js, "salvati e riaperti");
            ed.ApplyStackRows(s, k0.Select(e => R(e, e == k0[2], e == k0[1] ? 1.0 : null)).ToList(), true); Ok(ed.Project.StackMins.Count == 1, "i minimi restano se non si toccano");
            k0[3].OneWay = true; Ok(ed.Project.StackMin(k0[3]) == (k0[3].IsOneWay ? 2.75 : 5.5), $"carreggiata a senso unico: {F(ed.Project.StackMin(k0[3]))}");
        });
        run("stack: variatori accanto al cuscinetto", () =>
        {
            log("stack: variatori accanto al cuscinetto");
            // a caso: limiti, somma, larghezze tonde, pochi variatori, e mai più spazio mancante di quanto ne manca stringendo tutto
            var rnd = new Random(33); bool lim = true, sum = true, round = true, gap = true; int most = 0; double worst = 0;
            for (int q = 0; q < 200; q++)
            {
                int n = rnd.Next(2, 7), cu = rnd.Next(n), cv = q % 2 == 0 ? cu : rnd.Next(n); double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => Math.Round(rnd.NextDouble() * 2, 2) };
                var a = Enumerable.Range(0, n).Select(i => StackItem.Of(Math.Round(0.5 + rnd.NextDouble() * 5, 2), D(), i == cu ? 0.5 + rnd.NextDouble() * 2 : D(), i != cu && i != cv && rnd.Next(4) == 0, 0.5 + rnd.Next(5) * 0.25, i == cu || i == cv)).ToList();
                double S = a.Sum(z => z.W), f = 0.01 + rnd.NextDouble() * 0.01;
                var ly = new StackLayout { Length = 199.5 }; for (int i = 0; i < 400; i++) { double w = S * (1.0 + 0.2 * Math.Sin(i * f + q)); ly.Rungs.Add(new StackRung(new V2(i * 0.5, 0), new V2(i * 0.5, w), w, i * 0.5)); }
                var pl = StackCalc.Plan(ly, a, true); var id = StackCalc.Plan(ly, a, true, false);
                for (int i = 0; i < n; i++) if (!a[i].Cushion && !a[i].Opt)
                {
                    most = Math.Max(most, pl.Changes(i));
                    round &= pl.Nodes[i]!.All(z => new[] { a[i].W, a[i].Lo, a[i].Hi }.Any(v => Math.Abs(v - z.w) < 1e-6) || Math.Abs(z.w / 0.05 - Math.Round(z.w / 0.05)) < 1e-6);
                }
                for (int j = 0; j < 400; j++)
                {
                    double t = 0; for (int i = 0; i < n; i++) { t += pl.W[i, j] + (pl.PadL?[i, j] + pl.PadR?[i, j] ?? 0); lim &= pl.Cut[i, j] > 0 || pl.W[i, j] >= a[i].Lo - 1e-6 && pl.W[i, j] <= a[i].Hi + 1e-6; }
                    sum &= Math.Abs(t + pl.Gap[j] - ly.Rungs[j].W) < 1e-6; worst = Math.Max(worst, Math.Min(0, id.Gap[j]) - pl.Gap[j]);
                }
            }
            Ok(lim, "delta e minimi rispettati"); Ok(sum, "somma giusta"); Ok(round, "larghezze tonde a 5 cm"); Ok(worst < 0.03, $"spazio mancante in più: {F(worst)}"); Ok(most <= 16, $"al massimo {most} variatori in 200 m che si stringono e si allargano di continuo");

            // strettoia: marciapiede, ciclabile, aiuola cuscinetto, carreggiata
            foreach (bool rev in new[] { false, true })
            {
                var ed = New(); var xs = Enumerable.Range(0, 41).Select(i => i * 3.0).ToArray(); double Wd(double x) => 13 - 3 * Math.Exp(-Math.Pow((x - 60) / 18, 2)) + 0.15 * Math.Sin(x);
                var s = Two(ed, xs.Select(v => (v, 0.0)).ToArray(), xs.Select(v => (v, Wd(v))).ToArray());
                var k = new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Aiuola, ElementType.Carreggiata }.Select(t => ed.AddToStack(s, 1, 99, t)!).ToList();
                double[] w = { 2, 3, 2, 6 };
                ed.ApplyStackRows(s, k.Select((e, i) => new Editor.StackRow(e.Id, e.Type, w[i], i == 2 ? 1.5 : 0.8, null, false, i == 2)).ToList(), true);
                if (rev) { ed.Selected = k[1]; ed.ReverseSelected(); ed.Project.Regenerate(); }
                Full(ed, s, "strettoia"); Deltas(ed, s, "strettoia"); Ok(s.Stack!.Issues.Count == 0, "nessun tratto da segnalare");
                log("  " + string.Join(" | ", k.Select(e => $"{e.Name} {(e.IsIrregular ? "irregolare" : "regolare")}: {string.Join(", ", e.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)} {F(v.Delta)}"))}")));
                Ok(k.All(e => !e.IsIrregular && e.Variators.Count is > 0 and <= 8), "tutti regolari, con pochi variatori");
                bool same = true; foreach (var e in k.Where(e => e != k[2])) for (double t = 0; t < PL.Length(e.Guide); t += 0.5) same &= Math.Abs(e.WidthAt(t) - e.StackStart - e.Variators.Sum(v => v.Delta * v.Ramp(t))) < 0.03;
                Ok(same, "i variatori descrivono la larghezza vera");
                string js = ProjectFile.ToJson("x", ed.Project, ed.Data); Ok(!js.Contains("\"variatori\""), "nel file non si scrivono");
                var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate(); Ok(p2.Find(k[1].Id)!.Variators.Count == k[1].Variators.Count && ProjectFile.ToJson("x", p2, ed.Data) == js, "riaperto uguale");
                ed.Selected = k[1]; Ok(!ed.CanAddVariator && ed.HitVarHandle(ed.VarHandle(k[1], 0, true), 1) == null, "i variatori dello stack non si toccano a mano");
                ed.Selected = k[0]; ed.SetSelectedCushion(true); Ok(k[0].Cushion && k[2].Cushion && k.All(e => !e.IsIrregular), "due cuscinetti"); Full(ed, s, "due cuscinetti"); Deltas(ed, s, "due cuscinetti");
                Ok(Math.Abs(k[0].Metrics.WMax - k[2].Metrics.WMax) < 0.02, "stessa larghezza indicata: si allargano uguale");
                ed.Selected = k[1]; ed.SetSelectedCushion(true); Full(ed, s, "due cuscinetti vicini e uno staccato"); ed.Selected = k[3]; ed.SetSelectedCushion(true); Full(ed, s, "tutti cuscinetti"); Ok(k.All(e => !e.IsIrregular), "tutti cuscinetti: tutti regolari");
                js = ProjectFile.ToJson("x", ed.Project, ed.Data); p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate(); Ok(k.All(e => p2.Find(e.Id)!.Cushion) && ProjectFile.ToJson("x", p2, ed.Data) == js, "più cuscinetti salvati");
                foreach (int z in new[] { 1, 2, 3 }) { ed.Selected = k[z]; ed.SetSelectedCushion(false); }
                ed.Selected = k[0]; ed.SetSelectedOptional(true); Ok(!k[0].Cushion && k[0].Optional, "opzionale: non è più cuscinetto"); Full(ed, s, "senza cuscinetto");
            }
            // spazio che basta: nessun variatore
            var e5 = New(); var s5 = Two(e5, new[] { (0.0, 0.0), (100, 0) }, new[] { (0.0, 10.0), (100, 12) });
            var a5 = e5.AddToStack(s5, 1, 99, ElementType.Carreggiata)!; var b5 = e5.AddToStack(s5, 1, 99, ElementType.Aiuola)!;
            e5.ApplyStackRows(s5, new[] { new Editor.StackRow(a5.Id, a5.Type, 6, null, null, false, false), new Editor.StackRow(b5.Id, b5.Type, 4, null, null, false, true) }, true);
            Ok(a5.Variators.Count == 0 && a5.Metrics.WMax - a5.Metrics.WMin < 1e-6 && b5.Variators.Count == 1 && b5.StackPad == (0, 0), "il cuscinetto basta: l'altro resta costante"); Full(e5, s5, "basta il cuscinetto");
        });
        run("stack: cuscinetto con massimo", () =>
        {
            log("stack: cuscinetto con massimo");
            // come nella schermata di Marco: ciclabile e striscia costanti, corsia da 2,75 a 3 m cuscinetto, e uno stack più largo
            foreach (int pos in new[] { 0, 1, 2 }) foreach (double wide in new[] { 6.4, 8.1 })
            {
                var ed = New(); var s = Two(ed, new[] { (0.0, 0.0), (28.0, 0.4), (55.0, -1.5) }, new[] { (0.0, 5.9), (24.0, wide), (56.0, wide) });
                var t = new List<(ElementType t, double w)> { (ElementType.CiclabileBidirezionale, 2.5), (ElementType.Separatore, 0.5) }; t.Insert(pos, (ElementType.Corsia, 3));
                ed.ApplyStackRows(s, t.Select(q => q.w == 3 ? new Editor.StackRow(0, q.t, 3, 0.25, 0, false, true) : new(0, q.t, q.w, 0, 0, false)).ToList(), true);
                var k = Kids(ed, s); var c = k[pos]; var pl = s.Stack!.Plan!; int n = pl.Gap.Length; Full2(pos, wide);
                void Full2(int p0, double w0)
                {
                    string what = $"posizione {p0}, largo {w0}"; log("  " + Desc(ed, s));
                    Ok(Enumerable.Range(0, n).All(j => pl.PadL![pos, j] == pl.PadR![pos, j]) && c.StackPad.max > (w0 - 6.6) / 2, $"{what}: vuoto uguale ai due lati, da {F(c.StackPad.min)} a {F(c.StackPad.max)}");
                    Ok(c.Metrics.WMax <= 3 + 1e-6 && c.Metrics.WMin >= 2.75 - 1e-6 && c.Metrics.WMin < 2.95 && k.Where(e => e != c).All(e => e.Metrics.WMax - e.Metrics.WMin < 1e-6 && e.Variators.Count == 0) && Regular(k), $"{what}: corsia tra 2,75 e 3 con variatori {string.Join(", ", c.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)} {F(v.Delta)}"))}, gli altri costanti");
                    Ok(s.Stack!.Issues.Count == 0 && Editor.StackProblem(s) == null && ed.Project.Overlaps.Count == 0, $"{what}: niente da segnalare");
                    double gapL = pos > 0 ? G(k[pos - 1].Polygon).Distance(G(c.Polygon)) : 0, gapR = pos < 2 ? G(k[pos + 1].Polygon).Distance(G(c.Polygon)) : 0;
                    if (pos == 1) Ok(Math.Abs(gapL - gapR) < 0.02, $"{what}: staccata uguale dai due vicini {F(gapL)} {F(gapR)}");
                    var js = ProjectFile.ToJson("x", ed.Project, ed.Data); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate(); Ok(ProjectFile.ToJson("x", p2, ed.Data) == js && Math.Abs(p2.Find(c.Id)!.Metrics.Area - c.Metrics.Area) < 0.01, $"{what}: riaperto uguale");
                }
            }
            // a caso, anche in curva e in stack corti: mai variatori sotto i 5 m
            var rnd = new Random(5); bool all = true; int count = 0;
            for (int q = 0; q < 120; q++)
            {
                int m = rnd.Next(2, 9); double step = q % 4 == 0 ? 1 + rnd.NextDouble() * 3 : 4 + rnd.NextDouble() * 12, bend = q % 3 == 0 ? 0 : (rnd.NextDouble() - 0.5) * 0.5, a = 0; var p = new V2(0, 0); var r = new List<(double, double)>(); var l = new List<(double, double)>();
                for (int i = 0; i <= m; i++) { var nn = new V2(-Math.Sin(a), Math.Cos(a)); double w = 9 + rnd.NextDouble() * 4; r.Add((p.X, p.Y)); l.Add((p.X + nn.X * w, p.Y + nn.Y * w)); p += new V2(Math.Cos(a), Math.Sin(a)) * step; a += bend; }
                var ed = New(); NoMins(ed); var s = Two(ed, r.ToArray(), l.ToArray()); if (s.Error != null) continue;
                double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => rnd.NextDouble() };
                ed.ApplyStackRows(s, new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Corsia, ElementType.ParcheggioInLinea }.Select((t, i) => { bool o = i == 3 && q % 2 == 0, cu = !o && rnd.Next(3) == 0; return new Editor.StackRow(0, t, 2 + rnd.NextDouble(), D(), D(), o, cu, !cu && rnd.Next(4) == 0); }).ToList(), true);
                var ks = Kids(ed, s).SelectMany(e => (e.Parts ?? new()).Prepend(e)).ToList(); count += ks.Sum(e => e.Variators.Count);
                if (!Regular(ks)) { all = false; log($"  caso {q}: " + string.Join(" | ", ks.Select(e => $"{e.Name} {string.Join(", ", e.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)}"))}"))); }
            }
            Ok(all && count > 100, $"120 stack a caso: {count} variatori, tutti di almeno 5 m");
        });
        run("stack: opzionali prima dei minimi", () =>
        {
            log("stack: opzionali prima dei minimi");
            // via che si stringe da 17 a 10,5 m; corsia con un delta − che permetterebbe di scendere quasi a zero, due soste opzionali
            foreach (bool cus in new[] { true, false })
            {
                var ed = New(); var s = Two(ed, new[] { (0.0, 0.0), (160, 0) }, new[] { (0.0, 17.0), (160, 10.5) });
                var t = new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Separatore, ElementType.ParcheggioInLinea, ElementType.Corsia, ElementType.ParcheggioInLinea, ElementType.Marciapiede };
                var k = t.Select(q => ed.AddToStack(s, 1, 99, q)!).ToList(); double[] w = { 1.5, 2.5, 0.5, 2, 3.5, 2, 1.5 };
                ed.ApplyStackRows(s, k.Select((e, i) => new Editor.StackRow(e.Id, e.Type, w[i], e.Type == ElementType.Corsia ? 3.5 : null, null, e.IsParking, cus && e.Type == ElementType.Marciapiede)).ToList(), true);
                log("  " + Desc(ed, s)); Full(ed, s, "via stretta"); double mn = ed.Project.StackMin(k[4]);
                Ok(k[4].AllMetrics.WMin >= mn - 1e-6 && k.Any(e => e.IsParking && e.StackPresent < s.Stack!.Length - 1) && s.Stack!.Issues.Count == 0, $"corsia mai sotto {F(mn)}: {F(k[4].AllMetrics.WMin)}, soste per {F(k[3].StackPresent)} e {F(k[5].StackPresent)}");
                foreach (var e in k) e.Optional = false; ed.Project.Regenerate(); Ok(k[4].AllMetrics.WMin < mn - 0.5 && k.Where(e => e != k[4]).All(e => e.AllMetrics.WMin >= ed.Project.StackMin(e) - 1e-6), "senza opzionali il delta − scritto vale, ma solo per la corsia"); Full(ed, s, "senza opzionali");
            }
            // a caso: sotto il minimo del tipo solo se gli opzionali non ci sono più e tutti gli altri sono già al loro
            var rnd = new Random(77); bool ok = true;
            for (int q = 0; q < 200; q++)
            {
                int n = rnd.Next(2, 7); double? D() => rnd.Next(3) switch { 0 => null, 1 => 0, _ => rnd.NextDouble() * 3 };
                var a = Enumerable.Range(0, n).Select(_ => { bool o = rnd.Next(3) == 0; return StackItem.Of(0.5 + rnd.NextDouble() * 5, D(), D(), o, 0.5 + rnd.NextDouble() * 2, !o && rnd.Next(3) == 0); }).ToList(); double S = a.Sum(z => z.W);
                var ly = new StackLayout { Length = 149.5 }; for (int i = 0; i < 300; i++) { double w = S * (0.8 + 0.4 * Math.Sin(i * 0.02 + q)); ly.Rungs.Add(new StackRung(new V2(i * 0.5, 0), new V2(i * 0.5, w), w, i * 0.5)); }
                var pl = StackCalc.Plan(ly, a, true, false);
                for (int j = 0; j < 300; j++)
                    if (Enumerable.Range(0, n).Any(i => !a[i].Opt && pl.W[i, j] < a[i].Soft - 1e-6)) ok &= Enumerable.Range(0, n).All(i => a[i].Opt ? pl.Cut[i, j] >= 1 - 1e-9 : pl.W[i, j] <= a[i].Soft + 1e-6);
            }
            Ok(ok, "200 stack a caso: sotto il minimo solo senza opzionali e con tutti gli altri al minimo");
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
        run("stack: scomponi", () =>
        {
            log("stack: scomponi");
            void Split(Editor ed, Element s, string what, double tol, int count)
            {
                var ks = Kids(ed, s); var sg = G(s.Polygon); double L = s.Stack!.Length;
                var old = ks.SelectMany(e => (e.Parts ?? new()).Prepend(e)).Where(e => e.Error == null).Select(e => (e.Name, e.Type, A: e.Metrics.Area, poly: G(e.Polygon))).ToList();
                ed.SplitStack(s); var p = ed.Project; var now = old.Select(o => p.Elements.FirstOrDefault(e => e.Name == o.Name)).ToList();
                Ok(p.Elements.Count == count && now.All(e => e is { Error: null, InStack: false }) && !p.Elements.Any(e => e.IsStack || e.StackId != 0), $"{what}: {count} elementi indipendenti, senza contenitore");
                if (now.Any(e => e == null)) return;
                Ok(p.Elements.All(e => e.Variators.All(v => v.T1 == v.T2 || Math.Abs(v.T2 - v.T1) >= 4.9)), $"{what}: variatori lunghi almeno 5 m: " + string.Join(" | ", p.Elements.Select(e => string.Join(", ", e.Variators.Select(v => $"{F(v.T1)}-{F(v.T2)} {F(v.Delta)}")))));
                Ok(now.Zip(old).All(z => z.First!.Type == z.Second.Type && z.First is { Mode: ElementMode.Offset, Centered: true, Profile.Count: 0 }), $"{what}: stesso tipo, tutti regolari");
                double diff = now.Zip(old).Max(z => G(z.First!.Polygon).Buffer(0).SymmetricDifference(z.Second.poly.Buffer(0)).Area);
                Ok(diff < tol, $"{what}: fermi dove erano, scarto massimo {F(diff)} m²: " + string.Join(" ", now.Zip(old).Select(z => $"{z.First!.Name} {F(G(z.First.Polygon).Buffer(0).SymmetricDifference(z.Second.poly.Buffer(0)).Area)}")));
                var js = ProjectFile.ToJson("x.ciclo", p, ed.Data!); var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                Ok(p.Elements.All(e => Math.Abs(p2.Find(e.Id)!.Metrics.Area - e.Metrics.Area) < 0.01) && p.Edges.All(q => q.Owner < 0 || p.Find(q.Owner) != null), $"{what}: riaperto identico, nessuna linea orfana");
            }
            Element Fill4(Editor ed, Element s, int cushion)
            {
                NoMins(ed); foreach (var t in new[] { ElementType.Marciapiede, ElementType.CiclabileBidirezionale, ElementType.Corsia, ElementType.Aiuola }) ed.AddToStack(s, 1, 99, t);
                var k = Kids(ed, s); if (cushion >= 0) k[cushion].Cushion = true;
                Set(ed, s, (2, 0, 0), (2.5, 0, 0), (3.5, 0.5, cushion < 0 ? 0 : 0.5), (2, cushion < 0 ? 0 : 1.5, null)); return s;
            }
            { var ed = New(); var s = Fill4(ed, Two(ed, new[] { (0.0, 0.0), (80.0, 0.0) }, new[] { (0.0, 10.0), (80.0, 10.0) }), 3); Split(ed, s, "dritto", 0.01, 4); }
            { var ed = New(); var s = Fill4(ed, Two(ed, new[] { (0.0, 0.0), (80.0, 0.0) }, new[] { (0.0, 10.0), (30.0, 9.0), (80.0, 13.0) }), 3); Split(ed, s, "cuscinetto e bordo spezzato", 2, 4);
              var c = ed.Project.Elements.First(e => e.Type == ElementType.Corsia); ed.Selected = c; ed.SetSelectedWidth(3);
              Ok(Math.Abs(c.Width - 3) < 1e-9 && ed.CanAddVariator, "larghezza e variatori modificabili"); }
            { var ed = New(); var s = Fill4(ed, Axis(ed, 10, (0, 0), (40, 0), (70, 25), (110, 25)), 3); Split(ed, s, "con due spigoli", 1.5, 4); }
            {
                var ed = New(); NoMins(ed);
                var s = Two(ed, new[] { (0.0, 0.0), (150.0, 0.0) }, new[] { (0.0, 9.0), (50.0, 9.0), (56.0, 7.0), (94.0, 7.0), (100.0, 9.0), (150.0, 9.0) });
                foreach (var t in new[] { ElementType.Marciapiede, ElementType.ParcheggioInLinea, ElementType.Corsia }) ed.AddToStack(s, 1, 99, t);
                var k = Kids(ed, s); k[1].Optional = true; k[2].Cushion = true; Set(ed, s, (2, 0, 0), (2, 0, 0), (5, 0.5, 0.5));
                int n = 1 + (k[1].Parts?.Count ?? 0); int posti = k[1].AllStalls;
                Ok(n == 2, "l'opzionale è interrotto in due tratti");
                Split(ed, s, "opzionale interrotto", 1.6, 2 + n);
                var pk = ed.Project.Elements.Where(e => e.Type == ElementType.ParcheggioInLinea).ToList();
                Ok(pk.All(e => e.Width == 2 && e.Variators.Count > 0), "i tratti hanno la larghezza scritta e i raccordi come variatori");
                log($"  posti {posti} prima, {pk.Sum(e => e.StallCount)} dopo");
            }
        });
        run("stack: tempi", () =>
        {
            var ed = New(); NoMins(ed); var pts = Enumerable.Range(0, 60).Select(i => (i * 12.0, 25 * Math.Sin(i * 0.3))).ToArray();
            var s = Two(ed, pts, pts.Select((q, i) => (q.Item1, q.Item2 + 14 + 2 * Math.Cos(i))).ToArray());
            for (int i = 0; i < 6; i++) ed.AddToStack(s, i % 2 == 0 ? 1 : -1, 99, i < 2 ? ElementType.Marciapiede : i < 4 ? ElementType.CiclabileBidirezionale : ElementType.Corsia);
            ed.ApplyStack(s, Array.Empty<(int, double, double?, double?)>(), true); Full(ed, s, "720 m");
            double Ms(Action a) { a(); var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 3; i++) a(); return w.ElapsedMilliseconds / 3.0; }
            double t1 = Ms(() => ed.Project.Regenerate()), t2 = Ms(() => { s.Stack = null; ed.Project.Regenerate(); });
            Ok(t1 < 300 && t2 < 600, "tempi di ricalcolo accettabili");

            Console.WriteLine($"  (ricalcolo {t1:0} ms, con traverse nuove {t2:0} ms)");
        });
    }
}
