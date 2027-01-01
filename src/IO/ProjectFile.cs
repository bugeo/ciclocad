using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CicloCAD.Geometry;
using CicloCAD.Model;

namespace CicloCAD.IO;

/// <summary>
/// Salvataggio del progetto (.ciclo, JSON). Le coordinate sono assolute (CRS del GeoPackage), le misure in metri.
/// Regole del formato: ogni elemento contiene la sua linea; gli elementi di uno stack stanno nello stack, da sinistra a destra; ciò che
/// ha il valore normale o si ricalcola non si scrive.
/// </summary>
public static class ProjectFile
{
    /// <summary>3: formato semplificato. I file precedenti non si aprono.</summary>
    public const int FormatVersion = 3;

    /// <summary>Impostazioni dei livelli salvate nel progetto; quelle che mancano restano come proposte.</summary>
    public static void ApplyLayerFlags(Dto dto, GpkgData d)
    {
        d.ApplyOrder(dto.LayerOrder);
        foreach (var l in d.Layers)
        {
            var p = l.Proposed; var s = dto.Layers?.GetValueOrDefault(l.Name);
            l.Settings = s == null ? p : new(s.Title ?? p.Title, !(s.Hidden ?? !p.Visible), s.Snap ?? p.Snap, s.Is3D ?? p.Is3D, s.HeightFromFile ?? p.HeightFromFile, s.Height ?? p.Height, s.Obstacle ?? p.Obstacle);
        }
    }

    /// <summary>Solo ciò che è diverso dai valori proposti; null = niente da scrivere.</summary>
    static LayerDto? LayerOut(GpkgLayer l)
    {
        LayerSettings s = l.Settings, p = l.Proposed;
        var hidden = l.HiddenCount > 0 ? l.HiddenKeys.OrderBy(x => x).ToList() : null;
        if (s == p && hidden == null) return null;
        bool? Diff(bool a, bool b) => a == b ? null : a;
        return new LayerDto
        {
            Title = s.Title == p.Title ? null : s.Title, Hidden = Diff(!s.Visible, !p.Visible), Snap = Diff(s.Snap, p.Snap), Is3D = Diff(s.Is3D, p.Is3D),
            HeightFromFile = Diff(s.HeightFromFile, p.HeightFromFile), Height = s.Height == p.Height ? null : s.Height, Obstacle = Diff(s.Obstacle, p.Obstacle), HiddenFeatures = hidden
        };
    }

    public class Dto
    {
        [JsonPropertyName("versione")] public int Version { get; set; }
        [JsonPropertyName("geopackage")] public string? GpkgPath { get; set; }
        [JsonPropertyName("sistema_di_riferimento")] public string? Crs { get; set; }
        /// <summary>Origine delle coordinate locali usate dal programma.</summary>
        [JsonPropertyName("origine")] public double[]? Origin { get; set; }
        [JsonPropertyName("rotazione_vista")] public double? ViewRotation { get; set; }
        /// <summary>Livelli del GeoPackage con impostazioni diverse da quelle proposte, per nome nel file.</summary>
        [JsonPropertyName("livelli")] public Dictionary<string, LayerDto>? Layers { get; set; }
        /// <summary>Ordine dei livelli (nomi nel file, dall'alto), solo se diverso da quello proposto.</summary>
        [JsonPropertyName("ordine_livelli")] public List<string>? LayerOrder { get; set; }
        /// <summary>Minimi per tipo di elemento degli stack, solo quelli cambiati dall'utente.</summary>
        [JsonPropertyName("larghezze_minime_stack")] public Dictionary<string, double>? StackMins { get; set; }
        /// <summary>Linee che non sono di nessun elemento, usate da più elementi.</summary>
        [JsonPropertyName("linee")] public List<LineDto>? Lines { get; set; }
        [JsonPropertyName("elementi")] public List<ElementDto> Elements { get; set; } = new();
        [JsonPropertyName("gruppi")] public List<GroupDto>? Groups { get; set; }
        [JsonPropertyName("sezioni")] public List<SectionDto>? Sections { get; set; }
        [JsonPropertyName("segnaletica")] public List<MarkingDto>? Markings { get; set; }
        [JsonPropertyName("passi_carrai")] public List<DrivewayDto>? Driveways { get; set; }
        [JsonPropertyName("manovre")] public List<ManeuverDto>? Maneuvers { get; set; }
        [JsonPropertyName("note")] public List<NoteDto>? Notes { get; set; }
        [JsonPropertyName("foto")] public List<PhotoDto>? Photos { get; set; }
        /// <summary>Contatore degli identificativi: quello di un elemento cancellato non si riusa.</summary>
        [JsonPropertyName("prossimo_id")] public int NextId { get; set; }

        /// <summary>Oggetti dei livelli nascosti uno a uno: livello → chiavi.</summary>
        [JsonIgnore] public Dictionary<string, List<string>>? HiddenFeatures =>
            Layers?.Where(l => l.Value.HiddenFeatures is { Count: > 0 }).ToDictionary(l => l.Key, l => l.Value.HiddenFeatures!) is { Count: > 0 } d ? d : null;
    }
    public class LayerDto
    {
        /// <summary>Nome dato dall'utente.</summary>
        [JsonPropertyName("nome")] public string? Title { get; set; }
        [JsonPropertyName("nascosto")] public bool? Hidden { get; set; }
        [JsonPropertyName("aggancia")] public bool? Snap { get; set; }
        [JsonPropertyName("3d")] public bool? Is3D { get; set; }
        [JsonPropertyName("altezza_dal_file")] public bool? HeightFromFile { get; set; }
        [JsonPropertyName("altezza")] public double? Height { get; set; }
        [JsonPropertyName("ostacolo")] public bool? Obstacle { get; set; }
        /// <summary>Oggetti nascosti uno a uno (posizione assoluta).</summary>
        [JsonPropertyName("oggetti_nascosti")] public List<string>? HiddenFeatures { get; set; }
    }
    public class LineDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("punti")] public List<PointDto> Points { get; set; } = new();
    }
    /// <summary>Linea di un altro elemento, o una di «linee».</summary>
    public class LineRefDto
    {
        [JsonPropertyName("elemento")] public int? Element { get; set; }
        /// <summary>Dell'elemento irregolare si usa il secondo bordo.</summary>
        [JsonPropertyName("opposto")] public bool? Opposite { get; set; }
        [JsonPropertyName("linea")] public int? Line { get; set; }
    }

    public enum Track { regolare, irregolare, poligono }
    /// <summary>Lati nel verso della linea.</summary>
    public enum LR { sinistro, destro }
    public enum LegEnd { inizio, fine, lato }
    public enum BorderKind { esterno, interno }

    public class ElementDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("tipo")] public ElementType Type { get; set; }
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("gruppo")] public int? Group { get; set; }
        /// <summary>Assente per alberi, rotatorie, giunzioni ed elementi di uno stack.</summary>
        [JsonPropertyName("tracciato")] public Track? Track { get; set; }
        /// <summary>Solo se l'elemento ha una larghezza propria (regolari, chioma degli alberi).</summary>
        [JsonPropertyName("larghezza")] public double? Width { get; set; }
        [JsonPropertyName("raggio")] public double? Radius { get; set; }
        [JsonPropertyName("raggio_interno")] public double? InnerRadius { get; set; }
        /// <summary>Irregolari: larghezza minima da rispettare (assente = quella del tipo, 0 = nessun controllo).</summary>
        [JsonPropertyName("larghezza_minima")] public double? MinWidth { get; set; }

        // ── elementi di uno stack ──
        /// <summary>Lato dello stack da cui è messo in fila.</summary>
        [JsonPropertyName("dal_lato")] public LR? StackSide { get; set; }
        /// <summary>Di quanto può allargarsi e restringersi: assente = libero, 0 = bloccato.</summary>
        [JsonPropertyName("allargabile_di")] public double? DeltaPlus { get; set; }
        [JsonPropertyName("restringibile_di")] public double? DeltaMinus { get; set; }
        [JsonPropertyName("opzionale")] public bool? Optional { get; set; }
        [JsonPropertyName("cuscinetto")] public bool? Cushion { get; set; }
        [JsonPropertyName("dritto")] public bool? Straight { get; set; }
        // ── stack ──
        [JsonPropertyName("ottimizzato")] public bool? Optimized { get; set; }
        [JsonPropertyName("distanza_nodi")] public double? NodeDist { get; set; }

        // ── caratteristiche, solo se diverse da quelle normali ──
        [JsonPropertyName("altezza")] public double? Height { get; set; }
        [JsonPropertyName("senso_unico")] public bool? OneWay { get; set; }
        [JsonPropertyName("separata")] public bool? Separated { get; set; }
        [JsonPropertyName("mezzerie")] public int? Dividers { get; set; }
        [JsonPropertyName("stile_mezzerie")] public DividerStyle? DividerStyle { get; set; }
        [JsonPropertyName("linee_stalli")] public bool? StallLines { get; set; }
        [JsonPropertyName("lunghezza_stallo")] public double? StallLength { get; set; }
        [JsonPropertyName("larghezza_stallo")] public double? StallWidth { get; set; }
        [JsonPropertyName("angolo_stalli")] public double? StallAngle { get; set; }
        [JsonPropertyName("colore_stalli")] public StallColor? StallColor { get; set; }
        [JsonPropertyName("altezza_alberi")] public double? TreeHeight { get; set; }
        [JsonPropertyName("distanza_alberi")] public double? TreeSpacing { get; set; }
        [JsonPropertyName("tieni_alberi")] public bool? KeepTrees { get; set; }
        [JsonPropertyName("strada")] public RoadRulesDto? Road { get; set; }

        // ── geometria ──
        /// <summary>Larghezze diverse lungo la linea: [progressiva, larghezza].</summary>
        [JsonPropertyName("larghezze")] public List<double[]>? Profile { get; set; }
        [JsonPropertyName("variatori")] public List<VariatorDto>? Variators { get; set; }
        /// <summary>L'elemento comincia o finisce dentro la linea (progressive); assenti = tutta la linea.</summary>
        [JsonPropertyName("inizio")] public double? Start { get; set; }
        [JsonPropertyName("fine")] public double? End { get; set; }
        [JsonPropertyName("invertito")] public bool? Reverse { get; set; }
        /// <summary>Regolari: la linea è un bordo dell'elemento; assente = è l'interasse.</summary>
        [JsonPropertyName("linea_sul_bordo")] public LR? LineOn { get; set; }
        /// <summary>Interasse: bordo che fa da marciapiede per stalli, sosta bus e segnaletica.</summary>
        [JsonPropertyName("bordo_di_riferimento")] public LR? RefSide { get; set; }
        [JsonPropertyName("centro")] public double[]? Center { get; set; }
        /// <summary>Regolari: la linea disegnata. Poligoni: il contorno.</summary>
        [JsonPropertyName("linea")] public List<PointDto>? Line { get; set; }
        [JsonPropertyName("su_linea")] public LineRefDto? OnLine { get; set; }
        /// <summary>Irregolari: i due bordi; l'elemento va nel verso del primo.</summary>
        [JsonPropertyName("bordo")] public List<PointDto>? Border { get; set; }
        [JsonPropertyName("su_bordo")] public LineRefDto? OnBorder { get; set; }
        [JsonPropertyName("bordo_opposto")] public List<PointDto>? Opposite { get; set; }
        [JsonPropertyName("su_bordo_opposto")] public LineRefDto? OnOpposite { get; set; }
        /// <summary>Giunzione: le testate unite.</summary>
        [JsonPropertyName("unisce")] public List<LegDto>? Legs { get; set; }
        /// <summary>Stack: i suoi elementi, da sinistra a destra.</summary>
        [JsonPropertyName("elementi")] public List<ElementDto>? Elements { get; set; }
    }
    public class VariatorDto
    {
        [JsonPropertyName("da")] public double From { get; set; }
        [JsonPropertyName("a")] public double To { get; set; }
        [JsonPropertyName("variazione")] public double Delta { get; set; }
        [JsonPropertyName("mezzerie")] public int? Dividers { get; set; }
    }
    public class LegDto
    {
        [JsonPropertyName("elemento")] public int Element { get; set; }
        [JsonPropertyName("capo")] public LegEnd End { get; set; }
        [JsonPropertyName("punto")] public double[] P { get; set; } = new double[2];
    }
    /// <summary>Punto di una linea: [Est, Nord], o un oggetto se è agganciato, in curva o segue un bordo.</summary>
    [JsonConverter(typeof(PointConverter))]
    public class PointDto : PointData { }
    public class PointData
    {
        [JsonPropertyName("punto")] public double[] P { get; set; } = new double[2];
        /// <summary>Aggancio: elemento, suo bordo e progressiva lungo la sua linea.</summary>
        [JsonPropertyName("elemento")] public int? Element { get; set; }
        [JsonPropertyName("bordo")] public BorderKind? Border { get; set; }
        [JsonPropertyName("progressiva")] public double? Station { get; set; }
        /// <summary>È agganciato il nodo su questo bordo (assente = il punto della linea) e, se è agganciato alla mappa, dove sta.</summary>
        [JsonPropertyName("nodo")] public LR? Node { get; set; }
        [JsonPropertyName("posizione_nodo")] public double[]? NodeP { get; set; }
        /// <summary>Fino al punto dopo la linea segue il bordo agganciato; se è una linea dello sfondo, i suoi vertici.</summary>
        [JsonPropertyName("segue")] public bool? Follow { get; set; }
        [JsonPropertyName("sfondo")] public List<double[]>? Background { get; set; }
        /// <summary>Maniglia della curva di Bézier.</summary>
        [JsonPropertyName("curva")] public double[]? Curve { get; set; }
        /// <summary>Il tratto fino al punto dopo è una curva dolce.</summary>
        [JsonPropertyName("curva_dolce")] public bool? SmoothNext { get; set; }
        /// <summary>Vertice aggiunto seguendo un contorno, non cliccato.</summary>
        [JsonPropertyName("automatico")] public bool? Auto { get; set; }

        [JsonIgnore] public bool IsPlain => Element == null && Node == null && Follow == null && Background == null && Curve == null && SmoothNext == null && Auto == null;
    }
    class PointConverter : JsonConverter<PointDto>
    {
        public override PointDto Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType == JsonTokenType.StartArray) return new PointDto { P = Pair(JsonSerializer.Deserialize<double[]>(ref r, o)) };
            var d = JsonSerializer.Deserialize<PointData>(ref r, o)!;
            return new PointDto
            {
                P = Pair(d.P), Element = d.Element, Border = d.Border, Station = d.Station, Node = d.Node, NodeP = d.NodeP, Follow = d.Follow,
                Background = d.Background, Curve = d.Curve, SmoothNext = d.SmoothNext, Auto = d.Auto
            };
        }
        public override void Write(Utf8JsonWriter w, PointDto v, JsonSerializerOptions o)
        {
            if (v.IsPlain) JsonSerializer.Serialize(w, v.P, o); else JsonSerializer.Serialize<PointData>(w, v, o);
        }
        static double[] Pair(double[]? a) => a is { Length: 2 } ? a : throw new InvalidDataException("Un punto del progetto non ha due coordinate");
    }

    public class RoadRulesDto
    {
        [JsonPropertyName("categoria")] public RoadCategory Category { get; set; }
        [JsonPropertyName("velocita")] public int Speed { get; set; } = 50;
        [JsonPropertyName("senso_unico")] public bool? OneWay { get; set; }
        [JsonPropertyName("bus")] public bool? Bus { get; set; }
        [JsonPropertyName("ztl")] public bool? Ztl { get; set; }
    }
    public class GroupDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("nascosto")] public bool? Hidden { get; set; }
        [JsonPropertyName("colore")] public string? Color { get; set; }
    }
    public class SectionDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("a")] public double[] A { get; set; } = new double[2];
        [JsonPropertyName("b")] public double[] B { get; set; } = new double[2];
        [JsonPropertyName("girata")] public bool? Flip { get; set; }
        /// <summary>Elemento a cui la sezione è perpendicolare, progressiva e distanze di A e B dalla sua linea.</summary>
        [JsonPropertyName("elemento")] public int? ElementId { get; set; }
        [JsonPropertyName("progressiva")] public double? T { get; set; }
        [JsonPropertyName("distanza_a")] public double? OffA { get; set; }
        [JsonPropertyName("distanza_b")] public double? OffB { get; set; }
        [JsonPropertyName("strada")] public RoadRulesDto? Road { get; set; }
    }
    public class MarkingDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("tipo")] public MarkingKind Kind { get; set; }
        [JsonPropertyName("punto")] public double[] P { get; set; } = new double[2];
        /// <summary>Direzione di marcia in gradi (0 = Est, antiorario).</summary>
        [JsonPropertyName("direzione")] public double Angle { get; set; }
        [JsonPropertyName("larghezza")] public double Width { get; set; } = 3;
        /// <summary>Strisce pedonali: larghezza dell'attraversamento (lunghezza delle strisce).</summary>
        [JsonPropertyName("profondita")] public double? Depth { get; set; }
        /// <summary>Strisce pedonali disegnate come tracciato: punti relativi al punto di posa e alla direzione.</summary>
        [JsonPropertyName("punti_relativi")] public List<double[]>? Path { get; set; }
    }
    public class DrivewayDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("mezzo")] public DrivewayVehicle Vehicle { get; set; }
        [JsonPropertyName("ingresso")] public bool In { get; set; } = true;
        [JsonPropertyName("uscita")] public bool Out { get; set; } = true;
        [JsonPropertyName("cancello")] public double[] G { get; set; } = new double[2];
        [JsonPropertyName("corsie")] public List<DrivewayLaneDto>? Lanes { get; set; }
    }
    public class DrivewayLaneDto
    {
        /// <summary>Incrocio con il gambo.</summary>
        [JsonPropertyName("punto")] public double[] J { get; set; } = new double[2];
        /// <summary>Verso di marcia in gradi (0 = Est, antiorario).</summary>
        [JsonPropertyName("direzione")] public double Angle { get; set; }
        [JsonPropertyName("prima")] public double Back { get; set; } = 12;
        [JsonPropertyName("dopo")] public double Ahead { get; set; } = 12;
    }
    public class ManeuverDto
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("mezzo")] public DrivewayVehicle Vehicle { get; set; }
        /// <summary>Percorso dell'asse anteriore.</summary>
        [JsonPropertyName("percorso")] public List<double[]> Path { get; set; } = new();
    }
    public class NoteDto
    {
        /// <summary>Assente = tratto a penna.</summary>
        [JsonPropertyName("testo")] public string? Content { get; set; }
        [JsonPropertyName("colore")] public string Color { get; set; } = "#E53935";
        [JsonPropertyName("dimensione")] public double Size { get; set; }
        [JsonPropertyName("punti")] public List<double[]> Pts { get; set; } = new();
    }
    public class PhotoDto
    {
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("percorso")] public string Path { get; set; } = "";
        /// <summary>Percorso relativo alla cartella del progetto (se il progetto viene spostato).</summary>
        [JsonPropertyName("percorso_relativo")] public string? RelPath { get; set; }
    }

    static readonly JsonSerializerOptions Opts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new TypeConverter(), new JsonStringEnumConverter() }
    };

    /// <summary>Il tipo di un elemento. Si leggono anche i due nomi cambiati dopo nuovo54; si scrivono solo quelli nuovi.</summary>
    static bool TryType(string? s, out ElementType t) =>
        Enum.TryParse(s switch { "Parcheggio" => nameof(ElementType.ParcheggioInLinea), "Ciclabile" => nameof(ElementType.CiclabileBidirezionale), _ => s }, out t) && Enum.IsDefined(t);

    class TypeConverter : JsonConverter<ElementType>
    {
        public override ElementType Read(ref Utf8JsonReader r, Type _, JsonSerializerOptions o) =>
            r.TokenType == JsonTokenType.String && TryType(r.GetString(), out var t) ? t : throw new JsonException();
        public override void Write(Utf8JsonWriter w, ElementType t, JsonSerializerOptions o) => w.WriteStringValue(t.ToString());
    }

    // ───────────── scrittura ─────────────

    public static void Save(string path, Project p, GpkgData? data) => File.WriteAllText(path, ToJson(path, p, data));

    /// <summary>Il progetto come lo scriverebbe Save (serve anche a capire se ci sono modifiche non salvate).</summary>
    public static string ToJson(string path, Project p, GpkgData? data) => Serialize(ToDto(path, p, data));

    /// <summary>
    /// La stessa precisione dei dati nel programma (vedi Project.Clean): quello che si rilegge è esattamente quello che c'era.
    /// </summary>
    static double R(double v) => Project.Micron(v);
    static double? Unless(double v, double normal) => Math.Abs(v - normal) < 5e-10 ? null : R(v);
    static bool? Flag(bool v) => v ? true : null;
    static List<T>? Some<T>(IEnumerable<T> l) => l.ToList() is { Count: > 0 } r ? r : null;

    static Dto ToDto(string path, Project p, GpkgData? data)
    {
        V2 o = data?.Origin ?? new V2(0, 0);
        double[] Abs(V2 v) => new[] { R(v.X + o.X), R(v.Y + o.Y) };
        // appoggiata a un elemento la sezione si ricalcola dalle distanze: i capi al millimetro bastano
        double[] End(CrossSection s, V2 v) => s.ElementId == null ? Abs(v) : new[] { Math.Round(v.X + o.X, 3), Math.Round(v.Y + o.Y, 3) };
        static double Deg(double rad) => R(rad * 180 / Math.PI);

        PointDto Key(EdgeAnchor a) => new()
        {
            P = Abs(new V2(a.X, a.Y)),
            Element = a.El >= 0 ? a.El : null, Border = a.El >= 0 ? a.Sd < 0 ? BorderKind.interno : BorderKind.esterno : null, Station = a.El >= 0 ? R(a.S) : null,
            Node = a.Vs == 0 ? null : a.Vs > 0 ? LR.sinistro : LR.destro, NodeP = a.Vs != 0 && a.El < 0 ? Abs(new V2(a.Fx, a.Fy)) : null,
            Follow = Flag(a.Follow), Background = a.Bg?.Chunk(2).Where(q => q.Length == 2).Select(q => Abs(new V2(q[0], q[1]))).ToList(),
            Curve = a.Curve ? new[] { R(a.Hx), R(a.Hy) } : null, SmoothNext = Flag(a.SmoothNext), Auto = Flag(a.Auto)
        };
        // con i punti chiave la linea si ricalcola: si scrivono solo quelli
        List<PointDto> Points(RoadEdge e) => e.Anchors is { Count: >= 2 } an ? an.Select(Key).ToList() : e.Points.Select(v => new PointDto { P = Abs(v) }).ToList();

        // linee scritte dentro il loro elemento; le altre, se qualcuno le usa o si vedono, stanno in «linee»
        var own = new Dictionary<int, (int el, bool opposite)>();
        foreach (var e in p.Elements)
        {
            if (e.Base.Kind == EdgeKind.Road && p.FindEdge(e.Base.Id)?.Owner == e.Id) own[e.Base.Id] = (e.Id, false);
            if (e.Other is { Kind: EdgeKind.Road } b && p.FindEdge(b.Id)?.Owner == e.Id) own.TryAdd(b.Id, (e.Id, true));
        }
        var used = p.Elements.SelectMany(e => new[] { (EdgeRef?)e.Base, e.Other }).Where(r => r is { Kind: EdgeKind.Road }).Select(r => r!.Value.Id).ToHashSet();
        (List<PointDto>? line, LineRefDto? on) Line(Element e, EdgeRef? r)
        {
            if (r is not { Kind: EdgeKind.Road } rr || p.FindEdge(rr.Id) is not { } ed) return (null, null);
            if (!own.TryGetValue(ed.Id, out var w)) return (null, new LineRefDto { Line = ed.Id });
            return w.el == e.Id ? (Points(ed), null) : (null, new LineRefDto { Element = w.el, Opposite = Flag(w.opposite) });
        }

        ElementDto El(Element e)
        {
            bool point = e.IsPoint && e.Mode == ElementMode.Polygon, track = e.Mode != ElementMode.Polygon && !e.InStack, regular = track && e.Mode == ElementMode.Offset;
            var d = new ElementDto
            {
                Id = e.Id, Type = e.Type, Name = e.Name,
                Group = e.Group == 0 || e.InStack ? null : e.Group,   // nello stack vale il suo
                Width = regular || e.InStack || point && e.Type != ElementType.Rotatoria ? R(e.Width) : null,
                Radius = e.Type == ElementType.Rotatoria ? R(e.Width) : null, InnerRadius = e.Type == ElementType.Rotatoria ? R(e.InnerRadius) : null,
                MinWidth = e.HasMinWidth && e.MinWidthSet is { } mw ? R(mw) : null,
                Height = e.HasHeight ? Unless(e.Height, 0.15) : null,
                OneWay = e.OneWay == (e.Type == ElementType.Corsia) ? null : e.OneWay,   // la corsia di norma è a senso unico
                Separated = e.Type == ElementType.Ciclopedonale ? Flag(e.Separated) : null,
                Dividers = e.Dividers < 0 ? null : e.Dividers, DividerStyle = e.DividerStyle == default ? null : e.DividerStyle,
                StallLines = e.IsParking && !e.StallLines ? false : null,
                StallLength = e.IsParking ? Unless(e.StallLength, 5) : null,
                StallWidth = e.Type is ElementType.ParcheggioPettine or ElementType.ParcheggioLisca ? Unless(e.StallWidth, 2.5) : null,
                StallAngle = e.Type == ElementType.ParcheggioLisca ? Unless(e.StallAngle, 45) : null,
                StallColor = e.IsParking && e.StallColor != default ? e.StallColor : null,
                TreeHeight = e.IsTree ? Unless(e.TreeHeight, 8) : null,
                TreeSpacing = e.Type == ElementType.FilareAlberi ? Unless(e.TreeSpacing, 8) : null,
                KeepTrees = e.Type == ElementType.Aiuola && !e.KeepTrees ? false : null,
                Road = e.IsRoad ? Rules(e.RoadCategory, e.RoadSpeed, e.RoadOneWay, e.RoadBus, e.RoadZtl) : null,
                Reverse = Flag(e.Reverse)
            };
            if (e.InStack)
            {
                // linea, lato e variatori li calcola lo stack
                d.StackSide = e.StackSide >= 0 ? LR.sinistro : LR.destro;
                d.DeltaPlus = e.DeltaPlus is { } dp ? R(dp) : null; d.DeltaMinus = e.DeltaMinus is { } dm ? R(dm) : null;
                d.Optional = Flag(e.Optional); d.Cushion = Flag(e.Cushion); d.Straight = Flag(e.Straight);
                return d;
            }
            if (e.IsStack)
            {
                d.Optimized = Flag(e.Optimized); d.NodeDist = Unless(e.NodeDist, StackNodes.MinDist);
                d.Elements = Some(StackCalc.Items(p, e).Select(El));
            }
            if (e.IsJunction)
            {
                d.Legs = e.Legs.Select(l => new LegDto { Element = l.El, End = l.End switch { 0 => LegEnd.inizio, 1 => LegEnd.fine, _ => LegEnd.lato }, P = Abs(new V2(l.X, l.Y)) }).ToList();
                return d;
            }
            if (point)
            {
                if (p.FindEdge(e.Base.Id) is { Points.Count: >= 1 } c) d.Center = Abs(c.Points[0]);
                return d;
            }
            if (e.Mode == ElementMode.Fill)
            {
                d.Track = Track.irregolare;
                (d.Border, d.OnBorder) = Line(e, e.Base); (d.Opposite, d.OnOpposite) = Line(e, e.Other);
            }
            else
            {
                d.Track = regular ? Track.regolare : Track.poligono;
                (d.Line, d.OnLine) = Line(e, e.Base);
            }
            if (track)
            {
                double s0 = Math.Min(e.Start, e.End);
                d.Start = Unless(s0, 0); d.End = e.ToEnd ? null : R(Math.Max(e.Start, e.End));
                d.Profile = Some(e.Profile.Select(w => new[] { R(w.T), R(w.W) }));
                d.Variators = Some(e.Variators.Select(v => new VariatorDto { From = R(v.T1), To = R(v.T2), Delta = R(v.Delta), Dividers = v.DivDelta == 0 ? null : v.DivDelta }));
            }
            if (regular && !e.Centered) d.LineOn = e.Side >= 0 ? LR.destro : LR.sinistro;
            if (regular && e.Centered && e.RefSide != 0) d.RefSide = e.RefSide > 0 ? LR.sinistro : LR.destro;
            return d;
        }

        return new Dto
        {
            Version = FormatVersion, GpkgPath = data?.Path, Crs = string.IsNullOrEmpty(data?.Crs) ? null : data.Crs.Split(" (attenzione")[0], Origin = new[] { o.X, o.Y },
            ViewRotation = p.ViewRotation == 0 ? null : p.ViewRotation,
            Layers = data?.Layers.Select(l => (l.Name, dto: LayerOut(l))).Where(x => x.dto != null).ToDictionary(x => x.Name, x => x.dto!) is { Count: > 0 } ls ? ls : null,
            LayerOrder = data is { Reordered: true, ProposedOrder.Count: > 0 } ? data.Layers.Select(l => l.Name).ToList() : null,
            StackMins = p.StackMins.Count == 0 ? null : p.StackMins.OrderBy(m => m.Key).ToDictionary(m => m.Key.ToString(), m => R(m.Value)),
            Lines = Some(p.Edges.Where(e => !own.ContainsKey(e.Id) && (e.Owner == -1 || used.Contains(e.Id))).Select(e => new LineDto { Id = e.Id, Name = e.Name, Points = Points(e) })),
            // gli elementi di uno stack sono scritti nello stack
            Elements = p.Elements.Where(e => !(e.InStack && p.Find(e.StackId) is { IsStack: true })).Select(El).ToList(),
            Groups = Some(p.Groups.Select(g => new GroupDto { Id = g.Id, Name = g.Name, Hidden = Flag(!g.Visible), Color = g.Color })),
            Sections = Some(p.Sections.Select(s => new SectionDto
            {
                Id = s.Id, Name = s.Name, A = End(s, s.A), B = End(s, s.B), Flip = Flag(s.Flip),
                ElementId = s.ElementId, T = s.ElementId == null ? null : R(s.T), OffA = s.ElementId == null ? null : R(s.OffA), OffB = s.ElementId == null ? null : R(s.OffB),
                Road = s is { Category: RoadCategory.F, Speed: 50, OneWay: false, Bus: false, Ztl: false } ? null : Rules(s.Category, s.Speed, s.OneWay, s.Bus, s.Ztl)
            })),
            Markings = Some(p.Markings.Select(m => new MarkingDto
            {
                Id = m.Id, Kind = m.Kind, P = Abs(m.Pos), Angle = Deg(m.Angle), Width = R(m.Width), Depth = Unless(m.Depth, RoadMarking.CrossDepth),
                Path = m.Path?.Select(v => new[] { R(v.X), R(v.Y) }).ToList()
            })),
            Driveways = Some(p.Driveways.Select(d => new DrivewayDto
            {
                Id = d.Id, G = Abs(d.G), Vehicle = d.Vehicle, In = d.In, Out = d.Out,
                Lanes = d.Lanes.Select(l => new DrivewayLaneDto { J = Abs(l.J), Angle = Deg(Math.Atan2(l.Dir.Y, l.Dir.X)), Back = R(l.Back), Ahead = R(l.Ahead) }).ToList()
            })),
            Maneuvers = Some(p.Maneuvers.Select(m => new ManeuverDto { Id = m.Id, Vehicle = m.Vehicle, Path = m.Path.Select(Abs).ToList() })),
            Notes = Some(p.Annotations.Select(a => new NoteDto { Content = a.IsText ? a.Text ?? "" : null, Color = a.Color, Size = R(a.Size), Pts = a.Pts.Select(Abs).ToList() })),
            Photos = Some(p.Photos.Select(f => new PhotoDto { Path = f.Path, Name = f.Name, RelPath = Rel(Path.GetDirectoryName(Path.GetFullPath(path)), f.Path) })),
            NextId = p.NextId
        };
    }

    static RoadRulesDto Rules(RoadCategory c, int speed, bool oneWay, bool bus, bool ztl) => new() { Category = c, Speed = speed, OneWay = Flag(oneWay), Bus = Flag(bus), Ztl = Flag(ztl) };

    public static string Serialize(Dto dto)
    {
        var sb = new System.Text.StringBuilder();
        Write(sb, JsonSerializer.SerializeToNode(dto, Opts)!, "", 0);
        return sb.Append('\n').ToString();
    }

    /// <summary>JSON facile da leggere: ciò che sta in una riga resta in una riga (un punto, un elemento di uno stack), il resto va a capo.</summary>
    static void Write(System.Text.StringBuilder sb, JsonNode n, string indent, int used)
    {
        const int Max = 110;
        if (n is JsonValue) { sb.Append(n.ToJsonString(Opts)); return; }
        int start = sb.Length;
        if (indent.Length > 0 && Inline(sb, n, start + Max - indent.Length - used)) return;
        sb.Length = start;
        string inner = indent + "  ", sep = "";
        bool arr = n is JsonArray;
        sb.Append(arr ? '[' : '{');
        foreach (var (k, v) in Children(n))
        {
            sb.Append(sep).Append('\n').Append(inner); sep = ",";
            string key = k == null ? "" : Quote(k) + ": ";
            sb.Append(key); Write(sb, v, inner, key.Length);
        }
        if (sep != "") sb.Append('\n').Append(indent);
        sb.Append(arr ? ']' : '}');
    }

    static IEnumerable<(string? key, JsonNode node)> Children(JsonNode n) =>
        n is JsonArray a ? a.Select(x => ((string?)null, x!)) : n.AsObject().Select(x => ((string?)x.Key, x.Value!));
    static string Quote(string s) => JsonSerializer.Serialize(s, Opts);

    /// <summary>Prova a scrivere tutto in una riga; falso appena supera la lunghezza data.</summary>
    static bool Inline(System.Text.StringBuilder sb, JsonNode n, int end)
    {
        if (n is JsonValue) sb.Append(n.ToJsonString(Opts));
        else
        {
            string sep = ""; bool arr = n is JsonArray;
            sb.Append(arr ? "[" : "{ ");
            foreach (var (k, v) in Children(n))
            {
                sb.Append(sep); sep = ", ";
                if (k != null) sb.Append(Quote(k)).Append(": ");
                if (!Inline(sb, v, end)) return false;
            }
            sb.Append(arr ? "]" : " }");
        }
        return sb.Length <= end;
    }

    static string? Rel(string? dir, string file)
    {
        try { return dir == null ? null : Path.GetRelativePath(dir, file); } catch { return null; }
    }

    /// <summary>Foto del progetto: percorso salvato, oppure relativo alla cartella del progetto, oppure accanto al progetto.</summary>
    /// <summary>Nome del file da un percorso scritto su Windows o su Mac/Linux (le barre di entrambi valgono come separatori).</summary>
    public static string AnyFileName(string path) => path.Split('\\', '/').LastOrDefault(x => x.Length > 0) ?? path;

    /// <summary>Percorso relativo salvato su un altro sistema: si usano i separatori di questo.</summary>
    public static string LocalRel(string rel) => rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    public static void LoadPhotos(Dto dto, Project p, string projectPath, V2 origin)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? "";
        foreach (var f in dto.Photos ?? new())
        {
            string path = Path.IsPathRooted(f.Path) ? f.Path : Path.GetFullPath(Path.Combine(dir, LocalRel(f.Path)));
            if (!File.Exists(path) && f.RelPath != null && File.Exists(Path.Combine(dir, LocalRel(f.RelPath)))) path = Path.GetFullPath(Path.Combine(dir, LocalRel(f.RelPath)));
            if (!File.Exists(path) && File.Exists(Path.Combine(dir, AnyFileName(f.Path)))) path = Path.Combine(dir, AnyFileName(f.Path));
            var r = new PhotoInsertRef { Path = path, Name = f.Name };
            RefreshPhoto(r, origin);
            p.Photos.Add(r);
        }
    }

    public static string PhotoSidecar(string photo) => Path.ChangeExtension(photo, null) + ".fotoinserimento.json";

    /// <summary>Rilegge dai file accanto alla foto la fotocamera e il numero di punti.</summary>
    public static void RefreshPhoto(PhotoInsertRef r, V2 origin)
    {
        r.Missing = !File.Exists(r.Path);
        r.Cam = null; r.Pairs = 0;
        try
        {
            var sc = PhotoSidecar(r.Path);
            if (!File.Exists(sc)) return;
            var f = PhotoInsertFile.Load(sc);
            r.Pairs = f.Pairs.Count;
            if (f.Camera is { } c)
            {
                r.Cam = new V2(c.X - origin.X, c.Y - origin.Y);
                r.Yaw = c.Yaw;
                r.HFov = c.W > 0 && c.F > 0 ? c.HFov : 60;
            }
        }
        catch { }
    }

    // ───────────── lettura ─────────────

    public static Dto FromJson(string json)
    {
        using (var doc = JsonDocument.Parse(json))
        {
            // un file del formato vecchio si leggerebbe come un progetto vuoto: meglio dirlo che rischiare di salvarci sopra
            int v = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("versione", out var q) && q.TryGetInt32(out var n) ? n : 0;
            if (v < FormatVersion) throw new InvalidDataException("il file è nel formato di una versione precedente di CicloCAD, che non si può più aprire.");
            if (v > FormatVersion) throw new InvalidDataException("il file è stato salvato con una versione più recente di CicloCAD: aggiorna il programma.");
        }
        try { return JsonSerializer.Deserialize<Dto>(json, Opts) ?? throw new InvalidDataException("File di progetto non valido"); }
        catch (JsonException x) { throw new InvalidDataException($"il file contiene un valore che questa versione di CicloCAD non riconosce, in «{x.Path}».", x); }
    }

    public static Dto Read(string path) => FromJson(File.ReadAllText(path));

    public static Project ToProject(Dto dto, V2 origin)
    {
        var p = new Project { NextId = Math.Max(1, dto.NextId), ViewRotation = dto.ViewRotation ?? 0 };
        V2 Loc(double[] a) => new(a[0] - origin.X, a[1] - origin.Y);
        List<V2> Locs(IEnumerable<double[]> l) => l.Where(a => a.Length >= 2).Select(Loc).ToList();
        foreach (var (k, v) in dto.StackMins ?? new())
            if (TryType(k, out var mt) && v is >= 0.05 and <= 50) p.StackMins[mt] = v;

        EdgeAnchor Key(PointDto d)
        {
            var q = Loc(d.P); var f = d.Node != null && d.Element == null ? Loc(d.NodeP ?? d.P) : new V2(0, 0);
            return new EdgeAnchor
            {
                X = q.X, Y = q.Y, El = d.Element ?? -1, S = d.Station ?? 0, Sd = d.Border == BorderKind.interno ? -1 : 1,
                Vs = d.Node switch { LR.sinistro => 1, LR.destro => -1, _ => 0 }, Fx = f.X, Fy = f.Y,
                Follow = d.Follow ?? false, Bg = d.Background is { } bg ? Locs(bg).SelectMany(v => new[] { v.X, v.Y }).ToList() : null,
                Curve = d.Curve is { Length: 2 }, Hx = d.Curve is { Length: 2 } h ? h[0] : 0, Hy = d.Curve is { Length: 2 } h2 ? h2[1] : 0,
                SmoothNext = d.SmoothNext ?? false, Auto = d.Auto ?? false
            };
        }
        void SetPoints(RoadEdge e, List<PointDto> pts)
        {
            e.Points = pts.Select(q => Loc(q.P)).ToList();
            e.Anchors = pts.All(q => q.IsPlain) ? null : pts.Select(Key).ToList();
        }
        foreach (var l in dto.Lines ?? new())
        {
            var e = new RoadEdge { Id = l.Id, Name = l.Name };
            SetPoints(e, l.Points); p.Edges.Add(e);
        }

        var refs = new List<Action>();   // le linee degli altri elementi si cercano quando ci sono tutti
        EdgeRef Own(Element e, string name, List<PointDto> pts)
        {
            var l = p.AddEdge(name + " di " + e.Name); l.Owner = e.Id; SetPoints(l, pts);
            return new EdgeRef(EdgeKind.Road, l.Id);
        }
        void Attach(Element e, string name, List<PointDto>? pts, LineRefDto? on, Action<EdgeRef> set)
        {
            set(new EdgeRef(EdgeKind.Road, -1));
            if (pts != null) set(Own(e, name, pts));
            else if (on?.Line is { } id) set(new EdgeRef(EdgeKind.Road, id));
            else if (on?.Element is { } el) refs.Add(() => { if (p.Find(el) is { } x) set(on.Opposite == true && x.Other is { } ot ? ot : x.Base); });
        }
        void Add(ElementDto d, Element? stack, int index)
        {
            var track = d.Track; bool polygon = stack == null && track is not (Track.regolare or Track.irregolare);
            var e = new Element
            {
                Id = d.Id, Group = stack?.Group ?? d.Group ?? 0, Name = d.Name, Type = d.Type,
                Mode = polygon ? ElementMode.Polygon : track == Track.irregolare ? ElementMode.Fill : ElementMode.Offset, TwoLines = track == Track.irregolare,
                Centered = track == Track.regolare && d.LineOn == null, Side = d.LineOn == LR.sinistro ? -1 : 1,
                RefSide = d.RefSide switch { LR.sinistro => 1, LR.destro => -1, _ => 0 },
                Start = d.Start ?? 0, End = d.End ?? double.MaxValue, ToEnd = d.End == null, Reverse = d.Reverse ?? false,
                Width = (d.Type == ElementType.Rotatoria ? d.Radius : d.Width) ?? Element.DefaultWidth(d.Type), InnerRadius = d.InnerRadius ?? 7,
                Profile = (d.Profile ?? new()).Where(a => a.Length >= 2).Select(a => new WidthPoint { T = a[0], W = a[1] }).ToList(),
                Variators = (d.Variators ?? new()).Select(v => new SectionVariator { T1 = v.From, T2 = v.To, Delta = v.Delta, DivDelta = v.Dividers ?? 0 }).ToList(),
                MinWidthSet = d.MinWidth is >= 0 and <= 100 ? d.MinWidth : null,
                Height = d.Height is >= 0 ? d.Height.Value : 0.15, OneWay = d.OneWay ?? d.Type == ElementType.Corsia, Separated = d.Separated ?? false,
                Dividers = d.Dividers ?? -1, DividerStyle = d.DividerStyle ?? default,
                StallLines = d.StallLines ?? true, StallLength = d.StallLength is > 0 ? d.StallLength.Value : 5, StallWidth = d.StallWidth ?? 2.5, StallAngle = d.StallAngle ?? 45,
                StallColor = d.StallColor ?? default, TreeHeight = d.TreeHeight ?? 8, TreeSpacing = d.TreeSpacing ?? 8, KeepTrees = d.KeepTrees ?? true,
                RoadCategory = d.Road?.Category ?? RoadCategory.F, RoadSpeed = d.Road?.Speed is > 0 ? d.Road.Speed : 50,
                RoadOneWay = d.Road?.OneWay ?? false, RoadBus = d.Road?.Bus ?? false, RoadZtl = d.Road?.Ztl ?? false,
                Optimized = d.Optimized ?? false, NodeDist = d.NodeDist is >= 0 and <= StackNodes.MaxDist and var nd ? nd : StackNodes.MinDist,
                Legs = (d.Legs ?? new()).Where(l => l.P is { Length: 2 }).Select(l => new JunctionLeg
                    { El = l.Element, End = l.End switch { LegEnd.inizio => 0, LegEnd.fine => 1, _ => -1 }, X = l.P[0] - origin.X, Y = l.P[1] - origin.Y }).ToList()
            };
            p.Elements.Add(e);
            p.NextId = Math.Max(p.NextId, d.Id + 1);
            if (stack != null)
            {
                e.StackId = stack.Id; e.StackSide = d.StackSide == LR.destro ? -1 : 1; e.StackIndex = index;
                e.DeltaPlus = d.DeltaPlus; e.DeltaMinus = d.DeltaMinus;
                e.Optional = d.Optional ?? false; e.Cushion = d.Cushion ?? false; e.Straight = d.Straight ?? false;
                e.Base = Own(e, "Linea", new());
            }
            else if (d.Center is { Length: 2 } c) e.Base = Own(e, "Centro", new() { new PointDto { P = c } });
            else if (track == Track.irregolare)
            {
                Attach(e, "Linea destra", d.Border, d.OnBorder, r => e.Base = r);
                Attach(e, "Linea sinistra", d.Opposite, d.OnOpposite, r => e.Other = r);
            }
            else Attach(e, "Linea", d.Line, d.OnLine, r => e.Base = r);
            if (e.IsStack && d.Elements is { } items)
            {
                // da sinistra a destra: quelli messi in fila da destra si contano dal bordo destro
                var left = items.Where(x => x.StackSide != LR.destro).ToList(); var right = items.Where(x => x.StackSide == LR.destro).Reverse().ToList();
                for (int i = 0; i < left.Count; i++) Add(left[i], e, i);
                for (int i = 0; i < right.Count; i++) Add(right[i], e, i);
            }
        }
        foreach (var d in dto.Elements) Add(d, null, 0);
        foreach (var a in refs) a();

        foreach (var n in dto.Notes ?? new())
            if (n.Pts.Count > 0)
                p.Annotations.Add(new Annotation { IsText = n.Content != null, Color = n.Color, Size = n.Size > 0 ? n.Size : 3, Text = n.Content ?? "", Pts = Locs(n.Pts) });
        foreach (var g in dto.Groups ?? new()) p.Groups.Add(new ElementGroup { Id = g.Id, Name = g.Name, Visible = g.Hidden != true,
            Color = g.Color ?? ElementGroup.Palette[p.Groups.Count % ElementGroup.Palette.Length] });
        foreach (var e in p.Elements) if (e.Group != 0 && p.Groups.All(g => g.Id != e.Group)) e.Group = 0;
        foreach (var md in dto.Maneuvers ?? new())
            if (Locs(md.Path) is { Count: >= 2 } pts) p.Maneuvers.Add(new Maneuver { Id = md.Id, Vehicle = md.Vehicle, Path = pts });
        foreach (var dd in dto.Driveways ?? new())
        {
            if (dd.G is not { Length: 2 } || dd.Lanes is not { Count: > 0 }) continue;
            var d = new Driveway { Id = dd.Id, G = Loc(dd.G), Vehicle = dd.Vehicle, In = dd.In, Out = dd.Out };
            foreach (var ld in dd.Lanes.Where(x => x.J is { Length: 2 }))
            {
                double a = ld.Angle * Math.PI / 180;
                d.Lanes.Add(new DrivewayLane { J = Loc(ld.J), Dir = new V2(Math.Cos(a), Math.Sin(a)), Back = ld.Back > 0 ? ld.Back : 12, Ahead = ld.Ahead > 0 ? ld.Ahead : 12 });
            }
            if (d.Lanes.Count > 0) p.Driveways.Add(d);
        }
        foreach (var md in dto.Markings ?? new())
            if (md.P is { Length: 2 })
                p.Markings.Add(new RoadMarking { Id = md.Id, Kind = md.Kind, Pos = Loc(md.P), Angle = md.Angle * Math.PI / 180, Width = md.Width > 0 ? md.Width : 3, Depth = md.Depth is > 0 ? md.Depth.Value : RoadMarking.CrossDepth,
                    Path = md.Path is { Count: >= 2 } mp ? mp.Where(a => a.Length >= 2).Select(a => new V2(a[0], a[1])).ToList() : null });
        foreach (var sd in dto.Sections ?? new())
            if (sd.A is { Length: 2 } && sd.B is { Length: 2 })
                p.Sections.Add(new CrossSection { Id = sd.Id, Name = sd.Name, Flip = sd.Flip ?? false, ElementId = sd.ElementId, T = sd.T ?? 0, OffA = sd.OffA ?? 0, OffB = sd.OffB ?? 0,
                    Category = sd.Road?.Category ?? RoadCategory.F, Speed = sd.Road?.Speed ?? 50, OneWay = sd.Road?.OneWay ?? false, Bus = sd.Road?.Bus ?? false, Ztl = sd.Road?.Ztl ?? false,
                    A = Loc(sd.A), B = Loc(sd.B) });
        p.Regenerate();
        // le linee agganciate partono dai soli punti chiave: con una catena lunga di agganci serve qualche giro in più
        for (int i = 0; i < 10 && p.UpdateLinkedEdges(); i++) p.Regenerate();
        foreach (var e in p.Elements.Where(e => e.TwoLines && Editor.BaseIsRight(p, e) == false))
        {
            if (p.FindEdge(e.Base.Id) is { } a && a.Owner == e.Id) a.Name = "Linea sinistra di " + e.Name;
            if (p.FindEdge(e.Other!.Value.Id) is { } b && b.Owner == e.Id) b.Name = "Linea destra di " + e.Name;
        }
        foreach (var e in p.Elements)
            if (e.End == double.MaxValue) e.End = e.Mode != ElementMode.Polygon && p.GetEdge(e.Base) is { } l ? PL.Length(l) : 0;
        return p;
    }
}
