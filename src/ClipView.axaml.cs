using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Primo passo per file grandi: scelta dei livelli e dell'area, salvataggio di un GeoPackage ridotto.</summary>
public partial class ClipView : UserControl
{
    readonly List<SourceLayer> _all = new();
    readonly ObservableCollection<SourceLayer> _visible = new();
    readonly List<string> _files = new();
    readonly Action<string>? _openInMain;
    V2 _origin;
    bool _originSet;
    CancellationTokenSource? _countCts, _saveCts;
    DispatcherTimer? _countTimer;
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    // Livelli utili per disegnare (nomi DBGT e nomi generici)
    static readonly string[] Suggested =
    {
        "EDIFC_CR_EDF_IS", "EDI_MIN_CR_EDF_IS", "UN_VOL", "ALBERO", "AC_PED", "AC_VEI", "AC_CIC", "EL_STR", "AR_STR", "MAR_STR", "SV_STR",
        "EL_DIV", "MU_DIV_MU_DIV_SUP",   // cancellate, recinzioni e muretti; muri divisori
        "OSM_edifici", "OSM_strade", "OSM_marciapiedi", "OSM_ciclabili", "OSM_aree_pedonali", "OSM_alberi"
    };
    static readonly string[] SuggestedWords = { "edific", "fabbric", "build", "marciap", "pedon", "ciclab", "strad", "carregg", "viabil", "sidewalk", "footway", "cycle", "highway", "road", "fabbr", "case" };

    public ClipView() : this(Array.Empty<string>(), null) { }

    /// <summary>Il ritaglio è finito (salvato e aperto) o è stato annullato: chi l'ha aperto lo toglie.</summary>
    public event Action? Done;
    /// <summary>«Annulla»: oltre a chiudere, si torna alla prima pagina.</summary>
    public event Action? Cancelled;
    bool _started;
    StorageProviderShim StorageProvider => new(this);

    public ClipView(IEnumerable<string> files, Action<string>? openInMain)
    {
        InitializeComponent();
        _openInMain = openInMain;
        LayersList.ItemsSource = _visible;
        Map.Layers = _all;
        Map.AreaChanged += OnAreaChanged;
        Map.PointerWorldMoved += w => CoordText.Text = w is { } v ? $"E {v.X.ToString("0.00", It)}   N {v.Y.ToString("0.00", It)}" : "";

        FilterBox.TextChanged += (_, _) => RefreshList();
        SuggestBtn.Click += (_, _) => { ApplySuggestions(); RefreshList(); };
        DupBtn.Click += (_, _) => { _showDup = !_showDup; RefreshList(); };
        NoneBtn.Click += (_, _) => { foreach (var l in _all) { l.Include = false; l.Show = false; } RefreshList(); };

        NextBtn.Click += (_, _) => ShowStep(2);
        BackToLayersBtn.Click += (_, _) => ShowStep(1);
        BackToClipBtn.Click += (_, _) => ShowStep(2);
        ClipNextBtn.Click += (_, _) => ShowStep(3);
        // «Ridisegna»: si cancella il ritaglio e si torna a scegliere rettangolo o poligono
        RedrawBtn.Click += (_, _) =>
        {
            _drawMode = false;
            Map.ClearArea();
            EndDrawing();
            UpdateClipButtons();
            Status("Scegli «Disegna un rettangolo» o «Disegna un poligono» e disegna sulla mappa l'area da tenere.");
        };
        DrawClipBtn.Click += (_, _) => { if (ClipKindCard.IsVisible || Map.Tool != AreaTool.Pan) CancelDrawing(); else ClipKindCard.IsVisible = true; };
        ClipKindCloseBtn.Click += (_, _) => CancelDrawing();
        ClipRectBtn.Click += (_, _) => StartDrawing(AreaTool.Rect);
        ClipPolyBtn.Click += (_, _) => StartDrawing(AreaTool.Poly);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && (ClipKindCard.IsVisible || _drawMode || Map.Tool != AreaTool.Pan)) { CancelDrawing(); e.Handled = true; } };
        ApplyCoordsBtn.Click += (_, _) => ApplyCoords();
        ClearAreaBtn.Click += (_, _) => Map.ClearArea();
        MarginBox.ValueChanged += (_, _) => { Map.Margin = (double)(MarginBox.Value ?? 0); Map.InvalidateVisual(); ScheduleCount(); };
        KeepWholeRadio.IsCheckedChanged += (_, _) => UpdateSummary();
        CutRadio.IsCheckedChanged += (_, _) => UpdateSummary();

        SaveBtn.Click += async (_, _) => await Save(false);
        SaveOpenBtn.Click += async (_, _) => await Save(true);
        CancelBtn.Click += (_, _) => _saveCts?.Cancel();
        Map.Margin = 20;
        Map.ScaleBarLeft = 16;
        NextBtn.IsEnabled = false;

        AttachedToVisualTree += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            await AddPaths(files);
        };
        CloseViewBtn.Click += (_, _) => { Close(); Cancelled?.Invoke(); };
        BackViewBtn.Click += (_, _) => Close();
        // la vista può ricevere i dati prima di avere una dimensione: appena ce l'ha si inquadrano
        Map.SizeChanged += (_, e) => { if (e.PreviousSize.Width < 2 && e.NewSize.Width >= 2 && _all.Count > 0 && Map.Area.Count < 3) ZoomAll(); };
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) => { e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        DragDrop.AddDropHandler(this, async (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is not { } items) return;
            e.Handled = true;   // non arriva alla finestra principale
            await AddPaths(items.Select(i => i.TryGetLocalPath()).Where(p => p != null).Cast<string>());
        });
        DetachedFromVisualTree += (_, _) => { _countCts?.Cancel(); _saveCts?.Cancel(); };
    }

    void Status(string s) => StatusText.Text = s;

    public void Close() => Done?.Invoke();

    /// <summary>Le finestre di scelta dei file sono quelle della finestra che contiene la vista.</summary>
    readonly struct StorageProviderShim
    {
        readonly Control _c;
        public StorageProviderShim(Control c) { _c = c; }
        Avalonia.Platform.Storage.IStorageProvider P => TopLevel.GetTopLevel(_c)!.StorageProvider;
        public Task<IReadOnlyList<Avalonia.Platform.Storage.IStorageFile>> OpenFilePickerAsync(Avalonia.Platform.Storage.FilePickerOpenOptions o) => P.OpenFilePickerAsync(o);
        public Task<Avalonia.Platform.Storage.IStorageFile?> SaveFilePickerAsync(Avalonia.Platform.Storage.FilePickerSaveOptions o) => P.SaveFilePickerAsync(o);
        public Task<Avalonia.Platform.Storage.IStorageFolder?> TryGetFolderFromPathAsync(string path) => P.TryGetFolderFromPathAsync(path);
    }

    // ───────────── file e livelli ─────────────

    async Task AddFilesDialog()
    {
        var res = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Aggiungi dati da ritagliare", AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Dati geografici (gpkg, shp, zip, geojson, kml, kmz, gml, dxf)") { Patterns = Importers.Patterns },
            }
        });
        await AddPaths(res.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>());
    }

    /// <summary>File, cartelle o archivi: si espandono e si aggiungono i file leggibili.</summary>
    public async Task AddPaths(IEnumerable<string> paths)
    {
        var (files, notes) = await Task.Run(() => Importers.Expand(paths));
        foreach (var f in files) await AddFile(f, false);
        ZoomAll();
        if (notes.Count > 0) Status(string.Join(" ", notes));
        else if (files.Count == 0) Status("Nei file scelti non ci sono dati che CicloCAD sa leggere.");
    }

    public async Task AddFile(string path) => await AddPaths(new[] { path });

    async Task AddFile(string path, bool _)
    {
        if (_files.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        Status($"Lettura di {Path.GetFileName(path)}…");
        try
        {
            var layers = await Task.Run(() => SourceData.Open(path));
            _files.Add(path);
            foreach (var l in layers)
            {
                l.ColorIndex = _all.Count;
                l.PropertyChanged += Layer_PropertyChanged;
                _all.Add(l);
            }
            if (!_originSet)
            {
                var b = BBox.Empty;
                foreach (var l in layers) b = b.Union(l.Extent);
                if (!b.IsEmpty)
                {
                    _origin = new V2(Math.Round((b.MinX + b.MaxX) / 2 / 100) * 100, Math.Round((b.MinY + b.MaxY) / 2 / 100) * 100);
                    _originSet = true; Map.Origin = _origin;
                }
            }
            ApplySuggestions(layers);
            RefreshList();
            FileNameText.Text = string.Join(" · ", _files.Select(Path.GetFileName));
            ToolTip.SetTip(FileNameText, string.Join("\n", _files));
            UpdateCrs();
            Status($"{Path.GetFileName(path)}: {layers.Count} livelli. Spunta «Tieni» per i livelli da salvare: si vedono anche sulla mappa.");
        }
        catch (Exception ex) { Status($"Non riesco a leggere {Path.GetFileName(path)}: {ex.Message}"); }
    }

    void ApplySuggestions(IEnumerable<SourceLayer>? only = null)
    {
        var set = (only ?? _all).ToList();
        foreach (var l in set)
        {
            var n = l.Name.ToLowerInvariant();
            bool dxf = l.FilePath.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase);
            bool sug = (l.Kind == SourceKind.Shp || l.Kind == SourceKind.Mem && !dxf) && !l.IsPoint
                       || Suggested.Any(s => s.Equals(l.Name, StringComparison.OrdinalIgnoreCase))
                       || l.IsPoint && GpkgReader.IsTreeName(l.Name)
                       || (!l.IsPoint && !n.EndsWith("_sr") && !n.EndsWith("_me") && SuggestedWords.Any(n.Contains));
            if (only == null) l.Include = sug;
            else if (sug) l.Include = true;
            l.Show = l.Include;
        }
        // file piccolo senza nomi riconosciuti: si tengono tutte le linee e i poligoni
        if (only != null && !set.Any(l => l.Include) && set.Sum(l => l.Count) < 30000)
            foreach (var l in set.Where(l => !l.IsPoint)) { l.Include = true; l.Show = true; }
    }

    bool _showDup;

    /// <summary>Copie: stesso file, il nome comincia con quello di un altro livello + "_" e ha lo stesso numero di elementi
    /// (nel DBGT, es. AC_VEI_AC_VEI_SUP_SR accanto ad AC_VEI).</summary>
    void MarkDuplicates()
    {
        foreach (var l in _all)
            l.IsDuplicate = l.Count > 0 && _all.Any(p => p != l && p.FilePath == l.FilePath && p.Count == l.Count
                                                     && p.IsPoint == l.IsPoint && l.Name.StartsWith(p.Name + "_", StringComparison.OrdinalIgnoreCase));
    }

    void RefreshList()
    {
        var f = FilterBox.Text?.Trim() ?? "";
        var sel = LayersList.SelectedItem;
        MarkDuplicates();
        int hidden = 0;
        _visible.Clear();
        foreach (var l in _all)
        {
            bool match = f.Length == 0 || l.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || l.Title.Contains(f, StringComparison.OrdinalIgnoreCase);
            if (!match) continue;
            // le copie si nascondono (si vedono cercandole, se spuntate o con «Mostra anche…»)
            if (l.IsDuplicate && !l.Include && !_showDup && f.Length == 0) { hidden++; continue; }
            _visible.Add(l);
        }
        int dups = _all.Count(l => l.IsDuplicate);
        DupBtn.IsVisible = dups > 0 && f.Length == 0;
        DupText.Text = _showDup ? "Nascondi i livelli doppi" : $"Mostra anche i {hidden} livelli doppi";
        if (!_showDup && hidden == 0) DupBtn.IsVisible = false;
        if (sel != null && _visible.Contains(sel)) LayersList.SelectedItem = sel;
        UpdateNext();
    }

    void Layer_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not SourceLayer l) return;
        if (e.PropertyName == nameof(SourceLayer.Show))
        {
            if (l.Show && l.Preview == null && !l.PreviewLoading) _ = LoadPreview(l);
            Map.InvalidateVisual();
        }
        else if (e.PropertyName == nameof(SourceLayer.Include))
        {
            l.Show = l.Include;   // un solo segno: i livelli tenuti sono quelli che si vedono
            if (!l.Include) l.InArea = "";
            UpdateCrs(); ScheduleCount(); Map.InvalidateVisual(); UpdateNext();
        }
    }

    async Task LoadPreview(SourceLayer l)
    {
        l.PreviewLoading = true;
        Status($"Disegno di {l.Name} ({l.Count:N0} elementi)…");
        try
        {
            var o = _origin;
            var p = await Task.Run(() => SourceData.LoadPreview(l, o, CancellationToken.None));
            l.Preview = p;
            Map.InvalidateLayer(l);
            Status($"{l.Name} visibile sulla mappa.");
        }
        catch (Exception ex) { Status($"Non riesco a disegnare {l.Name}: {ex.Message}"); l.Show = false; }
        finally { l.PreviewLoading = false; }
    }

    void ZoomAll()
    {
        var b = BBox.Empty;
        foreach (var l in _all.Where(l => l.Show || l.Include)) b = b.Union(l.Extent);
        if (b.IsEmpty) foreach (var l in _all) b = b.Union(l.Extent);
        if (Map.Area.Count >= 3) b = b.Union(Shift(BBox.Of(Map.Area), _origin));
        if (!b.IsEmpty) Map.ZoomTo(Shift(b, new V2(-_origin.X, -_origin.Y)));
    }

    void ZoomArea()
    {
        if (Map.Area.Count < 3) return;
        var b = BBox.Of(Map.Area);
        double m = Math.Max(b.MaxX - b.MinX, b.MaxY - b.MinY) * 0.15 + Map.Margin;
        Map.ZoomTo(new BBox(b.MinX - m, b.MinY - m, b.MaxX + m, b.MaxY + m));
    }

    static BBox Shift(BBox b, V2 d) => new(b.MinX + d.X, b.MinY + d.Y, b.MaxX + d.X, b.MaxY + d.Y);

    void UpdateCrs()
    {
        var inc = _all.Where(l => l.Include).ToList();
        var known = inc.Select(l => l.Srs).Where(s => s is { Id: > 0 }).Select(s => s!).DistinctBy(s => s.Id).ToList();
        var main = known.FirstOrDefault() ?? _all.Select(l => l.Srs).FirstOrDefault(s => s is { Id: > 0 });
        var txt = "Sistema di riferimento: " + (main?.Label ?? "non definito");
        if (known.Count > 1) txt += "\nAttenzione: i livelli scelti hanno sistemi di riferimento diversi e non vengono riproiettati.";
        var noSrs = inc.Where(l => l.Srs == null).Select(l => l.Name).ToList();
        if (noSrs.Count > 0 && main != null)
            txt += $"\n{string.Join(", ", noSrs)}: il file non dichiara il sistema di riferimento, verrà salvato come {main.Org}:{main.OrgId}.";
        CrsText.Text = txt;
    }

    // ───────────── passi: livelli → ritaglio ─────────────

    int _step = 1;

    /// <summary>Passo 1 livelli, 2 ritaglio, 3 come tagliare e salvare: un solo riquadro a sinistra che cambia contenuto.</summary>
    void ShowStep(int n)
    {
        if (n >= 2 && !_all.Any(l => l.Include)) { Status("Scegli almeno un livello da importare (o «Selezione automatica»)."); return; }
        if (n == 1 && Map.Tool != AreaTool.Pan) CancelDrawing();
        _step = n;
        LayersStep.IsVisible = n == 1;
        ClipStep.IsVisible = n == 2;
        SaveStep.IsVisible = n == 3;
        if (n != 2) _drawMode = false;
        UpdateClipButtons();
        LeftCard.VerticalAlignment = n == 1 ? Avalonia.Layout.VerticalAlignment.Stretch : Avalonia.Layout.VerticalAlignment.Top;
        Status(n switch
        {
            1 => "Scegli i livelli da importare e premi «Prosegui».",
            2 => Map.AreaClosed ? "Scegli «Disegna un rettangolo» o «Disegna un poligono» per rifare il ritaglio, oppure «Procedi» per tenere quello disegnato." : "Scegli «Disegna un rettangolo» o «Disegna un poligono» e disegna sulla mappa l'area da tenere.",
            _ => "Scegli come tagliare e premi «Salva e apri in CicloCAD»."
        });
    }

    /// <summary>Scelto rettangolo o poligono, i due pulsanti spariscono finché non si annulla (Esc) o si cambia passo.</summary>
    bool _drawMode;
    AreaTool _lastTool = AreaTool.Rect;

    /// <summary>Passo 2: i due pulsanti di disegno oppure «Procedi», attivo solo a ritaglio finito.</summary>
    void UpdateClipButtons()
    {
        bool done = Map.AreaClosed && Map.Area.Count >= 3;
        ClipKindButtons.IsVisible = !_drawMode;
        ClipNextBtn.IsVisible = _drawMode || done;
        ClipNextBtn.IsEnabled = done;
        RedrawBtn.IsVisible = _drawMode && done;
    }

    /// <summary>«Prosegui» si può premere solo con almeno un livello scelto.</summary>
    void UpdateNext() => NextBtn.IsEnabled = _all.Any(l => l.Include);

    // ───────────── area ─────────────

    /// <summary>«Disegna ritaglio» → rettangolo o poligono: il ritaglio di prima si toglie e si disegna quello nuovo.</summary>
    void StartDrawing(AreaTool t)
    {
        ClipKindCard.IsVisible = false;
        _drawMode = true;
        _lastTool = t;
        Map.ClearArea();
        Map.Tool = t;
        UpdateClipButtons();
        DrawClipBtn.Content = "Annulla ritaglio";
        ClipStepHint.IsVisible = true;   // solo mentre si disegna
        ClipStepHint.Text = t == AreaTool.Rect
            ? "Clic su un angolo del rettangolo, poi sull'angolo opposto. Esc annulla."
            : "Clic sulla mappa per aggiungere i vertici, doppio clic o Invio per chiudere, Backspace toglie l'ultimo. Esc annulla.";
        Status(t == AreaTool.Rect
            ? "Clic su un angolo del rettangolo, poi sull'angolo opposto. Tasto destro: sposta la mappa. Esc annulla."
            : "Clic per aggiungere i vertici, doppio clic o Invio per chiudere, Backspace per togliere l'ultimo. Tasto destro: sposta la mappa. Esc annulla.");
        Map.Focus();
    }

    void CancelDrawing()
    {
        ClipKindCard.IsVisible = false;
        if (Map.Tool != AreaTool.Pan && !Map.AreaClosed) Map.ClearArea();
        _drawMode = false;
        EndDrawing();
        UpdateClipButtons();
        Status("Scegli «Disegna un rettangolo» o «Disegna un poligono» e disegna sulla mappa l'area da tenere.");
    }

    void EndDrawing()
    {
        Map.Tool = AreaTool.Pan;
        ClipStepHint.IsVisible = false;
        DrawClipBtn.Content = Map.AreaClosed ? "Ridisegna ritaglio" : "Disegna ritaglio";
        Map.Focus();
    }

    void UseSelectedExtent()
    {
        ClipKindCard.IsVisible = false;
        if (LayersList.SelectedItem is not SourceLayer l) { Status("Torna ai livelli, seleziona un livello nell'elenco (clic sul nome), poi «Prosegui» → «Usa l'estensione del livello selezionato»."); return; }
        if (l.Extent.IsEmpty) { Status($"L'estensione di {l.Name} non è nota: spunta «Tieni» per calcolarla."); return; }
        var e = l.Extent;
        Map.SetRect(new V2(e.MinX, e.MinY) - _origin, new V2(e.MaxX, e.MaxY) - _origin);
        ZoomArea();
        ShowStep(3);
        Status($"Area = estensione di {l.Name}: scegli come tagliare e salva.");
    }

    void ApplyCoords()
    {
        bool P(TextBox b, out double v) => double.TryParse((b.Text ?? "").Replace(" ", "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        if (P(XMinBox, out var x0) && P(YMinBox, out var y0) && P(XMaxBox, out var x1) && P(YMaxBox, out var y1) && x1 > x0 && y1 > y0)
        {
            Map.SetRect(new V2(x0, y0) - _origin, new V2(x1, y1) - _origin);
            ZoomArea();
        }
        else Status("Coordinate non valide: scrivi E min < E max e N min < N max, in metri.");
    }

    void OnAreaChanged()
    {
        // il riquadro con le opzioni di salvataggio compare quando il ritaglio è disegnato (e sparisce se lo si cancella)
        bool done = Map.AreaClosed && Map.Area.Count >= 3;
        bool drawing = Map.Tool != AreaTool.Pan;
        if (done && drawing)
        {
            // appena finito di disegnare: si attiva «Procedi»
            EndDrawing();
            ClipStepHint.Text = "Puoi trascinare i vertici per correggerlo, poi premi «Procedi».";
            ClipStepHint.IsVisible = true;
            Status("Ritaglio disegnato: trascina i vertici per correggerlo" + (_lastTool == AreaTool.Rect ? "" : " (doppio clic su un lato aggiunge un vertice)") + ", poi «Procedi».");
        }
        else if (!done && _step == 3) ShowStep(2);
        else if (!done && Map.Tool == AreaTool.Pan) DrawClipBtn.Content = "Disegna ritaglio";
        UpdateClipButtons();
        if (Map.Area.Count >= 3)
        {
            var b = Shift(BBox.Of(Map.Area), _origin);
            XMinBox.Text = b.MinX.ToString("0.00", CultureInfo.InvariantCulture); XMaxBox.Text = b.MaxX.ToString("0.00", CultureInfo.InvariantCulture);
            YMinBox.Text = b.MinY.ToString("0.00", CultureInfo.InvariantCulture); YMaxBox.Text = b.MaxY.ToString("0.00", CultureInfo.InvariantCulture);
        }
        ScheduleCount();
    }

    ClipOptions? Options()
    {
        if (!Map.AreaClosed || Map.Area.Count < 3) return null;
        return new ClipOptions
        {
            Area = Map.Area.Select(p => p + _origin).ToList(),
            Margin = (double)(MarginBox.Value ?? 0),
            Cut = KeepWholeRadio.IsChecked != true,
            KeepBuildingsWhole = CutKeepBuildingsRadio.IsChecked == true,
            DefaultSrs = _all.Where(l => l.Include).Select(l => l.Srs).FirstOrDefault(s => s is { Id: > 0 })
                         ?? _all.Select(l => l.Srs).FirstOrDefault(s => s is { Id: > 0 })
        };
    }

    void ScheduleCount()
    {
        _countTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, async (_, _) =>
        {
            _countTimer!.Stop();
            await CountInArea();
        });
        _countTimer.Stop(); _countTimer.Start();
    }

    async Task CountInArea()
    {
        _countCts?.Cancel();
        var o = Options();
        var inc = _all.Where(l => l.Include).ToList();
        if (o == null) { foreach (var l in inc) l.InArea = ""; UpdateSummary(); return; }
        var cts = _countCts = new CancellationTokenSource();
        SummaryText.Text = "Conteggio degli elementi nell'area…";
        try
        {
            foreach (var l in inc)
            {
                var n = await Task.Run(() => GpkgClipper.CountInside(l, o, cts.Token), cts.Token);
                if (cts.IsCancellationRequested) return;
                l.InArea = $"{n.ToString("N0", It)} nell'area";
                l.LastCount = n;
            }
            UpdateSummary();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SummaryText.Text = "Conteggio non riuscito: " + ex.Message; }
    }

    void UpdateSummary()
    {
        var inc = _all.Where(l => l.Include).ToList();
        if (Options() is not { } o) { SummaryText.Text = inc.Count == 0 ? "Scegli almeno un livello da tenere." : "Disegna l'area per vedere quanti elementi verranno salvati."; return; }
        var b = BBox.Of(o.Area);
        int tot = inc.Sum(l => l.LastCount);
        SummaryText.Text = $"Area {(b.MaxX - b.MinX + 2 * o.Margin).ToString("N0", It)} × {(b.MaxY - b.MinY + 2 * o.Margin).ToString("N0", It)} m (margine compreso)\n" +
                           $"{inc.Count} livelli, {tot.ToString("N0", It)} elementi in totale\n" +
                           (!o.Cut ? "Gli elementi che toccano l'area restano interi." :
                            o.KeepBuildingsWhole ? "Le geometrie vengono tagliate sul bordo, gli edifici restano interi." : "Le geometrie vengono tagliate sul bordo.");
    }

    // ───────────── salvataggio ─────────────

    async Task Save(bool open)
    {
        var inc = _all.Where(l => l.Include).ToList();
        if (inc.Count == 0) { Status("Spunta «Tieni» per almeno un livello."); return; }
        if (Options() is not { } o) { Status("Disegna prima l'area di interesse (rettangolo o poligono)."); return; }
        var first = _files.FirstOrDefault(f => f.EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase)) ?? _files.First();
        // in coda data e ora (AAAAMMGGhhmmss): ogni ritaglio ha un nome diverso
        var stamp = "_ritaglio_" + DateTime.Now.ToString("yyyyMMddHHmmss");
        var suggested = Path.GetFileNameWithoutExtension(first) + stamp + ".gpkg";
        // i ritagli si propongono tutti in Documenti\CicloCAD\Ritagli (si può comunque scegliere un'altra cartella)
        var dir = Importers.ClipFolder;
        if (Path.GetFullPath(first).StartsWith(Path.GetFullPath(Importers.TempRoot), StringComparison.OrdinalIgnoreCase))
            suggested = Importers.ZipNameOf(first) + stamp + ".gpkg";   // dati estratti da uno zip: il nome dello zip
        var folder = await StorageProvider.TryGetFolderFromPathAsync(dir);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Salva il GeoPackage ritagliato", SuggestedFileName = suggested, DefaultExtension = "gpkg",
            ShowOverwritePrompt = true, SuggestedStartLocation = folder,
            FileTypeChoices = new[] { new FilePickerFileType("GeoPackage") { Patterns = new[] { "*.gpkg" } } }
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (_files.Any(f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)))
        {
            Status("Scegli un nome diverso dal file di partenza: il file originale non viene sovrascritto.");
            return;
        }
        await SaveTo(path, open, o, inc);
    }

    public async Task<ClipResult?> SaveTo(string path, bool open, ClipOptions o, List<SourceLayer> inc)
    {
        _saveCts = new CancellationTokenSource();
        var ct = _saveCts.Token;
        SaveBtn.IsEnabled = SaveOpenBtn.IsEnabled = false; CancelBtn.IsVisible = true;
        var progress = new Progress<string>(Status);
        try
        {
            var res = await Task.Run(() => GpkgClipper.Write(path, inc, o, progress, ct), ct);
            var empty = res.Layers.Where(l => l.Features == 0).Select(l => l.SourceName).ToList();
            Status($"Salvato {Path.GetFileName(res.Path)}: {res.Layers.Count(l => l.Features > 0)} livelli, {res.Layers.Sum(l => l.Features).ToString("N0", It)} elementi, {(res.Bytes / 1048576.0).ToString("0.0", It)} MB."
                   + (empty.Count > 0 ? $" Non salvati perché vuoti nell'area: {string.Join(", ", empty)}." : ""));
            if (open && _openInMain != null) { _openInMain(res.Path); Close(); }
            return res;
        }
        catch (OperationCanceledException) { Status("Salvataggio annullato."); }
        catch (Exception ex) { Status("Salvataggio non riuscito: " + ex.Message); }
        finally { SaveBtn.IsEnabled = SaveOpenBtn.IsEnabled = true; CancelBtn.IsVisible = false; }
        return null;
    }

    // per le prove automatiche
    public IReadOnlyList<SourceLayer> AllLayers => _all;
    public ClipCanvas MapView => Map;
    public ClipOptions? CurrentOptions => Options();
    public V2 Origin => _origin;
    public Task RecountForTest() => CountInArea();
}
