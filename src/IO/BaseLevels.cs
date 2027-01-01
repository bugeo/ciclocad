namespace CicloCAD.IO;

/// <summary>Livelli base del programma: ogni livello gpkg (quelli codificati nel file) è associato a uno di questi, o non è usato.</summary>
public enum BaseLevel { NonUsato = 0, Strada = 1, Marciapiede = 2, Edifici = 3, Muretti = 4, Sfondo = 5 }

/// <summary>
/// Dai livelli gpkg ai livelli base. Il livello base segue sempre <see cref="GpkgLayer.Role"/>: la sola differenza è che «Edifici» raccoglie due
/// ruoli, i muri da ricalcare e i volumi con le altezze (UN_VOL), che servono al 3D e di solito non agganciano i punti.
/// </summary>
public static class BaseLevels
{
    /// <summary>I livelli base, nell'ordine in cui compaiono.</summary>
    public static readonly BaseLevel[] All = { BaseLevel.Strada, BaseLevel.Marciapiede, BaseLevel.Edifici, BaseLevel.Muretti, BaseLevel.Sfondo };

    public static string Name(BaseLevel b) => b == BaseLevel.NonUsato ? "Non usato" : b.ToString();

    public static BaseLevel Of(int role) => (LayerRole)role switch
    {
        LayerRole.Strada => BaseLevel.Strada,
        LayerRole.Marciapiedi => BaseLevel.Marciapiede,
        LayerRole.Muri or LayerRole.Edifici3D => BaseLevel.Edifici,
        LayerRole.Recinzioni => BaseLevel.Muretti,
        LayerRole.Sfondo => BaseLevel.Sfondo,
        _ => BaseLevel.NonUsato
    };

    public static LayerRole RoleFor(GpkgLayer l, BaseLevel b) => b switch
    {
        BaseLevel.Strada => LayerRole.Strada,
        BaseLevel.Marciapiede => LayerRole.Marciapiedi,
        BaseLevel.Edifici => IsVolumes(l) ? LayerRole.Edifici3D : LayerRole.Muri,
        BaseLevel.Muretti => LayerRole.Recinzioni,
        BaseLevel.Sfondo => LayerRole.Sfondo,
        _ => LayerRole.Nascosto
    };

    /// <summary>Unità volumetriche del DBGT, con la colonna delle altezze.</summary>
    static bool IsVolumes(GpkgLayer l)
    {
        var n = l.Name.ToLowerInvariant();
        return l.HeightColumn != null && (n.Contains("un_vol") || n.Contains("unita_vol") || n.Contains("uvol"));
    }

    /// <summary>Il livello base proposto per un livello gpkg, dal nome (codici del DBGT, OpenStreetMap o parole italiane).</summary>
    public static BaseLevel Guess(GpkgLayer l)
    {
        if (l.GeomType.ToUpperInvariant().Contains("POINT")) return l.IsTrees ? BaseLevel.Sfondo : BaseLevel.NonUsato;
        string n = l.Name.ToLowerInvariant(), parts = "_" + n + "_";
        bool Word(params string[] w) => w.Any(n.Contains);
        bool Code(params string[] c) => c.Any(x => parts.Contains("_" + x + "_"));   // solo come pezzo intero del nome
        // DBGT: EDIFC_CR_EDF_IS = edificio, ingombro al suolo; EDIFC_..._ME = massimo estradosso (tetti)
        if (n.StartsWith("edifc") && n.EndsWith("_me")) return BaseLevel.NonUsato;
        if (IsVolumes(l)) return BaseLevel.Edifici;
        // muretti, muri di sostegno e divisori, recinzioni: nel 3D si alzano di poco, non sono edifici
        if (Word("mn_mau", "mu_sos", "recinz", "muret", "sostegn", "cancell", "fence") || Code("el_div", "mu_div")) return BaseLevel.Muretti;
        if (GpkgReader.IsBuildingName(l.Name)) return BaseLevel.Edifici;
        if (Word("marciap", "sidewalk", "pedon", "footway", "ac_ped")) return BaseLevel.Marciapiede;
        if (n.EndsWith("_sr")) return BaseLevel.NonUsato; // DBGT: copie delle superfici di riferimento
        // carreggiate, aree e assi stradali, viabilità mista, piste ciclabili
        if (Word("strad", "carregg", "viabil", "road", "highway", "ciclab", "cycle") || Code("ac_vei", "str", "vms", "cic")) return BaseLevel.Strada;
        return BaseLevel.Sfondo;
    }
}
