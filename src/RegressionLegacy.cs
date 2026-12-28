using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Apertura dei progetti fatti quando c'erano l'interasse e le larghezze sui punti: niente si sposta.</summary>
public static partial class Regression
{
    static void RunLegacy(Action<string, Action> run, Action<string> log)
    {
        string F(double v) => v.ToString("0.000");
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        // elemento su interasse come lo salvava il programma di prima
        Element Old(Project p, ElementType t, double w, int refSide, params (double x, double y)[] pts)
        {
            var e = new Element { Id = p.NextId++, Type = t, Name = p.NewName(t), Mode = ElementMode.Offset, Centered = true, RefSide = refSide, Width = w, ToEnd = true };
            var ed = p.AddEdge("Interasse di " + e.Name); ed.Owner = e.Id;
            ed.Points = pts.Select(q => new V2(q.x, q.y)).ToList(); ed.Anchors = ed.Points.Select(q => new EdgeAnchor { X = q.X, Y = q.Y }).ToList();
            e.Base = new EdgeRef(EdgeKind.Road, ed.Id); p.Elements.Add(e); p.Regenerate();
            return e;
        }
        List<EdgeAnchor> An(Project p, Element e) => p.FindEdge(e.Base.Id)!.Anchors!;
        // apre il progetto vecchio com'è salvato e controlla che niente si sia mosso; poi lo salva e lo riapre
        Project Open(Project old, string what, double tol = 0.03)
        {
            old.Regenerate(); old.Regenerate();
            var far = new GpkgData { Origin = new V2(640612.337, 5000626.891) };
            var p = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("x.ciclo", old, far)), far.Origin);
            double dev = old.Elements.Max(o => LegacyTracks.Deviation(p.Find(o.Id)!.Polygon, o.Polygon));
            double sec = old.Sections.Select(s => { var n = p.Sections.First(x => x.Id == s.Id); return Math.Max(V2.Dist(n.A, s.A), V2.Dist(n.B, s.B)); }).DefaultIfEmpty(0).Max();
            log($"{what}: a 1 bordo {p.Upgraded.One}, a 2 bordi {p.Upgraded.Two} · " + string.Join(" | ", p.Elements.Select(e => $"{e.Name} {e.Mode} lato {e.Side} l={e.Width:0.00} var {string.Join(" ", e.Variators.Select(v => $"{v.T1:0.00}-{v.T2:0.00}:{v.Delta:0.00}"))} punti {p.FindEdge(e.Base.Id)?.Anchors?.Count} agg. {p.FindEdge(e.Base.Id)?.Anchors?.Count(a => a.El >= 0)} segue {p.FindEdge(e.Base.Id)?.Anchors?.Count(a => a.Follow)}")));
            Ok(dev <= tol && sec < 0.02 && p.Elements.All(e => e.Error == null), $"fermo: scarto {F(dev)}, sezioni {F(sec)}");
            Ok(p.Elements.All(e => (!e.Centered || e.IsTree) && e.Profile.Count == 0) && p.Edges.All(e => e.Anchors?.All(a => a.Vs == 0) != false) && p.Edges.All(e => e.Owner < 0 || p.Find(e.Owner) != null), "niente più interasse, larghezze sui punti o linee di troppo");
            string j = ProjectFile.ToJson("x.ciclo", p, far);
            var q = ProjectFile.ToProject(ProjectFile.FromJson(j), far.Origin);
            Ok(q.Upgraded.Total == 0 && ProjectFile.ToJson("x.ciclo", q, far) == j, "salvato e riaperto: identico");
            return p;
        }

        run("vecchi progetti: larghezza unica", () =>
        {
            foreach (int rs in new[] { 1, -1, 0 })
            {
                var p = new Project(); var e = Old(p, ElementType.Carreggiata, 6, rs, (0, 0), (40, 0), (60, 20), (100, 15));
                p.Sections.Add(new CrossSection { Id = p.NextId++, Name = "S", ElementId = e.Id, T = 25, OffA = -8, OffB = 7 });
                var n = Open(p, $"vecchio, riferimento {rs}");
                Ok(n.Elements[0].Mode == ElementMode.Offset && n.Elements[0].Side == (rs > 0 ? -1 : 1) && n.Elements[0].Width == 6, "un bordo, sul lato da cui era disegnato");
            }
        });
        run("vecchi progetti: curve", () =>
        {
            var p = new Project(); var a = Old(p, ElementType.Ciclabile, 2.5, -1, (0, 0), (30, 0), (50, 15), (90, 15)); An(p, a)[1].SmoothNext = true;
            var b = Old(p, ElementType.Carreggiata, 7, 1, (0, 50), (30, 50), (50, 70), (90, 70)); An(p, b)[1].Curve = true; An(p, b)[1].Hx = 8; An(p, b)[1].Hy = 3;
            Open(p, "vecchio, curve");
            // una curva larga resta un punto curvo
            p = new Project(); b = Old(p, ElementType.Ciclabile, 2, 1, (0, 0), (50, 10), (100, 0)); An(p, b)[1].Curve = true; An(p, b)[1].Hx = 15;
            var n = Open(p, "vecchio, curva larga");
            Ok(n.FindEdge(n.Elements[0].Base.Id)!.Anchors!.Any(a => a.Curve), "il punto resta curvo");
        });
        run("vecchi progetti: agganci", () =>
        {
            // b sta a destra di a, agganciato al suo bordo con i nodi e la calamita; c usa un bordo di a
            foreach (int rs in new[] { 1, -1 })
            {
                var p = new Project(); var a = Old(p, ElementType.Carreggiata, 6, rs, (0, 0), (40, 0), (70, 25));
                var b = Old(p, ElementType.Marciapiede, 1.5, 1, (0, -3.75), (40, -3.75), (70, 21));
                var an = An(p, b); an.RemoveAt(1);
                foreach (var k in an) { k.El = a.Id; k.Sd = 1; k.Vs = 1; k.S = k == an[0] ? 0 : PL.Length(a.Guide); }
                an[0].Follow = true;
                p.Regenerate();
                var n = Open(p, $"vecchio, agganciato {rs}");
                // il legame resta vivo: allargando il primo il secondo lo segue
                var (na, nb) = (n.Elements[0], n.Elements[1]); na.Width = 8; n.Regenerate();
                double gap = PL.Project(na.Outer, PL.PointAt(nb.Guide, 20)).Distance, gi = PL.Project(na.Inner, PL.PointAt(nb.Guide, 20)).Distance;
                Ok(Math.Min(gap, gi) < 0.01, $"allargando il vicino resta attaccato ({F(Math.Min(gap, gi))})");
            }
        });
        run("vecchi progetti: larghezze sui punti", () =>
        {
            var p = new Project(); var a = Old(p, ElementType.Marciapiede, 3, 1, (0, 0), (20, 0), (40, 0), (80, 0));
            a.Profile = new() { new() { T = 0, W = 3 }, new() { T = 20, W = 3 }, new() { T = 40, W = 4.5 }, new() { T = 80, W = 4.5 } };
            Open(p, "vecchio, un allargamento", 0.05);
            p = new Project(); a = Old(p, ElementType.Marciapiede, 3, 1, (0, 0), (20, 0), (40, 5), (60, 0), (80, 5), (100, 0), (120, 5));
            double t = 0; var g = a.Guide; a.Profile = g.Select((q, i) => { if (i > 0) t += V2.Dist(g[i - 1], q); return new WidthPoint { T = t, W = i % 2 == 0 ? 3 : 4.2 }; }).ToList();
            var n = Open(p, "vecchio, larghezza che cambia sempre", 0.05);
            Ok(n.Elements[0].Mode == ElementMode.Fill && n.Elements[0].TwoLines, "due bordi");
            // un bordo con le larghezze sui punti (ancora prima dell'interasse)
            p = new Project(); a = Old(p, ElementType.Parcheggio, 2, 0, (0, 0), (50, 0)); a.Centered = false; a.Side = -1; a.Profile = new() { new() { T = 0, W = 2 }, new() { T = 20, W = 2 }, new() { T = 30, W = 2.6 }, new() { T = 50, W = 2.6 } };
            Open(p, "vecchio, un bordo con punti di larghezza", 0.01);
        });
        run("vecchi progetti: variatori, bordi presi in prestito, filare", () =>
        {
            var p = new Project(); var a = Old(p, ElementType.Carreggiata, 6, -1, (0, 0), (100, 0));
            a.Variators.Add(new SectionVariator { T1 = 30, T2 = 40, Delta = 1.5 });
            // un marciapiede di prima appoggiato direttamente al bordo «Outer» della carreggiata
            p.Elements.Add(new Element { Id = p.NextId++, Type = ElementType.Marciapiede, Name = "Marciapiede 1", Mode = ElementMode.Offset, Base = new EdgeRef(EdgeKind.Outer, a.Id), Start = 5, End = 60, Side = -1, Width = 1.5 });
            Old(p, ElementType.FilareAlberi, 6, 0, (0, 20), (80, 20));
            var n = Open(p, "vecchio, misto", 0.05);
            Ok(n.Elements[2].Centered, "il filare resta sulla sua linea");
        });
    }
}
