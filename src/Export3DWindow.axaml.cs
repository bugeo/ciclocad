using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

public partial class Export3DWindow : Window
{
    readonly Project? _project;
    readonly GpkgData? _data;
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public Export3DWindow() { InitializeComponent(); }

    public Export3DWindow(Project project, GpkgData? data) : this()
    {
        _project = project; _data = data;
        var src = data?.Layers.Where(l => l.Look == Look3D.Building).ToList() ?? new();
        BuildingsCheck.IsChecked = src.Count > 0;
        // le altezze sono quelle dei livelli: qui si leggono, si cambiano in «Livelli»
        var all = data?.Layers.Where(l => l.Look is not (Look3D.None or Look3D.Trees)).ToList() ?? new();
        HeightsText.Text = all.Count == 0
            ? "Nessun livello in 3D: la scena avrà solo il progetto. Il 3D si accende livello per livello in Livelli › Modifica."
            : "Livelli in 3D: " + string.Join("; ", all.Select(l => $"{l.Title} ({(l.HeightFromFile ? $"altezza dal file, {l.HeightColumn}" : $"{l.Height3D.ToString("0.##", It)} m")})")) + ". Le altezze si cambiano in Livelli › Modifica.";
        var tl = data?.Layers.Where(l => l.Look == Look3D.Trees).ToList() ?? new();
        int trees = tl.Sum(l => l.Points.Count);
        TreesText.Text = trees > 0
            ? $"Alberi dal livello {string.Join(", ", tl.Select(l => l.Title))}: {trees.ToString("N0", It)} (quelli che cadono sul progetto vengono tolti)."
            : "Nessun livello di alberi in 3D (es. DBGT: ALBERO; aggiungilo nel ritaglio).";
        TreesCheck.IsEnabled = trees > 0;

        CloseBtn.Click += (_, _) => Close();
        ExportBtn.Click += async (_, _) => await Export();
    }

    Export3DOptions Options() => new()
    {
        Buildings = BuildingsCheck.IsChecked == true,
        ExistingSidewalks = SidewalksCheck.IsChecked == true,
        Markings = MarkingsCheck.IsChecked == true,
        Ground = GroundCheck.IsChecked == true,
        CurbHeight = (double)(CurbHBox.Value ?? 0.15m),
        CurbWidth = (double)(CurbWBox.Value ?? 0.15m),
        RaisedBikeLane = RaisedBikeCheck.IsChecked == true,
        Textures = TexturesCheck.IsChecked == true,
        Trees = TreesCheck.IsChecked == true,
        BikeSymbols = BikeSymCheck.IsChecked == true,
        Sun = SunCheck.IsChecked == true
    };

    async Task Export()
    {
        if (_project == null) return;
        var name = _data != null ? Path.GetFileNameWithoutExtension(_data.Path) + "_3d.glb" : "progetto_3d.glb";
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta 3D", SuggestedFileName = name, DefaultExtension = "glb", ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("glTF binario") { Patterns = new[] { "*.glb" } } }
        });
        if (f?.TryGetLocalPath() is not { } path) return;
        await ExportTo(path);
    }

    public async Task<Export3DResult?> ExportTo(string path)
    {
        var o = Options();
        ExportBtn.IsEnabled = false;
        StatusText.Text = "Costruzione della scena 3D…";
        try
        {
            var res = await Task.Run(() => Export3D.Write(path, _project!, _data, o));
            StatusText.Text = $"Esportato {Path.GetFileName(res.Path)}: {res.Elements} elementi del progetto, {res.Buildings.ToString("N0", It)} volumi di edifici, {res.Trees.ToString("N0", It)} alberi, " +
                              $"{res.Triangles.ToString("N0", It)} triangoli, {(res.Bytes / 1048576.0).ToString("0.0", It)} MB.";
            return res;
        }
        catch (Exception ex) { StatusText.Text = "Esportazione non riuscita: " + ex.Message; return null; }
        finally { ExportBtn.IsEnabled = true; }
    }
}
