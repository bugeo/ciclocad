using System.Globalization;
using System.Text.Json.Nodes;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>
/// Prove di regressione del disegno, senza interfaccia: CicloCAD --selftest [file.txt].
/// Tracciati da un bordo con le tre frecce, interasse e vertebre, curve, calamita (mappa ed elementi), elementi affiancati,
/// due bordi, poligoni (chiusura, unione, calamita), salvataggio e riapertura, taglio, DXF. Scrive una riga di misure per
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
            var lay = new GpkgLayer { Name = "muri", Obstacle = true };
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
            foreach (var k in new[] { 1, 0, -1 })
            {
                var ed = new Editor { Data = Data(), AutoCommit = true, FollowOn = true, SnapOn = true };
                ed.StartDrawElement(ElementType.Marciapiede, false, false, 0, chooseSide: true);
                ed.TraceClick(new V2(2, 0), 0.5); ed.TraceClick(new V2(20, 15), 0.5); ed.ChooseSide(k);
                ed.ExtendClick(new V2(30, 30), 0.5); ed.FinishExtend();
                Log($"1bordo k={k}: {Sum(ed.Project)}");
                var e = ed.Project.Elements[0]; ed.Selected = e; ed.StartEditLine();
                Log($"   ancore {string.Join(" ", ed.EditEdge!.Anchors!.Select(a => $"[{F(a.Fx)},{F(a.Fy)} Vs{a.Vs} El{a.El} F{(a.Follow?1:0)}]"))} icone {ed.FollowIcons().Count} SI {ed.SmoothIcons().Count}");
                ed.FinishEditLine();
            }
        });
        Run("interasse+vertebre", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Carreggiata, true);
            ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(30, 0), 0.3); ed.ExtendClick(new V2(50, 10), 0.3); ed.FinishExtend();
            var e = ed.Project.Elements[0]; ed.Selected = e; ed.StartEditLine();
            Log($"interasse: {Sum(ed.Project)}");
            ed.InsertKeyPoint(new V2(12, e.Width / 2 + 0.05), 0.3);
            Log($"  vertebra da bordo: {ed.EditEdge!.Anchors!.Count} {Sum(ed.Project)}");
            ed.StartAxisSide(1, 1); ed.MoveAxisSide(new V2(12, 6), 0.3, true);
            Log($"  sposta vertebra: {Sum(ed.Project)}");
            ed.ToggleSmoothAt(1); Log($"  curva: {Sum(ed.Project)}");
            ed.ToggleSmoothAt(1); Log($"  dritto: {Sum(ed.Project)}");
            ed.FinishEditLine();
            ed.Selected = e; ed.AddAlongside(true); Log($"  affianca sx: {Sum(ed.Project)}");
            ed.Selected = e; ed.AddAlongside(false); Log($"  affianca dx: {Sum(ed.Project)}");
            ed.Selected = e; ed.SetSelectedWidth(8); Log($"  larghezza 8: {Sum(ed.Project)}");
            ed.Selected = e; ed.ReverseSelected(); Log($"  inverti: {Sum(ed.Project)}");
            var tmp = Path.GetTempFileName() + ".ciclo"; ProjectFile.Save(tmp, ed.Project, ed.Data);
            var p2 = ProjectFile.ToProject(ProjectFile.Read(tmp), ed.Data!.Origin); p2.Regenerate();
            Log($"  riaperto: {Sum(p2)}");
            ed.Selected = ed.Project.Elements[1]; ed.ConvertSelectedToPolygon(); Log($"  in poligono: {Sum(ed.Project)}");
            ed.Selected = e; ed.StartCut(); ed.CutClick(new V2(25, -10)); ed.CutClick(new V2(25, 10)); Log($"  taglio: {Sum(ed.Project)}");
            var dxf = Path.GetTempFileName() + ".dxf"; DxfWriter.Write(dxf, ed.Project, ed.Data, false, true); Log($"  dxf righe {File.ReadAllLines(dxf).Length}");
        });
        Run("tipi: regolare, irregolare, poligono", () => {
            void Ok(bool ok, string what) => Log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
            List<V2> Closed(Element x) { var l = x.Inner.Concat(Enumerable.Reverse(x.Outer)).ToList(); l.Add(l[0]); return l; }
            Editor New() => new() { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            Project Reopen(Editor ed) { var p = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("x.ciclo", ed.Project, ed.Data)), ed.Data!.Origin); p.Regenerate(); return p; }
            Editor Regular(int k)
            {
                var ed = New();
                ed.StartDrawElement(ElementType.Marciapiede, false, false, 0, chooseSide: true);
                ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3);
                ed.ChooseSide(k); ed.ExtendClick(new V2(40, 5), 0.3); ed.FinishExtend();
                ed.Selected = ed.Project.Elements[0];
                return ed;
            }
            foreach (var k in new[] { 1, 0, -1 })
            {
                Log($"lato {k}");
                var ed = Regular(k); var e = ed.Selected!;
                Ok(Math.Abs(PL.Project(e.Inner, new V2(5, 0)).Distance - (k == 0 ? e.Width / 2 : k == 1 ? e.Width : 0)) < 0.02 && e.Centered && e.RefSide == -k, "la linea disegnata è " + (k == 0 ? "il centro" : "un bordo"));
                // vertebra: si sposta, la larghezza resta
                ed.StartEditLine(); double w = e.WidthAt(20); int i = ed.EditEdge!.Anchors!.FindIndex(q => Math.Abs(q.X - 20) < 1);
                ed.StartAxisSide(i, 1); ed.MoveAxisSide(new V2(20, 6), 0.3, true); ed.FinishEditLine();
                Ok(e.Profile.Count == 0 && Math.Abs(e.WidthAt(20) - w) < 0.01, $"vertebra spostata, larghezza uguale ({F(w)})");
                double area = e.Metrics.Area; var c0 = e.Inner.Concat(e.Outer).ToList();
                ed.ConvertSelectedToIrregular();
                Ok(e.Error == null && Editor.KindOf(e) == Editor.TrackKind.TwoBorders && e.RefSide == 0, "regolare → irregolare");
                Ok(Math.Abs(e.Metrics.Area - area) < 0.05 && c0.Max(p => PL.Project(Closed(e), p).Distance) < 0.03, $"resta dov'è ({F(area)} → {F(e.Metrics.Area)} m²)");
                var r = Reopen(ed).Elements[0]; Ok(Editor.KindOf(r) == Editor.TrackKind.TwoBorders && Math.Abs(r.Metrics.Area - e.Metrics.Area) < 0.02, "riaperto uguale");
                ed.ConvertSelectedToIrregular(); Ok(Editor.KindOf(e) == Editor.TrackKind.TwoBorders, "irregolare → irregolare: niente");
                ed.ConvertSelectedToPolygon(); Ok(ed.Selected is { Mode: ElementMode.Polygon, Error: null } q2 && Math.Abs(q2.Metrics.Area - area) < 0.1, "irregolare → poligono");
                ed.ConvertSelectedToIrregular(); Ok(ed.Selected is { Mode: ElementMode.Polygon }, "poligono → niente");
                var e2 = Regular(k); e2.ConvertSelectedToPolygon(); Ok(e2.Selected is { Mode: ElementMode.Polygon, Error: null }, "regolare → poligono");
            }
            // un elemento affiancato, agganciato al bordo
            foreach (var poly in new[] { false, true })
            {
            var v = Regular(1); v.AddAlongside(true); v.Selected = v.Project.Elements[0]; var b1 = v.Project.Elements[1]; double a1 = b1.Metrics.Area; var g1 = b1.Guide.ToList();
            if (poly) v.ConvertSelectedToPolygon(); else v.ConvertSelectedToIrregular();
            for (int n = 0; n < 3; n++) v.Project.Regenerate();
            Ok(v.Project.Elements.All(x => x.Error == null) && Math.Abs(b1.Metrics.Area - a1) < 0.1 && g1.Max(p => PL.Project(b1.Guide, p).Distance) < 0.02, (poly ? "in poligono" : "in irregolare") + ": l'elemento affiancato non si sposta");
            v.Project = Reopen(v); Ok(Math.Abs(v.Project.Elements[1].Metrics.Area - a1) < 0.1, "  e neanche riaprendo");
            }
        });
        Run("duebordi", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartTwoLines(ElementType.CiclabileBidirezionale);
            ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3); ed.TraceFinish();
            ed.TraceClick(new V2(0, 3), 0.3); ed.TraceClick(new V2(20, 4), 0.3); ed.TraceFinish();
            Log($"duebordi: {Sum(ed.Project)}");
        });
        Run("poligoni", () => {
            var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = true };
            Element Poly(params (double x, double y)[] p) { ed.StartDrawElement(ElementType.Aiuola, false, true); foreach (var q in p) ed.TraceClick(new V2(q.x, q.y), 0.3); if (ed.Mode == Mode.Trace) ed.TraceFinish(); return ed.Project.Elements.Last(); }
            var a = Poly((50, 0), (60, 0), (60, 5), (50.05, 0.03));
            var b = Poly((60, 0), (70, 0), (70, 5), (60.02, 5));
            Log($"poligoni: {Sum(ed.Project)}");
            ed.GroupSel.Clear(); ed.GroupSel.Add(a); ed.GroupSel.Add(b); ed.MergeSel(); Log($"  unisci: {Sum(ed.Project)}");
            var c = Poly((-30, 10), (-10, 10), (-20, 0));   // segue il contorno dell'edificio?
            Log($"  su edificio: {Sum(ed.Project)}");
        });
        Run("poligono calamita", () => {
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = true, FollowOn = false };
            ed.StartDrawElement(ElementType.Marciapiede, true); ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3); ed.ExtendClick(new V2(20, 20), 0.3); ed.FinishExtend();
            ed.StartDrawElement(ElementType.Aiuola, false, true);
            foreach (var q in new[] { (19.25, 5.0), (10.0, 10.0), (15.0, 0.75) }) ed.TraceClick(new V2(q.Item1, q.Item2), 0.3);
            ed.TraceFinish(); var p = ed.Project.Elements.Last(); ed.Selected = p; ed.StartEditLine();
            var ic = ed.FollowIcons(); Log($"poligono calamita: icone {ic.Count} {Sum(ed.Project)}");
            if (ic.Count > 0) { ed.ToggleFollowSide(ic[0].i); Log($"  segue: {Sum(ed.Project)}"); }
        });
        Run("vertebre dopo il disegno", () => {
            // finito il disegno con «Fine tracciato» (FinishEditLine diretto), riaprendo la linea si vedono tutte le vertebre
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Corsia, true); ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(20, 0), 0.3); ed.ExtendClick(new V2(30, 10), 0.3);
            bool during = ed.DrawSession; ed.FinishEditLine();
            ed.Selected = ed.Project.Elements[0]; ed.StartEditLine();
            Log($"vertebre: durante {during} dopo {ed.DrawSession} vertebre {ed.AxisVertebrae().Count}");
        });
        Run("calamita sfondo con punta", () => {
            // contorno con una punta tra i due nodi: il percorso è troppo lungo, la calamita non si attiva
            var d = new GpkgData();
            var lay = new GpkgLayer { Name = "aree" };
            var r = new Ring { Pts = new() { new V2(0, 0), new V2(8, 0), new V2(30, 20), new V2(9, 0), new V2(20, 0), new V2(20, -10), new V2(0, -10) }, Closed = true };
            r.Box = BBox.Of(r.Pts); lay.Rings.Add(r); d.Layers.Add(lay);
            var r2 = new Ring { Pts = new() { new V2(0, 5), new V2(10, 6), new V2(20, 5) } }; r2.Box = BBox.Of(r2.Pts); lay.Rings.Add(r2);
            var ed = new Editor { Data = d };
            EdgeAnchor A(double x, double y) => new EdgeAnchor { X = x, Y = y, Fx = x, Fy = y, Vs = 1, El = -1 };
            Log($"calamita sfondo: punta {ed.BgPair(A(2, 0), A(18, 0))} linea {ed.BgPair(A(0, 5), A(20, 5))}");
        });
        Run("poligono calamita sfondo", () => {
            // poligono con due lati sul muro (spigolo a 20,0): la calamita segue il muro, si sgancia e si riaggancia
            var ed = new Editor { Data = Data(), AutoCommit = true, SnapOn = true, FollowOn = true };
            ed.StartDrawElement(ElementType.Aiuola, false, true);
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
                ed.StartDrawElement(ElementType.Marciapiede, false, false, 0, chooseSide: true);
                ed.TraceClick(new V2(0, 0), 0.5); ed.TraceClick(new V2(10, 0), 0.5); ed.ChooseSide(-1);
                ed.ExtendClick(new V2(20, 15), 0.5); ed.FinishExtend();
                var an = ed.Project.Edges.First(x => x.Owner >= 0).Anchors!;
                Log($"segui {(fo ? "acceso" : "spento")}: calamite {an.Count(x => x.Follow)} {Sum(ed.Project)}");
            }
        });
        Run("variatore e aggancio", () => {
            // elemento affiancato (agganciato al bordo di un altro): con un variatore il lato agganciato resta sul bordo dell'altro
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Carreggiata, true); ed.TraceClick(new V2(0, 0), 0.3); ed.TraceClick(new V2(60, 0), 0.3); ed.FinishExtend();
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
            Log($"  con variatore: scarto {F(Gap())} vertebre {an.Count(x => !x.Auto)} {Sum(ed.Project)}");
            ed.MoveVarHandle(0, true, PL.PointAt(a.Guide, 35), true);
            Log($"  fine spostata: scarto {F(Gap())} vertebre {an.Count(x => !x.Auto)} T2 {F(a.Variators[0].T2)} {Sum(ed.Project)}");
            ed.RemoveVariator(0);
            Log($"  tolto: scarto {F(Gap())} vertebre {an.Count(x => !x.Auto)} {Sum(ed.Project)}");
        });
        Run("poligono nuovo punto", () => {
            // doppio clic su un lato in «Modifica poligono»: nuovo punto (anche sul lato di chiusura)
            var ed = new Editor { Data = new GpkgData(), AutoCommit = true, SnapOn = false };
            ed.StartDrawElement(ElementType.Aiuola, false, true);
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
            var muri = new GpkgLayer { Name = "EDIFC", Obstacle = true }; muri.Rings.Add(R((0, 0), (30, 0), (30, 20), (0, 20)));
            var vol = new GpkgLayer { Name = "UN_VOL", Is3D = true, Snap = false };
            vol.Rings.Add(R((0, 0), (15, 0), (15, 20), (0, 20))); vol.Rings.Add(R((15, 0), (30, 0), (30, 20), (15, 20)));
            d.Layers.Add(muri); d.Layers.Add(vol);
            var ed = new Editor { Data = d };
            EdgeAnchor A(double x, double y) => new EdgeAnchor { X = x, Y = y, Fx = x, Fy = y, Vs = 1, El = -1 };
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
            ed.StartDrawElement(ElementType.Marciapiede, false, false, 0, chooseSide: true);
            ed.TraceClick(new V2(0, 0), 0.5); ed.TraceClick(new V2(10, 0), 0.5); ed.ChooseSide(-1);
            ed.ExtendClick(new V2(20, 15), 0.5);
            var fi = ed.FollowIcons(); var si = ed.SmoothIcons();
            if (fi.Count > 0) ed.ToggleFollowSide(fi[0].i);
            if (si.Count > 0) ed.ToggleSmoothAt(si[0].i);
            Log($"creazione S e calamita: calamite {fi.Count} S {si.Count} ancora in creazione {ed.DrawSession} prosegue {ed.EditExtend}");
            ed.FinishExtend();
        });
        Run("claude", () => {
            // strumento «disegna_elemento» (connettore per Claude): bordo con lato e larghezza, interasse, poligono
            var d = Data();
            JsonArray Pts(params (double x, double y)[] p) { var r = new JsonArray(); foreach (var q in p) r.Add(new JsonArray(q.x, q.y)); return r; }
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Marciapiede", ["modalita"] = "regolare", ["lato"] = "sinistra", ["larghezza"] = 2.5, ["punti"] = Pts((100, 0), (130, 0)) });
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Carreggiata", ["modalita"] = "regolare", ["larghezza"] = 7.0, ["punti"] = Pts((100, 20), (130, 20), (140, 30)) });
            McpServer.TestCall(d, "disegna_elemento", new JsonObject { ["tipo"] = "Aiuola", ["modalita"] = "poligono", ["punti"] = Pts((100, 40), (110, 40), (110, 50)) });
            Log($"claude: {Sum(McpServer.TestEditor.Project)}");
        });
        RunIrregular(Run, Log);
        RunStack(Run, Log);
        RunJoin(Run, Log);
        RunCutIrregular(Run, Log);
        RunConnect(Run, Log);
        RunStackShape(Run, Log);
        RunStackNodes(Run, Log);
        Run("livelli gpkg", () =>
        {
            void Ok(bool ok, string what) => Log($"  {(ok ? "ok" : "ECCEZIONE prova fallita:")} {what}");
            GpkgLayer L(string name, string geom = "POLYGON", string? height = null) => new() { Name = name, GeomType = geom, HeightColumn = height };
            GpkgData D(params GpkgLayer[] ls) { var d = new GpkgData(); d.Layers.AddRange(ls); LayerProposals.Apply(d); return d; }
            // proposte: nome, aspetto 3D, altezza, ostacolo, occhio
            var lo = D(L("UN_VOL", height: "UN_VOL_AV"), L("EDIFC_CR_EDF_IS"), L("EDI_MIN_CR_EDF_IS"), L("AC_PED"), L("MU_SOS"), L("EL_DIV", "LINESTRING"), L("AC_VEI"), L("ALBERO", "POINT"), L("PT_QUO", "POINT"), L("AC_VEI_AC_VEI_SUP_SR"), L("EDIFC_IS_ME"));
            var src = new[] { "UN_VOL", "EDIFC_CR_EDF_IS", "EDI_MIN_CR_EDF_IS", "AC_PED", "MU_SOS", "EL_DIV", "AC_VEI", "ALBERO", "PT_QUO", "AC_VEI_AC_VEI_SUP_SR", "EDIFC_IS_ME" };
            var order = string.Join(" ", lo.Layers.Select(l => l.Name));
            Ok(order == "ALBERO EDIFC_CR_EDF_IS EDI_MIN_CR_EDF_IS MU_SOS AC_PED UN_VOL EL_DIV AC_VEI PT_QUO AC_VEI_AC_VEI_SUP_SR EDIFC_IS_ME", "ordine proposto: " + order);
            lo.Layers = src.Select(n => lo.Layers.First(l => l.Name == n)).ToList(); lo.ProposedOrder = src.ToList();   // sotto si guarda per posizione nel file
            void Is(int i, string title, Look3D look, double? h, bool obstacle, bool visible, bool snap = true)
            {
                var l = lo.Layers[i];
                Ok(l.Title == title && l.Look == look && (h == null || l.Height3D == h) && l.Obstacle == obstacle && l.Visible == visible && l.Snap == snap, $"{l.Name}: {l.Settings} {l.Look}");
            }
            Is(0, "Unità volumetriche", Look3D.Building, 10, false, true, false); Ok(lo.Layers[0].HeightFromFile, "volumi: altezza dal file");
            Is(1, "Edifici", Look3D.None, null, true, true); Is(2, "Edifici minori", Look3D.None, null, true, true);
            Is(3, "Marciapiedi e aree pedonali", Look3D.Slab, 0.15, false, true); Is(4, "Muri di sostegno", Look3D.Wall, 1.5, true, true); Is(5, "Cancellate, recinzioni e muretti", Look3D.Wall, 1.5, false, true);
            Is(6, "Carreggiate", Look3D.None, null, false, true); Is(7, "Alberi isolati", Look3D.Trees, null, false, true); Is(8, lo.Layers[8].Title, Look3D.None, null, false, false);
            Is(9, "Carreggiate (copia)", Look3D.None, null, false, false); Is(10, "Edifici (tetti)", Look3D.None, null, false, false);
            Ok(D(L("edifici")).Layers[0] is { Look: Look3D.Building, Height3D: 10, Obstacle: true }, "edifici senza volumi nel file: in 3D, 10 m");
            Ok(D(L("zona_A")).Layers[0] is { Title: "zona_A", Look: Look3D.None, Obstacle: false, Visible: true, Snap: true }, "nome non riconosciuto: com'è nel file, 3D e ostacolo spenti");

            // nel progetto si scrive solo ciò che cambia
            Ok(!ProjectFile.ToJson("x.ciclo", new Project(), lo).Contains("livelli"), "niente di cambiato: niente nel progetto");
            var v = lo.Layers[6]; v.Title = "Asfalto"; v.Is3D = true; v.Height3D = 0.4; v.Obstacle = true; v.Visible = false; lo.Layers[10].Visible = true; lo.Layers[0].HeightFromFile = false;
            var js = ProjectFile.ToJson("x.ciclo", new Project(), lo); var dto = ProjectFile.FromJson(js);
            Ok(dto.Layers!.Count == 3 && dto.Layers["UN_VOL"] is { HeightFromFile: false, Title: null, Is3D: null, Height: null }, "solo i tre livelli cambiati, solo i campi cambiati");
            var re = D(lo.Layers.Select(l => L(l.Name, l.GeomType, l.HeightColumn)).ToArray()); ProjectFile.ApplyLayerFlags(dto, re);
            Ok(re.Layers.All(l => l.Settings == lo.Layers.First(x => x.Name == l.Name).Settings), "riaperto uguale");
            // ordine: scritto solo se cambiato; con un altro file i livelli nuovi vanno dopo
            re.ApplyOrder(null); Ok(!ProjectFile.ToJson("x.ciclo", new Project(), re).Contains("ordine_livelli"), "ordine proposto: non si scrive");
            re.Layers.Reverse(); var ord = ProjectFile.FromJson(ProjectFile.ToJson("x.ciclo", new Project(), re));
            var re2 = D(re.Layers.Where(l => l.Name != "ALBERO").Select(l => L(l.Name, l.GeomType, l.HeightColumn)).Append(L("nuovo")).ToArray()); ProjectFile.ApplyLayerFlags(ord, re2);
            Ok(re2.Layers.Select(l => l.Name).SequenceEqual(re.Layers.Where(l => l.Name != "ALBERO").Select(l => l.Name).Append("nuovo")), "ordine cambiato: riaperto uguale, il livello nuovo in fondo");
            v.Title = "  "; Ok(v.Title == "Carreggiate", "nome vuoto: torna quello proposto");

            // ostacoli: un poligono e una linea (muro di 25 cm)
            var o = D(L("recinto"), L("rete", "LINESTRING")); foreach (var l in o.Layers) l.Obstacle = true;
            Ring R(bool closed, params (double, double)[] p) { var r = new Ring { Pts = p.Select(q => new V2(q.Item1, q.Item2)).ToList(), Closed = closed }; r.Box = BBox.Of(r.Pts); return r; }
            o.Layers[0].Rings.Add(R(true, (-10, 0), (-5, 0), (-5, 5), (-10, 5))); o.Layers[1].Rings.Add(R(false, (5, 0), (5, 5)));
            var areas = o.Obstacles(new BBox(-20, -20, 20, 20)).Select(x => x.shape.Area).ToList();
            Ok(areas.Count == 2 && Math.Abs(areas[0] - 25) < 1e-6 && Math.Abs(areas[1] - 1.25) < 1e-6 && o.InsideObstacle(new V2(-7, 2)) && !o.InsideObstacle(new V2(0, 2)), "ostacoli: " + string.Join(" ", areas.Select(F)));
        });
        RunStackContinue(Run, Log);
        RunFile(Run, Log);
        if (a.Length > 0) File.WriteAllLines(a[0], outp);
        return outp.Any(l => l.Contains("ECCEZIONE")) ? 1 : 0;
    }
}
