namespace CicloCAD.IO;

/// <summary>
/// Tipi in cui il riquadro «Livelli» raggruppa i livelli del GeoPackage. Seguono il ruolo; lo sfondo, che mette insieme di tutto, si divide
/// secondo il nome del livello (codici del DBGT, OpenStreetMap o parole italiane).
/// </summary>
public static class LayerTypes
{
    public const string Edifici = "Edifici", Edifici3D = "Edifici 3D", Strade = "Strade", Marciapiedi = "Marciapiedi", Ciclabili = "Piste ciclabili",
        Alberi = "Alberi", Verde = "Verde", Recinzioni = "Muretti e recinzioni", Acqua = "Acqua", Ferrovie = "Ferrovie", Altro = "Altro";

    static readonly string[] Order = { Edifici, Edifici3D, Strade, Marciapiedi, Ciclabili, Alberi, Verde, Recinzioni, Acqua, Ferrovie, Altro };

    // pezzi del nome: «_xx» e «xx_» sono codici (valgono solo come parola intera), gli altri bastano dentro al nome. Il primo che va bene decide
    static readonly (string type, string[] codes, string[] words)[] ByName =
    {
        (Alberi, new[] { "fil_al" }, new[] { "filari" }),
        (Ciclabili, new[] { "ac_cic", "el_cic", "gz_cic", "cic" }, new[] { "ciclab", "cycle" }),
        (Marciapiedi, new[] { "ac_ped" }, new[] { "marciap", "pedon", "sidewalk", "footway" }),
        (Ferrovie, new[] { "fer" }, new[] { "ferrov", "binari", "rail", "tramv" }),
        (Recinzioni, new[] { "el_div", "mu_div", "mu_sos", "mn_mau" }, new[] { "recinz", "muret", "sostegn", "cancell", "fence" }),
        (Strade, new[] { "ac_vei", "str", "vms" }, new[] { "strad", "carregg", "viabil", "road", "highway" }),
        (Acqua, new[] { "el_idr", "sp_acq", "ab_cda", "invaso" }, new[] { "acqua", "acque", "idrogr", "fiume", "fiumi", "canali", "water" }),
        (Verde, new[] { "ar_vrd", "bosco", "cl_agr", "ps_inc" }, new[] { "verde", "verdi", "boschi", "aiuol", "giardin", "prati" }),
    };

    public static string Of(GpkgLayer l)
    {
        if (l.IsTrees) return Alberi;
        switch ((LayerRole)l.Role)
        {
            case LayerRole.Muri: return Edifici;
            case LayerRole.Edifici3D: return Edifici3D;
            case LayerRole.Marciapiedi: return Marciapiedi;
            case LayerRole.Recinzioni: return Recinzioni;
        }
        string n = l.Name.ToLowerInvariant(), code = "_" + n + "_";
        foreach (var (type, codes, words) in ByName)
            if (codes.Any(c => code.Contains("_" + c + "_")) || words.Any(n.Contains)) return type;
        return Altro;
    }

    /// <summary>I livelli in uso (non quelli con il ruolo «Nascosto»), per tipo, sempre nello stesso ordine.</summary>
    public static List<(string Type, List<GpkgLayer> Layers)> Group(IEnumerable<GpkgLayer> layers) =>
        layers.Where(l => l.Role != (int)LayerRole.Nascosto).GroupBy(Of).OrderBy(g => Array.IndexOf(Order, g.Key)).Select(g => (g.Key, g.ToList())).ToList();
}
