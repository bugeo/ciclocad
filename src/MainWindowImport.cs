using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Punto di ingresso unico per i dati: «Apri dati…» e trascinamento sulla finestra.</summary>
public partial class MainWindow
{
    void SetupDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        DragDrop.AddDropHandler(this, async (_, e) =>
        {
            var items = e.DataTransfer.TryGetFiles();
            if (items == null) return;
            var paths = items.Select(i => i.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
            if (paths.Count > 0 && await LeaveOptimize()) await OpenData(paths);
        });
    }

    /// <summary>Peso di un file di dati (per lo shapefile anche il .dbf).</summary>
    static long DataBytes(string f)
    {
        long n = new FileInfo(f).Length;
        if (f.EndsWith(".shp", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(f, ".dbf"))) n += new FileInfo(Path.ChangeExtension(f, ".dbf")).Length;
        return n;
    }

    /// <summary>
    /// Apre ciò che l'utente ha scelto o trascinato. Un progetto si apre come progetto. Se i dati sono grandi
    /// propone di ritagliarne solo una parte; altrimenti un GeoPackage si apre così com'è e gli altri formati
    /// (shapefile, DXF, GeoJSON, KML, GML, zip, cartelle) si convertono in un GeoPackage e si aprono.
    /// </summary>
    public async Task OpenData(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1 && (paths[0].EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase) || ProjectPackage.IsPackage(paths[0])))
        { await OpenProjectPath(paths[0]); return; }
        Ok("Lettura dei file…");
        var (files, notes) = await Task.Run(() => Importers.Expand(paths));
        string note = notes.Count > 0 ? " " + string.Join(" ", notes) : "";
        if (files.Count == 0)
        {
            Fail(notes.Count > 0 ? string.Join(" ", notes) : "Nei file scelti non ci sono dati che CicloCAD sa leggere (GeoPackage, shapefile, GeoJSON, KML/KMZ, GML, DXF).");
            return;
        }
        long bytes = files.Sum(DataBytes);
        string what = files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} file";
        if (bytes > LargeFileBytes)
        {
            int c = await AskChoice("Dati grandi",
                $"{what} pesa {bytes / 1048576.0:0} MB. Conviene ritagliarne solo la zona del progetto e i livelli che servono: " +
                "il programma resta veloce e il file del progetto è più leggero.",
                "Ritaglia una parte", "Apri tutto");
            if (c < 0) { Ok("Apertura annullata."); return; }
            if (c == 0) { OpenClip(files); Ok($"Scegli l'area e i livelli da tenere, poi «Salva e apri in CicloCAD».{note}"); return; }
        }
        if (files.Count == 1 && files[0].EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase))
        {
            LoadGpkg(files[0]);
            if (note.Length > 0) Ok(_ed.Message + note);
            return;
        }
        await ConvertAndOpen(files, note);
    }

    /// <summary>
    /// «Cambia il file dei livelli»: il progetto prende i livelli da un altro file (un ritaglio più largo, con livelli in più,
    /// o una versione aggiornata). Un GeoPackage piccolo si usa subito; un file grande, o in un altro formato, passa dal ritaglio.
    /// Elementi, ruoli dei livelli con lo stesso nome, oggetti nascosti e foto restano.
    /// </summary>
    async Task ChangeLayersFile()
    {
        var d = _ed.Data;
        if (d == null) return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Cambia il file dei livelli", AllowMultiple = true,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Importers.ClipFolder),
            FileTypeFilter = new[] { new FilePickerFileType("Dati geografici (gpkg, shp, zip, geojson, kml, kmz, gml, dxf)") { Patterns = Importers.Patterns } },
        });
        var paths = picked.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count > 0) await ChangeLayersFrom(paths);
    }

    public async Task ChangeLayersFrom(IReadOnlyList<string> paths)
    {
        if (_ed.Data == null) return;
        Ok("Lettura dei file…");
        var (files, notes) = await Task.Run(() => Importers.Expand(paths));
        string note = notes.Count > 0 ? " " + string.Join(" ", notes) : "";
        if (files.Count == 0) { ShowError("File dei livelli non cambiato", "Nei file scelti non ci sono dati che CicloCAD sa leggere." + note); return; }
        if (files.Count == 1 && files[0].EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase) && DataBytes(files[0]) <= LargeFileBytes)
        {
            UseLayersFile(files[0], note);
            return;
        }
        // file grande o da convertire: si ritaglia la zona e si sceglie quali livelli tenere
        OpenClip(files, p => UseLayersFile(p, ""));
        Ok("Ritaglia la zona e scegli i livelli: il GeoPackage che salvi diventa il file dei livelli del progetto." + note);
    }

    void UseLayersFile(string gpkg, string note)
    {
        try
        {
            if (ReplaceData(gpkg) is { } err) { ShowError("File dei livelli non cambiato", err); return; }
            Ok($"Il progetto ora prende i livelli da {Path.GetFileName(gpkg)}. Livelli base e oggetti nascosti restano per i livelli con lo stesso nome: " +
               "controlla gli altri con «Modifica». Salva il progetto per tenere il cambio." + note);
        }
        catch (Exception ex) { ShowError("File dei livelli non cambiato", "Non riesco a usare il file: " + ex.Message); }
    }

    /// <summary>Un errore che non deve passare inosservato: finestra con il messaggio e «OK» (resta anche come messaggio di stato).</summary>
    void ShowError(string title, string text)
    {
        _ed.Message = text; _ed.NotifyAll();
        if (!IsVisible) return;   // finestra non ancora aperta o già chiusa
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var ok = new Button { Content = "OK", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = true, IsCancel = true,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => dlg.Close();
        var head = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(new PathIcon { Width = 20, Height = 20, Foreground = (IBrush)this.FindResource("WarnBrush")!,
            Data = Avalonia.Media.Geometry.Parse("M13,14H11V10H13M13,18H11V16H13M1,21H23L12,2L1,21Z") });
        head.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 500,
            Child = new StackPanel { Spacing = 14, Children = { head, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! }, ok } }
        };
        _ = dlg.ShowDialog(this);
    }

    /// <summary>Passa a un altro GeoPackage tenendo il progetto (elementi, ruoli dei livelli, oggetti nascosti, foto) e la vista.
    /// Restituisce il motivo se non si può (altro sistema di riferimento), null se fatto.</summary>
    string? ReplaceData(string gpkgPath)
    {
        var old = _ed.Data!;
        var nd = GpkgReader.Load(gpkgPath, old.Origin);
        int a = old.SrsCode, c = nd.SrsCode;
        if (a != c && !(GeoRef.UtmFamily(a) != 0 && GeoRef.UtmFamily(a) == GeoRef.UtmFamily(c)))
            return $"Il file usa un altro sistema di riferimento (EPSG:{c}) rispetto al progetto (EPSG:{a}): il disegno finirebbe fuori posto. " +
                   "Usa un file nello stesso sistema (o convertilo, es. con QGIS).";
        var view = Map.View;
        var refPath = _projectPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(gpkgPath))!, "progetto.ciclo");
        var dto = ProjectFile.FromJson(ProjectFile.ToJson(refPath, _ed.Project, old));
        ProjectFile.ApplyLayerFlags(dto, nd);
        nd.ApplyHidden(dto.HiddenFeatures);
        AttachLayers(nd);
        LayersList.ItemsSource = null;
        var proj = ProjectFile.ToProject(dto, nd.Origin);
        ProjectFile.LoadPhotos(dto, proj, refPath, nd.Origin);
        _ed.SetData(nd, proj);
        ResetHistory();
        _ed.NotifyAll();
        Map.InvalidateBackground();
        Map.View = view;
        return null;
    }

    /// <summary>Converte i file in un GeoPackage (tutti i livelli di linee e poligoni, e gli alberi) e lo apre.</summary>
    async Task ConvertAndOpen(List<string> files, string note)
    {
        Ok("Conversione in GeoPackage…");
        try
        {
            var layers = new List<SourceLayer>(); var bad = new List<string>();
            await Task.Run(() =>
            {
                foreach (var f in files)
                {
                    try { layers.AddRange(SourceData.Open(f)); }
                    catch (Exception ex) { bad.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
                }
            });
            var keep = layers.Where(l => !l.IsPoint || GpkgReader.IsTreeName(l.Name)).ToList();
            if (keep.Count == 0) { Fail("Nei file non ci sono linee o poligoni da usare." + (bad.Count > 0 ? " " + string.Join(" ", bad) : "") + note); return; }
            // sistemi di riferimento diversi: si sceglie nel ritaglio
            if (keep.Select(l => l.Srs?.OrgId > 0 ? l.Srs.OrgId : l.Srs?.Id ?? 0).Where(x => x != 0).Distinct().Count() > 1)
            {
                OpenClip(files);
                Ok("I file usano sistemi di riferimento diversi: tieni solo i livelli dello stesso sistema, poi «Salva e apri in CicloCAD»." + note);
                return;
            }
            var first = files[0];
            string baseName = Importers.TempRootContains(first) ? Importers.ZipNameOf(first) : files.Count == 1 ? Path.GetFileNameWithoutExtension(first) : new DirectoryInfo(Path.GetDirectoryName(first)!).Name;
            var dir = Importers.WritableDir(Path.GetDirectoryName(first)!);
            var outPath = Path.Combine(dir, baseName + ".gpkg");
            for (int k = 2; File.Exists(outPath); k++) outPath = Path.Combine(dir, $"{baseName}_{k}.gpkg");
            var o = new ClipOptions { Area = new() { new V2(-1e9, -1e9), new V2(1e9, -1e9), new V2(1e9, 1e9), new V2(-1e9, 1e9) }, Cut = false };
            var res = await Task.Run(() => GpkgClipper.Write(outPath, keep, o, null, default));
            LoadGpkg(res.Path);
            Ok($"Dati convertiti in {res.Path} ({res.Layers.Count(l => l.Features > 0)} livelli). Controlla i livelli base e conferma."
               + (bad.Count > 0 ? " Non letti: " + string.Join(" ", bad) : "") + note);
        }
        catch (Exception ex) { Fail("Conversione non riuscita: " + ex.Message + note); }
    }

    /// <summary>Una domanda con le risposte come pulsanti grandi: il clic chiude. −1 se la finestra si chiude senza scegliere.</summary>
    async Task<int> ChooseOne(string question, params string[] choices)
    {
        int res = -1;
        var dlg = new Window { Title = "CicloCAD", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        for (int i = 0; i < choices.Length; i++)
        {
            int k = i;
            var b = new Button
            {
                Width = 150, Height = 70, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new TextBlock { Text = choices[i], TextAlignment = TextAlignment.Center, FontSize = 14 }
            };
            b.Classes.Add("primary");
            b.Click += (_, _) => { res = k; dlg.Close(); };
            row.Children.Add(b);
        }
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(28, 22),
            Child = new StackPanel
            {
                Spacing = 18,
                Children = { new TextBlock { Text = question, FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center }, row }
            }
        };
        await dlg.ShowDialog(this);
        return res;
    }

    /// <summary>Avviso con il solo pulsante OK.</summary>
    async Task ShowAlert(string title, string text)
    {
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var ok = new Button { Content = "OK", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = true, IsCancel = true, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => dlg.Close();
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 480,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children =
                    {
                        new TextBlock { Text = "⚠", FontSize = 18, Foreground = (IBrush)this.FindResource("WarnBrush")!, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                        new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
                    } },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! },
                    ok
                }
            }
        };
        await dlg.ShowDialog(this);
    }

    /// <summary>Dialogo con più scelte: restituisce l'indice del pulsante premuto (il primo è quello consigliato), −1 se annullato.</summary>
    Task<int> AskChoice(string title, string text, params string[] choices) => AskChoiceOr("Annulla", title, text, choices);

    async Task<int> AskChoiceOr(string cancelText, string title, string text, params string[] choices)
    {
        int res = -1;
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0) };
        var cancel = new Button { Content = cancelText, MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true };
        cancel.Click += (_, _) => dlg.Close();
        row.Children.Add(cancel);
        for (int i = choices.Length - 1; i >= 0; i--)
        {
            int k = i;
            var b = new Button { Content = choices[i], MinWidth = 110, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = i == 0 };
            if (i == 0) b.Classes.Add("primary");
            b.Click += (_, _) => { res = k; dlg.Close(); };
            row.Children.Add(b);
        }
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 500,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! },
                    row
                }
            }
        };
        await dlg.ShowDialog(this);
        return res;
    }
}

/// <summary>Riquadro «supportami» della schermata iniziale: link e foto.</summary>
public partial class MainWindow
{
    const string SupportUrl = "https://buymeacoffee.com/bugeo";
    const string DataSourcesUrl = "https://github.com/bugeo/ciclocad/wiki/Dati-cartografici-regionali";

    async Task OpenLink(string url)
    {
        try
        {
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            bool ok = launcher != null && await launcher.LaunchUriAsync(new Uri(url));
            if (!ok) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il browser: " + ex.Message); }
    }

    void SetupSupport()
    {
        SupportBtn.Click += async (_, _) => await OpenLink(SupportUrl);
    }
}
