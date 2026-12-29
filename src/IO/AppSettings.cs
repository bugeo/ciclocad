using System.Text.Json;

namespace CicloCAD.IO;

/// <summary>Impostazioni del programma che restano tra un avvio e l'altro (impostazioni.json).</summary>
public sealed class AppSettings
{
    /// <summary>Server MCP nel programma acceso (un assistente AI può lavorare sul progetto aperto).</summary>
    public bool McpEnabled { get; set; } = true;

    /// <summary>blender.exe scelto a mano (quando non è in una cartella nota).</summary>
    public string? BlenderPath { get; set; }

    /// <summary>Puntina della colonna di sinistra: null finché non la si tocca (allora dipende dallo schermo).</summary>
    public bool? LeftPinned { get; set; }

    /// <summary>Mappa OpenStreetMap accesa sotto il disegno.</summary>
    public bool OsmOn { get; set; }
    /// <summary>Ortofoto accese (identificativi), opacità e livello scelto per ciascun servizio.</summary>
    public List<string> OrthoOn { get; set; } = new();
    public double OrthoOpacity { get; set; } = 1;
    public Dictionary<string, string> OrthoLayer { get; set; } = new();
    /// <summary>Servizi WMS incollati dall'utente.</summary>
    public List<OrthoLink> OrthoLinks { get; set; } = new();

    /// <summary>Servizi WMS tematici (pulsante «WMS»): accesi, livello scelto, opacità e link incollati.</summary>
    public List<string> WmsOn { get; set; } = new();
    public Dictionary<string, string> WmsLayer { get; set; } = new();
    public double WmsOpacity { get; set; } = 0.85;
    public List<OrthoLink> WmsLinks { get; set; } = new();

    public sealed class OrthoLink
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
    }

    /// <summary>Dopo un Reset: i ritagli salvati prima di questo momento non compaiono più tra i «Ritagli recenti».</summary>
    public DateTime? ClipsHiddenBefore { get; set; }

    /// <summary>Dopo il Reset, mentre il programma si chiude, le impostazioni non si riscrivono più.</summary>
    public static bool Locked;

    static string FilePath => Path.Combine(McpBridge.SettingsDir, "impostazioni.json");

    public static AppSettings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        if (Locked) return;
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }
}
