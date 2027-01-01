namespace CicloCAD.IO;

/// <summary>Le impostazioni di un livello gpkg.</summary>
public record LayerSettings(string Title, bool Visible = true, bool Snap = true, bool Is3D = false, bool HeightFromFile = false, double Height = 3, bool Obstacle = false);

/// <summary>
/// Impostazioni proposte all'apertura, lette dal nome del livello (codici del DBGT, OpenStreetMap o parole italiane comuni). Sono solo valori di
/// partenza: si vedono e si cambiano tutte in «Livelli». Un nome non riconosciuto resta com'è, con 3D e ostacolo spenti.
/// </summary>
public static class LayerProposals
{
    public static void Apply(GpkgData d)
    {
        // le impronte degli edifici vanno in 3D solo se nel file non ci sono i volumi con le altezze, che sono più precisi
        bool volumes = d.Layers.Any(IsVolumes);
        foreach (var l in d.Layers) { l.Proposed = For(l, volumes); l.Settings = l.Proposed; }
        // dall'alto: alberi, ostacoli, marciapiedi, il resto, i livelli spenti; a parità come nel file
        d.Layers = d.Layers.OrderBy(l => !l.Visible ? 4 : l.Look == Look3D.Trees ? 0 : l.Obstacle ? 1 : l.Look == Look3D.Slab ? 2 : 3).ToList();
        d.ProposedOrder = d.Layers.Select(l => l.Name).ToList();
    }

    /// <summary>Unità volumetriche del DBGT, con la colonna delle altezze.</summary>
    static bool IsVolumes(GpkgLayer l)
    {
        var n = l.Name.ToLowerInvariant();
        return l.HeightColumn != null && (n.Contains("un_vol") || n.Contains("unita_vol") || n.Contains("uvol"));
    }

    static string Title(GpkgLayer l)
    {
        var t = DbgtNames.Of(l.Name.Split(" · ")[0]).Split(" (")[0];
        return t.Length > 0 ? t : l.Name;
    }

    public static LayerSettings For(GpkgLayer l, bool volumes = false)
    {
        var s = new LayerSettings(Title(l), HeightFromFile: l.HeightColumn != null);
        // punti: si disegnano solo gli alberi
        if (l.IsPoints) return l.IsTrees ? s with { Is3D = true } : s with { Visible = false };
        string n = l.Name.ToLowerInvariant(), parts = "_" + n + "_";
        bool Word(params string[] w) => w.Any(n.Contains);
        bool Code(params string[] c) => c.Any(x => parts.Contains("_" + x + "_"));   // solo come pezzo intero del nome
        bool area = l.AllPolys.Count > 0 || l.GeomType.ToUpperInvariant().Contains("POLYGON") || l.GeomType.ToUpperInvariant().Contains("SURFACE");
        // DBGT: EDIFC_CR_EDF_IS = edificio, ingombro al suolo; EDIFC_..._ME = massimo estradosso (tetti)
        if (n.StartsWith("edifc") && n.EndsWith("_me")) return s with { Title = s.Title + " (tetti)", Visible = false };
        // i volumi dividono gli edifici con linee interne: non agganciano
        if (IsVolumes(l)) return s with { Snap = false, Is3D = true, Height = 10 };
        if (Word("mn_mau", "mu_sos", "recinz", "muret", "sostegn", "cancell", "fence") || Code("el_div", "mu_div")) return s with { Is3D = true, Height = 1.5, Obstacle = area };
        if (GpkgReader.IsBuildingName(l.Name)) return s with { Is3D = area && !volumes, Height = 10, Obstacle = area };
        if (Word("marciap", "sidewalk", "pedon", "footway", "ac_ped")) return s with { Is3D = area, HeightFromFile = false, Height = 0.15 };
        if (n.EndsWith("_sr")) return s with { Title = s.Title == l.Name ? s.Title : s.Title + " (copia)", Visible = false }; // DBGT: copie delle superfici di riferimento
        return s;
    }
}
