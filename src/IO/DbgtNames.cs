namespace CicloCAD.IO;

/// <summary>
/// Nomi leggibili delle classi del DataBase GeoTopografico (specifiche nazionali, DM 10/11/2011),
/// per mostrare accanto ai codici (AC_VEI, EDIFC…) cosa contiene un livello.
/// </summary>
public static class DbgtNames
{
    static readonly Dictionary<string, string> Classi = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AC_VEI"] = "Carreggiate (area di circolazione veicolare)",
        ["AC_PED"] = "Marciapiedi e aree pedonali",
        ["AC_CIC"] = "Piste ciclabili (area di circolazione ciclabile)",
        ["AR_STR"] = "Area stradale",
        ["AR_VMS"] = "Viabilità mista secondaria (area)",
        ["EL_STR"] = "Assi stradali",
        ["EL_CIC"] = "Assi delle piste ciclabili",
        ["EL_VMS"] = "Assi della viabilità mista secondaria",
        ["EL_FER"] = "Binari (elemento ferroviario)",
        ["EL_IDR"] = "Corsi d'acqua (elemento idrico)",
        ["EL_DIV"] = "Cancellate, recinzioni e muretti",
        ["GZ_STR"] = "Giunzioni stradali",
        ["GZ_CIC"] = "Giunzioni ciclabili",
        ["GZ_VMS"] = "Giunzioni della viabilità mista",
        ["GZ_FER"] = "Giunzioni ferroviarie",
        ["EDIFC"] = "Edifici",
        ["EDI_MIN"] = "Edifici minori",
        ["UN_VOL"] = "Unità volumetriche (con le altezze, per il 3D)",
        ["ALBERO"] = "Alberi isolati",
        ["FIL_AL"] = "Filari di alberi",
        ["BOSCO"] = "Boschi",
        ["AR_VRD"] = "Aree verdi",
        ["AATT"] = "Aree attrezzate del suolo",
        ["ATTR_SP"] = "Attrezzature sportive",
        ["CL_AGR"] = "Colture agricole",
        ["PS_INC"] = "Pascoli e incolti",
        ["A_TRAS"] = "Aree in trasformazione",
        ["MU_DIV"] = "Muri divisori",
        ["MU_SOS"] = "Muri di sostegno",
        ["MN_IND"] = "Manufatti industriali",
        ["MN_MAU"] = "Monumenti e arredo urbano",
        ["PONTE"] = "Ponti, viadotti e cavalcavia",
        ["GALLER"] = "Gallerie",
        ["SD_FER"] = "Sedi ferroviarie",
        ["SP_ACQ"] = "Specchi d'acqua",
        ["AB_CDA"] = "Alvei dei corsi d'acqua",
        ["INVASO"] = "Invasi artificiali",
        ["ARGINE"] = "Argini",
        ["SCARPT"] = "Scarpate",
        ["OP_POR"] = "Opere portuali",
        ["OP_REG"] = "Opere di regolazione dei corsi d'acqua",
        ["PALO"] = "Pali",
        ["TRALIC"] = "Tralicci",
        ["PT_QUO"] = "Punti quotati",
        ["BRK_LN"] = "Linee di discontinuità del terreno",
        ["LOC_SG"] = "Località significative",
    };

    /// <summary>Nome leggibile del livello (anche delle tabelle derivate: EDIFC_CR_EDF_IS → Edifici), "" se non noto.</summary>
    public static string Of(string table)
    {
        if (Classi.TryGetValue(table, out var t)) return t;
        // tabelle derivate: CLASSE_… (la classe più lunga che fa da prefisso)
        string? best = null;
        foreach (var k in Classi.Keys)
            if (table.StartsWith(k + "_", StringComparison.OrdinalIgnoreCase) && (best == null || k.Length > best.Length)) best = k;
        return best == null ? "" : Classi[best];
    }
}
