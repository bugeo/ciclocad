using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD.Model;

public enum Mode { Idle, Trace, SetWidth, EditLine, PickVar, PickSection, PlaceMarking, PlaceDriveway, PlaceManeuver, PlacePoint, HideFeatures, Cut, Join }

/// <summary>Punto agganciato: su un muro/livello dei dati (Layer, Ring) oppure su una linea del progetto (Line, Key).</summary>
public record SnapInfo(V2 P, GpkgLayer? Layer, int Ring, double RingStation, bool Vertex, Ring? Line = null, string? Key = null)
{
    public Ring? Geom => Line ?? Layer?.Rings[Ring];
    public bool SameLine(SnapInfo o) => Key != null ? Key == o.Key : Layer != null && Layer == o.Layer && Ring == o.Ring;
}

/// <summary>Stato e logica di interazione, indipendenti dall'interfaccia grafica.</summary>
public partial class Editor
{
    public Project Project = new();
    public GpkgData? Data;
    public Mode Mode;
    public string Message = "";

    // Tracciamento bordi
    public int TraceEdgeId;
    public List<V2> TracePts = new();
    public List<SnapInfo?> TraceSnaps = new();
    public List<bool> TraceAuto = new();
    public bool SnapOn = true, FollowOn = true;
    /// <summary>Finito il disegno l'elemento si salva subito (larghezza predefinita, lato proposto): niente passaggio intermedio.
    /// Il programma lo attiva; il server MCP e le prove lo lasciano spento per impostare larghezza e lato prima di salvare.</summary>
    public bool AutoCommit;
    /// <summary>Il progetto mostra l'anteprima di un riquadro aperto, non ancora confermata: niente cronologia e niente modifiche da fuori.</summary>
    public bool Previewing;

    // Nuovo elemento (bozza)
    public ElementType DraftType = ElementType.Marciapiede;
    public ElementMode DraftMode = ElementMode.Offset;
    public EdgeRef? DraftBase;
    public double DraftStart, DraftEnd;
    public double DraftWidth = 1.5;
    public double DraftSmooth = 0;
    public int DraftSide = 1;
    public EdgeRef? DraftOther;
    /// <summary>Si sta disegnando sulla mappa la linea (bordo o interasse) di un nuovo elemento.</summary>
    public bool DrawingElement;
    public bool DraftCentered;
    /// <summary>Tracciato da un bordo: lato scelto da chi disegna (1 = la linea è il bordo destro, l'elemento le sta a sinistra; −1 = bordo sinistro; 0 = lo propone il programma).</summary>
    public int DraftForcedSide;
    /// <summary>Il nuovo elemento è un poligono chiuso (non un tracciato).</summary>
    public bool DraftPolygon;

    // ── modifica della linea (punti chiave) ──
    public int EditEdgeId = -1;
    public int EditSel = -1;
    /// <summary>Si aggiungono punti in coda (+1) o in testa (-1); 0 = nessuno.</summary>
    public int EditExtend;
    Mode _editReturn = Mode.Idle;
    public RoadEdge? EditEdge => EditEdgeId >= 0 ? Project.FindEdge(EditEdgeId) : null;
    /// <summary>«Due bordi»: la seconda linea, modificata insieme alla prima (si lavora su quella toccata per ultima).</summary>
    public int EditEdgeId2 = -1;
    public RoadEdge? EditEdge2 => EditEdgeId2 >= 0 ? Project.FindEdge(EditEdgeId2) : null;

    /// <summary>Passa all'altra linea se la prova fallisce sulla linea attiva e riesce sull'altra.</summary>
    T OnEitherLine<T>(Func<T> test, Func<T, bool> ok)
    {
        var r = test();
        if (ok(r) || EditEdgeId2 < 0) return r;
        (EditEdgeId, EditEdgeId2) = (EditEdgeId2, EditEdgeId);
        var r2 = test();
        if (ok(r2)) { EditSel = -1; return r2; }
        (EditEdgeId, EditEdgeId2) = (EditEdgeId2, EditEdgeId);
        return r;
    }
    public Element? Preview;

    // Puntatore
    public V2? Mouse;
    public SnapInfo? Snap;

    // Selezione
    public Element? Selected;
    public int DragCp = -1;

    public event Action? StructureChanged;
    public event Action? Redraw;

    public void NotifyAll() { CheckSections(); StructureChanged?.Invoke(); Redraw?.Invoke(); }

    /// <summary>Verifica delle larghezze di tutte le sezioni (la linea diventa rossa se qualcosa è fuori norma).</summary>
    public void CheckSections()
    {
        foreach (var s in Project.Sections)
        {
            // dentro una strada valgono le sue caratteristiche
            s.Road = Project.RoadAt((s.A + s.B) * 0.5);
            if (s.Road is { } r) { s.Category = r.RoadCategory; s.Speed = r.RoadSpeed; s.OneWay = r.RoadOneWay; s.Bus = r.RoadBus; s.Ztl = r.RoadZtl; }
            try { s.Issues = SectionCheck.Run(s, SectionCalc.Compute(s, Project, Data)); }
            catch { s.Issues = new(); }
        }
    }
    public void NotifyRedraw() => Redraw?.Invoke();

    // ───────────────────────── Dati ─────────────────────────

    public void SetData(GpkgData d, Project? p = null)
    {
        Data = d;
        Project = p ?? new Project();
        Mode = Mode.Idle; Selected = null; Preview = null; TracePts.Clear(); TraceSnaps.Clear(); TraceAuto.Clear();
        Message = d.Geographic
            ? "Il file è in coordinate geografiche: è stato proiettato in metri locali. Per un DXF georiferito usa un GeoPackage in coordinate proiettate (es. EPSG:6707, 32632, 3003)."
            : "GeoPackage caricato. Controlla i livelli e conferma, poi scegli l'elemento da disegnare.";
        NotifyAll();
    }

    // ───────────────────────── Nuovo elemento ─────────────────────────

    /// <summary>Nuovo elemento: si disegna sulla mappa il suo bordo (l'elemento sta da un lato) o il suo interasse.</summary>

    /// <summary>«Due bordi»: si disegna la linea a destra, poi quella a sinistra; l'elemento sta tra le due.</summary>
    public bool DraftTwoLines;
    /// <summary>Linea a destra già disegnata (in attesa della sinistra).</summary>
    public RoadEdge? TwoFirst;

    public void StartTwoLines(ElementType t)
    {
        StartDrawElement(t, false);
        DraftTwoLines = true; TwoFirst = null;
        Message = $"«{Element.TypeLabel(t)}», tracciato irregolare: disegna il bordo DESTRO (si aggancia agli elementi se vuoi), doppio clic o Invio per finire.";
        NotifyAll();
    }

    /// <summary>«Disegna tracciato regolare»: dove sta l'elemento (a sinistra, al centro o a destra della linea) si sceglie dopo il secondo punto.</summary>
    public bool DraftChooseSide;
    /// <summary>Secondo punto messo: si aspetta il clic su una delle tre frecce.</summary>
    public bool SideChoosing;

    /// <summary>Scelta con le frecce: +1 l'elemento sta a sinistra della linea, 0 al centro (metà per parte), −1 a destra.</summary>
    public void ChooseSide(int k)
    {
        if (!SideChoosing || k is not (1 or 0 or -1)) return;
        SideChoosing = false; DraftChooseSide = false;
        DraftCentered = k == 0; DraftForcedSide = k;
        ContinueAsElement();
    }

    /// <summary>Anteprima dell'elemento per una delle tre scelte (stesso verso di <see cref="ChooseSide"/>).</summary>
    public List<V2>? SidePreview(int k)
    {
        var line = PL.Dedup(TracePts.ToList());
        if (line.Count < 2) return null;
        double w = DraftWidth;
        List<V2> a = k == 0 ? PL.OffsetProfile(line, _ => w / 2, 1, Array.Empty<double>(), 5) : line;
        var b = PL.OffsetProfile(line, _ => k == 0 ? w / 2 : w, k == 0 ? -1 : k, Array.Empty<double>(), 5);
        var poly = new List<V2>(a); poly.AddRange(Enumerable.Reverse(b));
        return poly;
    }

    public void StartDrawElement(ElementType t, bool centered, bool polygon = false, int side = 0, bool chooseSide = false)
    {
        DraftForcedSide = centered || polygon ? 0 : side;
        DraftChooseSide = chooseSide && !centered && !polygon; SideChoosing = false;
        if (Mode == Mode.Trace) TraceCancel();
        CancelDraft(false);
        DraftTwoLines = false; DropTwoFirst(); StackFrom = null;
        DraftType = t; DraftCentered = centered && !polygon; DraftPolygon = polygon; DraftMode = polygon ? ElementMode.Polygon : ElementMode.Offset;
        DraftWidth = Element.DefaultWidth(t);
        Selected = null;
        int n = 1; while (Project.Edges.Any(e => e.Name == $"Linea {n}")) n++;
        var edge = Project.AddEdge($"Linea {n}");
        edge.Owner = -2;
        StartTrace(edge.Id);
        DrawingElement = true;
        Message = (polygon ? $"Disegna il poligono di «{Element.TypeLabel(t)}»: clic su ogni vertice (si aggancia a muri ed elementi), doppio clic, Invio o clic sul primo punto per chiuderlo."
                  : DraftChooseSide ? $"Disegna una linea di «{Element.TypeLabel(t)}»: clic sul primo e sul secondo punto (si aggancia a muri ed elementi), poi scegli dove sta l'elemento."
                  : (centered ? $"Disegna la linea di «{Element.TypeLabel(t)}»" : side < 0 ? $"Disegna il bordo sinistro di «{Element.TypeLabel(t)}»" : side > 0 ? $"Disegna il bordo destro di «{Element.TypeLabel(t)}»" : $"Disegna il bordo di «{Element.TypeLabel(t)}»")
                  + ": clic per ogni punto (si aggancia a muri ed elementi), doppio clic o Invio per finire.");
        NotifyAll();
    }

    public double DraftBaseLength => DraftBase is { } r && Project.GetEdge(r) is { } b ? PL.Length(b) : 0;

    public void SetDraftWidth(double w)
    {
        DraftWidth = Math.Max(0.05, w);
        if (Mode == Mode.SetWidth) { BuildPreview(); NotifyRedraw(); }
    }

    public void SetDraftSmooth(double v)
    {
        DraftSmooth = Math.Max(0, v);
        if (Mode == Mode.SetWidth) { BuildPreview(); NotifyRedraw(); }
    }

    public void SetSelectedSmooth(double v)
    {
        if (Selected is not { Mode: ElementMode.Offset } e) return;
        e.Smooth = Math.Max(0, v);
        e.Profile.Clear();
        Project.Regenerate(); NotifyAll();
    }

    public void FlipDraftSide()
    {
        if (DraftCentered && Preview is { Centered: true }) return;
        DraftSide = -DraftSide;
        BuildPreview(); NotifyAll();
    }

    public void BuildPreview()
    {
        if (DraftBase is not { } b) { Preview = null; return; }
        if (DraftMode == ElementMode.Fill && DraftOther == null) { Preview = null; return; }
        Preview = new Element
        {
            Id = -1, Type = DraftType, Mode = DraftMode, Base = b,
            Start = Math.Min(DraftStart, DraftEnd), End = Math.Max(DraftStart, DraftEnd),
            Side = DraftSide, Width = DraftWidth, Smooth = DraftSmooth, Other = DraftOther,
            TwoLines = DraftTwoLines && DraftMode == ElementMode.Fill,
            Centered = DraftMode == ElementMode.Offset && DraftCentered && DraftBase is { Kind: EdgeKind.Road } bb && Project.FindEdge(bb.Id) is { Owner: -2 },
            ToEnd = Math.Max(DraftStart, DraftEnd) >= DraftBaseLength - 0.01,
            Name = Project.NewName(DraftType), OneWay = DraftType == ElementType.Corsia
        };
        Project.Build(Preview);
    }

    public void Commit()
    {
        if (Preview == null) { Message = DraftMode == ElementMode.Fill ? "Scegli prima il secondo bordo." : "Nessuna anteprima da disegnare."; NotifyAll(); return; }
        if (Preview.Error != null) { Message = Preview.Error; NotifyAll(); return; }
        var e = Preview;
        e.Id = Project.NextId++;
        if (e.Base.Kind == EdgeKind.Road && Project.FindEdge(e.Base.Id) is { Owner: -2 } own) { own.Owner = e.Id; own.Name = (e.TwoLines ? "Linea destra di " : "Linea di ") + e.Name; }
        if (e.TwoLines && e.Other is { Kind: EdgeKind.Road } ol && Project.FindEdge(ol.Id) is { Owner: -2 } own2) { own2.Owner = e.Id; own2.Name = "Linea sinistra di " + e.Name; }
        TwoFirst = null;
        Adopt(e);
        Project.Elements.Add(e);
        Project.Regenerate();
        Selected = e; Preview = null; DraftBase = null; DraftOther = null; DraftTwoLines = false;
        Mode = Mode.Idle;
        // un tracciato disegnato da un bordo diventa sempre un tracciato su interasse (il bordo disegnato resta il riferimento)
        if (KindOf(e) == TrackKind.OneBorder && e.Error == null && !e.IsTree && !e.IsPoint) ConvertToAxis(e, FollowOn);
        var from = StackFrom; StackFrom = null;
        Message = (e.IsStack && from is { } sf ? ContinueStack(e, sf) : null) ?? $"{e.Name} disegnato: {e.Metrics.Area:0.00} m². Puoi modificarne la larghezza o aggiungere un nuovo elemento.";
        NotifyAll();
    }

    public void CancelDraft(bool notify = true)
    {
        if (Mode == Mode.PickSection) { Mode = Mode.Idle; SectionA = null; Message = MovingSection != null ? "Spostamento annullato." : "Sezione annullata."; MovingSection = null; }
        if (Mode == Mode.PlaceMarking) { Mode = Mode.Idle; CrossPts.Clear(); Message = "Segnaletica annullata."; }
        if (Mode == Mode.PlaceDriveway) { Mode = Mode.Idle; DrivewayPts.Clear(); Message = "Passo carraio annullato."; }
        if (Mode == Mode.PlacePoint) { Mode = Mode.Idle; PointCenter = null; JunctionLegs = new(); JunctionFrom = new(); JunctionTarget = null; JunctionHover = null; Message = ""; }
        if (Mode == Mode.HideFeatures) { Mode = Mode.Idle; Message = HiddenSummary(); }
        if (Mode == Mode.Cut) { Mode = Mode.Idle; CutStart = null; Message = "Taglio annullato."; }
        if (Mode == Mode.Join) { Mode = Mode.Idle; JoinSel.Clear(); JoinFirst = JoinHover = null; Message = "Unione annullata."; }
        if (Mode == Mode.PlaceManeuver) { Mode = Mode.Idle; ManeuverPts.Clear(); Message = "Manovra annullata."; }
        ClearPick();
        if (Mode == Mode.PickVar) { Mode = Mode.Idle; VarStart = null; Message = "Variatore annullato."; }
        if (Mode == Mode.SetWidth)
        {
            // la linea disegnata per un elemento non confermato si butta
            if (DraftBase is { Kind: EdgeKind.Road } db && Project.FindEdge(db.Id) is { Owner: -2 } tmp) Project.Edges.Remove(tmp);
            if (DraftOther is { Kind: EdgeKind.Road } dob && Project.FindEdge(dob.Id) is { Owner: -2 } tmp2) Project.Edges.Remove(tmp2);
            DropTwoFirst(); StackFrom = null;
            Mode = Mode.Idle; Preview = null; DraftBase = null; DraftOther = null;
            Message = "Inserimento annullato.";
        }
        if (notify) NotifyAll();
    }

    /// <summary>Punto occupato da un edificio o da un elemento disegnato (la carreggiata non conta: gli altri elementi ci stanno sopra).</summary>
    bool Blocked(V2 q)
    {
        if (Data?.InsideObstacle(q) == true) return true;
        foreach (var e in Project.Shown)
            if (e.Type is not (ElementType.Carreggiata or ElementType.Rotatoria or ElementType.Giunzione) && !e.IsContainer && !e.IsTree && e.Polygon.Count >= 3 && PL.PointInRing(e.Polygon, q)) return true;
        return false;
    }

    /// <summary>Tipi che lungo il bordo di una carreggiata stanno dentro (sulla strada) o fuori (oltre il bordo).</summary>
    static bool GoesInsideRoad(ElementType t) => t is ElementType.ParcheggioInLinea or ElementType.ParcheggioPettine or ElementType.ParcheggioLisca or ElementType.SostaBus or ElementType.Corsia or ElementType.CorsiaDoppia
        or ElementType.CorsiaCiclabile or ElementType.Separatore;
    static bool GoesOutsideRoad(ElementType t) => t is ElementType.Marciapiede or ElementType.CiclabileBidirezionale or ElementType.CiclabileMono or ElementType.Aiuola
        or ElementType.Ciclopedonale;

    /// <summary>
    /// Sceglie il lato dell'offset: di norma a destra della linea; a sinistra se a destra c'è già qualcosa (edifici o elementi,
    /// non la carreggiata) e a sinistra no. Lungo il bordo di una carreggiata decide il tipo: parcheggi, corsie, corsie
    /// ciclabili e strisce gialle vanno dentro la carreggiata; marciapiedi, piste, aiuole e ciclopedonali fuori.
    /// </summary>
    public int SuggestSide()
    {
        if (DraftBase is not { } r) return -1;
        bool baseIsRoad = Project.Find(r.Id) is { Type: ElementType.Carreggiata } && r.Kind is EdgeKind.Outer or EdgeKind.Inner;
        if (!baseIsRoad)
        {
            if (r.Kind == EdgeKind.Outer && Project.Find(r.Id) is { Mode: ElementMode.Offset } po) return po.Side;
            if (r.Kind == EdgeKind.Inner && Project.Find(r.Id) is { Mode: ElementMode.Offset } pi) return -pi.Side;
        }
        var line = Project.GetEdge(r);
        if (line == null) return -1;
        var b = PL.Sub(line, Math.Min(DraftStart, DraftEnd), Math.Max(DraftStart, DraftEnd));
        double L = PL.Length(b);
        if (L < 0.05) return -1;
        double w = Math.Clamp(DraftWidth, 0.3, 4);
        int Score(int side)
        {
            int c = 0;
            for (int k = 1; k <= 9; k++)
            {
                var P = PL.PointAt(b, L * k / 10); var n = PL.TangentAt(b, L * k / 10).LeftNormal;
                if (Blocked(P + n * (side * w * 0.25))) c++;
                if (Blocked(P + n * (side * w * 0.75))) c++;
            }
            return c;
        }
        int sR = Score(-1), sL = Score(1);
        // lungo il bordo di una carreggiata: da che parte sta la carreggiata?
        int roadSide = 0;
        if (GoesInsideRoad(DraftType) || GoesOutsideRoad(DraftType))
        {
            var roads = Project.Shown.Where(e => e.Type == ElementType.Carreggiata && e.Error == null && e.Polygon.Count >= 3).ToList();
            int vote = 0, near = 0;
            for (int k = 1; k <= 9 && roads.Count > 0; k++)
            {
                var P = PL.PointAt(b, L * k / 10); var n = PL.TangentAt(b, L * k / 10).LeftNormal;
                foreach (var e in roads)
                {
                    var ring = e.Polygon.Append(e.Polygon[0]).ToList();
                    if (PL.Project(ring, P).Distance > 0.4) continue;
                    bool inL = PL.PointInRing(e.Polygon, P + n * 0.3), inR = PL.PointInRing(e.Polygon, P - n * 0.3);
                    if (inL == inR) continue;
                    near++; vote += inL ? 1 : -1;
                    break;
                }
            }
            if (near >= 5 && vote != 0) roadSide = Math.Sign(vote);
        }
        if (roadSide != 0)
        {
            int want = GoesInsideRoad(DraftType) ? roadSide : -roadSide;
            if (Score(want) <= Score(-want)) return want;
        }
        if (sR == 0 || sR <= sL) return -1;
        return 1;
    }

    // ───────────────────────── Selezione e modifica ─────────────────────────

    public void SelectAt(V2 w)
    {
        // tra gli elementi sotto il clic vince il più piccolo (come sulla mappa, dove sta sopra): un parcheggio dentro la carreggiata
        Selected = ElementAt(w);
        ClearPick();
        if (Selected != null) SelectedSection = null;
        SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null;
        NotifyAll();
    }

    public void Select(Element? e)
    {
        if (!ReferenceEquals(e, Selected)) { VarSel = -1; if (Mode == Mode.PickVar) { Mode = Mode.Idle; VarStart = null; } }
        if (e != null) { SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; }
        ClearPick();
        Selected = e; NotifyAll();
    }

    /// <summary>Linea trasversale all'elemento alla progressiva t (dal lato della linea al lato opposto).</summary>
    public (V2 a, V2 b) CrossLine(Element e, double t)
    {
        var P = PL.PointAt(e.Guide, t); var n = PL.TangentAt(e.Guide, t).LeftNormal; double w = e.WidthAt(t);
        if (e.Centered) return (P + n * (w / 2), P - n * (w / 2));
        var (an, far) = e.BandAt(t, w);
        return (P + n * an, P + n * far);
    }

    public V2 CpWorld(Element e, WidthPoint cp)
    {
        var P = PL.PointAt(e.Guide, cp.T);
        var n = PL.TangentAt(e.Guide, cp.T).LeftNormal;
        return P + n * (e.Centered ? cp.W : e.BandAt(cp.T, cp.W).far);
    }

    public int HitCp(V2 w, double tol)
    {
        if (Selected is not { Mode: ElementMode.Offset, Centered: false } e) return -1;
        for (int i = 0; i < e.Profile.Count; i++)
            if (V2.Dist(CpWorld(e, e.Profile[i]), w) < tol) return i;
        return -1;
    }

    /// <summary>Doppio clic sul bordo esterno: spezza la linea inserendo un punto di larghezza.</summary>
    public bool TryAddCp(V2 w, double tol)
    {
        if (Selected is not { Mode: ElementMode.Offset, Error: null, Centered: false, InStack: false } e) return false;
        var po = PL.Project(e.Outer, w);
        if (po.Distance > tol) return false;
        double L = PL.Length(e.Guide);
        double t = PL.Project(e.Guide, po.Point).Station;
        if (e.Profile.Count == 0)
        {
            e.Profile.Add(new WidthPoint { T = 0, W = e.Width });
            e.Profile.Add(new WidthPoint { T = L, W = e.Width });
        }
        if (e.Profile.Any(p => Math.Abs(p.T - t) < 0.05)) return false;
        e.Profile.Add(new WidthPoint { T = t, W = e.WidthAt(t) });
        e.Profile.Sort((a, b) => a.T.CompareTo(b.T));
        Project.Regenerate();
        DragCp = e.Profile.FindIndex(p => Math.Abs(p.T - t) < 1e-9);
        Message = $"Bordo spezzato a {t:0.00} m. Trascina il punto per cambiare la larghezza in quel punto.";
        NotifyAll();
        return true;
    }

    public void MoveCp(V2 w)
    {
        if (Selected is not { Mode: ElementMode.Offset } e || DragCp < 0 || DragCp >= e.Profile.Count) return;
        var cp = e.Profile[DragCp];
        double L = PL.Length(e.Guide);
        double lo = DragCp > 0 ? e.Profile[DragCp - 1].T + 0.05 : 0;
        double hi = DragCp < e.Profile.Count - 1 ? e.Profile[DragCp + 1].T - 0.05 : L;
        bool endpoint = DragCp == 0 || DragCp == e.Profile.Count - 1;
        double t = endpoint ? cp.T : Math.Clamp(PL.Project(e.Guide, w).Station, lo, hi);
        var P = PL.PointAt(e.Guide, t); var n = PL.TangentAt(e.Guide, t).LeftNormal;
        var (an0, far0) = e.BandAt(t);
        double wd = (V2.Dot(w - P, n) - an0) * (far0 >= an0 ? 1 : -1);
        cp.T = t; cp.W = Math.Clamp(Math.Round(wd, 2), 0.05, 100);
        Project.Regenerate();
        Message = $"Punto a {cp.T:0.00} m: larghezza {cp.W:0.00} m";
        NotifyAll();
    }

    public void RemoveCp(int i)
    {
        if (Selected is not { } e || i < 0 || i >= e.Profile.Count) return;
        e.Profile.RemoveAt(i);
        if (e.Profile.Count < 2) { e.Width = e.Profile.Count == 1 ? e.Profile[0].W : e.Width; e.Profile.Clear(); }
        Project.Regenerate(); NotifyAll();
    }

    /// <summary>Cambia il tipo dell'elemento selezionato; se il nome era quello automatico («Marciapiede 2»), si aggiorna.</summary>
    public void SetSelectedType(ElementType t)
    {
        if (Selected is not { } e || e.Type == t || e.IsStack || t == ElementType.Stack || e.InStack && !StackTypeOk(t)) return;
        var old = e.Type;
        bool autoName = System.Text.RegularExpressions.Regex.IsMatch(e.Name, "^" + System.Text.RegularExpressions.Regex.Escape(Element.TypeLabel(old)) + @" \d+$");
        if (autoName) { e.Name = ""; e.Name = Project.NewName(t); }   // calcolato prima del cambio: l'elemento non conta se stesso
        e.Type = t;
        if (t == ElementType.Corsia) e.OneWay = true;   // le corsie sono a senso unico (si può togliere nelle opzioni)
        foreach (var edge in Project.Edges.Where(x => x.Owner == e.Id)) edge.Name = "Linea di " + e.Name;
        Project.Regenerate();
        Message = $"{e.Name}: tipo cambiato da «{Element.TypeLabel(old)}» a «{Element.TypeLabel(t)}». Forma e larghezza restano le stesse.";
        NotifyAll();
    }

    /// <summary>Strisce di mezzeria dell'elemento selezionato: numero (-1 = automatico) e tipo.</summary>
    public void SetSelectedDividers(int count, DividerStyle style)
    {
        if (Selected is not { SupportsDividers: true } e) return;
        if (e.Dividers == count && e.DividerStyle == style) return;
        e.Dividers = count; e.DividerStyle = style;
        int n = e.EffectiveDividers;
        Message = n == 0 ? $"{e.Name}: nessuna striscia di mezzeria."
            : $"{e.Name}: {n} {(n == 1 ? "striscia" : "strisce")} di mezzeria ({style.ToString().ToLowerInvariant()}), {n + 1} parti larghe {e.Metrics.WMean / (n + 1):0.00} m.";
        NotifyAll();
    }

    public void SetSelectedStalls(bool on, double length, StallColor? color = null)
    {
        if (Selected is not { IsParking: true } e) return;
        e.StallLines = on; e.StallLength = Math.Clamp(Math.Round(length, 2), 0.5, 50);
        if (color is { } c) e.StallColor = c;
        Project.Regenerate();
        Message = "";
        NotifyAll();
    }

    /// <summary>Ciclopedonale: bici e pedoni separati (striscia continua a metà) oppure percorso misto.</summary>
    public void SetSelectedSeparated(bool on)
    {
        if (Selected is not { Type: ElementType.Ciclopedonale } e || e.Separated == on) return;
        e.Separated = on; e.DividerStyle = DividerStyle.Continua;
        Project.Regenerate();
        Message = "";
        NotifyAll();
    }

    public void SetSelectedHeight(double h)
    {
        if (Selected is not { HasHeight: true } e) return;
        e.Height = Math.Clamp(Math.Round(h, 2), 0, 2);
        Message = "";
        NotifyAll();
    }

    /// <summary>Pettine e lisca: larghezza degli stalli e (lisca) angolo.</summary>
    public void SetSelectedStallShape(double? width, double? angle)
    {
        if (Selected is not { IsParking: true } e) return;
        if (width is { } w) e.StallWidth = Math.Round(Math.Clamp(w, 1.5, 6), 2);
        if (angle is { } a) e.StallAngle = Math.Round(Math.Clamp(a, 20, 90));
        Project.Regenerate(); NotifyAll();
    }

    public void SetSelectedWidth(double value)
    {
        if (Selected is { IsPoint: true } pe)
        {
            pe.Width = pe.Type == ElementType.Rotatoria ? Math.Clamp(value, Math.Max(4, pe.IslandRadius + 2.5), 200) : Math.Clamp(value, 1, 30);
            Project.Regenerate(); NotifyAll(); return;
        }
        if (Selected is not { Mode: ElementMode.Offset } e) return;
        value = Math.Max(0.05, value);
        double delta = value - e.Width;
        // nello stack il minimo e il massimo scritti restano quelli; un elemento a larghezza costante resta costante
        if (e.InStack && !e.StackFixed)
        {
            if (e.DeltaMinus is { } dm) e.DeltaMinus = Math.Round(Math.Max(0, dm + delta), 4);
            if (e.DeltaPlus is { } dp) e.DeltaPlus = Math.Round(Math.Max(0, dp - delta), 4);
        }
        e.Width = value;
        foreach (var p in e.Profile) p.W = Math.Max(0.05, p.W + delta);
        Project.Regenerate(); NotifyAll();
    }

    public void FlipSelected()
    {
        if (Selected is not { Mode: ElementMode.Offset, InStack: false } e) return;
        e.Side = -e.Side; Project.Regenerate(); NotifyAll();
    }

    public void ResetProfile()
    {
        if (Selected is not { } e) return;
        e.Profile.Clear(); e.Variators.Clear(); Project.Regenerate(); NotifyAll();
    }

    // ───────────────────────── Conversione in poligono ─────────────────────────

    /// <summary>Si può convertire l'elemento selezionato in poligono? null = sì, altrimenti il motivo.</summary>
    public string? PolygonConversionBlocker()
    {
        if (Selected is not { } e) return "Nessun elemento selezionato.";
        if (StackBlocker(e) is { } sb) return sb;
        if (e.Mode == ElementMode.Polygon) return $"{e.Name} è già un poligono.";
        if (e.Error != null || e.Polygon.Count < 3) return $"{e.Name} ha un errore e non ha una forma da convertire.";
        var deps = Project.Elements.Where(x => x != e && Project.DependsOn(x, e.Id) && (x.Base.Kind != EdgeKind.Road || x.Other is { Kind: not EdgeKind.Road })).ToList();
        if (deps.Count > 0) return $"Non posso convertire {e.Name}: {string.Join(", ", deps.Select(d => d.Name))} {(deps.Count == 1 ? "è riempito" : "sono riempiti")} usando i suoi lati. Elimina prima {(deps.Count == 1 ? "quell'elemento" : "quegli elementi")}.";
        return null;
    }

    /// <summary>Elementi le cui linee sono agganciate al contorno dell'elemento selezionato (dopo la conversione non lo seguiranno più).</summary>
    public List<Element> LinkedToSelected()
    {
        if (Selected is not { } e) return new();
        var ids = Project.Edges.Where(ed => ed.Anchors?.Any(a => a.El == e.Id) == true && ed.Owner != e.Id).Select(ed => ed.Owner).ToHashSet();
        return Project.Elements.Where(x => ids.Contains(x.Id)).ToList();
    }

    /// <summary>
    /// Converte l'elemento tracciato selezionato in poligono: il contorno attuale diventa il poligono (non si torna indietro).
    /// Larghezza, variatori, strisce e lato non valgono più; restano tipo, nome e superficie.
    /// </summary>
    public void ConvertSelectedToPolygon()
    {
        if (PolygonConversionBlocker() is { } why) { Message = why; NotifyAll(); return; }
        var e = Selected!;
        double areaBefore = e.Metrics.Area;
        // contorno attuale, chiuso implicitamente; i vertici quasi allineati (sotto il centimetro) si tolgono
        var ring = CleanRing(e.Polygon);
        FreezeLinksTo(e.Id);
        // la linea dell'elemento diventa il contorno del poligono
        MakePolygon(e, ring);
        VarSel = -1;
        Project.Regenerate();
        Message = $"{e.Name} è ora un poligono di {e.Polygon.Count} vertici ({e.Metrics.Area:0.00} m², prima {areaBefore:0.00} m²). Puoi spostarne i vertici con «Modifica la linea».";
        NotifyAll();
    }

    /// <summary>Le linee agganciate al contorno dell'elemento restano dove sono: si congelano com'è ora, compreso il tratto che seguiva il contorno.</summary>
    void FreezeLinksTo(int elId, Func<RoadEdge, bool>? only = null)
    {
        var host = Project.Find(elId);
        foreach (var ed in Project.Edges)
        {
            if (ed.Anchors is not { } an || !an.Any(x => x.El == elId) || ed.Points.Count < 2 || only != null && !only(ed)) continue;
            var keys = an.Where(x => !x.Auto).ToList();
            var frozen = new List<EdgeAnchor>();
            foreach (var p in ed.Points)
            {
                // i vertici che coincidono con un punto chiave restano punti chiave (agganciati ad altri elementi, se lo erano)
                var k = keys.FirstOrDefault(x => V2.Dist(new V2(x.X, x.Y), p) < 0.01);
                if (k != null && !frozen.Contains(k)) { if (k.El == elId) { if (k.Vs != 0 && host != null && Project.AnchorPoint(host, k.S, k.Sd) is { } q) { k.Fx = q.X; k.Fy = q.Y; } k.El = -1; } k.Follow = false; frozen.Add(k); }
                else frozen.Add(new EdgeAnchor { X = p.X, Y = p.Y, Auto = true });
            }
            ed.Anchors = frozen;
        }
    }

    /// <summary>Rende l'elemento un poligono con il contorno dato (la sua linea diventa il contorno).</summary>
    void MakePolygon(Element e, List<V2> ring)
    {
        var closed = new List<V2>(ring) { ring[0] };
        var own = e.Base.Kind == EdgeKind.Road && Project.FindEdge(e.Base.Id) is { } be && be.Owner == e.Id ? be : null;
        if (own == null) { own = Project.AddEdge("Linea di " + e.Name); own.Owner = e.Id; }
        own.Points = ring; own.Anchors = null;
        e.Mode = ElementMode.Polygon; e.Base = new EdgeRef(EdgeKind.Road, own.Id); e.Other = null; e.TwoLines = false; e.RefSide = 0;
        e.Centered = false; e.Profile.Clear(); e.Variators.Clear(); e.Dividers = -1;
        e.Start = 0; e.End = PL.Length(closed); e.ToEnd = true; e.Side = 1;
    }

    public void DeleteSelected()
    {
        if (Selected is not { } e) return;
        if (DeleteStackPart(e)) return;
        var deps = Project.Elements.Where(x => x != e && Project.DependsOn(x, e.Id)).ToList();
        if (deps.Count > 0)
        {
            Message = $"Non posso eliminare {e.Name}: prima elimina gli elementi agganciati ({string.Join(", ", deps.Select(d => d.Name))}).";
            NotifyAll(); return;
        }
        Project.Elements.Remove(e);
        Project.Edges.RemoveAll(x => x.Owner == e.Id);
        Selected = null; Project.Regenerate();
        Message = $"{e.Name} eliminato.";
        NotifyAll();
    }

    public BBox Extent()
    {
        var b = Data?.Box ?? BBox.Empty;
        foreach (var e in Project.Edges) if (e.Points.Count > 0) b = b.Union(BBox.Of(e.Points));
        return b;
    }
}
