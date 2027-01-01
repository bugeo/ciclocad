using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove del file .ciclo: ogni cosa si riapre uguale, e salvata di nuovo dà lo stesso testo.</summary>
public static partial class Regression
{
    static void RunFile(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        Editor New() => new() { Data = new GpkgData { Origin = new V2(686000.12, 4929000.34), Crs = "EPSG:7791 RDN2008 / UTM 32N" }, AutoCommit = true, SnapOn = false };
        void Trace(Editor ed, params (double x, double y)[] p) { foreach (var (x, y) in p) ed.TraceClick(new V2(x, y), 0.01); }
        Element Axis(Editor ed, ElementType t, params (double, double)[] p) { ed.StartDrawElement(t, true); Trace(ed, p[0], p[1]); foreach (var (x, y) in p.Skip(2)) ed.ExtendClick(new V2(x, y), 0.01); ed.FinishExtend(); return ed.Project.Elements.Last(); }
        Element Two(Editor ed, ElementType t, (double, double)[] a, (double, double)[] b) { ed.StartTwoLines(t); Trace(ed, a); ed.TraceFinish(); Trace(ed, b); ed.TraceFinish(); return ed.Project.Elements.Last(); }
        (string js, Project p) Again(Editor ed, string what)
        {
            ed.Project.Regenerate();
            Project Open(string t) => ProjectFile.ToProject(ProjectFile.FromJson(t), ed.Data!.Origin);
            var js = ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data); var p = Open(js);
            // le linee agganciate si ricalcolano con una soglia di 0,1 mm: identico dalla prima riapertura in poi
            string again = ProjectFile.ToJson("x.ciclo", p, ed.Data);
            Ok(ProjectFile.ToJson("x.ciclo", Open(again), ed.Data) == again && again.Length == js.Length || again == js, what + ": salvato di nuovo, identico");
            string? diff = Differences(ed.Project, p); Ok(diff == null, what + ": riaperto uguale" + (diff == null ? "" : " — " + diff));
            return (js, p);
        }

        run("file: formato", () =>
        {
            log("file: formato");
            var ed = New(); var e = Axis(ed, ElementType.Marciapiede, (0, 0), (40, 0.5)); ed.Selected = e; ed.SetSelectedWidth(2);
            var (js, _) = Again(ed, "marciapiede dritto");
            Ok(js.Split('\n').Length <= 20 && js.Contains("\"tracciato\": \"regolare\"") && js.Contains("\"linea\": [[686000.12, 4929000.34], [686040.12, 4929000.84]]") && !js.Contains("null"), "poche righe, la linea nell'elemento, niente campi vuoti");
            Ok(js.Contains("\"sistema_di_riferimento\": \"EPSG:7791"), "sistema di riferimento");
            foreach (var (old, what) in new[] { ("{ \"Version\": 2, \"Elements\": [] }", "formato vecchio"), ("{ \"versione\": 99 }", "formato futuro") })
            {
                string? msg = null; try { ProjectFile.FromJson(old); } catch (InvalidDataException x) { msg = x.Message; }
                Ok(msg != null, $"{what}: rifiutato ({msg})");
            }
        });
        run("file: elementi", () =>
        {
            log("file: elementi");
            var ed = New(); ed.Data!.Layers.Add(new GpkgLayer { Name = "AC_VEI", Obstacle = true });
            var a = Axis(ed, ElementType.Carreggiata, (0, 0), (40, 0), (60, 15)); ed.Selected = a; ed.StartEditLine(); ed.ToggleSmoothAt(1); ed.FinishEditLine();
            a.Variators.Add(new SectionVariator { T1 = 10, T2 = 16, Delta = 1.5, DivDelta = 1 }); a.Dividers = 2; a.DividerStyle = DividerStyle.Continua; a.OneWay = true;
            ed.Selected = a; ed.AddAlongside(true);   // agganciato alla carreggiata
            var irr = Two(ed, ElementType.CiclabileBidirezionale, new[] { (0.0, 30.0), (30.0, 30.0) }, new[] { (30.0, 33.0), (0.0, 32.0) }); irr.MinWidthSet = 2.2;
            foreach (var (t, x) in new[] { (ElementType.ParcheggioInLinea, 0), (ElementType.ParcheggioPettine, 20), (ElementType.ParcheggioLisca, 40), (ElementType.Corsia, 60), (ElementType.Ciclopedonale, 80), (ElementType.FilareAlberi, 100) })
            {
                var q = Axis(ed, t, (x, 50), (x + 15, 50)); q.StallAngle = 60; q.StallWidth = 2.4; q.StallLength = 5.5; q.StallColor = StallColor.Giallo; q.Separated = true; q.Height = 0.1; q.TreeSpacing = 6; q.TreeHeight = 5;
                if (t == ElementType.Corsia) q.OneWay = false;
                if (t == ElementType.ParcheggioInLinea) { q.StallLines = false; q.RefSide = 1; }
            }
            var half = Axis(ed, ElementType.Marciapiede, (0, 70), (40, 70)); half.Start = 5; half.End = 30; half.ToEnd = false; half.Reverse = true;
            var late = Axis(ed, ElementType.Marciapiede, (0, 75), (40, 75)); late.Start = 12;
            var road = Axis(ed, ElementType.Marciapiede, (0, 90), (40, 90)); ed.Selected = road; ed.ConvertSelectedToPolygon(); road.Type = ElementType.Strada; road.RoadSpeed = 30; road.RoadBus = true; road.RoadCategory = RoadCategory.E;
            var green = Axis(ed, ElementType.Aiuola, (0, 100), (40, 100)); ed.Selected = green; ed.ConvertSelectedToPolygon(); green.KeepTrees = false;
            // un punto con tutto quello che può avere
            var own = ed.Project.FindEdge(late.Base.Id)!; own.Anchors = new() { new() { X = 0, Y = 75, El = -1, Vs = 1, Fx = 0, Fy = 75.75, Follow = true, Bg = new() { 10, 76, 20, 75.5 } }, new() { X = 40, Y = 75, Vs = 1, Fx = 40, Fy = 75.75, Curve = true, Hx = 3, Hy = -1 }, new() { X = 60, Y = 80, SmoothNext = true }, new() { X = 80, Y = 80, Auto = true } };
            // una linea di nessuno, usata da due elementi, e una presa da un altro elemento
            var free = ed.Project.AddEdge("Cordolo"); free.Points = new() { new(0, 120), new(50, 121) };
            foreach (var side in new[] { 1, -1 }) ed.Project.Elements.Add(new Element { Id = ed.Project.NextId++, Type = ElementType.Aiuola, Name = "Aiuola su cordolo " + side, Base = new EdgeRef(EdgeKind.Road, free.Id), ToEnd = true, Side = side, Width = 1.25 });
            ed.Project.Elements.Insert(0, new Element { Id = ed.Project.NextId++, Type = ElementType.Aiuola, Name = "Aiuola sul bordo", Base = irr.Other!.Value, ToEnd = true, Side = -1, Width = 1 });
            var (js, _) = Again(ed, "tutti i tipi");
            Ok(js.Contains("\"tipo\": \"ParcheggioInLinea\"") && !js.Contains("\"Parcheggio\""), "parcheggio in linea: tipo «ParcheggioInLinea»");
            Ok(js.Contains("\"tipo\": \"CiclabileBidirezionale\"") && !js.Contains("\"Ciclabile\""), "pista bidirezionale: tipo «CiclabileBidirezionale»");
            string? bad = null; try { ProjectFile.FromJson(js.Replace("ParcheggioInLinea", "Parcheggione")); } catch (InvalidDataException x) { bad = x.Message; }
            var old54 = ProjectFile.FromJson(js.Replace("\"ParcheggioInLinea\"", "\"Parcheggio\"").Replace("\"CiclabileBidirezionale\"", "\"Ciclabile\""));
            Ok(old54.Elements.Select(e => e.Type).SequenceEqual(ProjectFile.FromJson(js).Elements.Select(e => e.Type)), "i nomi di tipo di nuovo54 si leggono ancora");
            Ok(bad?.Contains(".tipo") == true, $"tipo sconosciuto: rifiutato ({bad})");
            Ok(js.Contains("\"su_linea\": { \"linea\": ") && js.Contains("\"opposto\": true"), "linee condivise: scritte una volta sola");
            // rotatoria e albero
            var pt = New(); foreach (var (t, w) in new[] { (ElementType.Albero, 4.0), (ElementType.Rotatoria, 12.5) })
            {
                var q = new Element { Id = pt.Project.NextId++, Type = t, Name = t.ToString(), Width = w, InnerRadius = 5.5, Mode = ElementMode.Polygon, ToEnd = true };
                var l = pt.Project.AddEdge("Centro"); l.Owner = q.Id; l.Points = new() { new(w, 3) }; q.Base = new EdgeRef(EdgeKind.Road, l.Id); pt.Project.Elements.Add(q);
            }
            Again(pt, "albero e rotatoria");
        });
        run("file: stack e resto", () =>
        {
            log("file: stack e resto");
            var ed = New(); var s = Two(ed, ElementType.Stack, new[] { (0.0, 0.0), (60.0, 0.0) }, new[] { (0.0, 14.0), (60.0, 16.0) });
            foreach (var (side, t) in new[] { (1, ElementType.Marciapiede), (1, ElementType.CiclabileBidirezionale), (-1, ElementType.Marciapiede), (-1, ElementType.Carreggiata) }) ed.AddToStack(s, side, 9, t);
            var k = StackCalc.Items(ed.Project, s); k[0].DeltaPlus = 0; k[0].DeltaMinus = 0; k[1].Optional = true; k[2].Cushion = true; k[3].Straight = true; s.NodeDist = 8; s.Optimized = true;
            var names = k.Select(e => e.Name).ToList();
            var (js, p) = Again(ed, "stack");
            Ok(StackCalc.Items(p, p.Find(s.Id)!).Select(e => e.Name).SequenceEqual(names) && p.Elements.Count == 5, "elementi nello stesso ordine: " + string.Join(", ", names));
            Ok(ProjectFile.FromJson(js).Elements is { Count: 1 } one && one[0].Elements!.Select(e => e.Name).SequenceEqual(names), "nel file stanno nello stack, da sinistra a destra");
            var q = ed.Project; q.ViewRotation = 12.5; q.StackMins[ElementType.Carreggiata] = 5.5; q.Groups.Add(new ElementGroup { Id = 1, Name = "Variante «A»", Visible = false }); s.Group = 1;
            q.Sections.Add(new CrossSection { Id = q.NextId++, Name = "Sezione 1", A = new(5, 0), B = new(5, 14), Flip = true, ElementId = s.Id, T = 5, OffA = 0, OffB = 14, Speed = 30, Ztl = true, Category = RoadCategory.E });
            q.Markings.Add(new RoadMarking { Id = 3, Kind = MarkingKind.Pedonale, Pos = new(9, 9), Angle = 1, Width = 4, Depth = 3, Path = new() { new(0, -2), new(0.5, 2) } });
            q.Driveways.Add(new Driveway { Id = 4, G = new(1, 2), Vehicle = DrivewayVehicle.Furgone, Out = false, Lanes = { new DrivewayLane { J = new(1, 9), Dir = new(1, 0), Back = 8 } } });
            q.Maneuvers.Add(new Maneuver { Id = 5, Vehicle = DrivewayVehicle.Furgone, Path = new() { new(0, 0), new(9, 1), new(20, 5) } });
            q.Annotations.Add(new Annotation { IsText = true, Text = "Perché qui? \"nota\"", Color = "#112233", Size = 4, Pts = new() { new(1, 1) } }); q.Annotations.Add(new Annotation { Color = "#445566", Size = 2, Pts = new() { new(1, 1), new(2, 2) } });
            q.Photos.Add(new PhotoInsertRef { Name = "Foto 1", Path = Path.Combine(Path.GetTempPath(), "foto.jpg") });
            var (js2, r) = Again2(ed);
            Ok(js2.Contains("Perché qui? \\\"nota\\\"") && r.ViewRotation == 12.5 && r.StackMins[ElementType.Carreggiata] == 5.5 && r.Groups[0] is { Visible: false, Name: "Variante «A»" } && r.Find(s.Id)!.Group == 1, "testi, rotazione, minimi, gruppi");
            Ok(r.Sections[0] is { Flip: true, Speed: 30, Ztl: true, Category: RoadCategory.E, OffB: 14, T: 5 } x && x.ElementId == s.Id && r.Markings[0] is { Depth: 3, Path.Count: 2 } && r.Driveways[0] is { Out: false, In: true, Vehicle: DrivewayVehicle.Furgone } && r.Maneuvers[0].Path.Count == 3
                && r.Annotations is [{ IsText: true, Size: 4 }, { IsText: false, Pts.Count: 2 }], "sezioni, segnaletica, passi carrai, manovre, note");
            (string, Project) Again2(Editor e2)
            {
                var dto = ProjectFile.FromJson(ProjectFile.ToJson("x.ciclo", e2.Project, e2.Data)); var p2 = ProjectFile.ToProject(dto, e2.Data!.Origin); ProjectFile.LoadPhotos(dto, p2, "x.ciclo", e2.Data.Origin);
                var j = ProjectFile.ToJson("x.ciclo", e2.Project, e2.Data); Ok(ProjectFile.ToJson("x.ciclo", p2, e2.Data) == j, "tutto il progetto: salvato di nuovo, identico"); return (j, p2);
            }
        });
        run("file: duplica gruppo", () =>
        {
            log("file: duplica gruppo");
            // elemento del gruppo appoggiato alla linea di uno fuori dal gruppo: la copia deve usare la stessa linea
            var ed = New(); var gone = Axis(ed, ElementType.Aiuola, (0, -50), (9, -50)); var host = Axis(ed, ElementType.Carreggiata, (0, 0), (40, 0)); Axis(ed, ElementType.Aiuola, (0, 50), (9, 50));
            ed.Selected = gone; ed.DeleteSelected();   // i numeri delle linee non partono più da zero
            var g = new ElementGroup { Id = 1, Name = "G" }; ed.Project.Groups.Add(g);
            ed.Project.Elements.Add(new Element { Id = ed.Project.NextId++, Type = ElementType.Marciapiede, Name = "M", Group = 1, Base = host.Base, ToEnd = true, Width = 2 }); ed.Project.Regenerate();
            var ng = ed.DuplicateGroup(g); var c = ed.Project.Elements.Single(e => e.Group == ng.Id);
            Ok(c.Base == host.Base && c.Error == null && Math.Abs(c.Metrics.Area - 80) < 0.01, "la copia sta sulla stessa linea");
        });
    }

    /// <summary>La prima differenza tra due progetti, o null: proprietà degli elementi, contorni (5 mm) e linee.</summary>
    internal static string? Differences(Project a, Project b)
    {
        if (a.Elements.Count != b.Elements.Count) return $"{a.Elements.Count} elementi, poi {b.Elements.Count}";
        static bool Near(List<V2> x, List<V2> y, bool ring)
        {
            if (x.Count < 2 || y.Count < 2) return x.Count == y.Count && x.Zip(y).All(q => V2.Dist(q.First, q.Second) < 0.005);
            if (ring) { x = x.Append(x[0]).ToList(); y = y.Append(y[0]).ToList(); }
            return x.All(q => PL.Project(y, q).Distance < 0.005) && y.All(q => PL.Project(x, q).Distance < 0.005);
        }
        static double Far(List<V2> x, List<V2> y) => x.Max(q => PL.Project(y.Append(y[0]).ToList(), q).Distance);
        foreach (var e in a.Elements)
        {
            if (b.Find(e.Id) is not { } f) return e.Name + ": manca";
            string Sig(Element q) => string.Join(";", q.Name, q.Type, q.Group, q.Mode, q.TwoLines, q.InStack || q.Mode != ElementMode.Offset ? "" : q.Centered + "," + q.RefSide + "," + (q.Centered ? 1 : q.Side), q.Mode == ElementMode.Offset || q.IsPoint ? q.Width.ToString("0.000") : "",
                q.ToEnd, q.Reverse, q.Dividers, q.DividerStyle, q.OneWay, q.HasHeight ? q.Height : 0, q.IsParking ? $"{q.StallLines},{q.StallLength},{q.StallColor}" : "", q.Type == ElementType.ParcheggioLisca ? q.StallAngle : 0,
                q.IsTree ? q.TreeHeight : 0, q.Type == ElementType.FilareAlberi ? q.TreeSpacing : 0, q.Type == ElementType.Rotatoria ? q.InnerRadius : 0, q.Type == ElementType.Aiuola && !q.KeepTrees, q.Type == ElementType.Ciclopedonale && q.Separated,
                q.IsRoad ? $"{q.RoadCategory},{q.RoadSpeed},{q.RoadOneWay},{q.RoadBus},{q.RoadZtl}" : "", q.StackId, q.InStack ? $"{q.StackSide},{q.DeltaPlus:0.000},{q.DeltaMinus:0.000},{q.Optional},{q.Cushion},{q.Straight}" : "", q.IsStack ? $"{q.Optimized},{q.NodeDist}" : "",
                q.HasMinWidth ? q.MinWidthSet : null, q.Variators.Count, string.Join(",", q.Legs.Select(l => l.El + "/" + l.End)), q.Error);
            if (Sig(e) != Sig(f)) return $"{Sig(e)} → {Sig(f)}";
            if (e.Variators.Zip(f.Variators).Any(v => Math.Abs(v.First.T1 - v.Second.T1) + Math.Abs(v.First.T2 - v.Second.T2) + Math.Abs(v.First.Delta - v.Second.Delta) > 0.002 || v.First.DivDelta != v.Second.DivDelta)) return e.Name + ": variatori";
            if (!Near(e.Polygon, f.Polygon, true)) return $"{e.Name}: contorno {Far(e.Polygon, f.Polygon):0.0000} {Far(f.Polygon, e.Polygon):0.0000} ({e.Polygon.Count}, {f.Polygon.Count} punti)";
            if (e.Mode != ElementMode.Polygon && !Near(e.Guide, f.Guide, false)) return e.Name + ": linea";
            int Keys(Project p, EdgeRef r) => p.FindEdge(r.Id)?.Anchors?.Count(q => q.El >= 0 || q.Vs != 0 || q.Curve || q.Follow || q.SmoothNext) ?? 0;
            if (Keys(a, e.Base) != Keys(b, f.Base) || e.Other is { } eo && f.Other is { } fo && Keys(a, eo) != Keys(b, fo)) return e.Name + ": punti agganciati";
        }
        return null;
    }
}
