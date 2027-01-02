using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>
/// Crea nuovo progetto: si riapre uno degli ultimi ritagli, si apre un proprio file di livelli oppure «Ottieni il file con i livelli», passo per
/// passo: 1) in quale comune; 2A) se il comune è tra quelli pronti (comuni.csv del
/// repository ciclocad-dati) i suoi file, da scaricare una volta e poi selezionare; 2B) altrimenti si carica un proprio
/// file. Il file scelto si apre nel ritaglio, dentro la finestra principale.
/// </summary>
public partial class MainWindow
{
    CancellationTokenSource? _comuneCts;
    bool _suggestLock;

    void SetupComuni()
    {
        // il pulsante di supporto si vede solo nella prima pagina
        StartMainPage.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) SupportBtn.IsVisible = StartMainPage.IsVisible; };
        SupportBtn.IsVisible = StartMainPage.IsVisible;
        // «Indietro» sotto il riquadro: uno per pagina, visibile con la sua pagina
        foreach (var (page, back) in new (Control, Control)[] { (StartClipsPage, ClipsBackBtn), (StartNewPage, StartBackBtn), (StartComunePage, ComuneBackBtn), (StartUploadPage, UploadBackBtn) })
        {
            page.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) back.IsVisible = page.IsVisible; };
            back.IsVisible = page.IsVisible;
        }
        ClipsBackBtn.Click += (_, _) => { if (_startOverlay) CloseStartOverlay(); else ShowStartPage(false); };
        StartBackBtn.Click += (_, _) => ShowClipsPage();
        OwnLayersBtn.Click += async (_, _) => await UploadLayers();
        DownloadLayersBtn.Click += (_, _) => BeginComuneSearch();
        ComuneBackBtn.Click += (_, _) => { if (_comuneCts == null) ShowNewPage(); };
        UploadBackBtn.Click += (_, _) => ShowNewPage();
        ComuneSitesBtn.Click += async (_, _) => await OpenLink(DataSourcesUrl);
        ComuneSearch.TextChanged += (_, _) => FillSuggestions();
        ComuneSearch.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { ComuneNext(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Escape) ComuneSuggestBox.IsVisible = false;
        };
        ComuneNextBtn.Click += (_, _) => ComuneNext();
        ComuneCancelBtn.Click += (_, _) => _comuneCts?.Cancel();
        UseOtherFileBtn.Click += (_, _) => ShowUploadPage(null);
        UploadBtn.Click += async (_, _) => await UploadLayers();
        ComuniCatalog.Loaded += () => { if (StartNewPage.IsVisible) FillSuggestions(); };
        _ = ComuniCatalog.Load();
    }

    void ShowOnly(Control page)
    {
        StartMainPage.IsVisible = page == StartMainPage;
        StartClipsPage.IsVisible = page == StartClipsPage;
        StartNewPage.IsVisible = page == StartNewPage;
        StartComunePage.IsVisible = page == StartComunePage;
        StartUploadPage.IsVisible = page == StartUploadPage;
    }

    /// <summary>Si arriva qui da «Crea nuovo progetto»: gli ultimi ritagli aperti e, sopra, «Apri un tuo file di livelli» e «Ottieni il file con i livelli».</summary>
    void ShowClipsPage()
    {
        UpdateRecentList();
        ShowOnly(StartClipsPage);
    }

    /// <summary>«Ottieni il file con i livelli»: si riparte dalla domanda sul comune.</summary>
    void BeginComuneSearch()
    {
        _suggestLock = true;
        ComuneSearch.Text = "";
        _suggestLock = false;
        ComuneSuggestBox.IsVisible = false;
        ComuneInfo.Text = "";
        if (ComuniCatalog.Items.Count == 0 && !ComuniCatalog.Loading) _ = ComuniCatalog.Load();
        ShowNewPage();
    }

    void ShowNewPage()
    {
        ShowOnly(StartNewPage);
        ComuneSuggestBox.IsVisible = false;
        ComuneSearch.Focus();
    }

    // ───────────── 1: il comune, con i suggerimenti tra quelli pronti ─────────────

    void FillSuggestions()
    {
        ComuneInfo.Text = "";
        ComuneList.Children.Clear();
        var q = ComuneSearch.Text ?? "";
        if (_suggestLock || ComuniCatalog.Key(q).Length == 0) { ComuneSuggestBox.IsVisible = false; return; }
        var list = ComuniCatalog.Search(q, 6);
        if (list.Count == 1 && ComuniCatalog.Key(list[0].Comune) == ComuniCatalog.Key(q)) list.Clear();   // già scritto per intero
        foreach (var e in list)
        {
            var b = new Button { Classes = { "transparent" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = e.Comune, FontSize = 13, FontWeight = FontWeight.SemiBold });
            row.Children.Add(new TextBlock { Text = e.Provincia.Length > 0 ? $"({e.Provincia})" : "", FontSize = 12, Foreground = (IBrush)this.FindResource("TextTertiary")!, VerticalAlignment = VerticalAlignment.Center });
            b.Content = row;
            b.Click += (_, _) =>
            {
                _suggestLock = true;
                ComuneSearch.Text = e.Comune;
                ComuneSearch.CaretIndex = e.Comune.Length;
                _suggestLock = false;
                ComuneSuggestBox.IsVisible = false;
                ComuneNext();   // scegliere un comune proposto vale come «Procedi»
            };
            ComuneList.Children.Add(b);
        }
        ComuneSuggestBox.IsVisible = list.Count > 0;
    }

    void ComuneNext()
    {
        var q = (ComuneSearch.Text ?? "").Trim();
        if (ComuniCatalog.Key(q).Length == 0) { ComuneInfo.Text = "Scrivi il nome del comune."; return; }
        ComuneSuggestBox.IsVisible = false;
        var k = ComuniCatalog.Key(q);
        var found = ComuniCatalog.Items.Where(e => ComuniCatalog.Key(e.Comune) == k).ToList();
        if (found.Count > 0) ShowComuneFiles(found);
        else ShowUploadPage(q);
    }

    // ───────────── 2A: i file del comune ─────────────

    List<ComuneEntry> _comuneShown = new();

    void ShowComuneFiles(List<ComuneEntry> entries)
    {
        _comuneShown = entries;
        FillComuneFiles();
        ShowOnly(StartComunePage);
    }

    void FillComuneFiles()
    {
        ComuneFilesList.Children.Clear();
        foreach (var e in _comuneShown)
        {
            var sub = new List<string>();
            if (e.Provincia.Length > 0) sub.Add("prov. " + e.Provincia);
            if (e.Rilievo.Length > 0) sub.Add("rilievo " + e.Rilievo);
            else if (e.Data is { } d) sub.Add("aggiornato al " + d.ToString("dd/MM/yyyy"));
            if (e.Mb > 0) sub.Add(e.Mb < 10 ? $"{e.Mb:0.0} MB" : $"{e.Mb:0} MB");
            if (e.Licenza.Length > 0) sub.Add(e.Licenza);
            ComuneFilesList.Children.Add(FileRow(e.FileName, string.Join(" · ", sub), e.Downloaded ? e.LocalPath : null, () => _ = DownloadComune(e)));
        }
        // versioni scaricate in passato (con un'altra data) dello stesso comune
        var istat = _comuneShown.Select(e => e.Istat).Where(i => i.Length > 0).ToHashSet();
        var known = _comuneShown.Select(e => e.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (istat.Count > 0 && Directory.Exists(ComuniCatalog.DownloadDir))
                foreach (var f in new DirectoryInfo(ComuniCatalog.DownloadDir).GetFiles("*.gpkg").OrderByDescending(f => f.LastWriteTimeUtc))
                    if (f.Name.Length > 7 && istat.Contains(f.Name[..6]) && !known.Contains(f.Name)
                        && !Path.GetFileNameWithoutExtension(f.Name).Contains("_ritaglio", StringComparison.OrdinalIgnoreCase))
                        ComuneFilesList.Children.Add(FileRow(f.Name, $"versione precedente · scaricata il {f.LastWriteTime:dd/MM/yyyy}", f.FullName, null));
        }
        catch { }
        // linee di separazione solo tra una riga e l'altra
        for (int i = ComuneFilesList.Children.Count - 1; i > 0; i--)
            ComuneFilesList.Children.Insert(i, new Avalonia.Controls.Shapes.Rectangle { Height = 1, Fill = (IBrush)this.FindResource("CardBorder")! });
    }

    /// <summary>Una riga: nome del file e dettagli; «Seleziona» se il file è sul PC, altrimenti «Scarica».</summary>
    Control FileRow(string name, string sub, string? localPath, Action? download)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        var txt = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        txt.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        txt.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = (IBrush)this.FindResource("TextTertiary")!, TextWrapping = TextWrapping.Wrap });
        g.Children.Add(txt);
        var btn = new Button
        {
            Content = localPath != null ? "Seleziona" : "Scarica", Classes = { localPath != null ? "accent" : "primary" },
            Padding = new Thickness(14, 6), VerticalAlignment = VerticalAlignment.Center, IsEnabled = _comuneCts == null, MinWidth = 96,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Click += (_, _) => { if (localPath != null) SelectLayersFile(localPath); else download?.Invoke(); };
        Grid.SetColumn(btn, 1);
        g.Children.Add(btn);
        if (localPath != null) ToolTip.SetTip(txt, localPath);
        var row = new Border
        {
            Child = g, Padding = new Thickness(6, 8), Background = Brushes.Transparent,
        };
        row.PointerEntered += (_, _) => row.Background = HoverRow;
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        return row;
    }

    static readonly IBrush HoverRow = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));

    async Task DownloadComune(ComuneEntry e)
    {
        if (_comuneCts != null) return;
        _comuneCts = new CancellationTokenSource();
        ComuneProgressBox.IsVisible = true;
        ComuneProgress.Value = 0;
        ComuneProgressText.Text = $"Scarico {e.Comune}…";
        FillComuneFiles();
        var prog = new Progress<(long done, long total)>(p =>
        {
            ComuneProgress.Value = p.total > 0 ? Math.Min(1, p.done / (double)p.total) : 0;
            ComuneProgressText.Text = $"Scarico {e.Comune}… {p.done / 1048576.0:0.0} MB" + (p.total > 0 ? $" di {p.total / 1048576.0:0.0}" : "");
        });
        try { await ComuniCatalog.Download(e, prog, _comuneCts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Fail($"Non sono riuscito a scaricare {e.Comune}: {ex.Message}"); ComuneProgressText.Text = "Download non riuscito: " + ex.Message; }
        finally
        {
            _comuneCts.Dispose(); _comuneCts = null;
            ComuneProgressBox.IsVisible = false;
            FillComuneFiles();   // il pulsante diventa «Seleziona»
        }
    }

    // ───────────── 2B: il file lo carica l'utente ─────────────

    void ShowUploadPage(string? comune)
    {
        UploadInfo.Text = comune == null ? ""
            : ComuniCatalog.Items.Count == 0 && ComuniCatalog.Error != null
                ? "Non riesco a scaricare l'elenco dei comuni già pronti (serve internet)."
                : $"«{comune}» non è tra i comuni già pronti.";
        UploadInfo.IsVisible = UploadInfo.Text.Length > 0;
        ShowOnly(StartUploadPage);
    }

    async Task UploadLayers()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Carica i livelli", AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType($"Livelli {Importers.Extensions}") { Patterns = Importers.Patterns } }
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count > 0) SelectLayersFiles(paths);
    }

    void SelectLayersFile(string path) => SelectLayersFiles(new[] { path });

    /// <summary>File scelto: si apre il ritaglio nella finestra principale.</summary>
    void SelectLayersFiles(IEnumerable<string> paths)
    {
        if (!paths.All(File.Exists) && !paths.All(Directory.Exists)) { Fail("Il file non c'è più."); if (StartComunePage.IsVisible) FillComuneFiles(); return; }
        OpenClip(paths);
    }
}
