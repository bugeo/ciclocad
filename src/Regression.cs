using System.Globalization;
using System.Text.Json.Nodes;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>
/// Prove di regressione del disegno, senza interfaccia: CicloCAD --selftest [file.txt].
/// Tracciati a un bordo (a sinistra o a destra della linea) e a due bordi, progetti fatti con l'interasse, curve, calamita (mappa ed elementi), elementi affiancati,
/// poligoni (chiusura, unione, calamita), salvataggio e riapertura, taglio, DXF. Scrive una riga di misure per
/// passo: confrontando il file prima e dopo una modifica si vede se qualcosa è cambiato.
/// </summary>
public static partial class Regression
{
    public static int Run(string[] a)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var outp = new List<string>();
        void Log(string s) { outp.Add(s); Console.WriteLine(s); }
        string F(double v) => v.ToString("0.00");
        string Sum(Project p) => string.Join(" | ", p.Elements.Select(e => $"{e.Name}:{e.Type}:{e.Mode}{(e.Centered?"C":"")} A={F(e.Metrics.Area)} L={F(e.Metrics.Length)} n={e.Polygon.Count} err={e.Error ?? "-"}"));
        GpkgData Data()
        {
            var d = new GpkgData();
            var lay = new GpkgLayer { Name = "muri", Role = 1 };
            Ring R(bool closed, params (double, double)[] p) { var r = new Ring { Pts = p.Select(q => new V2(q.Item1, q.Item2)).ToList(), Closed = closed }; r.Box = BBox.Of(r.Pts); return r; }
            lay.Rings.Add(R(false, (20, 0), (40, -10)));
            lay.Rings.Add(R(false, (0, 0), (20, 0), (20, 20)));
            lay.Rings.Add(R(true, (-30, 10), (-10, 10), (-10, 25), (-30, 25)));
            d.Layers.Add(lay);
            return d;
        }
        // secondo argomento: solo le prove il cui nome contiene quel testo
        void Run(string name, Action a0) { if (a.Length > 1 && !name.Contains(a[1])) return; try { a0(); } catch (Exception ex) { Log($"{name}: ECCEZIONE {ex.GetType().Name} {ex.Message}"); } }

        Run("1bordo", () => {
            foreach (var k in new[] { 1, -1 })
            {
                var ed = new Editor { Data = Data(), AutoCommit = true, FollowOn = true, SnapOn = true };
                ed.StartDrawElement(ElementType.Marciapiede, chooseSide: true);
                ed.TraceClick(new V2(2, 0), 0.5); ed.TraceClick(new V2(20, 15), 0.5); ed.ChooseSide(k);
                ed.ExtendClick(new V2(30, 30), 0.5); ed.FinishExtend();
                Log($"1bordo k={k}: {Sum(ed.Project)}");
                var e = ed.Project.Elements[0]; ed.Selected = e; ed.StartEditLine();
                Log($"   ancore {string.Join(" ", ed.EditEdge!.Anchors!.Select(a => $"[{F(a.X)},{F(a.Y)} El{a.El} F{(a.Follow?1:0)}]"))} icone {ed.FollowIcons().Count} SI {ed.SmoothIcons().Count}");
                ed.FinishEditLine();
            }
        });
        Run("un bordo: modifica", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Carreggiata, chooseSide: true);
            ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(30, 0), 0.3); ed.ChooseSide(1); ed.ExtendClick(new V2(50, 10), 0.3); ed.FinishExtend();
            var e = ed.Project.Elements[0];
            void One(string what)
            {
                // sempre una larghezza sola: il bordo disegnato è la linea, l'altro le sta alla larghezza impostata
                double L = PL.Length(e.Outer), mx = 0, mn = 99;
                for (int i = 1; i < 60; i++) { double d = PL.Project(e.Inner, PL.PointAt(e.Outer, L * i / 60)).Distance; mx = Math.Max(mx, d); mn = Math.Min(mn, d); }
                bool ok = !e.Centered && e.Mode == ElementMode.Offset && e.Profile.Count == 0 && Math.Abs(mn - e.Width) < 0.01 && Math.Abs(mx - e.Width) < 0.01;
                Log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}: larghezza {F(mn)}-{F(mx)} {Sum(ed.Project)}");
            }
            Log("un bordo"); One("disegnato");
            ed.Selected = e; ed.StartEditLine();
            ed.InsertKeyPoint(new V2(12, 0.05), 0.3); One($"punto inserito ({ed.EditEdge!.Anchors!.Count})");
            ed.MoveKeyPoint(1, new V2(12, -2), 0.3, true); One("punto spostato");
            // (un doppio clic sul bordo opposto non aggiunge punti di larghezza)
            Log($"  bordo opposto: punto {ed.InsertKeyPoint(PL.PointAt(e.Outer, 20), 0.3)}");
            ed.ToggleSmoothAt(1); One("curva"); ed.ToggleSmoothAt(1); One("dritto");
            ed.FinishEditLine();
            ed.Selected = e; ed.AddAlongside(true); Log($"  affianca sx: {Sum(ed.Project)}");
            ed.Selected = e; ed.AddAlongside(false); Log($"  affianca dx: {Sum(ed.Project)}");
            ed.Selected = e; ed.SetSelectedWidth(8); One("larghezza 8");
            ed.Selected = e; ed.ReverseSelected(); One("inverti");
            var tmp = Path.GetTempFileName() + ".ciclo"; ProjectFile.Save(tmp, ed.Project, ed.Data);
            var p2 = ProjectFile.ToProject(ProjectFile.Read(tmp), ed.Data!.Origin); p2.Regenerate();
            Log($"  {(Sum(p2) == Sum(ed.Project) && p2.Upgraded.Total == 0 ? "ok" : "ECCEZIONE prova fallita:")} riaperto uguale");
            ed.Selected = ed.Project.Elements[1]; ed.ConvertSelectedToPolygon(); Log($"  in poligono: {Sum(ed.Project)}");
            ed.Selected = e; ed.StartCut(); ed.CutClick(new V2(25, -10)); ed.CutClick(new V2(25, 12)); Log($"  taglio: {Sum(ed.Project)}");
            var dxf = Path.GetTempFileName() + ".dxf"; DxfWriter.Write(dxf, ed.Project, ed.Data, false, true); Log($"  dxf righe {File.ReadAllLines(dxf).Length}");
        });
        RunLegacy(Run, Log);
        Run("duebordi", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartTwoLines(ElementType.Ciclabile);
            ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3); ed.TraceFinish();
            ed.TraceClick(new V2(0, 3), 0.3); ed.TraceClick(new V2(20, 4), 0.3); ed.TraceFinish();
            Log($"duebordi: {Sum(ed.Project)}");
            ed.Selected = ed.Project.Elements[0]; ed.ConvertSelected(Editor.TrackKind.OneBorder, true); Log($"  a un bordo, destro: {Sum(ed.Project)}");
            ed.ConvertSelected(Editor.TrackKind.TwoBorders); Log($"  di nuovo a due: {Sum(ed.Project)}");
            ed.ConvertSelected(Editor.TrackKind.OneBorder, false); Log($"  a un bordo, sinistro: {Sum(ed.Project)}");
            var t = ed.Project.Elements[0]; ed.SetSelectedType(ElementType.FilareAlberi); Log($"  filare: {Sum(ed.Project)}");
            ed.SetSelectedType(ElementType.Ciclabile); Log($"  di nuovo tracciato: {Sum(ed.Project)}");

        });
        Run("poligoni", () => {
            var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = true };
            Element Poly(params (double x, double y)[] p) { ed.StartDrawElement(ElementType.Aiuola, polygon: true); foreach (var q in p) ed.TraceClick(new V2(q.x, q.y), 0.3); if (ed.Mode == Mode.Trace) ed.TraceFinish(); return ed.Project.Elements.Last(); }
            var a = Poly((50, 0), (60, 0), (60, 5), (50.05, 0.03));
            var b = Poly((60, 0), (70, 0), (70, 5), (60.02, 5));
            Log($"poligoni: {Sum(ed.Project)}");
            ed.GroupSel.Clear(); ed.GroupSel.Add(a); ed.GroupSel.Add(b); ed.MergeSel(); Log($"  unisci: {Sum(ed.Project)}");
            var c = Poly((-30, 10), (-10, 10), (-20, 0));   // segue il contorno dell'edificio?
            Log($"  su edificio: {Sum(ed.Project)}");
        });
        Run("poligono calamita", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = true, FollowOn = false };
            ed.StartDrawElement(ElementType.Marciapiede, side: 1); ed.TraceClick(new V2(0, -0.75), 0.3); ed.TraceClick(new V2(20.75, -0.75), 0.3); ed.ExtendClick(new V2(20.75, 20), 0.3); ed.FinishExtend();
            ed.StartDrawElement(ElementType.Aiuola, polygon: true);
            foreach (var q in new[] { (19.25, 5.0), (10.0, 10.0), (15.0, 0.75) }) ed.TraceClick(new V2(q.Item1, q.Item2), 0.3);
            ed.TraceFinish(); var p = ed.Project.Elements.Last(); ed.Selected = p; ed.StartEditLine();
            var ic = ed.FollowIcons(); Log($"poligono calamita: icone {ic.Count} {Sum(ed.Project)}");
            if (ic.Count > 0) { ed.ToggleFollowSide(ic[0].i); Log($"  segue: {Sum(ed.Project)}"); }
        });
        Run("punti dopo il disegno", () => {
            // finito il disegno con «Fine tracciato» (FinishEditLine diretto), riaprendo la linea si è in modifica
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Corsia, side: 1); ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3); ed.ExtendClick(new V2(30, 10), 0.3);
            bool during = ed.DrawSession; ed.FinishEditLine();
            ed.Selected = ed.Project.Elements[0]; ed.StartEditLine();
            Log($"punti: durante {during} dopo {ed.DrawSession} punti {ed.EditEdge!.Anchors!.Count}");
            ed.StartExtendPickEnd(-1); bool pick = ed.ExtendPicking; ed.ExtendClick(new V2(-10, 0), 0.3); ed.FinishExtend();
            Log($"  prolungato dall'inizio: scelta {pick} punti {ed.EditEdge!.Anchors!.Count} {Sum(ed.Project)}");
        });
        Run("calamita sfondo con punta", () => {
            // contorno con una punta tra i due nodi: il percorso è troppo lungo, la calamita non si attiva
            var d = new GpkgData();
            var lay = new GpkgLayer { Name = "aree", Role = 2 };
            var r = new Ring { Pts = new() { new V2(0, 0), new V2(8, 0), new V2(30, 20), new V2(9, 0), new V2(20, 0), new V2(20, -10), new V2(0, -10) }, Closed = true };
            r.Box = BBox.Of(r.Pts); lay.Rings.Add(r); d.Layers.Add(lay);
            var r2 = new Ring { Pts = new() { new V2(0, 5), new V2(10, 6), new V2(20, 5) } }; r2.Box = BBox.Of(r2.Pts); lay.Rings.Add(r2);
            var ed = new Editor { Data = d };
            EdgeAnchor A(double x, double y) => new EdgeAnchor { X = x, Y = y };
            Log($"calamita sfondo: punta {ed.BgPair(A(2, 0), A(18, 0))} linea {ed.BgPair(A(0, 5), A(20, 5))}");
        });
        Run("poligono calamita sfondo", () => {
            // poligono con due lati sul muro (spigolo a 20,0): la calamita segue il muro, si sgancia e si riaggancia
            var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = true };
            ed.StartDrawElement(ElementType.Aiuola, polygon: true);
            foreach (var q in new[] { (5.0, 0.0), (20.0, 10.0), (12.0, 14.0) }) ed.TraceClick(new V2(q.Item1, q.Item2), 0.3);
            if (ed.Mode == Mode.Trace) ed.TraceFinish();
            var p = ed.Project.Elements.Last(); ed.Selected = p; ed.StartEditLine();
            var ic = ed.FollowIcons(); Log($"poligono sfondo: icone {ic.Count} on {string.Join(",", ic.Select(x => x.on))} {Sum(ed.Project)}");
            if (ic.Count > 0) { ed.ToggleFollowSide(ic[0].i); Log($"  sganciato: {Sum(ed.Project)}"); ed.ToggleFollowSide(ic[0].i); Log($"  riagganciato: {Sum(ed.Project)}"); }
            ed.FinishEditLine();
        });
        Run("segui spento", () => {
            // «Segui il contorno» spento: proseguendo dal bordo lungo il muro, il bordo resta dritto (nessuna calamita attiva)
            foreach (var fo in new[] { true, false })
            {
                var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = fo };
                ed.StartDrawElement(ElementType.Marciapiede, chooseSide: true);
                ed.TraceClick(new V2(0, 0), 0.5); ed.TraceClick(new V2(10, 0), 0.5); ed.ChooseSide(-1);
                ed.ExtendClick(new V2(20, 15), 0.5); ed.FinishExtend();
                var an = ed.Project.Edges.First(x => x.Owner >= 0).Anchors!;
                Log($"segui {(fo ? "acceso" : "spento")}: calamite {an.Count(x => x.Follow)} {Sum(ed.Project)}");
            }
        });
        Run("variatore e aggancio", () => {
            // elemento affiancato (agganciato al bordo di un altro): con un variatore il lato agganciato resta sul bordo dell'altro
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Carreggiata, side: 1); ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(60, 0), 0.3); ed.FinishExtend();
            var b = ed.Project.Elements[0]; ed.Selected = b; ed.AddAlongside(false);
            var a = ed.Project.Elements[1];
            double Gap()
            {
                double best = double.MaxValue;
                foreach (var side in new[] { a.Inner, a.Outer })
                {
                    double mx = 0; double L = PL.Length(side);
                    for (int k = 1; k < 20; k++) { var q = PL.PointAt(side, L * k / 20); mx = Math.Max(mx, Math.Min(PL.Project(b.Inner, q).Distance, PL.Project(b.Outer, q).Distance)); }
                    best = Math.Min(best, mx);
                }
                return best;
            }
            Log($"variatore aggancio: prima scarto {F(Gap())} {Sum(ed.Project)}");
            ed.Selected = a; ed.StartVariator(); ed.ClickVar(PL.PointAt(a.Guide, 20)); ed.ClickVar(PL.PointAt(a.Guide, 30)); ed.ChangeVariator(0, 1.0);
            var an = ed.Project.Edges.First(x => x.Owner == a.Id).Anchors!;
            Log($"  con variatore: scarto {F(Gap())} punti {an.Count(x => !x.Auto)} {Sum(ed.Project)}");
            ed.MoveVarHandle(0, true, PL.PointAt(a.Guide, 35), true);
            Log($"  fine spostata: scarto {F(Gap())} punti {an.Count(x => !x.Auto)} T2 {F(a.Variators[0].T2)} {Sum(ed.Project)}");
            ed.RemoveVariator(0);
            Log($"  tolto: scarto {F(Gap())} punti {an.Count(x => !x.Auto)} {Sum(ed.Project)}");
        });
        Run("poligono nuovo punto", () => {
            // doppio clic su un lato in «Modifica poligono»: nuovo punto (anche sul lato di chiusura)
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Aiuola, polygon: true);
            foreach (var q in new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 10.0), (0.0, 10.0) }) ed.TraceClick(new V2(q.Item1, q.Item2), 0.3);
            if (ed.Mode == Mode.Trace) ed.TraceFinish();
            var p = ed.Project.Elements.Last(); ed.Selected = p; ed.StartEditLine();
            bool a1 = ed.InsertKeyPoint(new V2(5, 0.05), 0.3);
            bool a2 = ed.InsertKeyPoint(new V2(0.05, 5), 0.3);   // lato di chiusura
            var an = ed.EditEdge!.Anchors!;
            Log($"poligono nuovo punto: lato {a1} chiusura {a2} punti {an.Count(x => !x.Auto)} {Sum(ed.Project)}");
            ed.FinishEditLine();
        });
        Run("calamita edificio e volumi", () => {
            // edificio 30×20 (muri) diviso in due volumi 3D: tra due nodi sulla facciata la calamita segue l'edificio,
            // non la linea interna tra i volumi (anche se il percorso è più corto)
            var d = new GpkgData();
            Ring R(params (double x, double y)[] p) { var r = new Ring { Pts = p.Select(q => new V2(q.x, q.y)).ToList(), Closed = true }; r.Box = BBox.Of(r.Pts); return r; }
            var muri = new GpkgLayer { Name = "EDIFC", Role = (int)LayerRole.Muri }; muri.Rings.Add(R((0, 0), (30, 0), (30, 20), (0, 20)));
            var vol = new GpkgLayer { Name = "UN_VOL", Role = (int)LayerRole.Edifici3D };
            vol.Rings.Add(R((0, 0), (15, 0), (15, 20), (0, 20))); vol.Rings.Add(R((15, 0), (30, 0), (30, 20), (15, 20)));
            d.Layers.Add(muri); d.Layers.Add(vol);
            var ed = new Editor { Data = d };
            EdgeAnchor A(double x, double y) => new EdgeAnchor { X = x, Y = y };
            var an = new List<EdgeAnchor> { A(16, 0), A(28, 20) }; an[0].Follow = true;
            ed.TestRefreshBg(an);
            var bg = an[0].Bg ?? new();
            Log($"calamita edificio e volumi: segue {an[0].Follow} percorso {string.Join(" ", Enumerable.Range(0, bg.Count / 2).Select(k => $"({F(bg[2 * k])},{F(bg[2 * k + 1])})"))}");
            // «Aggancia bordi» spento sui muri e sui volumi: nessuna linea da seguire né punti a cui agganciarsi
            // livello nascosto alla vista: non aggancia anche con «Aggancia bordi» acceso
            muri.Visible = false; vol.Visible = false; an[0].Follow = true; ed.TestRefreshBg(an);
            Log($"  livelli nascosti: segue {an[0].Follow} aggancio {ed.FindSnap(new V2(16, 0.05), 0.3, true) != null}");
            muri.Visible = true; vol.Visible = true;
            muri.Snap = false; vol.Snap = false; an[0].Follow = true; ed.TestRefreshBg(an);
            Log($"  aggancia bordi spento: segue {an[0].Follow} aggancio {ed.FindSnap(new V2(16, 0.05), 0.3, true) != null}");
        });
        Run("creazione: S e calamita", () => {
            // in «creazione tracciato» i pulsanti S e calamita funzionano senza uscire dalla creazione
            var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = true };
            ed.StartDrawElement(ElementType.Marciapiede, chooseSide: true);
            ed.TraceClick(new V2(0, 0), 0.5); ed.TraceClick(new V2(10, 0), 0.5); ed.ChooseSide(-1);
            ed.ExtendClick(new V2(20, 15), 0.5);
            var fi = ed.FollowIcons(); var si = ed.SmoothIcons();
            if (fi.Count > 0) ed.ToggleFollowSide(fi[0].i);
            if (si.Count > 0) ed.ToggleSmoothAt(si[0].i);
            Log($"creazione S e calamita: calamite {fi.Count} S {si.Count} ancora in creazione {ed.DrawSession} prosegue {ed.EditExtend}");
            ed.FinishExtend();
        });
        Run("claude", () => {
            // strumento «disegna_elemento» (connettore per Claude): bordo con lato e larghezza, filare, poligono; l'interasse non c'è più
            var d = Data();
            JsonArray Pts(params (double x, double y)[] p) { var r = new JsonArray(); foreach (var q in p) r.Add(new JsonArray(q.x, q.y)); return r; }
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Marciapiede", ["modalita"] = "bordo", ["lato"] = "sinistra", ["larghezza"] = 2.5, ["punti"] = Pts((100, 0), (130, 0)) });
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "FilareAlberi", ["modalita"] = "bordo", ["larghezza"] = 7.0, ["punti"] = Pts((100, 20), (130, 20), (140, 30)) });
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Aiuola", ["modalita"] = "poligono", ["punti"] = Pts((100, 40), (110, 40), (110, 50)) });
            Log($"claude: {Sum(McpServer.TestEditor.Project)}");
            string no = ""; try { no = McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Carreggiata", ["modalita"] = "interasse", ["punti"] = Pts((0, 0), (9, 0)) })?.ToString() ?? ""; } catch (Exception ex) { no = ex.Message; }
            Log($"  interasse: {no}");
        });
        RunStack(Run, Log);
        if (a.Length > 0) File.WriteAllLines(a[0], outp);
        return outp.Any(l => l.Contains("ECCEZIONE")) ? 1 : 0;
    }
}
