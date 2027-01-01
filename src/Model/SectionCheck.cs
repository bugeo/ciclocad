namespace CicloCAD.Model;

/// <summary>Classificazione della strada (Codice della strada, art. 2) per le verifiche della sezione.</summary>
public enum RoadCategory { F, E, Ebis, D, Fbis, Residenziale }

/// <summary>Un problema trovato nella sezione: Alarm = fuori norma (la sezione si colora di rosso), altrimenti un consiglio.</summary>
public record SectionIssue(Element? Element, string Text, bool Alarm);

/// <summary>
/// Verifiche della sezione sulle larghezze minime: DM 5/11/2001 (corsie, marciapiedi, sosta), DM 557/1999 (piste e
/// corsie ciclabili, spartitraffico) e Codice della strada (limiti di velocità, corsie ciclabili, strade E-bis).
/// </summary>
public static class SectionCheck
{
    public static string CategoryLabel(RoadCategory c) => c switch
    {
        RoadCategory.D => "D · urbana di scorrimento",
        RoadCategory.E => "E · urbana di quartiere",
        RoadCategory.Ebis => "E-bis · urbana ciclabile",
        RoadCategory.F => "F · locale",
        RoadCategory.Fbis => "F-bis · itinerario ciclopedonale",
        RoadCategory.Residenziale => "Zona residenziale",
        _ => c.ToString()
    };

    public static readonly int[] Speeds = { 10, 20, 30, 40, 50, 70 };

    /// <summary>Descrizione breve della strada (per il riquadro e l'immagine della sezione).</summary>
    public static string Describe(CrossSection s)
    {
        var parts = new List<string> { CategoryLabel(s.Category), $"{s.Speed} km/h" };
        if (s.OneWay) parts.Add("senso unico");
        if (s.Bus) parts.Add("linea bus");
        if (s.Ztl) parts.Add("ZTL");
        return string.Join(" · ", parts);
    }

    /// <summary>Larghezza minima di una corsia: 3,50 m se passa il bus, poi per tipo di strada (DM 5/11/2001).</summary>
    public static double LaneMin(CrossSection s) => s.Bus ? 3.50 : s.Category switch
    {
        RoadCategory.D => 3.25,
        RoadCategory.E or RoadCategory.Ebis => 3.00,
        _ => 2.75
    };

    static string M(double v) => v.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " m";

    public static List<SectionIssue> Run(CrossSection s, SectionResult r)
    {
        var res = new List<SectionIssue>();
        int max = s.Category == RoadCategory.D ? 70 : 50;
        if (s.Speed > max) res.Add(new(null, $"Limite {s.Speed} km/h: in città al massimo {max} km/h su una strada {CategoryLabel(s.Category)}.", true));
        if (s.Category == RoadCategory.Ebis && s.Speed > 30) res.Add(new(null, "Strada urbana ciclabile (E-bis): il limite è 30 km/h.", true));

        // larghezza di ogni elemento lungo la linea (un elemento diviso da un altro conta i suoi tratti)
        var byEl = r.Pieces.Where(p => p.Element != null).GroupBy(p => p.Element!).Select(g => (e: g.Key, w: g.Sum(p => p.Width))).ToList();
        bool lanesDrawn = r.Pieces.Any(p => p.Element!.Type is ElementType.Corsia or ElementType.CorsiaDoppia);
        double lane = LaneMin(s);
        string laneRule = s.Bus ? "3,50 m con il bus" : $"{M(lane)} per una strada {s.Category switch { RoadCategory.D => "D", RoadCategory.E or RoadCategory.Ebis => "E", _ => "F" }}";
        bool carsAllowed = s.Category is not (RoadCategory.Fbis or RoadCategory.Residenziale);

        foreach (var (e, w) in byEl)
        {
            double? min = null; string why = ""; bool alarm = true;
            switch (e.Type)
            {
                case ElementType.Carreggiata when carsAllowed && !lanesDrawn:
                    int n = Math.Max(s.OneWay ? 1 : 2, e.EffectiveDividers + 1);
                    min = n * lane; why = $"{n} {(n == 1 ? "corsia" : "corsie")} da almeno {laneRule} (DM 5/11/2001)";
                    break;
                case ElementType.Corsia when carsAllowed:
                    min = lane; why = $"corsia di almeno {laneRule} (DM 5/11/2001)"; break;
                case ElementType.CorsiaDoppia when carsAllowed:
                    min = 2 * lane; why = $"due corsie da almeno {laneRule} (DM 5/11/2001)"; break;
                case ElementType.CiclabileBidirezionale:
                    min = 2.50; why = "pista bidirezionale: 2,50 m (DM 557/1999, art. 7)"; break;
                case ElementType.CiclabileMono:
                    min = 1.50; why = "pista monodirezionale: 1,50 m (DM 557/1999, art. 7)"; break;
                case ElementType.CorsiaCiclabile:
                    min = e.EffectiveDividers >= 1 ? 2.50 : 1.50;
                    why = e.EffectiveDividers >= 1 ? "due corsie ciclabili affiancate: 2,50 m (DM 557/1999, art. 7)" : "corsia ciclabile: 1,50 m (DM 557/1999, art. 7)"; break;
                case ElementType.Ciclopedonale:
                    min = 2.50; alarm = false; why = "percorso ciclopedonale: più largo dei minimi delle piste (DM 557/1999, art. 4), consigliati 2,50 m"; break;
                case ElementType.Marciapiede:
                    min = 1.50; why = "marciapiede: 1,50 m (DM 5/11/2001; DM 236/1989 per l'accessibilità)"; break;
                case ElementType.ParcheggioInLinea:
                    min = 2.00; why = "sosta in linea: 2,00 m (DM 5/11/2001)"; break;
                case ElementType.SostaBus:
                    min = 3.00; why = "fermata bus: 3,00 m"; break;
            }
            if (min is { } mn && w < mn - 0.005)
                res.Add(new(e, $"{e.Name}: {M(w)}, minimo {M(mn)} — {why}.", alarm));
        }

        // spartitraffico tra pista ciclabile e corsie delle auto: almeno 0,50 m (DM 557/1999, art. 7 c. 4)
        for (int i = 1; i + 1 < r.Pieces.Count; i++)
        {
            var p = r.Pieces[i];
            if (p.Element!.Type is not (ElementType.Separatore or ElementType.Aiuola)) continue;
            var a = r.Pieces[i - 1].Element!.Type; var b = r.Pieces[i + 1].Element!.Type;
            bool bike(ElementType t) => t is ElementType.CiclabileBidirezionale or ElementType.CiclabileMono;
            bool car(ElementType t) => t is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia;
            if ((bike(a) && car(b) || bike(b) && car(a)) && p.Width < 0.495)
                res.Add(new(p.Element, $"{p.Element.Name}: {M(p.Width)}, minimo 0,50 m — spartitraffico tra pista ciclabile e carreggiata (DM 557/1999, art. 7).", true));
        }
        if (r.Pieces.Any(p => p.Element!.Type == ElementType.CorsiaCiclabile) && s.Speed > 50)
            res.Add(new(null, "Corsia ciclabile: solo su strade con limite fino a 50 km/h (Codice della strada, art. 3).", true));
        return res;
    }
}
