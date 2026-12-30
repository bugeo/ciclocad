using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove di «Congiungi» e dell'intersezione tra elementi dello stesso tipo.</summary>
public static partial class Regression
{
    static void RunConnect(Action<string, Action> run, Action<string> log)
    {
        void Ok(bool ok, string what) => log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
        Element Track(Editor ed, ElementType t, double w, V2 a, V2 b)
        {
            ed.StartDrawElement(t, true); ed.TraceClick(a, 0.01); ed.TraceClick(b, 0.01); ed.FinishExtend();
            var e = ed.Project.Elements.Last(); ed.Selected = e; ed.SetSelectedWidth(w); return e;
        }
        V2 Mid(Element e, int end) { var (a, b) = Editor.FaceOf(e, end); return (a + b) * 0.5; }
        run("congiungi", () =>
        {
            log("congiungi");
            foreach (var t in Element.Choosable.Where(t => t is not (ElementType.Albero or ElementType.Arbusto or ElementType.FilareAlberi or ElementType.Rotatoria or ElementType.Intersezione or ElementType.Stack or ElementType.Indefinito)))
            {
                var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; var p = ed.Project;
                var a = Track(ed, t, 3, new(0, 0), new(30, 0)); var b = Track(ed, t, 3, new(40, 10), new(40, 40));
                a.Height = 0.2;
                ed.Selected = null; ed.GroupSel.Clear(); ed.GroupSel.Add(a); ed.GroupSel.Add(b);
                bool can = ed.CanConnectSel; ed.StartConnect();
                can &= ed.JunctionLegs.Count == 2 && ed.JunctionLegs[0].End == 1 && ed.JunctionLegs[1].End == 0; ed.FinishJunction();   // testate più vicine già proposte
                var j = p.Elements.Last(); string js = ProjectFile.ToJson("x.ciclo", p, ed.Data!);
                bool road = t is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia or ElementType.Strada;
                Ok(can && j.IsJunction && j.Error == null && p.Elements.Count == 3 && j.Type == (road ? ElementType.Intersezione : t) && j.Metrics.Area > 20, $"{Element.TypeLabel(t)}: area {j.Metrics.Area:0.0} di tipo {Element.TypeLabel(j.Type)}, «{j.Name}»");
                var p2 = ProjectFile.ToProject(ProjectFile.FromJson(js), new V2(0, 0)); p2.Regenerate();
                Ok(p2.Find(j.Id) is { IsJunction: true, Error: null } r && r.Type == j.Type && Math.Abs(r.Metrics.Area - j.Metrics.Area) < 0.01 && p.OverlapPairs.Count == 0 && j.StallCount == 0 && (road || j.Height == 0.2), "  riaperta uguale, senza sconfinamenti né stalli");
            }
            {
                var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false }; var p = ed.Project;
                var a = Track(ed, ElementType.Marciapiede, 2, new(0, 0), new(30, 0)); var b = Track(ed, ElementType.Marciapiede, 2, new(40, 10), new(40, 40)); var c = Track(ed, ElementType.Marciapiede, 2, new(40, -10), new(40, -40));
                var x = Track(ed, ElementType.Ciclabile, 2.5, new(50, 0), new(80, 0));
                ed.Selected = null; ed.GroupSel.Clear(); ed.GroupSel.AddRange(new[] { a, x }); Ok(!ed.CanConnectSel, "tipi diversi: niente pulsante");
                ed.GroupSel.Clear(); ed.GroupSel.AddRange(new[] { a, b, c }); Ok(ed.CanConnectSel, "tre marciapiedi: pulsante");
                ed.StartConnect(); Ok(ed.JunctionLegs.Select(l => l.End).SequenceEqual(new[] { 1, 0, 0 }) && ed.Message.Contains("proposta"), "proposte le tre testate più vicine");
                ed.JunctionClick(Mid(c, 0), 0.5, false); Ok(ed.JunctionLegs.Count == 2, "un clic toglie una testata proposta");
                ed.JunctionClick(Mid(x, 0), 0.5, false); Ok(ed.JunctionLegs.Count == 2 && ed.Message.Contains("stesso tipo"), "clic su una pista: rifiutato con il motivo");
                ed.JunctionClick(Mid(c, 0), 0.5, false); ed.FinishJunction(); var j = p.Elements.Last(); double ar = j.Metrics.Area;
                Ok(j.Legs.Count == 3 && j.Error == null && ed.JunctionFrom.Count == 0, "tre testate unite");
                ed.Selected = a; ed.SetSelectedWidth(4); Ok(Math.Abs(j.Metrics.Area - ar) > 0.5, "segue la larghezza");
                foreach (var e in new[] { a, b, c }) { ed.Selected = e; ed.SetSelectedType(ElementType.Aiuola); }
                Ok(j.Type == ElementType.Aiuola, "cambiato il tipo di tutti, cambia anche l'area");
                ed.StartJunction(); ed.JunctionClick(Mid(x, 1), 0.5, false); ed.JunctionClick(Mid(a, 0), 0.5, false); Ok(ed.JunctionLegs.Count == 1, "anche da Aggiungi › Intersezione solo lo stesso tipo"); ed.CancelDraft();
                ed.GroupSel.Clear(); ed.GroupSel.AddRange(new[] { a, j }); Ok(!ed.CanConnectSel && ed.MergeRing() == null, "l'intersezione non si congiunge né si unisce");
            }
            // qualunque sia il verso in cui sono disegnati, due elementi o una croce di quattro: sempre le testate verso il centro
            for (int mask = 0; mask < 16; mask++)
                foreach (int n in new[] { 2, 4 })
                {
                    var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
                    var arms = new (V2 near, V2 far)[] { (new(-8, 0), new(-40, 5)), (new(8, 1), new(30, 0)), (new(0, 9), new(3, 50)), (new(1, -8), new(0, -25)) }.Take(n).ToArray();
                    var els = arms.Select((q, i) => (mask >> i & 1) == 0 ? Track(ed, ElementType.Corsia, 3, q.near, q.far) : Track(ed, ElementType.Corsia, 3, q.far, q.near)).ToList();
                    ed.Selected = null; ed.GroupSel.Clear(); ed.GroupSel.AddRange(els); ed.StartConnect();
                    bool good = ed.JunctionLegs.Count == n && ed.JunctionLegs.Select((l, i) => l.End == (mask >> i & 1)).All(x => x);
                    int before = ed.Project.Elements.Count; ed.FinishJunction();
                    if (!good || ed.Project.Elements.Count != before + 1 || ed.Project.Elements.Last().Error != null) Ok(false, $"{n} elementi, versi {mask}: proposta sbagliata");
                }
            Ok(true, "proposta giusta con ogni verso di disegno, 2 e 4 elementi");
        });
    }
}
