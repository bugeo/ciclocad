using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Conversione di un tracciato da un bordo a due bordi e viceversa. L'elemento resta dov'è e con la stessa forma (a parte la
/// larghezza, che con un bordo diventa costante: la media); chi è agganciato ai suoi lati e le sezioni restano dove sono.
/// </summary>
public partial class Editor
{
    /// <summary>I due soli tipi di tracciato; None: poligoni, alberi e tutto ciò che non è un tracciato con una larghezza.</summary>
    public enum TrackKind { None, OneBorder, TwoBorders }

    public static TrackKind KindOf(Element e) => e.IsTree || e.IsPoint || e.Mode == ElementMode.Polygon ? TrackKind.None
        : e.Mode == ElementMode.Fill ? TrackKind.TwoBorders : TrackKind.OneBorder;

    /// <summary>Nuova linea dell'elemento, con i punti dati (senza agganci).</summary>
    RoadEdge OwnLine(Element e, List<V2> pts, string name)
    {
        var ed = Project.AddEdge(name + " di " + e.Name);
        ed.Owner = e.Id; ed.Points = PL.Dedup(pts); ed.Anchors = null;
        return ed;
    }

    RoadEdge? OwnEdge(EdgeRef? r, Element e) => r is { Kind: EdgeKind.Road } rr && Project.FindEdge(rr.Id) is { } x && x.Owner == e.Id ? x : null;

    /// <summary>Toglie una linea dell'elemento se non la usa nessun altro.</summary>
    void DropOwnLine(RoadEdge? ed, Element e)
    {
        if (ed == null || ed.Owner != e.Id) return;
        if (Project.Elements.Any(x => x != e && Project.UsersOfEdge(ed.Id).Contains(x))) { ed.Owner = -1; return; }
        Project.Edges.Remove(ed);
    }

    /// <param name="keepRight">Da due bordi a uno: true = resta la linea di destra, false = quella di sinistra (null = la linea principale).</param>
    public void ConvertSelected(TrackKind to, bool? keepRight = null)
    {
        if (Selected is not { Error: null, InStack: false } e) return;
        var from = KindOf(e);
        if (from == to || from == TrackKind.None || to == TrackKind.None) return;
        if (e.Inner.Count < 2 || e.Outer.Count < 2) return;
        var links = new LegacyTracks.Links(Project, e);
        var inner = new List<V2>(e.Inner); var outer = new List<V2>(e.Outer);
        double wMean = e.Metrics.WMean > 0.05 ? e.Metrics.WMean : e.Width;
        var baseOwn = OwnEdge(e.Base, e);
        var otherOwn = OwnEdge(e.Other, e);
        bool swapped = false;
        if (to == TrackKind.TwoBorders)
        {
            var no = OwnLine(e, outer, "Linea");
            DropOwnLine(otherOwn, e);
            e.Other = new EdgeRef(EdgeKind.Road, no.Id);
            e.Mode = ElementMode.Fill; e.TwoLines = true; e.Centered = false;
            e.Profile = new(); e.Variators = new();
            Project.Build(e);
            links.Restore();
            NameLines(e);
            Message = $"{e.Name} ora sta tra due bordi: modifica la linea a destra o quella a sinistra.";
        }
        else // un bordo
        {
            // tenendo la linea dell'altro lato, le due linee si scambiano i ruoli
            if (keepRight is { } kr && BaseIsRight(e) is { } br && kr != br && e.Other is { } oref)
            {
                swapped = true;
                (inner, outer) = (outer, inner);
                (baseOwn, otherOwn) = (otherOwn, baseOwn);
                e.Base = oref; e.Start = 0; e.End = Project.GetEdge(oref) is { } og ? PL.Length(og) : e.End; e.ToEnd = true; e.Reverse = false;
            }
            // la linea che resta deve essere dell'elemento e andare nel verso di prima
            if (baseOwn == null || e.Reverse || V2.Dist(baseOwn.Points[0], inner[0]) > V2.Dist(baseOwn.Points[^1], inner[0]))
            {
                var nb = OwnLine(e, inner, "Linea");
                DropOwnLine(baseOwn, e);
                baseOwn = nb;
                e.Base = new EdgeRef(EdgeKind.Road, nb.Id); e.Start = 0; e.End = PL.Length(nb.Points); e.ToEnd = true; e.Reverse = false;
            }
            // il lato è quello verso il bordo opposto, rispetto al verso della linea
            double L = PL.Length(inner);
            var mid = PL.PointAt(inner, L / 2); var n = PL.TangentAt(inner, L / 2).LeftNormal;
            e.Side = V2.Dot(PL.Project(outer, mid).Point - mid, n) >= 0 ? 1 : -1;
            // larghezza: distanza media del bordo opposto dalla linea
            double OL = PL.Length(outer), sum = 0; int cnt = 0;
            for (double s = OL * 0.02; s <= OL * 0.98; s += 0.5) { sum += PL.Project(inner, PL.PointAt(outer, s)).Distance; cnt++; }
            e.Width = Math.Round(cnt > 0 ? sum / cnt : wMean, 2);
            DropOwnLine(otherOwn, e);
            e.Other = null; e.Mode = ElementMode.Offset; e.Centered = false; e.TwoLines = false; e.Smooth = 0;
            e.Profile = new(); e.Variators = new();
            baseOwn.Name = "Linea di " + e.Name;
            Project.Build(e);
            links.Restore(swapped);
            Message = $"{e.Name} ora ha un bordo solo, largo {e.Width:0.00} m: cambia la larghezza se serve.";
        }
        NotifyAll();
    }

    /// <summary>Nomi delle due linee secondo la loro posizione: «destra» quella con l'altra alla sua sinistra.</summary>
    void NameLines(Element e)
    {
        var a = OwnEdge(e.Base, e); var b = OwnEdge(e.Other, e);
        if (a == null || b == null) return;
        bool baseRight = BaseIsRight(e) ?? true;
        a.Name = (baseRight ? "Linea destra di " : "Linea sinistra di ") + e.Name;
        b.Name = (baseRight ? "Linea sinistra di " : "Linea destra di ") + e.Name;
    }

    /// <summary>Per un elemento a due bordi: la linea Base sta a destra (l'altra alla sua sinistra)?</summary>
    public bool? BaseIsRight(Element e)
    {
        if (e.Mode != ElementMode.Fill || e.Inner is not { Count: >= 2 } g || e.Outer is not { Count: >= 2 } og) return null;
        double L = PL.Length(g); var mid = PL.PointAt(g, L / 2); var n = PL.TangentAt(g, L / 2).LeftNormal;
        return V2.Dot(PL.Project(og, mid).Point - mid, n) >= 0;
    }
}
