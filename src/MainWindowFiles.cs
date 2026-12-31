using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Finestra principale: aprire, salvare, esportare.</summary>
public partial class MainWindow
{
    // ───────────── file ─────────────

    async Task<string?> PickOpen(string title, string label, string pattern, string? startDir = null)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            SuggestedStartLocation = startDir == null ? null : await StorageProvider.TryGetFolderFromPathAsync(startDir),
            FileTypeFilter = new[] { new FilePickerFileType(label) { Patterns = pattern.Split(';') } }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    async Task<string?> PickSave(string title, string label, string ext, string suggested, string? startDir = null)
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggested, DefaultExtension = ext, ShowOverwritePrompt = true,
            SuggestedStartLocation = startDir == null ? null : await StorageProvider.TryGetFolderFromPathAsync(startDir),
            FileTypeChoices = new[] { new FilePickerFileType(label) { Patterns = new[] { "*." + ext } } }
        });
        return f?.TryGetLocalPath();
    }

    void AttachLayers(GpkgData d)
    {
        foreach (var l in d.Layers)
            l.PropertyChanged += (_, _) => Map.InvalidateBackground();
    }

    string BaseName => _ed.Data != null ? Path.GetFileNameWithoutExtension(_ed.Data.Path) : "ciclocad";

    /// <summary>Oltre questa dimensione il GeoPackage passa prima dal ritaglio.</summary>
    const long LargeFileBytes = 25L * 1024 * 1024;

    /// <summary>Il ritaglio si apre dentro la finestra principale, sopra a tutto tranne il menu.</summary>
    void OpenClip(IEnumerable<string> files, Action<string>? onSaved = null)
    {
        ClipHost.Children.Clear();
        var v = new ClipView(files, onSaved ?? (path => LoadGpkg(path)));
        v.Done += () => { ClipHost.Children.Clear(); ClipHost.IsVisible = false; };
        // «Annulla» torna all'inizio; se si stava cambiando il file dei livelli di un progetto aperto, si torna al progetto
        if (onSaved == null) v.Cancelled += () => { if (_startOverlay) CloseStartOverlay(); else ShowStartPage(false); };
        ClipHost.Children.Add(v);
        ClipHost.IsVisible = true;
    }

    async Task OpenGpkg()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importa livelli", AllowMultiple = true,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Importers.ClipFolder),
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Dati geografici (gpkg, shp, zip, geojson, kml, kmz, gml, dxf)") { Patterns = Importers.Patterns },
                new FilePickerFileType("Progetto CicloCAD") { Patterns = new[] { "*.ciclo", "*.ciclozip" } },
            }
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count > 0) await OpenData(paths);
    }

    bool _layersFound;

    /// <summary>Riepilogo dei livelli a cui il programma ha dato un ruolo da solo (edifici, marciapiedi, alberi…).</summary>
    void ShowLayersFound(GpkgData d)
    {
        var groups = new (string label, Func<GpkgLayer, bool> f)[]
        {
            ("Muri abitazioni", l => l.Role == (int)LayerRole.Muri),
            ("Edifici 3D", l => l.Role == (int)LayerRole.Edifici3D),
            ("Marciapiedi", l => l.Role == (int)LayerRole.Marciapiedi),
            ("Muretti e recinzioni", l => l.Role == (int)LayerRole.Recinzioni),
            ("Alberi", l => l.IsTrees && l.Role != (int)LayerRole.Nascosto),
        };
        LayersFoundList.Children.Clear();
        int n = 0;
        foreach (var (label, f) in groups)
        {
            int c = d.Layers.Count(f);
            if (c == 0) continue;
            n += c;
            LayersFoundList.Children.Add(new TextBlock { Text = $"•  {label} ({c})", FontSize = 13.5 });
        }
        LayersFoundTitle.Text = n > 0 ? $"Livelli riconosciuti ({n}/{d.Layers.Count})" : $"Nessun livello riconosciuto (0/{d.Layers.Count})";
        LayersFoundList.IsVisible = n > 0;
        _layersFound = true;
    }

    public void LoadGpkg(string path)
    {
        ClosePhotoView();
        try
        {
            var d = GpkgReader.Load(path);
            AttachLayers(d);
            LayersList.ItemsSource = null;
            _layersConfirmed = false;
            _addOpen = false;
            ShowLayersFound(d);
            _ed.SetData(d);
            _projectPath = null; MarkSaved(); ResetHistory();
            RecentFiles.Add(path, "geopackage");
            _ed.Message = $"GeoPackage aperto: {d.Layers.Count} livelli.";
            _ed.NotifyAll();
            Map.InvalidateBackground();
            ApplyLeftColumn();
            Map.ZoomTo(_ed.Extent());
            Avalonia.Threading.Dispatcher.UIThread.Post(FitView, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il GeoPackage: " + ex.Message); }
    }

    async Task OpenProject()
    {
        var path = await PickOpen("Apri progetto", "Progetto CicloCAD (.ciclo, .ciclozip)", "*.ciclo;*.ciclozip", Importers.ProjectsFolder);
        if (path == null) return;
        await OpenProjectPath(path);
    }

    public async Task OpenProjectPath(string path)
    {
        if (ProjectPackage.IsPackage(path)) await OpenPackage(path);
        else await OpenProjectPath(path, false);
    }

    /// <summary>Apre un file passato al programma (doppio clic, riga di comando): progetto, pacchetto o GeoPackage.</summary>
    public async Task OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        if (path.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase) || ProjectPackage.IsPackage(path)) await OpenProjectPath(path);
        else await OpenData(new[] { path });
    }

    /// <summary>
    /// Pacchetto .ciclozip: si sceglie dove metterlo, viene estratto in una cartella nuova con il nome del progetto
    /// e poi aperto come un progetto normale (si salva lì).
    /// </summary>
    public async Task OpenPackage(string path, string? parentDir = null)
    {
        try
        {
            var info = ProjectPackage.ReadInfo(path);
            var name = info?.Nome is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(path);
            // si estrae accanto al pacchetto, in una cartella con il suo nome (se lì non si può scrivere, in Documenti\CicloCAD)
            parentDir ??= Importers.WritableDir(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var dest = ProjectPackage.FreeFolder(parentDir, name);
            var ciclo = await Task.Run(() => ProjectPackage.Extract(path, dest));
            await OpenProjectPath(ciclo, false);
            Ok($"Progetto «{name}» estratto in {dest}" + (info?.Fotoinserimenti > 0 ? $", con {info.Fotoinserimenti} fotoinserimenti." : "."));
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il pacchetto: " + ex.Message); }
    }

    async Task OpenProjectPath(string path, bool keepView)
    {
        var view = Map.View;
        ClosePhotoView();
        try
        {
            var dto = ProjectFile.Read(path);
            var gp = dto.GpkgPath;
            // percorso relativo (pacchetti .ciclozip): rispetto alla cartella del progetto
            if (gp != null && !Path.IsPathRooted(gp)) gp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.LocalRel(gp));
            if (gp == null || !File.Exists(gp))
            {
                var alt = gp != null ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.AnyFileName(gp)) : null;
                if (alt != null && File.Exists(alt)) gp = alt;
                else
                {
                    _ed.Message = "Il GeoPackage del progetto non è stato trovato: indicane la posizione.";
                    StatusText.Text = _ed.Message;
                    gp = await PickOpen("Dov'è il GeoPackage del progetto?", "GeoPackage", "*.gpkg");
                    if (gp == null) return;
                }
            }
            V2? origin = dto.Origin is { Length: 2 } o ? new V2(o[0], o[1]) : null;
            var d = GpkgReader.Load(gp, origin);
            ProjectFile.ApplyLayerFlags(dto, d);
            d.ApplyHidden(dto.HiddenFeatures);
            AttachLayers(d);
            LayersList.ItemsSource = null;
            // un progetto salvato ha già i livelli impostati: il riquadro resta chiuso (si riapre con «Modifica»)
            _layersConfirmed = true; _layersFound = false;
            _addOpen = false;
            var proj = ProjectFile.ToProject(dto, d.Origin);
            ProjectFile.LoadPhotos(dto, proj, path, d.Origin);
            _ed.SetData(d, proj);
            // i progetti fatti prima: i tracciati a un bordo prendono la linea di mezzo con le vertebre (come quelli disegnati ora)
            int conv = _ed.ConvertLegacyTracks();
            // variatori fatti prima: una vertebra a ogni capo (il lato agganciato resta sul bordo che segue)
            foreach (var ve in _ed.Project.Elements.Where(x => x.Variators.Count > 0).ToList()) _ed.SyncVariatorVertebrae(ve);
            _projectPath = path; if (conv == 0) MarkSaved(); ResetHistory();
            RecentFiles.Add(path, "progetto");
            _lastElemCount = _ed.Project.Elements.Count;
            _ed.Message = $"Progetto aperto: {_ed.Project.Elements.Count} elementi{(conv > 0 ? $" ({conv} tracciati regolari aggiornati)" : "")}. Seleziona un elemento per modificarlo o premi «+ Elemento».";
            _ed.NotifyAll();
            Map.InvalidateBackground();
            WatchProject(path);
            if (keepView) { Map.View = view; return; }
            ApplyLeftColumn();
            Map.ZoomTo(_ed.Extent());
            Avalonia.Threading.Dispatcher.UIThread.Post(FitView, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il progetto: " + ex.Message); }
    }

    /// <summary>Salva il progetto; con direct = true e un progetto già salvato scrive nello stesso file senza chiedere.</summary>
    async Task<bool> SaveProject(bool direct = false)
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return false; }
        var path = direct && _projectPath != null ? _projectPath
            : await PickSave("Salva progetto", "Progetto CicloCAD", "ciclo", _projectPath != null ? Path.GetFileName(_projectPath) : BaseName + ".ciclo",
                             Importers.ProjectsFolder);   // i progetti si propongono in Documenti\CicloCAD\Progetti
        if (path == null) return false;
        try
        {
            ProjectFile.Save(path, _ed.Project, _ed.Data);
            _projectPath = path; _savedSnap = Snapshot();
            RecentFiles.Add(path, "progetto");   // anche un progetto nuovo, mai riaperto, sta tra gli ultimi
            WatchProject(path);
            Ok("Progetto salvato in " + path);
            return true;
        }
        catch (Exception ex) { Fail("Salvataggio non riuscito: " + ex.Message); return false; }
    }

    // ───────────── progetto modificato da fuori (es. dal server MCP) ─────────────

    FileSystemWatcher? _watch;
    string? _diskText;              // contenuto del file come l'abbiamo letto o scritto noi
    int _watchVer;
    bool _askingReload;

    void WatchProject(string path)
    {
        try { _diskText = File.ReadAllText(path); } catch { _diskText = null; }
        _watch?.Dispose(); _watch = null;
        try
        {
            var full = Path.GetFullPath(path);
            _watch = new FileSystemWatcher(Path.GetDirectoryName(full)!, Path.GetFileName(full))
            { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName, EnableRaisingEvents = true };
            // si aspetta che il file smetta di cambiare (scrittura finita) prima di rileggerlo
            void Kick()
            {
                int v = Interlocked.Increment(ref _watchVer);
                Task.Delay(700).ContinueWith(_ =>
                {
                    if (v == Volatile.Read(ref _watchVer))
                        Avalonia.Threading.Dispatcher.UIThread.Post(async () => await ProjectChangedOnDisk());
                });
            }
            _watch.Changed += (_, _) => Kick();
            _watch.Created += (_, _) => Kick();
            _watch.Renamed += (_, _) => Kick();
        }
        catch { _watch = null; }
    }

    async Task ProjectChangedOnDisk()
    {
        if (_ed.Previewing || _projectPath is not { } path || _askingReload || !File.Exists(path)) return;
        string text;
        try { text = File.ReadAllText(path); } catch { return; }
        if (text == _diskText) return;
        _diskText = text;
        if (HasUnsavedChanges)
        {
            _askingReload = true;
            try
            {
                if (!await AskConfirm("Progetto modificato", $"Il file «{Path.GetFileName(path)}» è stato modificato da un altro programma (per esempio dall'assistente tramite il server MCP). Ricaricarlo? Le modifiche non salvate qui andrebbero perse.", "Ricarica"))
                    return;
            }
            finally { _askingReload = false; }
        }
        await OpenProjectPath(path, keepView: true);
        _ed.Message = "Progetto ricaricato: è stato modificato da un altro programma.";
        _ed.NotifyAll();
    }

    // ───────────── modifiche non salvate ─────────────

    string? _projectPath;   // file .ciclo aperto o salvato per ultimo
    string? _savedSnap;     // il progetto com'era all'ultimo salvataggio o apertura
    bool _closeConfirmed;

    string Snapshot() => _ed.Data == null ? "" : ProjectFile.ToJson(_projectPath ?? Path.Combine(Path.GetTempPath(), "progetto.ciclo"), _ed.Project, _ed.Data);

    /// <summary>Ci sono modifiche da salvare (un GeoPackage appena aperto e ancora vuoto non conta).</summary>
    public bool HasUnsavedChanges =>
        _ed.Data != null && (_ed.Project.Elements.Count > 0 || _ed.Project.Photos.Count > 0 || _projectPath != null) && Snapshot() != _savedSnap;

    void MarkSaved() => _savedSnap = Snapshot();

    async Task OnClosingAsk(WindowClosingEventArgs e)
    {
        if (_closeConfirmed) return;
        if (_ed.Previewing)
        {
            if (_optimizeChanged?.Invoke() != true) _closeOptimize?.Invoke();
            else
            {
                e.Cancel = true;
                if (!await LeaveOptimize()) return;
                if (!HasUnsavedChanges) { _closeConfirmed = true; Close(); return; }
            }
        }
        if (!HasUnsavedChanges) return;
        e.Cancel = true;
        var r = await AskUnsaved();
        if (r == 0) return;                                  // Annulla: si resta nel programma
        if (r == 2 && !await SaveProject(direct: true)) return;  // Salva (se il salvataggio non riesce o viene annullato, si resta)
        _closeConfirmed = true;
        Close();
    }

    /// <summary>
    /// File → Reset: riporta il programma come appena installato (impostazioni, elenchi dei recenti, ritagli recenti,
    /// mappe di sfondo e immagini tenute in memoria) e lo riavvia. I file sul disco (progetti, ritagli, comuni) restano.
    /// </summary>
    async Task ResetProgram()
    {
        if (HasUnsavedChanges)
        {
            var r = await AskUnsaved();
            if (r == 0) return;
            if (r == 2 && !await SaveProject(direct: true)) return;
        }
        bool ok = false;
        var dlg = new Window
        {
            Title = "Reset", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var go = new Button { Content = "Reset e riavvia", Classes = { "primary" }, MinWidth = 120, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true, IsDefault = true };
        go.Click += (_, _) => { ok = true; dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 480,
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Riportare CicloCAD come appena installato?", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")!,
                        Text = "Si azzerano le impostazioni, i progetti e i livelli recenti, i ritagli recenti, OpenStreetMap e le ortofoto " +
                               "(compresi i link WMS aggiunti) e le immagini di sfondo tenute sul PC. Poi il programma si riavvia." },
                    new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")!,
                        Text = "Nessun file viene cancellato: progetti, ritagli e comuni scaricati restano nelle loro cartelle e si possono riaprire." },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { cancel, go } }
                }
            }
        };
        await dlg.ShowDialog(this);
        if (!ok) return;

        void Del(string path) { try { if (File.Exists(path)) File.Delete(path); else if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
        Del(Path.Combine(McpBridge.SettingsDir, "recenti.json"));
        Del(TileFetcher.CacheDir);
        // impostazioni come nuove, tranne il momento del reset (i ritagli già fatti non sono più «recenti»)
        new AppSettings { ClipsHiddenBefore = DateTime.UtcNow }.Save();
        AppSettings.Locked = true;
        _closeConfirmed = true;
        try
        {
            if (Environment.ProcessPath is { } exe)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        }
        catch { }
        Close();
    }

    /// <summary>Finestra «Modifiche non salvate»: 2 = Salva, 1 = Non salvare, 0 = Annulla.</summary>
    async Task<int> AskUnsaved()
    {
        int result = 0;
        var dlg = new Window
        {
            Title = "Modifiche non salvate", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var save = new Button { Content = "Salva", Classes = { "primary" }, MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = true };
        var dont = new Button { Content = "Non salvare", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true };
        save.Click += (_, _) => { result = 2; dlg.Close(); };
        dont.Click += (_, _) => { result = 1; dlg.Close(); };
        cancel.Click += (_, _) => { result = 0; dlg.Close(); };
        var name = _projectPath != null ? $"«{Path.GetFileName(_projectPath)}»" : "Il progetto";
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 460,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = "Ci sono modifiche non salvate", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = $"{name} è stato modificato dopo l'ultimo salvataggio. Vuoi salvare le modifiche prima di chiudere?", TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { cancel, dont, save } }
                }
            }
        };
        await dlg.ShowDialog(this);
        return result;
    }

    async Task ExportDxf()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
        var path = await PickSave("Esporta DXF", "Disegno DXF", "dxf", BaseName + "_progetto.dxf");
        if (path == null) return;
        try
        {
            DxfWriter.Write(path, _ed.Project, _ed.Data, DxfContextOnMenu.IsChecked, DxfLabelsOnMenu.IsChecked);
            Ok($"DXF esportato in {path} (unità: metri, {_ed.Project.Shown.Count()} elementi).");
        }
        catch (Exception ex) { Fail("Esportazione DXF non riuscita: " + ex.Message); }
    }

    async Task ExportCsv()
    {
        if (!_ed.Project.Shown.Any()) { Fail("Non ci sono elementi visibili da esportare."); return; }
        var path = await PickSave("Esporta tabella", "CSV (Excel)", "csv", BaseName + "_misure.csv");
        if (path == null) return;
        try { CsvWriter.Write(path, _ed.Project); Ok("Tabella esportata in " + path); }
        catch (Exception ex) { Fail("Esportazione CSV non riuscita: " + ex.Message); }
    }

    void Ok(string m) { _ed.Message = m; _ed.NotifyAll(); }
    /// <summary>Qualcosa non è riuscito: finestra con il messaggio, perché quello di stato si legge solo passando sul badge.</summary>
    void Fail(string m) => ShowError("Attenzione", m);
}
