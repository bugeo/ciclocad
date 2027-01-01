using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove dei tracciati irregolari: linea mediana e larghezza minima.</summary>
public static partial class Regression
{
    static void RunIrregular(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        Element Irr(Editor ed, ElementType t, (double, double)[] r, (double, double)[] l)
        {
            ed.StartTwoLines(t);
            foreach (var s in new[] { r, l }) { foreach (var (x, y) in s) ed.TraceClick(new V2(x, y), 0.01); ed.TraceFinish(); }
            return ed.Project.Elements.Last();
        }
        Editor New() => new() { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
        double Off(Element e) => Enumerable.Range(1, 99).Select(i => PL.PointAt(e.Median!, PL.Length(e.Median!) * i / 100)).Max(p => Math.Abs(PL.Project(e.Inner, p).Distance - PL.Project(e.Outer, p).Distance));
        run("irregolari: mediana e minimo", () =>
        {
            log("irregolari: mediana e minimo");
            var ed = New();
            var a = Irr(ed, ElementType.Marciapiede, new[] { (0.0, 0.0), (40.0, 0.0) }, new[] { (40.0, 2.0), (0.0, 2.0) });   // seconda linea nel verso opposto
            Ok(a.Median!.All(p => Math.Abs(p.Y - 1) < 0.01) && Math.Abs(PL.Length(a.Median!) - 40) < 0.05, "bordi paralleli: mediana a metà");
            Ok(ed.Project.MinWidthOf(a) == 1.5 && ed.Project.CheckWidth(a) is { Ok: true } k && Math.Abs(k.Narrowest - 2) < 1e-6, "marciapiede di 2,00 m: minimo del tipo rispettato");
            ed.Selected = a; ed.SetSelectedMinWidth(2); Ok(ed.Project.CheckWidth(a)!.Ok, "largo esattamente il minimo: va bene");
            ed.SetSelectedMinWidth(2.2); Ok(ed.Project.CheckWidth(a) is { Ok: false } q && Math.Abs(q.BadLength - 40) < 0.2, "minimo 2,20: tutto sotto");
            ed.SetSelectedMinWidth(0); Ok(ed.Project.CheckWidth(a) == null, "0: nessun controllo");
            // strettoia con uno spigolo del bordo sinistro che non cade su un punto del destro
            var b = Irr(ed, ElementType.Marciapiede, new[] { (0.0, 10.0), (40.0, 10.0) }, new[] { (0.0, 12.0), (18.0, 12.0), (20.03, 11.2), (22.0, 12.0), (40.0, 12.0) });
            var c = ed.Project.CheckWidth(b)!;
            Ok(!c.Ok && Math.Abs(c.Narrowest - 1.2) < 0.002 && Math.Abs(c.B.X - 20.03) < 0.06, $"strettoia: {c.Narrowest:0.000} m a x={c.B.X:0.00}, {c.BadLength:0.00} m sotto il minimo");
            Ok(c.Left.Count == 1 && c.Right.Count == 1 && c.BadLength is > 1 and < 2.5 && Off(b) < 0.03, $"un tratto solo per bordo, mediana equidistante ({Off(b):0.000})");
            // curva a gomito con larghezza che cambia, e bordi di lunghezza molto diversa
            var g = Irr(ed, ElementType.Aiuola, new[] { (0.0, 30.0), (20.0, 30.0), (20.0, 50.0) }, new[] { (0.0, 33.0), (16.0, 34.0), (16.0, 50.0) });
            var m = g.Median!; Ok(Off(g) < 0.1 && V2.Dist(m[0], new V2(0, 31.5)) < 0.01 && V2.Dist(m[^1], new V2(18, 50)) < 0.01 && PL.Length(m) is > 34 and < 40, $"gomito: scarto {Off(g):0.000}, lunga {PL.Length(m):0.00}");
            Ok(ed.Project.CheckWidth(g) == null, "aiuola: nessun minimo se non si scrive");
            // bordi che si incrociano
            var x = Irr(ed, ElementType.CiclabileBidirezionale, new[] { (0.0, 70.0), (30.0, 72.0) }, new[] { (0.0, 73.0), (30.0, 71.0) });
            Ok(ed.Project.CheckWidth(x) is { Ok: false }, "bordi che si incrociano: non rispettata");
            // regolare: nessuna mediana in più; trasformato in irregolare la prende dove aveva l'interasse
            ed.StartDrawElement(ElementType.Marciapiede, true); ed.TraceClick(new V2(0, 90), 0.01); ed.TraceClick(new V2(30, 90), 0.01); ed.FinishExtend();
            var t = ed.Project.Elements.Last(); Ok(t.Median == null && !t.HasMinWidth, "regolare: niente minimo da impostare");
            ed.Selected = t; ed.ConvertSelectedToIrregular(); Ok(t.Median!.All(p => Math.Abs(p.Y - 90) < 0.01), "da regolare a irregolare: mediana sull'interasse");
            // salvataggio
            ed.Selected = b; ed.SetSelectedMinWidth(1.1);
            var dto = System.Text.Json.JsonSerializer.Serialize(ed.Project.Elements.Select(e => e.MinWidthSet)); var back = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data!)), new V2(0, 0)); back.Regenerate();
            Ok(System.Text.Json.JsonSerializer.Serialize(back.Elements.Select(e => e.MinWidthSet)) == dto && back.CheckWidth(back.Elements[1]) is { Ok: true }, "salva e riapri: il minimo resta");
        });
    }
}
