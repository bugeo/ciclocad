using CicloCAD.Geometry;
using CicloCAD.IO;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;

namespace CicloCAD.Model;

/// <summary>
/// Aree libere (doppio clic su una parte della mappa senza elementi → «Crea elemento») e
/// selezione multipla (Maiusc+clic) per unire più elementi in un solo poligono.
/// </summary>
public partial class Editor
{
    static readonly GeometryFactory AreaGf = new();

    /// <summary>Parti scelte sulla mappa (doppio clic, poi Ctrl+clic per aggiungerne): aree dei livelli o spazi liberi.</summary>
    public readonly List<List<V2>> AreaParts = new();
    /// <summary>Elementi disegnati inclusi nella scelta (verranno uniti nel nuovo poligono).</summary>
    public readonly List<Element> MultiSel = new();
    /// <summary>Contorni uniti della scelta: uno per ogni gruppo di parti che si toccano.</summary>
    public readonly List<List<V2>> PickedRings = new();
    public bool HasPick => AreaParts.Count > 0 || MultiSel.Count > 0;
    public int PickCount => AreaParts.Count + MultiSel.Count;
    /// <summary>Le parti scelte racchiudono un vuoto (un elemento non può avere buchi).</summary>
    public bool PickHole;

    /// <summary>L'elemento sotto il punto: il più piccolo (sulla mappa sta sopra agli altri).</summary>
    public Element? ElementAt(V2 w) =>
        Project.Shown.Where(e => e.Polygon.Count >= 3 && PL.PointInRing(e.Polygon, w))
            .OrderByDescending(e => e.Under).ThenBy(e => e.Metrics.Area).FirstOrDefault()?.Real;   // strada e carreggiata stanno sotto

    static Polygon? ToPoly(IReadOnlyList<V2> ring)
    {
        if (ring.Count < 3) return null;
        var cs = ring.Select(p => new Coordinate(p.X, p.Y)).Append(new Coordinate(ring[0].X, ring[0].Y)).ToArray();
        try { var g = AreaGf.CreatePolygon(cs); return g.IsValid ? g : g.Buffer(0) as Polygon; } catch { return null; }
    }

    static List<V2> RingOf(Polygon p) =>
        p.ExteriorRing.Coordinates.Take(p.ExteriorRing.NumPoints - 1).Select(c => new V2(c.X, c.Y)).ToList();

    /// <summary>Toglie i doppioni e i vertici quasi allineati (sotto il centimetro); il contorno resta chiuso implicitamente.</summary>
    static List<V2> CleanRing(List<V2> pts)
    {
        var ring = PL.Dedup(new List<V2>(pts));
        if (ring.Count >= 2 && V2.Dist(ring[0], ring[^1]) < 1e-6) ring.RemoveAt(ring.Count - 1);
        var simp = PL.Simplify(new List<V2>(ring) { ring[0] }, 0.01);
        if (simp.Count >= 4) { simp.RemoveAt(simp.Count - 1); ring = simp; }
        return ring;
    }

    // ───────────────────────── Scelta delle aree ─────────────────────────

    /// <summary>Area della mappa sotto il punto: il più piccolo poligono dei livelli visibili (non gli edifici),
    /// altrimenti lo spazio libero tra edifici ed elementi disegnati.</summary>
    public List<V2>? AreaAt(V2 w)
    {
        if (Data != null)
        {
            var best = Data.Layers
                .Where(l => l.Visible && l.Role != 0 && l.Role != (int)LayerRole.Muri && l.Role != (int)LayerRole.Edifici3D)
                .SelectMany(l => l.Rings)
                .Where(r => r.Closed && r.Pts.Count >= 3 && r.Box.Contains(w) && PL.PointInRing(r.Pts, w))
                .Select(r => (r, a: Math.Abs(PL.RingArea(r.Pts))))
                .Where(x => x.a > 0.05)
                .OrderBy(x => x.a).FirstOrDefault();
            if (best.r != null) return CleanRing(best.r.Pts);
        }
        return FaceAt(w);
    }

    /// <summary>
    /// Area chiusa sotto il punto delimitata da tutte le linee visibili (livelli, edifici, elementi disegnati), entro 120 m.
    /// Se le linee non la chiudono (l'area arriverebbe al limite dei 120 m) non si sceglie niente: prima si prendeva lo spazio
    /// libero fino a 60 m, e veniva fuori un quadrato enorme.
    /// </summary>
    List<V2>? FaceAt(V2 w)
    {
        if (Data?.InsideBuilding(w) == true) return null;
        const double R = 120;
        var box = new BBox(w.X - R, w.Y - R, w.X + R, w.Y + R);
        var env = new Envelope(box.MinX, box.MaxX, box.MinY, box.MaxY);
        var lines = new List<NetTopologySuite.Geometries.Geometry>();
        void Add(IReadOnlyList<V2> pts, bool closed)
        {
            if (pts.Count < 2) return;
            var cs = pts.Select(q => new Coordinate(q.X, q.Y)).ToList();
            if (closed && V2.Dist(pts[0], pts[^1]) > 1e-9) cs.Add(cs[0]);
            var ls = AreaGf.CreateLineString(cs.ToArray());
            if (ls.EnvelopeInternal.Intersects(env)) lines.Add(ls);
        }
        if (Data != null)
            foreach (var l in Data.Layers.Where(l => l.Visible && l.Role != (int)LayerRole.Edifici3D))
                foreach (var r in l.Rings)
                    if (r.Box.Intersects(box)) Add(r.Pts, r.Closed);
        foreach (var e in Project.Built)
            if (e.Polygon.Count >= 3) Add(e.Polygon, true);
        if (lines.Count == 0) return null;
        // bordo dei 120 m: serve a chiudere le facce, ma una faccia che lo tocca non è un'area chiusa
        var frame = AreaGf.ToGeometry(env);
        lines.Add(frame.Boundary);
        try
        {
            var noded = AreaGf.BuildGeometry(lines).Union();
            var pz = new NetTopologySuite.Operation.Polygonize.Polygonizer();
            pz.Add(noded);
            var pt = AreaGf.CreatePoint(new Coordinate(w.X, w.Y));
            var face = pz.GetPolygons().OfType<Polygon>().Where(pg => pg.Contains(pt)).OrderBy(pg => pg.Area).FirstOrDefault();
            if (face == null || face.Area < 0.05) return null;
            var fe = face.EnvelopeInternal;
            if (fe.MinX <= env.MinX + 1e-6 || fe.MaxX >= env.MaxX - 1e-6 || fe.MinY <= env.MinY + 1e-6 || fe.MaxY >= env.MaxY - 1e-6) return null;
            return CleanRing(RingOf(face));
        }
        catch { return null; }
    }

    /// <summary>
    /// Doppio clic (add = false) comincia una nuova scelta; Ctrl+clic (add = true) aggiunge o toglie la parte sotto il punto.
    /// Sopra un elemento disegnato si sceglie l'elemento, altrove l'area della mappa.
    /// </summary>
    public void PickAt(V2 w, bool add)
    {
        SelectedSection = null; VarSel = -1;
        GroupSel.Clear();
        if (!add) { AreaParts.Clear(); MultiSel.Clear(); }
        // (un elemento già selezionato non entra nella scelta delle aree: gli elementi disegnati vanno nei gruppi)
        Selected = null;
        if (ElementAt(w) is { IsRoad: false } e)   // dentro una strada si scelgono le aree della mappa, non la strada
        {
            if (!MultiSel.Remove(e)) MultiSel.Add(e);
        }
        else
        {
            int i = AreaParts.FindIndex(r => PL.PointInRing(r, w));
            if (i >= 0) AreaParts.RemoveAt(i);
            else if (AreaAt(w) is { } ring) AreaParts.Add(ring);
            else { Message = "Qui le linee della mappa non chiudono un'area: disegnala con «Poligono»."; NotifyAll(); return; }
        }
        UpdatePick();
        Message = HasPick && PickBlocker() is { } why && why != "Niente di scelto." ? why
            : PickType is { } pt ? $"Scelti {AreaParts.Count + MultiSel.Count}: altri clic per aggiungere o togliere, poi «Conferma» in alto. Esc annulla." : "";
        NotifyAll();
    }

    void UpdatePick()
    {
        PickedRings.Clear(); PickHole = false;
        var polys = AreaParts.Select(ToPoly).Concat(MultiSel.Select(e => ToPoly(e.Polygon)))
            .Where(p => p != null).Cast<NetTopologySuite.Geometries.Geometry>().ToList();
        if (polys.Count == 0) return;
        try
        {
            var u = polys.Count == 1 ? polys[0] : CascadedPolygonUnion.Union(polys);
            // piccole fessure tra parti accostate (sotto i 5 cm) si chiudono
            if (polys.Count > 1) u = u.Buffer(0.05).Buffer(-0.05);
            for (int i = 0; i < u.NumGeometries; i++)
                if (u.GetGeometryN(i) is Polygon pg && pg.Area > 0.05)
                {
                    PickedRings.Add(CleanRing(RingOf(pg)));
                    if (pg.InteriorRings.Any(h => Math.Abs(NetTopologySuite.Algorithm.Area.OfRing(h.CoordinateSequence)) > 1.0)) PickHole = true;
                }
        }
        catch { PickedRings.Clear(); }
    }

    /// <summary>
    /// «Aggiungi elemento › Seleziona poligoni esistenti»: il tipo è già scelto e un clic semplice sulla mappa sceglie o
    /// toglie un'area o un elemento; «Crea …» li unisce in elementi di questo tipo.
    /// </summary>
    public ElementType? PickType;

    public void StartPickFor(ElementType t)
    {
        if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null;
        ClearPick(); PickType = t;
        Message = $"Clic sui poligoni della mappa o sugli elementi da unire in un «{Element.TypeLabel(t)}» (un altro clic li toglie); poi «Conferma» in alto. Esc annulla.";
        NotifyAll();
    }

    public void StopPickFor() { if (PickType == null) return; PickType = null; ClearPick(); Message = ""; NotifyAll(); }

    public void ClearPick() { AreaParts.Clear(); MultiSel.Clear(); PickedRings.Clear(); PickHole = false; GroupSel.Clear(); }

    /// <summary>Perché non si possono creare gli elementi dalla scelta (null = si può).</summary>
    public string? PickBlocker()
    {
        if (!HasPick || PickedRings.Count == 0) return "Niente di scelto.";
        if (MultiSel.FirstOrDefault(e => e.Error != null || e.Polygon.Count < 3) is { } bad) return $"{bad.Name} ha un errore.";
        var ids = MultiSel.Select(e => e.Id).ToHashSet();
        var deps = Project.Elements.Where(x => !ids.Contains(x.Id) && MultiSel.Any(m => Project.DependsOn(x, m.Id))
                                               && (x.Base.Kind != EdgeKind.Road || x.Other is { Kind: not EdgeKind.Road })).ToList();
        if (deps.Count > 0) return $"{string.Join(", ", deps.Select(d => d.Name))} {(deps.Count == 1 ? "è riempito" : "sono riempiti")} usando i lati degli elementi scelti: elimina prima {(deps.Count == 1 ? "quell'elemento" : "quegli elementi")}.";
        if (PickHole) return "Le parti scelte racchiudono un vuoto: aggiungilo con Ctrl+clic.";
        return null;
    }

    /// <summary>
    /// Crea gli elementi dalla scelta: le parti che si toccano si uniscono e ogni gruppo diventa un elemento poligono
    /// del tipo indicato. Gli elementi disegnati inclusi nella scelta vengono sostituiti dai nuovi.
    /// </summary>
    public void CreateFromPick(ElementType t)
    {
        if (PickBlocker() is { } why) { Message = why; NotifyAll(); return; }
        int group = MultiSel.FirstOrDefault()?.Group ?? -1;
        foreach (var m in MultiSel) FreezeLinksTo(m.Id);
        foreach (var m in MultiSel) { Project.Elements.Remove(m); Project.Edges.RemoveAll(x => x.Owner == m.Id); }
        var made = new List<Element>();
        foreach (var ring in PickedRings)
        {
            var e = new Element { Id = Project.NextId++, Type = t, Name = Project.NewName(t), Width = Element.DefaultWidth(t) };
            Adopt(e);
            if (group >= 0 && e.Group == 0) e.Group = group;
            Project.Elements.Add(e);
            MakePolygon(e, new List<V2>(ring));
            made.Add(e);
        }
        ClearPick();
        Project.Regenerate();
        Selected = made.Count == 1 ? made[0] : null;
        Message = made.Count > 1 ? $"Creati {made.Count} elementi." : "";
        NotifyAll();
    }

    // ───────────── «Unisci»: più elementi poligono scelti con Maiusc+clic che si toccano diventano uno solo ─────────────

    /// <summary>Contorno unito degli elementi poligono scelti, se si toccano e non racchiudono un vuoto (null = non si possono unire).</summary>
    public List<V2>? MergeRing()
    {
        if (GroupSel.Count < 2 || GroupSel.Any(e => e.Mode != ElementMode.Polygon || e.IsJunction || e.Error != null || e.Polygon.Count < 3)) return null;
        var polys = GroupSel.Select(e => ToPoly(e.Polygon)).ToList();
        if (polys.Any(x => x == null)) return null;
        try
        {
            // le fessure sotto i 5 cm si chiudono, come in «Crea elemento»
            var u = CascadedPolygonUnion.Union(polys.Cast<NetTopologySuite.Geometries.Geometry>().ToList()).Buffer(0.05).Buffer(-0.05);
            if (u is not Polygon pg) return null;   // più pezzi: non si toccano
            if (pg.InteriorRings.Any(h => Math.Abs(NetTopologySuite.Algorithm.Area.OfRing(h.CoordinateSequence)) > 1.0)) return null;
            return CleanRing(RingOf(pg));
        }
        catch { return null; }
    }

    /// <summary>Unisce gli elementi poligono scelti nel primo: tipo, nome, gruppo e opzioni restano quelli del primo scelto.</summary>
    public void MergeSel()
    {
        if (MergeRing() is not { } ring) return;
        var keep = GroupSel[0];
        var gone = GroupSel.Skip(1).ToList();
        var ids = GroupSel.Select(e => e.Id).ToHashSet();
        var deps = Project.Elements.Where(x => !ids.Contains(x.Id) && GroupSel.Any(m => Project.DependsOn(x, m.Id))
                                               && (x.Base.Kind != EdgeKind.Road || x.Other is { Kind: not EdgeKind.Road })).ToList();
        if (deps.Count > 0)
        {
            Message = $"{string.Join(", ", deps.Select(d => d.Name))} {(deps.Count == 1 ? "è riempito" : "sono riempiti")} usando i lati degli elementi scelti: elimina prima {(deps.Count == 1 ? "quell'elemento" : "quegli elementi")}.";
            NotifyAll(); return;
        }
        // gli elementi agganciati ai contorni restano dove sono
        foreach (var m in GroupSel) FreezeLinksTo(m.Id);
        foreach (var m in gone) { Project.Elements.Remove(m); Project.Edges.RemoveAll(x => x.Owner == m.Id); }
        MakePolygon(keep, ring);
        GroupSel.Clear();
        Project.Regenerate();
        Selected = keep;
        Message = $"{gone.Count + 1} poligoni uniti in {keep.Name}.";
        NotifyAll();
    }
}
