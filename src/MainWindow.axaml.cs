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

/// <summary>Riga dell'elenco elementi: aggiornata al suo posto, mai ricreata durante una selezione.</summary>
public class ElementRow : System.ComponentModel.INotifyPropertyChanged
{
    public Element El { get; }
    string _name = "", _area = "";
    IBrush _swatch = Brushes.Transparent;
    public ElementRow(Element el) => El = el;
    public string Name { get => _name; set => Set(ref _name, value, nameof(Name)); }
    public string Area { get => _area; set => Set(ref _area, value, nameof(Area)); }
    public IBrush Swatch { get => _swatch; set => Set(ref _swatch, value, nameof(Swatch)); }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    void Set<T>(ref T field, T value, string name)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }
}
public record TotalRow(string Label, string Value, IBrush Swatch);
/// <summary>Voce della tendina dei tipi: nome e quadratino del colore.</summary>
public record TypeItem(string Label, IBrush Swatch)
{
    public static TypeItem Of(ElementType t) => new(Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill);
}

public partial class MainWindow : Window
{
    readonly Editor _ed = new();
    readonly ObservableCollection<ElementRow> _rows = new();
    readonly ObservableCollection<TotalRow> _totals = new();
    bool _updating;
    /// <summary>I livelli sono stati controllati e confermati: si possono tracciare i bordi e aggiungere elementi.</summary>
    bool _layersConfirmed;
    /// <summary>Il riquadro «Aggiungi elemento» è aperto (si apre dal pulsante sulla mappa).</summary>
    bool _addOpen;
    int _lastElemCount;
    public Editor Editor => _ed;
    public void ConfirmLayersForDemo() { _layersConfirmed = true; UpdatePanels(); }
    public MapCanvas MapView => Map;
    public void AttachDataForDemo(GpkgData d) { AttachLayers(d); Map.InvalidateBackground(); }
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public MainWindow()
    {
        InitializeComponent();
        Map.Editor = _ed;
        Map3D.Editor = _ed;
        _ed.StructureChanged += UpdatePanels;
        Map.PointerWorldMoved += w =>
        {
            CoordText.Text = w is { } v && _ed.Data != null
                ? $"E {(v.X + _ed.Data.Origin.X).ToString("0.00", It)}   N {(v.Y + _ed.Data.Origin.Y).ToString("0.00", It)}"
                : "";
            CoordBox.IsVisible = CoordText.Text.Length > 0;
        };

        TypeCombo.ItemsSource = Enum.GetValues<ElementType>().Where(t => t != ElementType.Indefinito).Select(Element.TypeLabel).ToList();
        TypeCombo.SelectedIndex = -1;
        TypeCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || TypeCombo.SelectedIndex < 0) return;
            var t = (ElementType)TypeCombo.SelectedIndex;
            _typeChosen = true;
            // si cambia solo l'elemento: la linea e la modalità restano
            if (_ed.Mode != Mode.Idle) Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ed.SetDraftType(t); UpdatePanels(); });
            else UpdatePanels();
        };
        foreach (var tb in new[] { GroupSearch, PhotoSearch, SectionSearch, ElemSearch })
            tb.TextChanged += (_, _) => UpdatePanels();
        LeftTabs.SelectionChanged += (_, _) => { if (!_updating && LeftTabs.SelectedIndex >= 0 && LeftTabs.SelectedIndex != _leftTab) SetLeftTab(LeftTabs.SelectedIndex); };
        InitLeftColumn();
        NewGroupBtn.Click += (_, _) => { _editGroupId = _ed.NewGroup().Id; _groupSig = ""; };
        SaveGroupBtn.Click += (_, _) => { if (_ed.FindGroup(_ed.AssignGroup) is { } sg) _ed.ToggleAssign(sg); Map.Focus(); };
        NewGroupFromSelBtn.Click += (_, _) => { _leftTab = 0; _editGroupId = _ed.GroupFromSelection().Id; _groupSig = ""; OpenLeftColumn(); };
        MergeBtn.Click += async (_, _) => { if (_ed.JoinBlocker() is { } why) await ShowAlert("Non si possono unire", why); else _ed.StartJoin(); Map.Focus(); };
        // «Congiungi»: come Aggiungi › Intersezione, con le testate più vicine già proposte
        ConnectBtn.Click += (_, _) => { _chosenType = ElementType.Intersezione; _typeChosen = true; _kind = 4; _drawStarted = true; _ed.StartConnect(); OpenAddPanelForJunction(); Map.Focus(); };
        AddToGroupBtn.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var g in _ed.Project.Groups)
            {
                var gg = g;
                var mi = new MenuItem { Header = g.Name, Icon = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(6), Background = new SolidColorBrush(Color.Parse(g.Color)) } };
                mi.Click += (_, _) => { _ed.AddSelectionToGroup(gg); Map.Focus(); };
                menu.Items.Add(mi);
            }
            menu.ShowAt(AddToGroupBtn);
        };
        SelGroupCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || SelGroupCombo.SelectedIndex < 0) return;
            int i = SelGroupCombo.SelectedIndex;
            int id = i == 0 ? 0 : _ed.Project.Groups[i - 1].Id;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ed.SetSelectedGroup(id));
        };
        // tipo dell'elemento selezionato: la scelta si apre con i gruppi di «Aggiungi»
        SelTypeBtn.Click += (_, _) =>
        {
            if (_ed.Selected is not { } s) return;
            OpenTypePicker($"Cambia il tipo di «{s.Name}»", t => TypeChangeOk(s, t), t => _ed.SetSelectedType(t), s.Type);
        };
        TypePickCloseBtn.Click += (_, _) => CloseTypePicker();
        TypePickVeil.PointerPressed += (_, e) => { CloseTypePicker(); e.Handled = true; };
        MapAddPhotoBtn.Click += (_, _) => _ = NewPhoto();
        MapAddSectionBtn.Click += (_, _) => { _ed.StartSection(); Map.Focus(); UpdatePanels(); };
        DivCountBox.ValueChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se || DivCountBox.Value is not { } v) return;
            _ed.SetSelectedDividers((int)v, (DividerStyle)Math.Max(0, DivStyleCombo.SelectedIndex));
        };
        DivStyleCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se) return;
            int cnt = se.Dividers >= 0 ? se.Dividers : se.EffectiveDividers;
            var st = (DividerStyle)Math.Max(0, DivStyleCombo.SelectedIndex);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ed.SetSelectedDividers(cnt, st));
        };
        StallCheck.IsCheckedChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se) return;
            _ed.SetSelectedStalls(StallCheck.IsChecked == true, se.StallLength);
        };
        void StallCol(StallColor c) { if (_ed.Selected is { } se) _ed.SetSelectedStalls(se.StallLines, se.StallLength, c); UpdatePanels(); }
        StallBlueBtn.Click += (_, _) => StallCol(StallColor.Blu);
        StallWhiteBtn.Click += (_, _) => StallCol(StallColor.Bianco);
        StallYellowBtn.Click += (_, _) => StallCol(StallColor.Giallo);
        MixedBtn.Click += (_, _) => { _ed.SetSelectedSeparated(false); UpdatePanels(); };
        SeparatedBtn.Click += (_, _) => { _ed.SetSelectedSeparated(true); UpdatePanels(); };
        HeightBox.ValueChanged += (_, _) =>
        {
            if (_updating || HeightBox.Value is not { } v) return;
            _ed.SetSelectedHeight((double)v);
        };
        StallLenBox.ValueChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se || StallLenBox.Value is not { } v) return;
            if (se.Type == ElementType.Parcheggio) _ed.SetSelectedStalls(se.StallLines, (double)v);
            else _ed.SetSelectedStallShape((double)v, null);
        };
        StallAngleBox.ValueChanged += (_, _) =>
        {
            if (_updating || StallAngleBox.Value is not { } v) return;
            _ed.SetSelectedStallShape(null, (double)v);
        };
        DivAutoBtn.Click += (_, _) => { if (_ed.Selected is { } se) _ed.SetSelectedDividers(-1, se.DividerStyle); };
        ElementsList.ItemsSource = _rows;

        NewProjMenu.Click += async (_, _) => { if (await LeaveOptimize()) await NewProjectFromMenu(); };
        ResetMenu.Click += async (_, _) => { if (await LeaveOptimize()) await ResetProgram(); };
        StartVeil.PointerPressed += (_, e) => { CloseStartOverlay(); e.Handled = true; };
        OpenProjMenu.Click += async (_, _) => { if (await LeaveOptimize()) await OpenProject(); };
        FileMenu.SubmenuOpened += (_, e) => { if (e.Source == FileMenu) FillRecentMenu(); };
        FillRecentMenu();
        SetupDrop();
        SetupSupport();
        SetupComuni();
        ConfirmLayersBtn.Click += (_, _) =>
        {
            _layersConfirmed = true;
            var p = _ed.Project;
            _ed.Message = p.Edges.All(e => e.Points.Count >= 2)
                ? "Livelli confermati. Premi «+ Elemento» in alto sulla mappa per disegnare un elemento."
                : "Livelli confermati. Premi «+ Elemento» in alto sulla mappa per disegnare un elemento.";
            _ed.NotifyAll();
        };
        // mappa appena aperta: riepilogo dei livelli riconosciuti
        LayersFoundOkBtn.Click += (_, _) => { _layersFound = false; ConfirmLayersBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Map.Focus(); };
        LayersFoundEditBtn.Click += (_, _) =>
        {
            _layersFound = false;
            _ed.Message = "Modifica ruoli e visibilità dei livelli, poi conferma.";
            _ed.NotifyAll();
        };
        EditLayersBtn.Click += (_, _) =>
        {
            if (_ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); else _ed.CancelDraft(); }
            // anche la modifica dei livelli è uno stato a sé
            if (Map3D.IsVisible) Toggle3D();
            ClosePhotoView();
            _addOpen = false;
            _ed.Selected = null; _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
            _layersConfirmed = false; _layersFound = false;
            _ed.Message = "Modifica ruoli e visibilità dei livelli, poi conferma.";
            _ed.NotifyAll();
        };
        NewPhotoBtn.Click += async (_, _) => await NewPhoto();
        UndoMenu.Click += async (_, _) => await UndoRedo(false);
        RedoMenu.Click += async (_, _) => await UndoRedo(true);
        _ed.StructureChanged += ScheduleHistory;
        NewSectionBtn.Click += (_, _) => { _ed.StartSection(); Map.Focus(); };
        FlipSectionBtn.Click += (_, _) => _ed.FlipSection();
        MoveSectionBtn.Click += (_, _) => { _ed.StartMoveSection(); Map.Focus(); };
        SaveSectionPngBtn.Click += async (_, _) => await SaveSectionPng();
        DeleteSectionBtn.Click += (_, _) => { if (_ed.ShownSection is { } s) _ed.DeleteSection(s); };
        CloseSectionBtn.Click += (_, _) => { _ed.PinnedSection = null; _ed.SelectSection(null); };
        PinSectionBtn.IsCheckedChanged += (_, _) => PinSection(PinSectionBtn.IsChecked == true);
        SectionNameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { RenameSection(); Map.Focus(); } };
        SectionNameBox.LostFocus += (_, _) => RenameSection();
        Closing += async (_, e) => await OnClosingAsk(e);
        InitMcp();
        InitOrtho();
        InitWms();
        Map.PhotoClicked += r => _ = OpenPhotoRef(r);
        Map.StreetViewRequested += (w, heading) => _ = OpenStreetView(w, heading);
        VrMenu.Click += (_, _) => OpenVr();
        HideFeaturesBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.HideFeatures) _ed.StopHideFeatures();
            else { _addOpen = false; _ed.StartHideFeatures(); }
            Map.InvalidateBackground(); Map.Focus();
        };
        ShowAllFeaturesBtn.Click += (_, _) => { _ed.ShowAllFeatures(); Map.InvalidateBackground(); };
        ChangeLayersFileBtn.Click += async (_, _) => await ChangeLayersFile();
        VrBtn.Click += (_, _) => OpenVr();
        Export3DMenu.Click += async (_, _) =>
        {
            if (!await LeaveOptimize()) return;
            if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
            _ = new Export3DWindow(_ed.Project, _ed.Data).ShowDialog(this);
        };
        OpenProjBtn.Click += async (_, _) => await OpenProject();
        // schermata di avvio: «Crea nuovo progetto» porta agli ultimi ritagli aperti e alla scelta dei livelli, «Indietro» torna
        NewProjBtn.Click += (_, _) => ShowStartPage(true);
        SaveProjMenu.Click += async (_, _) => { if (await LeaveOptimize()) await SaveProject(direct: true); };
        SaveAsProjMenu.Click += async (_, _) => { if (await LeaveOptimize()) await SaveProject(); };
        ShareProjMenu.Click += async (_, _) =>
        {
            if (!await LeaveOptimize()) return;
            if (_ed.Data == null) { Fail("Apri prima un progetto o un GeoPackage."); return; }
            _ = new SharePackageWindow(_ed.Project, _ed.Data, _projectPath != null ? Path.GetFileNameWithoutExtension(_projectPath) : BaseName).ShowDialog(this);
        };
        ExportDxfMenu.Click += async (_, _) => { if (await LeaveOptimize()) await ExportDxf(); };
        ExportCsvMenu.Click += async (_, _) => { if (await LeaveOptimize()) await ExportCsv(); };
        ExportPdfMenu.Click += async (_, _) =>
        {
            if (!await LeaveOptimize()) return;
            if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
            _ = new ExportPdfWindow(this, _ed.Project, _projectPath != null ? Path.GetFileNameWithoutExtension(_projectPath) : BaseName).ShowDialog(this);
        };
        ZoomBtn.Click += (_, _) => { if (Map3D.IsVisible) Map3D.Fit(); else FitView(); };
        View3DBtn.Click += (_, _) => Toggle3D();
        BlenderBtn.Click += async (_, _) => await ExportBlender();
        BlenderRenderBtn.Click += (_, _) =>
        {
            if (BlenderJob() is not { } job) return;
            new BlenderRenderWindow(job.export, job.cam).Show(this);
        };
        PhotoRealBtn.Click += (_, _) =>
        {
            if (Map3D.PhotoSetup() is not { } ps) return;
            new PhotoRealWindow(ps.build, ps.camera, Map3D.Bounds.Width / Math.Max(1, Map3D.Bounds.Height)).Show(this);
        };
        UsersBtn.IsCheckedChanged += (_, _) => { Map3D.ShowUsers = UsersBtn.IsChecked == true; Map3D.Focus(); };
        FacadesBtn.IsCheckedChanged += (_, _) => { Map3D.Facades = FacadesBtn.IsChecked == true; Map3D.Focus(); };
        AutoHideBtn.IsCheckedChanged += (_, _) =>
        {
            Map3D.AutoHide = AutoHideBtn.IsChecked == true;
            AutoHideIcon.Data = (Avalonia.Media.Geometry)this.FindResource(Map3D.AutoHide ? "IconEyeOff" : "IconEye")!;
            Map3D.Focus();
        };
        AddVarBtn.Click += (_, _) => { _ed.StartVariator(); Map.Focus(); };
        SelTabs.SelectionChanged += (_, _) => { if (SelTabs.SelectedIndex >= 0) _selTab = SelTabs.SelectedIndex; };
        CancelVarBtn.Click += (_, _) => _ed.CancelVariator();
        MapLabelsMenu.Click += (_, _) => { Map.ShowLabels = MapLabelsMenu.IsChecked; UpdatePanels(); };
        PhotoIconsMenu.Click += (_, _) => { Map.ShowPhotoIcons = PhotoIconsMenu.IsChecked; UpdatePanels(); };
        NotesMenu.Click += (_, _) => { Map.ShowNotes = NotesMenu.IsChecked; if (!NotesMenu.IsChecked) SetNoteTool(MapCanvas.NoteTool.None); };
        SetupNoteTools();
        RotateBtn.IsCheckedChanged += (_, _) => { Map.RotateTool = RotateBtn.IsChecked == true; Map.Focus(); };
        RotResetBtn.Click += (_, _) => Map.Rotate(-Map.Rotation);
        Map.ViewChanged += UpdateRotationLabel;

        EditSelLineBtn.Click += (_, _) =>
        {
            if (_ed.Selected is { IsJunction: true } sj) { _chosenType = ElementType.Intersezione; _typeChosen = true; _kind = 4; _drawStarted = true; _ed.StartJunction(sj); OpenAddPanelForJunction(); Map.Focus(); return; }
            _ed.EditOtherLine = false; _ed.StartEditLine(); Map.Focus();
        };
        JunctionCreateBtn.Click += (_, _) => { _ed.FinishJunction(); Map.Focus(); UpdatePanels(); };
        ConfirmJunctionBtn.Click += (_, _) => { _ed.FinishJunction(); Map.Focus(); UpdatePanels(); };
        ConvTwoBtn.Click += (_, _) => _ed.ConvertSelectedToIrregular();
        EditSelLine2Btn.Click += (_, _) => { _ed.EditOtherLine = true; _ed.StartEditLine(); _ed.EditOtherLine = false; Map.Focus(); };
        EditDraftLineBtn.Click += (_, _) => { _ed.StartEditLine(); Map.Focus(); };
        // «Fine tracciato» chiude la creazione (nuovo tracciato: si torna all'elemento; prolungamento: a «Modifica linea»);
        // «Fine modifica» chiude la modifica della linea
        FinishEditBtn.Click += (_, _) =>
        {
            if (_ed.DrawSession) _ed.FinishExtend();
            else { if (_ed.EditExtend != 0) _ed.FinishExtend(); if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); }
            Map.Focus();
        };
        CloseEditLineBtn.Click += (_, _) => { if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); Map.Focus(); };
        CloseSelBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
            else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
            _ed.Select(null); Map.Focus();
        };
        EditSnapCheck.IsCheckedChanged += (_, _) => { _ed.SnapOn = EditSnapCheck.IsChecked == true; if (!_updating) SnapCheck.IsChecked = EditSnapCheck.IsChecked; };
        EditFollowCheck.IsCheckedChanged += (_, _) => { _ed.FollowOn = EditFollowCheck.IsChecked == true; if (!_updating) FollowCheck.IsChecked = EditFollowCheck.IsChecked; };
        MapAddBtn.Click += (_, _) => OpenAddCard();
        CutBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.Cut) _ed.CancelDraft();
            else
            {
                // dalla modifica della linea o dei variatori si passa al taglio (le modifiche fatte restano)
                if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
                else if (_ed.Mode == Mode.PickVar) _ed.CancelDraft(false);
                _ed.StartCut();
            }
            Map.Focus();
        };
        ShowGroupsBtn.Click += (_, _) =>
        {
            // il pulsante annulla anche la selezione del singolo gruppo (bordi di quel gruppo soltanto)
            if (_ed.CurrentGroup != 0) { _ed.CurrentGroup = 0; _groupSig = ""; UpdateGroups(); }
            Map.ShowGroups = !Map.ShowGroups; UpdatePanels(); Map.Focus();
        };
        ShowLabelsBtn.Click += (_, _) => { Map.ShowLabels = MapLabelsMenu.IsChecked = !Map.ShowLabels; UpdatePanels(); Map.Focus(); };
        ShowSectionsBtn.Click += (_, _) => { Map.ShowSections = !Map.ShowSections; UpdatePanels(); Map.Focus(); };
        FilterTypesBtn.Click += async (_, _) => { await ShowTypeFilter(); Map.Focus(); };
        ShowPhotosBtn.Click += (_, _) => { Map.ShowPhotoIcons = PhotoIconsMenu.IsChecked = !Map.ShowPhotoIcons; UpdatePanels(); Map.Focus(); };
        CreateAreaBtn.Click += async (_, _) =>
        {
            // il pulsante è sempre acceso: se la scelta non va bene lo si dice qui
            if (_ed.PickBlocker() is { } why) { await ShowAlert("Non posso creare l'elemento", why); return; }
            // da «Aggiungi elemento › Seleziona poligoni esistenti» il tipo è già scelto
            if (_ed.PickType is { } pt)
            {
                _ed.PickType = null; _addOpen = false; _kind = 0;
                _ed.CreateFromPick(pt); SetSelTab(0); Map.Focus(); return;
            }
            // si sceglie solo il tipo (la scelta di sempre, con i gruppi): poi ogni gruppo di parti che si toccano diventa
            // un elemento poligono di quel tipo
            OpenTypePicker("Crea elemento: scegli il tipo", PolygonOk,
                t => { _lastPolyType = t; _ed.CreateFromPick(t); SetSelTab(0); Map.Focus(); }, null);
        };
        NewElemListBtn.Click += (_, _) => OpenAddCard();
        CloseAddBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
            else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
            _ed.StopPickFor();
            _addOpen = false; UpdatePanels();
        };
        KindTrackBtn.Click += (_, _) => ChooseSub(6);
        KindIrrBtn.Click += (_, _) => ChooseSub(4);
        KindPolyBtn.Click += (_, _) => ChooseKind(2);
        KindPickBtn.Click += (_, _) => ChooseKind(3);
        RepeatBtn.Click += (_, _) => RepeatLast();
        void StopDraft() { _ed.StopPickFor(); if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false); }
        // percorso nel titolo: Aggiungi › tipo › Tracciato regolare/irregolare/Poligono; clic per tornare a quella scelta
        AddCrumbTypeBtn.Click += (_, _) => { StopDraft(); _kind = 0; _sub = 0; ResetTypeStep(); UpdatePanels(); };
        AddCrumbKindBtn.Click += (_, _) => { StopDraft(); _kind = 0; _sub = 0; _drawStarted = false; if (_chosenType == ElementType.FilareAlberi) _typeChosen = false; UpdatePanels(); };
        BuildTypeList();
        UndoPointBtn.Click += (_, _) => { if (_ed.Mode == Mode.Trace) _ed.TraceUndo(); else _ed.DrawUndo(); Map.Focus(); };
        MatchHostBtn.Click += (_, _) => { _ed.MatchFirstHostLength(); Map.Focus(); };
        TraceFinishBtn.Click += (_, _) => _ed.TraceFinish();
        SnapCheck.IsCheckedChanged += (_, _) => _ed.SnapOn = SnapCheck.IsChecked == true;
        _ed.FollowOn = false;   // «Segui il contorno» spento all'avvio: si accende quando serve
        FollowCheck.IsCheckedChanged += (_, _) => _ed.FollowOn = FollowCheck.IsChecked == true;

        DraftWidthBox.ValueChanged += (_, _) => { if (!_updating && DraftWidthBox.Value is { } v) _ed.SetDraftWidth((double)v); };
        FlipDraftBtn.Click += (_, _) => _ed.FlipDraftSide();
        CommitBtn.Click += (_, _) => { if (_typeChosen) _ed.Commit(); };
        CancelDraftBtn.Click += (_, _) => _ed.CancelDraft();

        ElementsList.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            // La selezione viene applicata dopo che l'elenco ha finito di gestire il clic
            if (ElementsList.SelectedItem is ElementRow r && _ed.Selected != r.El)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_ed.Selected != r.El) _ed.Select(r.El); });
        };
        NameBox.LostFocus += (_, _) => RenameSelected();
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { RenameSelected(); Map.Focus(); } };
        KeepTreesCheck.IsCheckedChanged += (_, _) => { if (!_updating && _ed.Selected is { Type: ElementType.Aiuola } se) { se.KeepTrees = KeepTreesCheck.IsChecked == true; _ed.NotifyAll(); } };
        TreeHeightBox.ValueChanged += (_, _) => { if (!_updating && TreeHeightBox.Value is { } v) _ed.SetSelectedTree((double)v, null); };
        TreeSpacingBox.ValueChanged += (_, _) => { if (!_updating && TreeSpacingBox.Value is { } v) _ed.SetSelectedTree(null, (double)v); };
        InnerRadiusBox.ValueChanged += (_, _) => { if (!_updating && InnerRadiusBox.Value is { } v) _ed.SetSelectedInnerRadius((double)v); };
        MinWidthBtn.Click += (_, _) => { if (_ed.Selected is { } se && Element.MinWidth(se.Type) is { } mw) { _ed.SetSelectedWidth(mw); UpdatePanels(); } };
        SelWidthBox.ValueChanged += (_, _) => { if (!_updating && SelWidthBox.Value is { } v) _ed.SetSelectedWidth((double)v); };
        WMinus50.Click += (_, _) => Nudge(-0.5);
        WMinus10.Click += (_, _) => Nudge(-0.1);
        WPlus10.Click += (_, _) => Nudge(0.1);
        WPlus50.Click += (_, _) => Nudge(0.5);
        FlipSelBtn.Click += (_, _) => _ed.FlipSelected();
        ReverseSelBtn.Click += (_, _) => _ed.ReverseSelected();
        OneWayCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedOneWay(OneWayCheck.IsChecked == true); };
        // segnaletica orizzontale
        SignStopMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Stop); Map.Focus(); };
        SignStraightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Dritto); Map.Focus(); };
        SignRightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Destra); Map.Focus(); };
        SignStraightRightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.DrittoDestra); Map.Focus(); };
        SignCrossMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Pedonale); Map.Focus(); };
        CloseMarkBtn.Click += (_, _) => _ed.SelectMarking(null);
        // passi carrai
        ManeuverMenu.Click += (_, _) => { _ed.StartManeuver(); Map.Focus(); };
        CloseManBtn.Click += (_, _) => _ed.SelectManeuver(null);
        ManVehicleCombo.SelectionChanged += (_, _) => { if (!_updating && ManVehicleCombo.SelectedIndex >= 0) _ed.SetManeuverVehicle((DrivewayVehicle)ManVehicleCombo.SelectedIndex); };
        ManReverseBtn.Click += (_, _) => _ed.ReverseManeuver();
        ManDeleteBtn.Click += (_, _) => _ed.DeleteManeuver();
        DriveOneWayMenu.Click += (_, _) => { _ed.StartDriveway(false); Map.Focus(); };
        DriveTwoWayMenu.Click += (_, _) => { _ed.StartDriveway(true); Map.Focus(); };
        DriveOneWayRadio.IsCheckedChanged += (_, _) => { if (!_updating && DriveOneWayRadio.IsChecked == true) _ed.SetDrivewayTwoWay(false); };
        DriveTwoWayRadio.IsCheckedChanged += (_, _) => { if (!_updating && DriveTwoWayRadio.IsChecked == true) _ed.SetDrivewayTwoWay(true); };
        DriveReverseBtn.Click += (_, _) => _ed.ReverseDriveway();
        CloseDriveBtn.Click += (_, _) => _ed.SelectDriveway(null);
        DriveVehicleCombo.SelectionChanged += (_, _) => { if (!_updating && DriveVehicleCombo.SelectedIndex >= 0) _ed.SetDriveway(v: (DrivewayVehicle)DriveVehicleCombo.SelectedIndex); };
        DriveInCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetDriveway(inn: DriveInCheck.IsChecked == true); };
        DriveOutCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetDriveway(outt: DriveOutCheck.IsChecked == true); };
        DriveDeleteBtn.Click += (_, _) => _ed.DeleteDriveway();
        MarkKindCombo.SelectionChanged += (_, _) => { if (!_updating && MarkKindCombo.SelectedIndex >= 0) _ed.SetMarkingKind((MarkingKind)MarkKindCombo.SelectedIndex); };
        MarkWidthBox.ValueChanged += (_, _) => { if (!_updating && MarkWidthBox.Value is { } v) _ed.SetMarkingWidth((double)v); };
        MarkDepthBox.ValueChanged += (_, _) => { if (!_updating && MarkDepthBox.Value is { } v) _ed.SetMarkingDepth((double)v); };
        MarkRotLeftBtn.Click += (_, _) => _ed.RotateMarking(15);
        MarkRotRightBtn.Click += (_, _) => _ed.RotateMarking(-15);
        MarkFlipBtn.Click += (_, _) => _ed.RotateMarking(180);
        MarkAlignBtn.Click += (_, _) => _ed.RealignMarking();
        MarkDeleteBtn.Click += (_, _) => _ed.DeleteMarking();
        SelFrom.ValueChanged += (_, _) => { if (!_updating) _ed.SetSelectedRange((double)(SelFrom.Value ?? 0), (double)(SelTo.Value ?? 0)); };
        SelTo.ValueChanged += (_, _) => { if (!_updating) _ed.SetSelectedRange((double)(SelFrom.Value ?? 0), (double)(SelTo.Value ?? 0)); };
        DeleteBtn.Click += (_, _) => _ed.DeleteSelected();
        ToPolygonBtn.Click += async (_, _) => await ConvertToPolygon();
        // prima si sceglie il tipo: il nuovo elemento nasce con la larghezza predefinita di quel tipo
        void Alongside(bool left)
        {
            if (_ed.Selected is not { } s) return;
            OpenTypePicker($"Aggiungi a {(left ? "sinistra" : "destra")} di «{s.Name}»: che elemento?", AlongsideOk,
                t => { _ed.AddAlongside(left, t); Map.Focus(); }, null);
        }
        Map.AddSideRequested += Alongside;   // i pulsanti «+» ai lati del tracciato selezionato
        InitStack();

        _ed.AutoCommit = true;   // finito il disegno si salva subito e si passa a «Elemento selezionato»
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        if (string.IsNullOrEmpty(_ed.Message)) _ed.Message = "Per iniziare apri un progetto o dei dati (anche trascinandoli sulla finestra).";
        UpdatePanels();
    }

    /// <summary>Allinea l'elenco agli elementi del progetto toccando solo le righe che cambiano.</summary>
    void SyncRows(Project p)
    {
        var eq = (ElemSearch.Text ?? "").Trim();
        var shown = p.Shown.Where(e => e.Whole == null).Where(e => Match(e.Name, eq) || Match(Element.TypeLabel(e.Type), eq)).OrderBy(e => e.Group == 0 ? int.MaxValue : p.Groups.FindIndex(g => g.Id == e.Group)).ToList();
        bool same = _rows.Count == shown.Count && _rows.Select(r => r.El).SequenceEqual(shown);
        if (!same)
        {
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (!shown.Contains(_rows[i].El)) _rows.RemoveAt(i);
            for (int i = 0; i < shown.Count; i++)
            {
                var e = shown[i];
                int at = -1;
                for (int k = i; k < _rows.Count; k++) if (_rows[k].El == e) { at = k; break; }
                if (at < 0) _rows.Insert(i, new ElementRow(e));
                else if (at != i) _rows.Move(at, i);
            }
        }
        foreach (var r in _rows)
        {
            var e = r.El;
            r.Name = e.Name + (e.Error != null || p.CheckWidth(e) is { Ok: false } ? "  ⚠" : "");
            r.Area = e.Error == null ? M(e.AllMetrics.Area, "m²") : "—";
            r.Swatch = MapCanvas.Colors(e.Type).fill;
        }
    }

    void Nudge(double d)
    {
        if (_ed.Selected is { } e) _ed.SetSelectedWidth(Math.Round(e.Width + d, 2));
    }

    void RenameSelected()
    {
        if (_ed.Selected is { } e && !string.IsNullOrWhiteSpace(NameBox.Text) && NameBox.Text != e.Name)
        {
            e.Name = NameBox.Text.Trim(); _ed.NotifyAll();
        }
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        // con il fotoinserimento aperto i tasti vanno a lui (salvo Ctrl+S)
        if (PhotoHost.IsVisible && !(e.Key == Key.S && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))) return;
        if (_ed.Previewing) { OptimizeKey(e); return; }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            if (e.Key == Key.O) { _ = OpenProject(); e.Handled = true; return; }
            if (e.Key == Key.N) { _ = NewProjectFromMenu(); e.Handled = true; return; }
            // Ctrl+Z / Ctrl+Y (⌘ sul Mac): annulla e ripeti, tranne mentre si scrive in una casella di testo
            if ((e.Key == Key.Z || e.Key == Key.Y) && FocusManager?.GetFocusedElement() is not TextBox && !PhotoHost.IsVisible)
            {
                if (e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Redo(); else Undo();
                e.Handled = true; return;
            }
            if (e.Key == Key.S) { _ = SaveProject(direct: true); e.Handled = true; return; }
        }
        if (FocusManager?.GetFocusedElement() is TextBox or NumericUpDown) return;
        switch (e.Key)
        {
            case Key.Escape:
                if (TypePickCard.IsVisible) { CloseTypePicker(); e.Handled = true; break; }
                if (_startOverlay) { CloseStartOverlay(); e.Handled = true; break; }
                if (OrthoBtn.IsChecked == true) { OrthoBtn.IsChecked = false; e.Handled = true; break; }
                if (WmsBtn.IsChecked == true) { WmsBtn.IsChecked = false; e.Handled = true; break; }
                if (RotateBtn.IsChecked == true) { RotateBtn.IsChecked = false; e.Handled = true; break; }
                if (_ed.PickType != null && _ed.Mode == Mode.Idle) { _ed.StopPickFor(); _kind = 0; UpdatePanels(); e.Handled = true; break; }
                if (_ed.Mode is Mode.PlaceMarking or Mode.PlaceDriveway or Mode.PlaceManeuver or Mode.PlacePoint or Mode.HideFeatures) { _ed.CancelDraft(); Map.InvalidateBackground(); e.Handled = true; break; }
                if (_ed.SelectedManeuver != null && _ed.Mode == Mode.Idle) { _ed.SelectManeuver(null); e.Handled = true; break; }
                if (_ed.SelectedDriveway != null && _ed.Mode == Mode.Idle) { _ed.SelectDriveway(null); e.Handled = true; break; }
                if (_ed.SelectedMarking != null && _ed.Mode == Mode.Idle) { _ed.SelectMarking(null); e.Handled = true; break; }
                if (_ed.AssignGroup != 0 && _ed.FindGroup(_ed.AssignGroup) is { } ag) { _ed.ToggleAssign(ag); e.Handled = true; break; }
                if (Map.Tool != MapCanvas.NoteTool.None && _ed.Mode == Mode.Idle) { SetNoteTool(MapCanvas.NoteTool.None); e.Handled = true; break; }
                if (_ed.Mode == Mode.EditLine) { if (_ed.EditExtend != 0 || _ed.ExtendPicking) _ed.StartExtend(0); else _ed.FinishEditLine(); }
                else if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
                else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
                else if (_ed.SelectedSection != null) _ed.SelectSection(null);
                else _ed.Select(null);
                e.Handled = true; break;
            case Key.Enter:
                if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
                else if (_ed.PickingJunction) _ed.FinishJunction();
                else if (_ed.Mode == Mode.PlacePoint && _ed.PointCenter != null) _ed.FinishRoundabout(_ed.Mouse is { } em ? _ed.PointPreviewRadius(em) : null);
                else if (_ed.Mode == Mode.Trace) _ed.TraceFinish();
                else if (_ed.Mode == Mode.PlaceMarking) _ed.FinishCrossing();
                else if (_ed.Mode == Mode.PlaceManeuver) _ed.FinishManeuver();
                else if (_ed.Mode == Mode.SetWidth) { if (_typeChosen) _ed.Commit(); }
                e.Handled = true; break;
            case Key.Back:
                if (_ed.Mode == Mode.Trace) { _ed.TraceUndo(); e.Handled = true; }
                else if (_ed.CanDrawUndo) { _ed.DrawUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceMarking) { _ed.CrossUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceManeuver) { _ed.ManeuverUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceDriveway && _ed.DrivewayPts.Count > 0) { _ed.DrivewayPts.RemoveAt(_ed.DrivewayPts.Count - 1); _ed.NotifyRedraw(); e.Handled = true; }
                break;
            case Key.Delete:
                if (_ed.Mode == Mode.EditLine) { _ed.DeleteKeyPoint(); e.Handled = true; break; }
                if (_ed.Mode == Mode.Idle && _ed.Selected != null) { _ed.DeleteSelected(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedMarking != null) { _ed.DeleteMarking(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedDriveway != null) { _ed.DeleteDriveway(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedManeuver != null) { _ed.DeleteManeuver(); e.Handled = true; }
                break;
            case Key.Add or Key.OemPlus:
                if (_ed.Selected != null) { Nudge(0.1); e.Handled = true; }
                break;
            case Key.Subtract or Key.OemMinus:
                if (_ed.Selected != null) { Nudge(-0.1); e.Handled = true; }
                break;
        }
    }

    /// <summary>Aggiungi elemento: 0 = non ancora scelto, 1 = tracciato, 2 = poligono.</summary>
    int _kind;
    /// <summary>Tracciato: 0 = non ancora scelto, 6 = regolare, 4 = irregolare, 2 = linea del filare di alberi.</summary>
    int _sub;

    /// <summary>Tracciato regolare (6) o irregolare (4): il disegno parte subito.</summary>
    void ChooseSub(int s)
    {
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false);
        _ed.StopPickFor();
        _kind = 1; _sub = s;
        StartDrawing();
    }

    /// <summary>Il disegno è partito (dopo la scelta del tipo): se torna a riposo senza salvare, si torna alla scelta del tipo.</summary>
    bool _drawStarted;
    ElementType _chosenType;

    void ResetTypeStep() { _typeChosen = false; _drawStarted = false; TypeCombo.SelectedIndex = -1; }

    /// <summary>
    /// Il riquadro «Aggiungi»: tutto ciò che si mette sulla mappa, diviso in gruppi (stradale, verde, segnaletica, ingombri,
    /// altro). Ogni gruppo in due colonne, in ordine alfabetico per colonna. Un clic sceglie e il disegno parte.
    /// </summary>
    void BuildTypeList()
    {
        TypeList.Children.Clear();
        (string label, Avalonia.Media.IBrush color, Action act) El(ElementType t) => (Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill, () => ChooseType(t));
        Avalonia.Media.IBrush Br(string hex) => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(hex));
        void Other(Action a) { _addOpen = false; ResetTypeStep(); a(); Map.Focus(); UpdatePanels(); }
        var groups = ElementGroups.Select(g => (g.title, g.types.Select(El).ToList())).ToList();
        // segnaletica e ingombri non sono elementi: compaiono solo qui (fotoinserimento e sezione hanno i loro pulsanti sulla mappa)
        groups.First(g => g.title == "SEGNALETICA").Item2.AddRange(new List<(string, Avalonia.Media.IBrush, Action)>
        {
            ("Stop", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Stop))),
            ("Freccia dritto", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Dritto))),
            ("Freccia a destra", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Destra))),
            ("Freccia dritto e a destra", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.DrittoDestra))),
            ("Strisce pedonali", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Pedonale))),
        });
        groups.Add(("INGOMBRI", new List<(string, Avalonia.Media.IBrush, Action)>
        {
            ("Passo carraio · senso unico", Br("#F59E0B"), () => Other(() => _ed.StartDriveway(false))),
            ("Passo carraio · doppio senso", Br("#F59E0B"), () => Other(() => _ed.StartDriveway(true))),
            ("Manovra mezzo", Br("#A855F7"), () => Other(() => _ed.StartManeuver())),
        }));
        RenderTypeGroups(TypeList, groups, null);
    }

    /// <summary>I tipi di elemento per gruppo, come nel riquadro «Aggiungi» (anche per «Aggiungi a sinistra/destra» e «Cambia tipo»).</summary>
    static readonly (string title, ElementType[] types)[] ElementGroups =
    {
        ("STRADALE", new[] { ElementType.Strada, ElementType.Stack, ElementType.Carreggiata, ElementType.Corsia, ElementType.Intersezione, ElementType.Rotatoria }),
        ("MOBILITÀ DEBOLE", new[] { ElementType.Ciclabile, ElementType.CiclabileMono, ElementType.Ciclopedonale, ElementType.CorsiaCiclabile, ElementType.Marciapiede }),
        ("SOSTA", new[] { ElementType.Parcheggio, ElementType.ParcheggioPettine, ElementType.ParcheggioLisca, ElementType.SostaBus }),
        ("VERDE", new[] { ElementType.Aiuola, ElementType.Albero, ElementType.FilareAlberi, ElementType.Arbusto }),
        ("SEGNALETICA", new[] { ElementType.Separatore }),
    };

    /// <summary>Disegna i gruppi: titolo, icona a sinistra e pulsanti su tre colonne, in ordine alfabetico per colonna.
    /// <paramref name="current"/>: il pulsante di quel nome è evidenziato (il tipo attuale).</summary>
    void RenderTypeGroups(Panel target, List<(string title, List<(string label, Avalonia.Media.IBrush color, Action act)> items)> groups, string? current)
    {
        var cmp = StringComparer.Create(new System.Globalization.CultureInfo("it-IT"), true);
        foreach (var (title, items0) in groups)
        {
            if (items0.Count == 0) continue;
            var items = items0.OrderBy(i => i.label, cmp).ToList();
            target.Children.Add(new TextBlock { Text = title, Classes = { "step" }, Margin = new Avalonia.Thickness(38, target.Children.Count == 0 ? 0 : 8, 0, 2) });
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 6, RowSpacing = 6 };
            int rows = (items.Count + 2) / 3;
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < items.Count; i++)
            {
                var (label, color, act) = items[i];
                var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new Avalonia.CornerRadius(3), Background = color,
                    BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#55FFFFFF")), BorderThickness = new Avalonia.Thickness(1),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                    FontWeight = label == current ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal });
                var b = new Button { Classes = { "wide" }, Content = row, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(10, 6) };
                if (label == current) { b.BorderBrush = (Avalonia.Media.IBrush)this.FindResource("AccentBrush")!; b.BorderThickness = new Avalonia.Thickness(2); }
                ToolTip.SetTip(b, label == current ? label + " (tipo attuale)" : label);
                b.Click += (_, _) => act();
                Grid.SetRow(b, i % rows); Grid.SetColumn(b, i / rows);
                grid.Children.Add(b);
            }
            var wrap = new Grid { ColumnDefinitions = new ColumnDefinitions("38,*") };
            if (GroupIcons.TryGetValue(title, out var gi))
                wrap.Children.Add(new PathIcon { Data = Avalonia.Media.Geometry.Parse(gi), Width = 22, Height = 22, Opacity = 0.75,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            Grid.SetColumn(grid, 1); wrap.Children.Add(grid);
            target.Children.Add(wrap);
        }
    }

    /// <summary>Scelta del tipo in un riquadro al centro (velo sulla mappa): solo i tipi ammessi, il tipo attuale evidenziato.</summary>
    void OpenTypePicker(string title, Func<ElementType, bool> allowed, Action<ElementType> pick, ElementType? current)
    {
        TypePickTitle.Text = title;
        TypePickList.Children.Clear();
        var groups = ElementGroups.Select(g => (g.title, g.types.Where(t => t == current || allowed(t))
            .Select(t => (Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill, (Action)(() =>
            {
                CloseTypePicker();
                if (t != current) pick(t);
            }))).ToList())).ToList();
        RenderTypeGroups(TypePickList, groups, current is { } c ? Element.TypeLabel(c) : null);
        TypePickVeil.IsVisible = TypePickCard.IsVisible = true;
    }

    void CloseTypePicker() { TypePickVeil.IsVisible = TypePickCard.IsVisible = false; Map.Focus(); }

    /// <summary>Tipi che possono essere un poligono (aree scelte sulla mappa): non quelli che si mettono con un clic, né il filare.</summary>
    static bool PolygonOk(ElementType t) => t is not (ElementType.Stack or ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria or ElementType.Intersezione or ElementType.FilareAlberi or ElementType.Indefinito);

    /// <summary>Tipi che si possono affiancare a un tracciato: quelli che si sviluppano lungo una linea.</summary>
    static bool AlongsideOk(ElementType t) => t is not (ElementType.Stack or ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria or ElementType.Intersezione or ElementType.Indefinito);

    /// <summary>In che tipo si può trasformare un elemento: alberi e arbusti tra loro; tracciati e poligoni in ogni tipo
    /// che non si mette con un clic (il filare solo da un tracciato: gli alberi stanno lungo la linea).</summary>
    static bool TypeChangeOk(Element e, ElementType t)
    {
        if (t is ElementType.Indefinito or ElementType.Stack || e.IsStack) return false;
        if (e.InStack) return Editor.StackTypeOk(t);
        if (e.IsJunction || e.Type is ElementType.Rotatoria) return false;
        if (e.Type is ElementType.Albero or ElementType.Arbusto) return t is ElementType.Albero or ElementType.Arbusto;
        if (t is ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria or ElementType.Intersezione) return false;
        if (t == ElementType.FilareAlberi) return e.Mode == ElementMode.Offset;
        return true;
    }

    /// <summary>Primo passo: il tipo di elemento. Poi si sceglie come disegnarlo.</summary>
    void ChooseType(ElementType t)
    {
        _typeChosen = true; _chosenType = t; _kind = 0; _sub = 0; _drawStarted = false;
        _updating = true; TypeCombo.SelectedIndex = (int)t; _updating = false;
        if (t is ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria)
        {
            // albero e rotatoria: si mettono con un clic, senza scegliere la modalità
            _kind = 4; _drawStarted = true; _lastRecipe = new Recipe(t, 4, 0);
            _ed.StartPlacePoint(t); Map.Focus(); UpdatePanels(); return;
        }
        if (t == ElementType.Intersezione)
        {
            // intersezione: clic sulle testate degli elementi da unire
            _kind = 4; _drawStarted = true; _lastRecipe = new Recipe(t, 4, 0);
            _ed.StartJunction(); Map.Focus(); UpdatePanels(); return;
        }
        if (t == ElementType.FilareAlberi) { ChooseSub(2); return; }   // filare: una linea, con gli alberi sopra
        UpdatePanels();
    }

    /// <summary>Ricetta di un elemento: tipo, modalità (1 tracciato, 2 poligono, 3 poligoni esistenti) e sotto-modalità del tracciato.</summary>
    record Recipe(ElementType Type, int Kind, int Sub);
    /// <summary>Quella con cui si sta creando l'elemento, e quella dell'ultimo elemento creato (per «ripeti»).</summary>
    Recipe? _pendingRecipe, _lastRecipe;

    static string SubLabel(int sub) => sub switch { 4 => "Tracciato irregolare", 2 => "Linea", _ => "Tracciato regolare" };

    static string RecipeLabel(Recipe r) => Element.TypeLabel(r.Type) + " · " + r.Kind switch
    {
        2 => "Poligono",
        3 => "Poligoni esistenti",
        4 => "Clic sulla mappa",
        _ => SubLabel(r.Sub)
    };

    /// <summary>Ripete l'ultimo elemento: tipo, modalità e sotto-modalità già scelti, il disegno parte subito.</summary>
    void RepeatLast()
    {
        if (_lastRecipe is not { } r) return;
        ChooseType(r.Type);
        if (r.Kind == 4 || r.Type == ElementType.FilareAlberi) return;
        if (r.Kind == 1) ChooseSub(r.Sub == 4 ? 4 : 6);
        else ChooseKind(r.Kind);
    }

    /// <summary>Modo di disegno di un elemento già creato (se non si sa come è stato creato).</summary>
    static Recipe RecipeOf(Element e) => e.Mode switch
    {
        ElementMode.Polygon => new(e.Type, 2, 0),
        ElementMode.Fill => new(e.Type, 1, 4),
        _ => new(e.Type, 1, 6)
    };

    /// <summary>Scelti tipo e modalità: il disegno parte.</summary>
    void StartDrawing()
    {
        _drawStarted = true;
        var t = _chosenType;
        _pendingRecipe = new Recipe(t, _kind, _kind == 1 ? _sub : 0);
        if (_kind == 2) _ed.StartDrawElement(t, false, polygon: true);
        else if (_sub == 4) _ed.StartTwoLines(t);
        else _ed.StartDrawElement(t, _sub == 2, chooseSide: _sub == 6);
        Map.Focus();
        UpdatePanels();
    }
    bool _typeChosen;
    /// <summary>Ultimo tipo usato per un poligono: il prossimo poligono parte da lì.</summary>
    ElementType _lastPolyType = ElementType.Aiuola;

    void ChooseKind(int k)
    {
        // cambiando modalità si lascia il disegno in corso
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false);
        _kind = k; _sub = 0; _drawStarted = false;
        _ed.StopPickFor();
        if (k == 2) { StartDrawing(); return; }   // poligono: si disegna subito
        if (k == 3) { _pendingRecipe = new Recipe(_chosenType, 3, 0); _ed.StartPickFor(_chosenType); Map.Focus(); UpdatePanels(); return; }
        UpdatePanels();
    }

    /// <summary>Due pulsanti affiancati: se uno è nascosto l'altro prende tutta la riga; se lo sono entrambi sparisce la riga.</summary>
    static void PairRow(Grid row, Control a, Control b)
    {
        Grid.SetColumn(a, 0); Grid.SetColumnSpan(a, b.IsVisible ? 1 : 2);
        Grid.SetColumn(b, a.IsVisible ? 1 : 0); Grid.SetColumnSpan(b, a.IsVisible ? 1 : 2);
        row.IsVisible = a.IsVisible || b.IsVisible;
    }

    /// <summary>Pulsanti della stessa larghezza su una riga: si dividono la riga solo quelli visibili.</summary>
    static void EqualRow(Grid row, params Control[] items)
    {
        var vis = items.Where(c => c.IsVisible).ToList();
        row.ColumnDefinitions.Clear();
        foreach (var _ in vis) row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int k = 0; k < vis.Count; k++) Grid.SetColumn(vis[k], k);
    }

    static void SetActive(Border b, bool on) => b.Classes.Set("active", on);

    static string M(double v, string unit = "m") => v.ToString("0.00", It) + " " + unit;

    // un'icona per ogni gruppo di «Aggiungi» (anche nel titolo del riquadro dell'elemento)
    static readonly Dictionary<string, string> GroupIcons = new()
        {
            ["STRADALE"] = "M18.1,4.8C18,4.3 17.6,4 17.1,4H13L13.2,7H10.8L11,4H6.8C6.3,4 5.9,4.4 5.8,4.8L3.1,18.8C3,19.4 3.5,20 4.1,20H10L10.3,16H13.7L14,20H19.8C20.4,20 20.9,19.4 20.7,18.8L18.1,4.8M10.4,13L10.6,9H13.2L13.4,13H10.4Z",
            ["MOBILITÀ DEBOLE"] = "M5,20.5A3.5,3.5 0 0,1 1.5,17A3.5,3.5 0 0,1 5,13.5A3.5,3.5 0 0,1 8.5,17A3.5,3.5 0 0,1 5,20.5M5,12A5,5 0 0,0 0,17A5,5 0 0,0 5,22A5,5 0 0,0 10,17A5,5 0 0,0 5,12M14.8,10H19V8.2H15.8L13.86,4.93C13.57,4.43 13,4.1 12.4,4.1C11.93,4.1 11.5,4.29 11.2,4.6L7.5,8.29C7.19,8.6 7,9 7,9.5C7,10.13 7.33,10.66 7.85,10.97L11.2,13V18H13V11.5L10.75,9.85L13.07,7.5M19,20.5A3.5,3.5 0 0,1 15.5,17A3.5,3.5 0 0,1 19,13.5A3.5,3.5 0 0,1 22.5,17A3.5,3.5 0 0,1 19,20.5M19,12A5,5 0 0,0 14,17A5,5 0 0,0 19,22A5,5 0 0,0 24,17A5,5 0 0,0 19,12M16,4.8C17,4.8 17.8,4 17.8,3C17.8,2 17,1.2 16,1.2C15,1.2 14.2,2 14.2,3C14.2,4 15,4.8 16,4.8Z",
            ["SOSTA"] = "M13.2,11H10V7H13.2A2,2 0 0,1 15.2,9A2,2 0 0,1 13.2,11M13,3H6V21H10V15H13A6,6 0 0,0 19,9C19,5.68 16.31,3 13,3Z",
            ["VERDE"] = "M11,21V16.74C10.53,16.91 10.03,17 9.5,17C7,17 5,15 5,12.5C5,11.23 5.5,10.09 6.36,9.27C6.13,8.73 6,8.13 6,7.5C6,5 8,3 10.5,3C12.06,3 13.44,3.8 14.25,5C14.33,5 14.41,5 14.5,5A5.5,5.5 0 0,1 20,10.5A5.5,5.5 0 0,1 14.5,16C14,16 13.5,15.93 13,15.79V21H11Z",
            ["SEGNALETICA"] = "M11,2H13V7H18L22,11L18,15H13V22H11V15H4V7H11V2Z",
            ["INGOMBRI"] = "M18,18.5A1.5,1.5 0 0,1 16.5,17A1.5,1.5 0 0,1 18,15.5A1.5,1.5 0 0,1 19.5,17A1.5,1.5 0 0,1 18,18.5M19.5,9.5L21.46,12H17V9.5M6,18.5A1.5,1.5 0 0,1 4.5,17A1.5,1.5 0 0,1 6,15.5A1.5,1.5 0 0,1 7.5,17A1.5,1.5 0 0,1 6,18.5M20,8H17V4H3C1.89,4 1,4.89 1,6V17H3A3,3 0 0,0 6,20A3,3 0 0,0 9,17H15A3,3 0 0,0 18,20A3,3 0 0,0 21,17H23V12L20,8Z",
            ["ALTRO"] = "M16,12A2,2 0 0,1 18,10A2,2 0 0,1 20,12A2,2 0 0,1 18,14A2,2 0 0,1 16,12M10,12A2,2 0 0,1 12,10A2,2 0 0,1 14,12A2,2 0 0,1 12,14A2,2 0 0,1 10,12M4,12A2,2 0 0,1 6,10A2,2 0 0,1 8,12A2,2 0 0,1 6,14A2,2 0 0,1 4,12Z",
        };

    void UpdatePanels()
    {
        UpdateFilterBtn();
        _updating = true;
        try
        {
            var p = _ed.Project;
            StatusText.Text = _ed.Message;
            // un solo stato alla volta: una nuova selezione chiude l'aggiunta (se non si sta disegnando) e il fotoinserimento
            object? selKey = (object?)_ed.Selected ?? (object?)_ed.SelectedMarking ?? (object?)_ed.SelectedDriveway ?? (object?)_ed.SelectedManeuver ?? _ed.SelectedSection;
            if (selKey != null && !ReferenceEquals(selKey, _lastSelKey))
            {
                if (_addOpen && _ed.Mode == Mode.Idle && !_ed.HasPick) _addOpen = false;
                if (PhotoHost.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(ClosePhotoView);
            }
            _lastSelKey = selKey;

            // Guida: un riquadro alla volta ha la cornice verde
            bool hasData = _ed.Data != null;
            bool draftingNow = _ed.Mode == Mode.SetWidth;
            if (_startOverlay && !ReferenceEquals(_ed.Data, _overlayData)) CloseStartOverlay();   // aperto il nuovo progetto
            StartCard.IsVisible = !hasData || _startOverlay;
            // senza progetto: niente colonna di sinistra né istruzioni in alto, la schermata iniziale al centro della finestra
            if (!hasData && !_noDataChrome) { _noDataChrome = true; MainStatusBar.IsVisible = false; ShowStartBg(true); }
            else if (hasData && _noDataChrome) { _noDataChrome = false; MainStatusBar.IsVisible = true; ShowStartBg(false); }
            ApplyLeftColumn();
            StartVeil.IsVisible = _startOverlay;
            if (hasData && !_startOverlay && (StartClipsPage.IsVisible || StartNewPage.IsVisible || StartComunePage.IsVisible || StartUploadPage.IsVisible)) ShowStartPage(false);
            if (!hasData) UpdateRecentList();
            UpdateUndoMenu();
            // nessun elemento ancora: «+ Nuovo» verde e cornice verde sul riquadro Elementi
            bool noElems = hasData && _layersConfirmed && p.Elements.Count == 0 && !_addOpen && _ed.Mode == Mode.Idle;
            ElementsCard.Classes.Set("active", noElems);
            NewElemListBtn.Classes.Set("primary", noElems);
            NewElemListBtn.IsEnabled = hasData && _layersConfirmed && _ed.Mode == Mode.Idle;
            ViewBtns.IsVisible = hasData;
            if (!hasData) { OrthoBtn.IsChecked = false; WmsBtn.IsChecked = false; }
            OrthoCheckData();
            WmsCheckData();
            if (!hasData && Map3D.IsVisible) Toggle3D();
            TopBtns.IsVisible = !Map3D.IsVisible && !_ed.Previewing;
            Top3DBtns.IsVisible = Map3D.IsVisible;
            UpdateRotationLabel();
            LayersFoundCard.IsVisible = ShowLayersFoundCard && !_startOverlay;
            LayersCard.IsVisible = hasData && !ShowLayersFoundCard;
            SetActive(LayersCard, hasData && !_layersConfirmed);
            LayersBody.IsVisible = !_layersConfirmed;
            LayersSummary.IsVisible = EditLayersBtn.IsVisible = _layersConfirmed;
            // confermati, i livelli di base stanno in fondo; mentre si scelgono i ruoli prendono tutta la colonna
            LeftGrid.RowDefinitions[0].Height = _layersConfirmed || !LayersCard.IsVisible ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            LeftGrid.RowDefinitions[1].Height = _layersConfirmed || !LayersCard.IsVisible ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            HideRow.IsVisible = _layersConfirmed && !Map3D.IsVisible;
            ChangeLayersFileBtn.IsVisible = hasData && !Map3D.IsVisible && _ed.Mode == Mode.Idle;
            HideFeaturesBtn.IsChecked = _ed.Mode == Mode.HideFeatures;
            int nHidden = _ed.Data?.Layers.Sum(l => l.HiddenCount) ?? 0;
            HideFeaturesText.Text = _ed.Mode == Mode.HideFeatures ? "Fine" : nHidden > 0 ? $"Nascondi oggetti ({nHidden} nascosti)" : "Nascondi oggetti";
            ShowAllFeaturesBtn.IsVisible = nHidden > 0;
            // elemento appena aggiunto: il riquadro si chiude (si riapre con il pulsante sulla mappa)
            if (p.Elements.Count > _lastElemCount && p.Elements.Count > 0)
            {
                // ultimo elemento creato: per «ripeti» si tiene come è stato fatto (o, se non si sa, come è fatto)
                var last = p.Elements[^1];
                if (!last.InStack) { _lastRecipe = _pendingRecipe is { } pr && pr.Type == last.Type ? pr : RecipeOf(last); _pendingRecipe = null; }
            }
            if (p.Elements.Count > _lastElemCount && _ed.Mode == Mode.Idle)
            {
                _addOpen = false;
                if (p.Elements[^1].Mode == ElementMode.Polygon && p.Elements[^1].Type != ElementType.Indefinito) _lastPolyType = p.Elements[^1].Type;
            }
            _lastElemCount = p.Elements.Count;
            // finita (o annullata) la modifica delle testate di un'intersezione, il riquadro si chiude
            if (_junctionEdit && !_ed.PickingJunction) { _junctionEdit = false; _addOpen = false; _kind = 0; _typeChosen = false; _drawStarted = false; }
            // il riquadro resta aperto mentre si disegna; si apre con il pulsante sulla mappa
            if (draftingNow || _ed.Mode == Mode.Trace && _ed.DrawingElement) _addOpen = true;
            bool editingLine = _ed.Mode == Mode.EditLine;
            AddCard.IsVisible = hasData && _layersConfirmed && _addOpen && !editingLine;
            EditLineCard.IsVisible = editingLine;
            // tipo di elemento: si sceglie alla fine; finché non è scelto la tendina resta vuota
            // per il poligono la tendina c'è già mentre si disegna (alla chiusura si salva subito)
            bool polyDrawing = _ed.Mode == Mode.Trace && _ed.DrawingElement && _ed.DraftPolygon;
            bool chooseType = _ed.Mode == Mode.SetWidth;
            if (polyDrawing && !_typeChosen && _ed.DraftType != ElementType.Indefinito && TypeCombo.SelectedIndex != (int)_ed.DraftType) TypeCombo.SelectedIndex = (int)_ed.DraftType;   // siamo già dentro _updating
            TypeRow.IsVisible = false;   // il tipo si è scelto all'inizio
            if (!_typeChosen && !polyDrawing && TypeCombo.SelectedIndex != -1) TypeCombo.SelectedIndex = -1;
            if (_typeChosen && chooseType && TypeCombo.SelectedIndex != (int)_ed.DraftType) TypeCombo.SelectedIndex = (int)_ed.DraftType;
            TypeRow.Classes.Set("missing", chooseType && !_typeChosen && !polyDrawing);
            CommitBtn.IsEnabled = _typeChosen;
            if (editingLine && _ed.EditEdge is { Anchors: { } ean } eedge)
            {
                // nel disegno di un tracciato (c'è da quando sono stati messi due punti) il pulsante finisce il tracciato
                FinishEditText.Text = _ed.DrawSession ? "Fine tracciato" : "Fine modifica";
                EditLineInfo.Text = $"{ean.Count(a => !a.Auto)} punti chiave · {M(PL.Length(eedge.Points))}"
                    + (_ed.EditExtend > 0 ? " · aggiungi punti alla fine" : _ed.EditExtend < 0 ? " · aggiungi punti all'inizio" : "");
                EditLineTitle.Text = _ed.DrawSession ? "Creazione tracciato" : _ed.EditIsPolygon ? "Modifica poligono" : _ed.EditEdge2 != null ? "Modifica le due linee" : "Modifica linea";
                EditLineHelp.Text = _ed.DrawSession
                    ? "Clic sulla mappa per ogni nuovo punto · clic su uno dei tre nodi dell'ultima vertebra per proseguire da lì · clic su un altro nodo o sul tracciato: si passa a «Modifica linea» · doppio clic, Invio o «Fine tracciato» per finire."
                    : _ed.AxisEditElement != null
                    ? "Trascina un punto o un nodo di bordo per spostare la vertebra (la larghezza resta quella) · clic su un punto e Canc per toglierlo · doppio clic sulla linea di mezzo o su un bordo: nuova vertebra · pulsante «S» a metà di un tratto: curva dolce («I»: di nuovo dritto) · doppio clic su un punto: curva con maniglie. I nodi rossi sono agganciati."
                    : _ed.EditIsPolygon
                    ? "Trascina un punto per spostarlo · Canc per toglierlo · doppio clic sul contorno per inserirne uno · doppio clic su un punto per renderlo curvo (trascina le maniglie) o tornare spigolo."
                    : "Trascina un punto per spostarlo · clic su un punto e Canc per toglierlo · doppio clic sulla linea per inserirne uno nuovo · doppio clic su un punto per renderlo curvo (trascina le maniglie) o tornare spigolo. I punti verdi sono agganciati a un altro elemento e lo seguono.";
                // nello stato «disegno tracciato» il pulsante chiude il disegno: «Fine tracciato», verde
                // sempre verde: «Prosegui tracciato»; mentre si prosegue (o si sceglie da dove) diventa «Fine tracciato»
                EditSnapCheck.IsChecked = _ed.SnapOn; EditFollowCheck.IsChecked = _ed.FollowOn;
            }
            EditDraftLineBtn.IsVisible = _ed.Mode == Mode.SetWidth && _ed.EditableLine() != null;
            SetActive(AddCard, AddCard.IsVisible);
            // con elementi scelti (Maiusc+clic) in alto ci sono solo «Crea gruppo» e «Aggiungi a gruppo»
            // pulsanti in alto secondo la modalità: normale → «Aggiungi elemento»; modifica di un gruppo → «Salva gruppo»;
            // elementi scelti → «Crea gruppo» / «Aggiungi a gruppo»; aree scelte → «Crea elemento»
            bool editGroup = hasData && _layersConfirmed && _ed.FindGroup(_ed.AssignGroup) != null;
            bool groupSel = hasData && _layersConfirmed && _ed.Mode == Mode.Idle && _ed.GroupSel.Count > 0 && !editGroup;
            SaveGroupBtn.IsVisible = editGroup;
            if (editGroup) SaveGroupText.Text = $"Salva gruppo «{_ed.FindGroup(_ed.AssignGroup)!.Name}»";
            NewGroupFromSelBtn.IsVisible = groupSel;
            AddToGroupBtn.IsVisible = groupSel && p.Groups.Count > 0;   // quello che non si può scegliere non si mostra
            MergeBtn.IsVisible = groupSel && (_ed.CanJoinSel || _ed.MergeRing() != null);   // due elementi dello stesso tipo, o poligoni che si toccano
            ConnectBtn.IsVisible = groupSel && _ed.CanConnectSel && !Map3D.IsVisible;   // più tracciati dello stesso tipo
            ConfirmJunctionBtn.IsVisible = _ed.PickingJunction && _ed.JunctionFrom.Count > 0;
            // cutter: in «modifica elemento» (elemento selezionato, anche mentre se ne modifica la linea o i variatori)
            // nello stato «disegno tracciato» nessun pulsante di contesto in alto
            CutBtn.IsVisible = hasData && _layersConfirmed && !_addOpen && !_ed.DrawSession && (_ed.Mode == Mode.Cut || _ed.Mode is Mode.Idle or Mode.EditLine or Mode.PickVar && Editor.CanCut(_ed.Selected) && _ed.MultiSel.Count == 0);
            if (_ed.Mode != Mode.Cut && _ed.CurrentStack != null) CutBtn.IsVisible = false;
            CutBtn.IsChecked = _ed.Mode == Mode.Cut;
            MapOptimizeBtn.IsVisible = hasData && _layersConfirmed && !_addOpen && _ed.Mode == Mode.Idle && !groupSel && !editGroup && StackToOptimize() != null && _ed.CurrentStack != null && !Map3D.IsVisible;
            OptimizeStackMenu.IsEnabled = hasData && _layersConfirmed && _ed.Mode == Mode.Idle && p.Elements.Any(x => x.InStack);
            // «Elimina ultimo punto»: pulsante di contesto mentre si disegna una linea, dal primo punto
            UndoPointBtn.IsVisible = _ed.Mode == Mode.Trace && _ed.TracePts.Count > 0 || _ed.CanDrawUndo;
            MapAddBtn.IsVisible = hasData && _layersConfirmed && !_addOpen && _ed.Mode == Mode.Idle && !groupSel && !editGroup && _ed.SelectedMarking == null && _ed.SelectedDriveway == null && _ed.SelectedManeuver == null && !_ed.HasPick
                && (!SectionOpen || _ed.PinnedSection != null);   // con il riquadro della sezione no, salvo la puntina: serve a lavorare sugli elementi
            // in navigazione (niente selezionato): anche fotoinserimento e sezione
            MapAddPhotoBtn.IsVisible = MapAddSectionBtn.IsVisible = MapAddBtn.IsVisible && _ed.Selected == null && _ed.SelectedSection == null && !Map3D.IsVisible;
            MapDriveBtn.IsVisible = false;   // segnaletica e ingombri stanno nel riquadro «Aggiungi»
            // in basso a sinistra: che cosa mostrare (sempre, con i dati aperti e la mappa in 2D)
            ViewToggles.IsVisible = hasData && _layersConfirmed && !Map3D.IsVisible && !_ed.Previewing && !SectionOpen;
            foreach (var (ic, on) in new[] { (ShowGroupsIcon, Map.ShowGroups), (ShowLabelsIcon, Map.ShowLabels), (ShowSectionsIcon, Map.ShowSections), (ShowPhotosIcon, Map.ShowPhotoIcons) })
                ic.Data = (Avalonia.Media.Geometry)this.FindResource(on ? "IconEye" : "IconEyeOff")!;
            Map.ScaleBarLift = ViewToggles.IsVisible ? 46 : 0;
            MapSignBtn.IsVisible = false;
            CreateAreaBtn.IsVisible = hasData && _layersConfirmed && _ed.Mode == Mode.Idle && _ed.HasPick && !groupSel && !editGroup;
            // «Seleziona poligoni esistenti»: dal primo poligono scelto si accende «Conferma (n) poligoni selezionati»
            int nPick = _ed.PickCount;
            CreateAreaText.Text = _ed.PickType is not null ? $"Conferma ({nPick}) {(nPick == 1 ? "poligono selezionato" : "poligoni selezionati")}" : "Crea elemento";
            CreateAreaBtn.Classes.Set("primary", _ed.PickType is not null);
            CreateAreaBtn.Classes.Set("accent", _ed.PickType is null);
            if (CreateAreaBtn.IsVisible)
            {
                CreateAreaBtn.IsEnabled = true;
                ToolTip.SetTip(CreateAreaBtn, _ed.PickBlocker());
            }
            // tracciato / poligono: se si sta disegnando un poligono resta acceso «Poligono»
            if (_ed.Mode == Mode.Trace && _ed.DrawingElement) _kind = _ed.DraftPolygon ? 2 : 1;
            else if (draftingNow) _kind = _ed.DraftMode == ElementMode.Polygon ? 2 : 1;
            bool addBusy = _ed.Mode == Mode.Trace && _ed.DrawingElement || draftingNow || _ed.Mode == Mode.PlacePoint;
            if (_ed.Mode == Mode.PlacePoint) { _kind = 4; _typeChosen = true; _chosenType = _ed.PointType; }
            // annullato il disegno (Esc) si torna alla scelta della modalità; il tipo resta
            if (!addBusy && _ed.Mode == Mode.Idle && _drawStarted) { _drawStarted = false; if (_kind == 4 || _chosenType == ElementType.FilareAlberi) _typeChosen = false; if (_kind != 3) { _kind = 0; _sub = 0; } }
            if (addBusy && _kind == 1 && _sub == 0) _sub = _ed.DraftTwoLines ? 4 : _ed.DraftCentered ? 2 : 6;
            if (addBusy && !_typeChosen && _ed.Mode != Mode.PlacePoint) { _typeChosen = true; _drawStarted = true; _chosenType = _ed.DraftType; }
            // 1) tipo  2) tracciato regolare, tracciato irregolare, poligono o poligoni esistenti
            TypeList.IsVisible = _addOpen && !_typeChosen && _ed.Mode == Mode.Idle;
            RepeatBtn.IsVisible = TypeList.IsVisible && _lastRecipe != null;
            if (_lastRecipe is { } lr)
            {
                RepeatText.Text = RecipeLabel(lr);
                RepeatSwatch.Background = MapCanvas.Colors(lr.Type, 255).fill;
            }
            // la scelta dei poligoni finisce se si chiude il riquadro o si cambia modalità
            if (_ed.PickType != null && (!_addOpen || _kind != 3)) _ed.PickType = null;
            if (_addOpen && _kind == 3 && _ed.PickType == null && _typeChosen) _kind = 0;
            if (_kind == 1 && _sub == 0) _kind = 0;
            KindTrackBtn.IsChecked = KindIrrBtn.IsChecked = KindPolyBtn.IsChecked = KindPickBtn.IsChecked = true;
            KindPolyBtn.IsVisible = KindPickBtn.IsVisible = _chosenType != ElementType.Stack;   // lo stack è sempre un tracciato
            PickOptions.IsVisible = _addOpen && _kind == 3;
            JunctionOptions.IsVisible = _addOpen && _ed.PickingJunction;
            if (JunctionOptions.IsVisible)
            {
                int nl = _ed.JunctionLegs.Count;
                string? jerr = null;
                bool ok = nl >= 2 && Junction.Ring(_ed.Project, _ed.JunctionLegs, out jerr) != null;
                JunctionInfo.Text = nl == 0 ? "Nessuna testata scelta." : $"{nl} testat{(nl == 1 ? "a" : "e")} scelt{(nl == 1 ? "a" : "e")}" + (nl >= 2 && !ok ? " · " + jerr : "");
                JunctionCreateBtn.IsEnabled = ConfirmJunctionBtn.IsEnabled = ok;
                JunctionCreateText.Text = _ed.JunctionTarget != null ? "Aggiorna l'intersezione" : _ed.JunctionFrom.Count > 0 ? "Conferma intersezione" : "Crea intersezione";
            }
            if (PickOptions.IsVisible)
                PickInfo.Text = !_ed.HasPick ? "Niente di scelto." : $"Scelti: {_ed.AreaParts.Count} poligon{(_ed.AreaParts.Count == 1 ? "o" : "i")} della mappa, {_ed.MultiSel.Count} element{(_ed.MultiSel.Count == 1 ? "o" : "i")}" + (_ed.PickBlocker() is { } why && why != "Niente di scelto." ? " · " + why : "");
            KindRow.IsVisible = _typeChosen && _kind == 0;   // scelta la modalità, i pulsanti spariscono (si torna indietro dal titolo)
            AddSep0.IsVisible = AddCrumbTypeBtn.IsVisible = _typeChosen;
            if (_typeChosen) AddCrumbTypeBtn.Content = Element.TypeLabel(addBusy && _ed.Mode != Mode.PlacePoint ? _ed.DraftType : _chosenType);
            AddTitle.Text = _typeChosen ? "Elemento" : "Seleziona il tipo di elemento";   // poi il percorso: Elemento › tipo › …
            AddSep1.IsVisible = AddCrumbKindBtn.IsVisible = _kind != 0;
            AddCrumbKindBtn.Content = _kind == 4 && _chosenType == ElementType.Intersezione ? "Testate" : _kind == 4 ? "Clic sulla mappa" : _kind == 3 ? "Poligoni esistenti" : _kind == 2 ? "Poligono" : SubLabel(_sub);

            // Livelli
            if (_ed.Data is { } d)
            {
                FileText.Text = "File: " + Path.GetFileName(d.Path);
                CrsText.Text = "Sistema di riferimento: " + (string.IsNullOrWhiteSpace(d.Crs) ? "non indicato" : d.Crs);
                if (!ReferenceEquals(LayersList.ItemsSource, d.Layers)) LayersList.ItemsSource = d.Layers;
                int Count(LayerRole r) => d.Layers.Count(l => (LayerRole)l.Role == r);
                var parts = new List<string>();
                if (Count(LayerRole.Muri) > 0) parts.Add($"{Count(LayerRole.Muri)} muri");
                if (Count(LayerRole.Marciapiedi) > 0) parts.Add($"{Count(LayerRole.Marciapiedi)} marciapiedi");
                if (Count(LayerRole.Edifici3D) > 0) parts.Add($"{Count(LayerRole.Edifici3D)} edifici 3D");
                if (Count(LayerRole.Recinzioni) > 0) parts.Add($"{Count(LayerRole.Recinzioni)} muretti e recinzioni");
                if (Count(LayerRole.Sfondo) > 0) parts.Add($"{Count(LayerRole.Sfondo)} sfondo");
                int hidden = d.Layers.Count(l => l.Role != 0 && !l.Visible);
                LayersSummary.Text = $"{d.Layers.Count(l => l.Role != 0)} livelli in uso" + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "")
                                     + (hidden > 0 ? $" · {hidden} non visibili sulla mappa" : "") + ".";
            }
            if (hasData && !_layersConfirmed && _ed.Mode == Mode.Idle && !_ed.Message.StartsWith("Modifica ruoli"))
                StatusText.Text = "Controlla i livelli a sinistra (ruolo e visibilità) e premi «Conferma i livelli».";

            // Disegno della linea
            DrawPanel.IsVisible = _ed.Mode == Mode.Trace;
            TracePanel.IsVisible = _ed.Mode == Mode.Trace;
            // «Fine tracciato» (largo, sotto): solo con almeno due punti; per il poligono «Chiudi poligono» dal terzo
            int nClicks = _ed.TraceAuto.Count(a => !a);
            TraceFinishBtn.IsVisible = _ed.Mode == Mode.Trace && !_ed.SideChoosing && nClicks >= (_ed.DraftPolygon && _ed.DrawingElement ? 3 : 2);
            TraceFinishText.Text = _ed.DrawingElement && _ed.DraftPolygon ? "Chiudi poligono" : _ed.DrawingElement && _ed.DraftTwoLines ? (_ed.TwoFirst == null ? "Fine primo bordo" : "Fine secondo bordo")
                : _ed.DrawingElement ? "Fine tracciato" : "Fine linea";
            var fh = _ed.FirstPointHost;
            MatchHostBtn.IsVisible = fh != null;
            if (fh is { } fhv) MatchHostBtn.Content = $"Lungo come «{fhv.e.Name}»";
            TraceNote.IsVisible = _ed.Mode == Mode.Trace;

            // Nuovo elemento
            bool drafting = _ed.Mode == Mode.SetWidth;
            TypeCombo.IsEnabled = true;   // l'elemento si può cambiare in ogni momento
            KindTrackBtn.IsEnabled = KindIrrBtn.IsEnabled = hasData;
            WidthPanel.IsVisible = _ed.Mode == Mode.SetWidth && _ed.DraftMode != ElementMode.Polygon;
            FlipDraftBtn.IsVisible = WidthPanel.IsVisible && !(_ed.Preview?.Centered ?? false);
            EqualRow(DraftBtnRow, FlipDraftBtn, EditDraftLineBtn, CancelDraftBtn);
            DraftWidthBox.Value = (decimal)_ed.DraftWidth;
            CommitPanel.IsVisible = drafting;
            ViewHelp.IsVisible = !drafting && _ed.Mode != Mode.Trace;
            CommitBtn.IsVisible = _ed.Mode == Mode.SetWidth;

            // Elenco elementi
            SyncRows(p);
            NoElemText.IsVisible = p.Elements.Count == 0;
            var wanted = _rows.FirstOrDefault(r => r.El == _ed.Selected);
            if (!ReferenceEquals(ElementsList.SelectedItem, wanted)) ElementsList.SelectedItem = wanted;

            // Selezione
            var s = _ed.Selected;
            SelPanel.IsVisible = s != null && !editingLine;
            var mk = _ed.SelectedMarking;
            if (mk != null && !p.Markings.Contains(mk)) { _ed.SelectedMarking = mk = null; }
            MarkCard.IsVisible = mk != null && s == null && !editingLine;
            if (mk != null)
            {
                if (MarkKindCombo.SelectedIndex != (int)mk.Kind) MarkKindCombo.SelectedIndex = (int)mk.Kind;
                MarkWidthRow.IsVisible = mk.Kind == MarkingKind.Stop || mk.Kind == MarkingKind.Pedonale && mk.Path == null;
                MarkPathNote.IsVisible = MarkDepthRow.IsVisible = mk.Kind == MarkingKind.Pedonale;
                if (!MarkDepthBox.IsFocused) MarkDepthBox.Value = (decimal)Math.Round(mk.Depth, 2);
                MarkWidthLabel.Text = mk.Kind == MarkingKind.Pedonale ? "Lunghezza dell'attraversamento, da bordo a bordo (m)" : "Lunghezza della linea di arresto (m)";
                if (!MarkWidthBox.IsFocused) MarkWidthBox.Value = (decimal)Math.Round(mk.Width, 2);
            }
            var dw = _ed.SelectedDriveway;
            if (dw != null && !p.Driveways.Contains(dw)) { _ed.SelectedDriveway = dw = null; }
            DriveCard.IsVisible = dw != null && s == null && !editingLine;
            if (dw != null)
            {
                DrivewayCalc.Ensure(dw, p);
                if (DriveVehicleCombo.SelectedIndex != (int)dw.Vehicle) DriveVehicleCombo.SelectedIndex = (int)dw.Vehicle;
                bool upd = _updating; _updating = true;
                DriveInCheck.IsChecked = dw.In; DriveOutCheck.IsChecked = dw.Out;
                DriveOneWayRadio.IsChecked = !dw.TwoWay; DriveTwoWayRadio.IsChecked = dw.TwoWay;
                _updating = upd;
                DriveInfo.Text = dw.Problem ?? $"Area di manovra {(dw.Area?.Area ?? 0):0.0} m² · gambo {V2.Dist(dw.G, dw.Lanes[0].J):0.0} m";
                DriveConflicts.Text = dw.Conflicts.Count == 0
                    ? (dw.Problem == null ? "✓ Nessuna sosta nell'area di manovra." : "")
                    : "✕ L'area di manovra attraversa: " + string.Join(", ", dw.Conflicts.Select(c => $"{c.el.Name} ({c.area:0.0} m²)"));
                DriveConflicts.Foreground = dw.Conflicts.Count == 0 ? Avalonia.Media.Brushes.SeaGreen : Avalonia.Media.Brushes.IndianRed;
            }
            var mn = _ed.SelectedManeuver;
            if (mn != null && !p.Maneuvers.Contains(mn)) { _ed.SelectedManeuver = mn = null; }
            ManCard.IsVisible = mn != null && s == null && !editingLine;
            if (mn != null)
            {
                ManeuverCalc.Ensure(mn, p, _ed.Data);
                bool upd = _updating; _updating = true;
                if (ManVehicleCombo.SelectedIndex != (int)mn.Vehicle) ManVehicleCombo.SelectedIndex = (int)mn.Vehicle;
                _updating = upd;
                ManInfo.Text = mn.Problem ?? $"Percorso {mn.Length:0.0} m · ingombro {(mn.Area?.Area ?? 0):0.0} m²";
                var bad = new List<string>();
                foreach (var c in mn.Conflicts) bad.Add($"{c.el.Name} ({c.area:0.0} m²)");
                if (mn.BuildingArea > 0.05) bad.Add($"edifici ({mn.BuildingArea:0.0} m²)");
                ManConflicts.Text = (bad.Count == 0 ? (mn.Problem == null ? "✓ L'ingombro resta sulla strada." : "") : "✕ L'ingombro attraversa: " + string.Join(", ", bad))
                    + (mn.Tight.Count > 0 ? $"\n✕ {mn.Tight.Count} curv{(mn.Tight.Count == 1 ? "a troppo stretta" : "e troppo strette")}: i tratti vicini sono troppo corti per girare con il raggio del mezzo (allontana i punti, o serve una manovra in più tempi)." : "");
                ManConflicts.Foreground = bad.Count == 0 && mn.Tight.Count == 0 ? Avalonia.Media.Brushes.SeaGreen : Avalonia.Media.Brushes.IndianRed;
            }
            // i riquadri di destra galleggiano sulla mappa e compaiono solo quando servono
            RightHintCard.IsVisible = false;
            RightPanel.IsVisible = (AddCard.IsVisible || SelPanel.IsVisible || EditLineCard.IsVisible || MarkCard.IsVisible || DriveCard.IsVisible || ManCard.IsVisible) && !Map3D.IsVisible && !_ed.Previewing;   // con «Ottimizza» aperto si nasconde, poi torna
            // scelta del tipo e della modalità: il riquadro sta al centro; quando si disegna torna a destra
            bool centerAdd = AddCard.IsVisible && !addBusy && _ed.Mode == Mode.Idle && _kind != 3
                             && !SelPanel.IsVisible && !EditLineCard.IsVisible && !MarkCard.IsVisible && !DriveCard.IsVisible && !ManCard.IsVisible;
            RightPanel.HorizontalAlignment = centerAdd ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Right;
            RightPanel.VerticalAlignment = centerAdd ? Avalonia.Layout.VerticalAlignment.Center : Avalonia.Layout.VerticalAlignment.Stretch;
            RightPanel.Margin = centerAdd ? new Avalonia.Thickness(0, 12, 0, 64) : new Avalonia.Thickness(0, 12, 12, 86);   // sotto: pulsanti e coordinate
            Map.Covered = new Avalonia.Thickness(LeftSpace, 56, RightPanel.IsVisible && !centerAdd ? 372 : 0, OptimizeHost.IsVisible ? OptimizeHost.Bounds.Height + 12 : SectionOpen ? SectionSpace : 64);
            RightPanel.Width = centerAdd && TypeList.IsVisible ? 760 : 360;   // l'elenco di «Aggiungi» ha nomi lunghi
            UpdateState();
            NoteTools.IsVisible = hasData && !_ed.Previewing;
            PenBtn.IsVisible = TextBtn.IsVisible = hasData && _layersConfirmed && !Map3D.IsVisible;
            // i pulsanti in basso a destra restano fermi: il riquadro di destra si ferma sopra di loro
            NoteTools.Margin = new Avalonia.Thickness(0, 0, 14, 14);   // il riquadro della sezione si apre sopra di loro
            RightHintText.Text = !hasData ? "Apri un progetto o dei dati per iniziare."
                : !_layersConfirmed ? "Conferma i livelli a sinistra: poi qui potrai aggiungere e modificare gli elementi."
                : "Nessun elemento selezionato. Clicca un elemento sulla mappa o nell'elenco a sinistra per modificarlo, oppure premi «+ Elemento».";
            bool leftOn = _ed.Data != null && _layersConfirmed;
            // una sezione aperta (dalla mappa o appena disegnata) mostra la scheda delle sezioni
            if (_ed.SelectedSection?.Id != _lastSecTab) { _lastSecTab = _ed.SelectedSection?.Id; if (_lastSecTab != null) _leftTab = 2; }
            LeftTabs.IsVisible = leftOn;
            // un riquadro alla volta, scelto con le schede (con il numero di voci)
            if (LeftTabs.SelectedIndex != _leftTab) LeftTabs.SelectedIndex = _leftTab;
            LCntGroups.Text = $"({p.Groups.Count})";
            LCntPhotos.Text = $"({p.Photos.Count})";
            LCntSections.Text = $"({p.Sections.Count})";
            LCntElements.Text = $"({p.Elements.Count})";
            UpdateSections();
            UpdateGroups();
            UpdatePhotoList();
            if (s != null)
            {
                if (NameBox.Text != s.Name && !NameBox.IsFocused) NameBox.Text = s.Name;
                // «Indefinito» compare in fondo solo per gli elementi che lo sono ancora
                SelTypeSwatch.Background = MapCanvas.Colors(s.Type, 255).fill;
                SelTypeText.Text = Element.TypeLabel(s.Type);
                SelTypeBtn.IsEnabled = Element.Choosable.Any(t => t != s.Type && TypeChangeOk(s, t));
                // titolo: come è disegnato l'elemento
                // titolo: come è disegnato l'elemento, con un'icona davanti a ogni voce
                var (t1, i1, t2, i2) = s.IsJunction ? ("Intersezione", GroupIcons["STRADALE"], "Testate", "IconPick")
                    : s.IsPoint ? (s.Type == ElementType.Rotatoria ? ("Rotatoria", GroupIcons["STRADALE"], "Centro e raggi", "IconPick")
                        : (s.Type == ElementType.Arbusto ? "Arbusto" : "Albero", GroupIcons["VERDE"], "Punto", "IconPick"))
                    : s.Mode switch
                    {
                        ElementMode.Polygon => ("Poligono", "IconPolygon", (string?)null, (string?)null),
                        _ when s.IsIrregular => ("Tracciato irregolare", "IconModeTwo", (string?)null, (string?)null),
                        _ => s.IsTree ? ("Linea di alberi", "IconTrack", (string?)null, (string?)null) : ("Tracciato regolare", "IconModeBorder", (string?)null, (string?)null)
                    };
                Avalonia.Media.Geometry? Ic(string? k) => k == null ? null : k.StartsWith("Icon") ? this.FindResource(k) as Avalonia.Media.Geometry : Avalonia.Media.Geometry.Parse(k);
                SelTitle.Text = t1; SelTitleIcon.Data = Ic(i1);
                SelTitle2.Text = t2 ?? ""; SelTitleIcon2.Data = Ic(i2);
                SelTitleSep.IsVisible = SelTitle2.IsVisible = SelTitleIcon2.IsVisible = t2 != null;
                SelTypeRow.Classes.Set("missing", s.Type == ElementType.Indefinito);
                SelGroupRow.IsVisible = p.Groups.Count > 0;
                var gnames = new List<string> { "Nessuno" }; gnames.AddRange(p.Groups.Select(g => g.Name));
                if (SelGroupCombo.ItemsSource is not List<string> cur || !cur.SequenceEqual(gnames)) SelGroupCombo.ItemsSource = gnames;
                int gi = s.Group == 0 ? 0 : p.Groups.FindIndex(g => g.Id == s.Group) + 1;
                if (SelGroupCombo.SelectedIndex != gi) SelGroupCombo.SelectedIndex = gi;
                DividerPanel.IsVisible = s.SupportsDividers && s.Type != ElementType.Ciclabile;   // la pista bidirezionale ha sempre la sua mezzeria
                StallPanel.IsVisible = s.IsParking && s.Mode == ElementMode.Offset;
                if (StallPanel.IsVisible)
                {
                    StallCheck.IsChecked = s.StallLines;
                    bool filare = s.Type == ElementType.Parcheggio;
                    StallLenLabel.Text = filare ? "Lunghezza degli stalli (m)" : "Larghezza degli stalli (m)";
                    StallLenBox.Value = (decimal)Math.Round(filare ? s.StallLength : s.StallWidth, 2);
                    StallLenBox.IsEnabled = s.StallLines;
                    StallAngleRow.IsVisible = s.Type == ElementType.ParcheggioLisca;
                    StallAngleBox.Value = (decimal)Math.Round(s.StallAngle);
                    StallColorRow.IsEnabled = s.StallLines;
                    StallBlueBtn.IsChecked = s.StallColor == StallColor.Blu;
                    StallWhiteBtn.IsChecked = s.StallColor == StallColor.Bianco;
                    StallYellowBtn.IsChecked = s.StallColor == StallColor.Giallo;
                    int ns = s.AllStalls;
                    StallInfo.Text = s.StallLines ? $"circa {ns} stalli lungo {M(s.AllMetrics.Length)}" : "";
                    StallInfo.IsVisible = s.StallLines;
                }
                SepPanel.IsVisible = s.Type == ElementType.Ciclopedonale && s.Mode != ElementMode.Polygon;
                MixedBtn.IsChecked = !s.Separated; SeparatedBtn.IsChecked = s.Separated;
                HeightPanel.IsVisible = s.HasHeight;
                if (s.HasHeight) HeightBox.Value = (decimal)Math.Round(s.Height, 2);
                RoadPanel.IsVisible = s.IsRoad;
                if (s.IsRoad) FillRoadRules(s);
                OneWayPanel.IsVisible = s.SupportsOneWay;
                OneWayCheck.IsChecked = s.OneWay;
                KeepTreesCheck.IsVisible = s.Type == ElementType.Aiuola;
                KeepTreesCheck.IsChecked = s.KeepTrees;
                TreePanel.IsVisible = s.IsTree;
                if (s.IsTree)
                {
                    bool shrub = s.Type == ElementType.Arbusto;
                    TreeHeightLabel.Text = shrub ? "Altezza (m, al massimo 1,2)" : "Altezza degli alberi (m)";
                    TreeHeightBox.Minimum = shrub ? 0.2m : 2; TreeHeightBox.Maximum = shrub ? (decimal)Element.ShrubMaxHeight : 40;
                    TreeHeightBox.Increment = shrub ? 0.1m : 0.5m; TreeHeightBox.FormatString = shrub ? "0.00" : "0.0";
                    TreeHeightBox.Value = (decimal)Math.Round(s.TreeHeight, 2);
                    TreeSpacingRow.IsVisible = s.Type == ElementType.FilareAlberi;
                    TreeSpacingBox.Value = (decimal)Math.Round(s.TreeSpacing, 1);
                    int nt = s.TreePositions().Count;
                    TreeInfo.Text = s.Type == ElementType.FilareAlberi ? $"{nt} alberi lungo {M(s.Metrics.Length)}, uno ogni {M(nt > 1 ? s.Metrics.Length / (nt - 1) : 0)}" : "";
                    TreeInfo.IsVisible = s.Type == ElementType.FilareAlberi;
                }
                RoundPanel.IsVisible = s.Type == ElementType.Rotatoria;
                if (RoundPanel.IsVisible)
                {
                    InnerRadiusBox.Maximum = (decimal)Math.Max(0, s.Width - 2.5);
                    InnerRadiusBox.Value = (decimal)Math.Round(s.IslandRadius, 1);
                    RoundInfo.Text = $"Anello largo {M(s.Radius - s.IslandRadius)}, diametro esterno {M(2 * s.Radius)}. Sulla mappa: trascina il centro per spostarla, il cerchio esterno o quello dell'isola per cambiare i raggi.";
                }
                OptNone.IsVisible = !DividerPanel.IsVisible && !StallPanel.IsVisible && !HeightPanel.IsVisible && !SepPanel.IsVisible && !OneWayPanel.IsVisible && !TreePanel.IsVisible && !RoundPanel.IsVisible && !KeepTreesCheck.IsVisible && !RoadPanel.IsVisible;
                if (s.SupportsDividers)
                {
                    int nd = s.EffectiveDividers;
                    DivCountBox.Value = nd;
                    DivStyleCombo.SelectedIndex = (int)s.DividerStyle;
                    DivInfo.Text = (s.Dividers < 0 ? "automatico · " : "") + (nd == 0 ? "nessuna striscia" : $"{nd + 1} parti da {M(s.Metrics.WMean / (nd + 1))}");
                    DivAutoBtn.IsVisible = s.Dividers >= 0;
                }
                var own = s.Base.Kind == EdgeKind.Road && p.FindEdge(s.Base.Id) is { } be && be.Owner == s.Id ? be : null;
                var follows = own?.Anchors?.Where(x => x.El >= 0).Select(x => p.Find(x.El)?.Name).Where(n => n != null).Distinct().ToList();
                AttachText.Text = s.IsJunction ? $"Intersezione · unisce {s.Legs.Count} testate: " + string.Join(", ", s.Legs.Select(l => p.Find(l.El)?.Name ?? "?").Distinct()) + " · li segue quando cambiano"
                    : s.IsPoint ? $"{Element.TypeLabel(s.Type)} · centro in E {s.Center.X + (_ed.Data?.Origin.X ?? 0):0.00}  N {s.Center.Y + (_ed.Data?.Origin.Y ?? 0):0.00} · trascina il centro sulla mappa per spostarlo"
                    : s.Mode == ElementMode.Polygon
                    ? $"{Element.TypeLabel(s.Type)} · poligono di {s.Polygon.Count} vertici" + (follows is { Count: > 0 } ? " · segue " + string.Join(", ", follows) : "")
                    : own != null
                    ? $"{Element.TypeLabel(s.Type)} · {(s.IsTree ? "linea" : s.IsIrregular ? "tracciato irregolare" : "tracciato regolare")} ({M(PL.Length(own.Points))})"
                      + (follows is { Count: > 0 } ? " · segue " + string.Join(", ", follows) : "")
                    : $"{Element.TypeLabel(s.Type)} · agganciato a {p.EdgeName(s.Base)}"
                      + (s.Mode == ElementMode.Fill && s.Other is { } so ? $" e {p.EdgeName(so)}" : "");
                EditSelLineBtn.IsVisible = own != null || (s.TwoLines && _ed.EditableLine() != null);
                EditSelLine2Btn.IsVisible = false;   // le due linee si modificano insieme
                bool baseRight = _ed.BaseIsRight(s) ?? true;
                EditSelLineText.Text = s.IsJunction ? "Cambia le testate" : s.TwoLines ? "Modifica le linee" : "Modifica la linea";
                if (s.IsJunction) EditSelLineBtn.IsVisible = true;
                EditSelLine2Text.Text = baseRight ? "Linea sinistra" : "Linea destra";
                var tk = Editor.KindOf(s);
                // «Trasforma in»: regolare → irregolare o poligono, irregolare → poligono, poligono → niente
                bool conv = !s.IsTree && !s.IsPoint;
                ConvTwoBtn.IsVisible = conv && tk is (Editor.TrackKind.OneBorder or Editor.TrackKind.Axis);
                ToPolygonBtn.IsVisible = conv && tk != Editor.TrackKind.None && !s.IsStack;   // lo stack è sempre un tracciato
                PairRow(ConvRow, ConvTwoBtn, ToPolygonBtn);
                ConvPanel.IsVisible = s.Error == null && ConvRow.IsVisible;
                if (s.InStack) { EditSelLineBtn.IsVisible = false; ConvPanel.IsVisible = false; AttachText.Text = $"{Element.TypeLabel(s.Type)} · dentro {p.Find(s.StackId)?.Name}: i bordi seguono lo stack"; }
                UpdateStackPanels(s);
                PairRow(EditLineRow, EditSelLineBtn, EditSelLine2Btn);
                if (s.IsPoint) { EditSelLineBtn.IsVisible = false; PairRow(EditLineRow, EditSelLineBtn, EditSelLine2Btn); }
                if (s.IsTree) { ConvPanel.IsVisible = false; }
                SelRangeLabel.IsVisible = SelRangeGrid.IsVisible = own == null && !s.IsJunction;
                FlipSelBtn.IsVisible = !s.Centered && s.Mode == ElementMode.Offset && !s.InStack;
                ReverseSelBtn.IsVisible = s.Mode != ElementMode.Polygon;
                PairRow(LineBtns, FlipSelBtn, ReverseSelBtn);
                SelError.IsVisible = s.Error != null; SelError.Text = s.Error;
                SelWidthPanel.IsVisible = s.Mode == ElementMode.Offset || s.IsPoint;
                SelWidthLabel.Text = s.Type == ElementType.Arbusto ? "Diametro (m)" : s.IsTree ? "Diametro della chioma (m)" : s.Type == ElementType.Rotatoria ? "Raggio esterno (m)" : "Larghezza (m)";
                UpdateVariators(s);
                TabVarText.Text = $"Variatori ({s.Variators.Count})";
                bool canVar = s.Mode == ElementMode.Offset && !s.IsTree;
                VarNotAvail.Text = "I variatori di sezione si usano sui tracciati regolari (non sui poligoni né sui tracciati irregolari).";
                VarHint.Text = !s.InStack ? "Tra l'inizio e la fine del variatore la larghezza cambia gradualmente; oltre la fine resta quella nuova. Sulla mappa trascina i pallini per spostare l'inizio (bianco) e la fine (arancione)."
                    : s.Variators.Count > 0 ? "Questi variatori li calcola lo stack, e sono lunghi almeno 5 m. Cambiano da soli con le larghezze, i minimi e i massimi degli elementi."
                    : "Nessun variatore: l'elemento ha dappertutto la stessa larghezza.";
                VarNotAvail.IsVisible = !canVar; VarPanel.IsVisible = canVar;
                if (_ed.Mode == Mode.PickVar && _selTab != 2) SetSelTab(2);
                SelWidthBox.Value = (decimal)Math.Round(s.Width, 2);
                var mw = s.Centered && s.Mode != ElementMode.Offset ? null : Element.MinWidth(s.Type);
                MinWidthBtn.IsVisible = mw != null && !s.IsPoint && !s.IsTree;
                if (mw is { } mwv) MinWidthBtn.Content = $"minima {mwv.ToString("0.00", It)} m";
                double L = p.GetEdge(s.Base) is { } bl ? PL.Length(bl) : 0;
                SelFrom.Maximum = SelTo.Maximum = (decimal)Math.Ceiling(L * 100) / 100;
                SelFrom.Value = (decimal)Math.Round(Math.Min(s.Start, L), 2);
                SelTo.Value = (decimal)Math.Round(Math.Min(s.End, L), 2);
                bool isPoly = s.Mode == ElementMode.Polygon;
                MLenLabel.Text = isPoly ? "Perimetro" : "Estensione";
                var sm = s.AllMetrics;   // un opzionale interrotto: tutti i suoi tratti
                MLen.Text = M(sm.Length);
                MArea.Text = M(sm.Area, "m²");
                MWMin.Text = isPoly ? "—" : M(sm.WMin);
                MWMax.Text = isPoly ? "—" : M(sm.WMax);
                MWMean.Text = isPoly ? "—" : M(sm.WMean);
            }

            _totals.Clear();
            foreach (var g in p.Built.Where(e => e.Error == null).GroupBy(e => e.Type).OrderBy(g => g.Key))
                _totals.Add(new TotalRow(Element.TypeLabel(g.Key),
                    $"{M(g.Sum(e => e.Metrics.Area), "m²")}  ·  {M(g.Sum(e => e.Metrics.Length))}",
                    MapCanvas.Colors(g.Key).fill));
        }
        finally { _updating = false; }
    }


    /// <summary>Passa dalla mappa 2D alla vista 3D (solo da guardare) e viceversa.</summary>
    public void Toggle3D()
    {
        bool on = !Map3D.IsVisible;
        if (on)
        {
            if (_ed.Data == null || _ed.Mode != Mode.Idle) return;
            SetNoteTool(MapCanvas.NoteTool.None);
            _ed.Selected = null; _ed.SelectedSection = null; _ed.ClearPick();
            _addOpen = false;
            var (cx, cy, sc) = Map.View;
            Map3D.StartFrom(cx, cy, _ed.Project.ViewRotation, Map.Bounds.Width / Math.Max(1e-6, sc));
        }
        Map3D.IsVisible = on;
        Map.IsHitTestVisible = !on;
        View3DBtn.Content = on ? "2D" : "3D";
        UpdateState();
        ToolTip.SetTip(View3DBtn, on ? "Torna alla mappa 2D" : "Vista 3D della mappa");
        View3DBtn.Classes.Set("accent", on);
        _ed.Message = on ? "Vista 3D: trascina per ruotare, tasto destro per spostare, rotella per avvicinare. «Nascondi automaticamente edifici» toglie quelli davanti al progetto." : "";
        _ed.NotifyAll();
        if (on) Map3D.Focus(); else Map.Focus();
    }

    /// <summary>Accanto ai pulsanti di rotazione: l'angolo attuale (clic = nord in alto), solo se il disegno è ruotato.</summary>
    void UpdateRotationLabel()
    {
        double r = Map.Rotation;
        RotResetBtn.IsVisible = Math.Abs(r) > 1e-9 && !Map3D.IsVisible;
        // nella vista 3D si ruota trascinando: «Ruota» serve solo alla mappa
        RotateBtn.IsVisible = !Map3D.IsVisible;
        if (Map3D.IsVisible && RotateBtn.IsChecked == true) RotateBtn.IsChecked = false;
        RotResetBtn.Content = $"{(r > 0 ? "+" : "")}{r.ToString("0.#", It)}°  ·  N ↑";
    }


    string _varSig = "";

    void UpdateVariators(Element s)
    {
        bool picking = _ed.Mode == Mode.PickVar;
        AddVarBtn.IsVisible = !picking && !s.InStack;
        AddVarBtn.IsEnabled = _ed.CanAddVariator;
        VarPickPanel.IsVisible = picking;
        if (picking)
            VarPickText.Text = _ed.VarStart is { } t1
                ? $"Inizio a {t1.ToString("0.00", It)} m. Clic sull'elemento dove finisce il cambio di larghezza."
                : "Clic sull'elemento nel punto in cui inizia il cambio di larghezza.";
        var sig = s.Id + "|" + s.InStack + "|" + _ed.VarSel + "|" + string.Join(";", s.Variators.Select((v, i) =>
        {
            var (b, a) = _ed.VariatorWidths(s, i);
            return $"{v.T1:0.00},{v.T2:0.00},{b:0.00},{a:0.00},{_ed.DividersAfter(s, i)}";
        }));
        if (sig == _varSig) return;
        _varSig = sig;
        VarList.Children.Clear();
        for (int i = 0; i < s.Variators.Count; i++)
        {
            int idx = i;
            var v = s.Variators[i];
            var (wb, wa) = _ed.VariatorWidths(s, i);
            var row = new Border { Classes = { "inset" }, Padding = new Avalonia.Thickness(8, 6) };
            if (i == _ed.VarSel) row.BorderBrush = (IBrush)this.FindResource("AccentBrush")!;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 4 };
            var info = new StackPanel { Spacing = 1, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Classes = { "v" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Text = $"V{i + 1}   {wb.ToString("0.00", It)} → {wa.ToString("0.00", It)} m" });
            info.Children.Add(new TextBlock { Classes = { "note" },
                Text = (v.T1 == v.T2 ? "dall'inizio" : $"da {v.T1.ToString("0.0", It)} a {v.T2.ToString("0.0", It)} m") + $" · {(v.Delta >= 0 ? "+" : "")}{(v.Delta * 100).ToString("0", It)} cm" });
            g.Children.Add(info);
            Button B(string text, int col, string tip, Action act)
            {
                var b = new Button { Content = text, Padding = new Avalonia.Thickness(10, 4), FontSize = 14, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                ToolTip.SetTip(b, tip);
                Grid.SetColumn(b, col);
                b.Click += (_, _) => { act(); Map.Focus(); };
                g.Children.Add(b);
                return b;
            }
            if (!s.InStack)
            {
            B("−", 1, "Restringe il tratto in uscita di 10 cm", () => _ed.ChangeVariator(idx, -0.10));
            B("+", 2, "Allarga il tratto in uscita di 10 cm", () => _ed.ChangeVariator(idx, 0.10));
            var del = B("", 3, "Elimina il variatore", () => _ed.RemoveVariator(idx));
            del.Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 13, Height = 13 };
            }
            var box = new StackPanel { Spacing = 6 };
            box.Children.Add(g);
            if (s.SupportsDividers && !s.InStack)
            {
                // linee di mezzeria da qui in avanti
                int nd = _ed.DividersAfter(s, i);
                var g2 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 4 };
                g2.Children.Add(new TextBlock { Classes = { "note" }, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Text = $"Linee di mezzeria da qui: {nd}" + (v.DivDelta != 0 ? $" ({(v.DivDelta > 0 ? "+" : "")}{v.DivDelta})" : "") });
                Button B2(string text, int col, string tip, int d)
                {
                    var b = new Button { Content = text, Padding = new Avalonia.Thickness(10, 4), FontSize = 14, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                    ToolTip.SetTip(b, tip); Grid.SetColumn(b, col);
                    b.Click += (_, _) => { _ed.ChangeVariatorDividers(idx, d); Map.Focus(); };
                    g2.Children.Add(b); return b;
                }
                B2("−", 1, "Una linea di mezzeria in meno da qui in avanti", -1).IsEnabled = nd > 0;
                B2("+", 2, "Una linea di mezzeria in più da qui in avanti", 1).IsEnabled = nd < 8;
                box.Children.Add(g2);
            }
            row.Child = box;
            VarList.Children.Add(row);
        }
    }


    void UpdatePhotoList()
    {
        var ph = _ed.Project.Photos;
        NoPhotoText.IsVisible = ph.Count == 0;
        var pq = (PhotoSearch.Text ?? "").Trim();
        var sig = pq + "§" + (_photoRef?.Name ?? "") + "#" + string.Join("|", ph.Select(r => $"{r.Name},{r.Pairs},{r.Cam.HasValue},{r.Missing}"));
        if (sig == _photoSig) return;
        _photoSig = sig;
        PhotoList.Children.Clear();
        foreach (var r in ph.Where(x => Match(x.Name, pq)))
        {
            var rr = r;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
            var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(6, 4) };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            row.Children.Add(new PathIcon
            {
                Data = (Avalonia.Media.Geometry)this.FindResource("IconEye")!, Width = 15, Height = 15, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Foreground = r.Cam.HasValue ? (IBrush)this.FindResource("AccentBrush")! : (IBrush)this.FindResource("TextTertiary")!
            });
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = r.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock
            {
                FontSize = 11, Foreground = (IBrush)this.FindResource("TextSecondary")!,
                Text = r.Missing ? "foto non trovata" : r.Cam.HasValue ? $"fotocamera calcolata · {r.Pairs} punti" : r.Pairs > 0 ? $"{r.Pairs} punti · fotocamera da calcolare" : "da iniziare"
            });
            Grid.SetColumn(txt, 1); row.Children.Add(txt);
            open.Content = row;
            ToolTip.SetTip(open, rr.Path);
            if (rr == _photoRef) { open.Background = (IBrush)this.FindResource("SelectedBackground")!; open.FontWeight = FontWeight.SemiBold; }
            open.Click += (_, _) => _ = OpenPhotoRef(rr);
            g.Children.Add(open);
            var del = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 12, Height = 12, Foreground = (IBrush)this.FindResource("TextTertiary")! } };
            ToolTip.SetTip(del, "Togli dall'elenco (la foto e i suoi file restano)");
            del.Click += (_, _) => RemovePhotoRef(rr);
            Grid.SetColumn(del, 1); g.Children.Add(del);
            PhotoList.Children.Add(g);
        }
    }


    int _selTab;
    /// <summary>Schede del riquadro «Elemento selezionato»: 0 = Dati, 1 = Variatori, 2 = Info.</summary>
    public void SetSelTab(int t)
    {
        _selTab = t;
        if (SelTabs.SelectedIndex != t) SelTabs.SelectedIndex = t;
    }


    /// <summary>Esporta l'inquadratura della vista 3D per Blender e, se Blender c'è, lo apre con la scena pronta.</summary>
    async Task ExportBlender()
    {
        if (BlenderJob() is not { } job) return;
        var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Dove salvo la cartella per Blender? Verrà creata «CicloCAD-Blender»", AllowMultiple = false });
        if (dirs.Count == 0 || dirs[0].TryGetLocalPath() is not { } parent) return;
        var dest = ProjectPackage.FreeFolder(parent, "CicloCAD-Blender");
        _ed.Message = "Preparo la scena per Blender…"; _ed.NotifyAll();
        try
        {
            await Task.Run(() => job.export(dest));
            var blender = BlenderExport.FindBlender();
            if (blender != null)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(blender) { ArgumentList = { "--python", Path.Combine(dest, "scena.py") }, WorkingDirectory = dest, UseShellExecute = false });
                Ok($"Scena per Blender in {dest}: apro Blender (premi F12 per il render). La prossima volta basta aprire scena.blend.");
            }
            else Ok($"Scena per Blender in {dest}. Blender non è installato in una cartella nota: installalo da blender.org e fai doppio clic su «Apri in Blender.bat» (o apri scena.py nella scheda Scripting).");
        }
        catch (Exception ex) { Fail("Esportazione per Blender non riuscita: " + ex.Message); }
    }

    /// <summary>Scena dell'inquadratura per Blender: come scriverla in una cartella e la camera.</summary>
    (Action<string> export, BlenderExport.Camera cam)? BlenderJob()
    {
        if (Map3D.BlenderSetup(1920) is not { } bs || _ed.Data is not { } data) return null;
        var o = new Export3DOptions { Textures = true, Buildings = true, Trees = true, BikeSymbols = true, Ground = true, HiddenBuildings = bs.hidden };
        return (dir => BlenderExport.Write(dir, bs.copy, data, o, bs.users ? View3D.UsersForVr(bs.copy) : null, bs.cam), bs.cam);
    }

    VrWindow? _vrWin;
    /// <summary>Visore VR: una sola finestra (che tiene acceso il server) alla volta.</summary>
    void OpenVr()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
        if (_vrWin != null) { _vrWin.Activate(); return; }
        _vrWin = new VrWindow(_ed, () => (Map.ViewCenter, Map.ViewUp));
        _vrWin.Closed += (_, _) => _vrWin = null;
        _vrWin.Show(this);
    }

    object? _lastSelKey;

    /// <summary>Stato della finestra principale (il badge in alto a destra): da qui dipendono i pulsanti di contesto. Uno solo alla volta.</summary>
    void UpdateState()
    {
        bool hasData = _ed.Data != null;
        bool placing = _ed.Mode is Mode.Trace or Mode.PlacePoint or Mode.SetWidth
                       or Mode.PlaceMarking or Mode.PlaceDriveway or Mode.PlaceManeuver;
        bool editGroup = hasData && _ed.FindGroup(_ed.AssignGroup) != null;
        (string text, string color) st =
            !hasData ? ("nessun progetto", "#FF7D8593")
            : !_layersConfirmed ? ("modifica livelli", "#FFFFB547")
            : PhotoHost.IsVisible ? ("edit fotoinserimento", "#FFC792EA")
            : Map3D.IsVisible ? ("vista 3D", "#FF7D8593")
            : _ed.Previewing ? ("ottimizza stack", "#FFA78BFA")
            : _ed.Mode == Mode.HideFeatures ? ("nascondi oggetti", "#FFFF6B6B")
            : _ed.Mode == Mode.Cut ? ("taglio elemento", "#FFE5484D")
            : _ed.Mode == Mode.Join ? ("unione tracciati", "#FFFF5A0A")
            : _ed.Mode == Mode.PickSection || _ed.SelectedSection != null ? ("edit sezione", "#FFFFB547")
            // disegno di un tracciato (dal primo punto fino alla fine del proseguimento) e modifica della linea
            : _ed.DrawSession || _ed.Mode == Mode.Trace && _ed.DrawingElement && !_ed.DraftPolygon ? ("creazione tracciato", "#FF00E676")
            : _ed.Mode == Mode.EditLine ? ("modifica linea", "#FF4CC2FF")
            : _addOpen || placing || _ed.HasPick ? ("aggiunta elemento", "#FF00E676")
            : _ed.Mode is Mode.EditLine or Mode.PickVar || _ed.Selected != null || _ed.SelectedMarking != null || _ed.SelectedDriveway != null || _ed.SelectedManeuver != null ? ("modifica elemento", "#FF4CC2FF")
            : editGroup ? ("modifica gruppo", "#FF4CC2FF")
            : _ed.GroupSel.Count > 0 ? ("selezione multipla", "#FF4CC2FF")
            : ("navigazione", "#FF7D8593");
        StateText.Text = char.ToUpper(st.text[0]) + st.text[1..];
        StateDot.Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(st.color));
    }

    bool _junctionEdit;

    /// <summary>«Cambia le testate» di un'intersezione: il riquadro Aggiungi mostra la scelta delle testate.</summary>
    void OpenAddPanelForJunction()
    {
        if (Map3D.IsVisible) Toggle3D();
        _junctionEdit = true; _addOpen = true; _lastElemCount = _ed.Project.Elements.Count; UpdatePanels();
    }

    void OpenAddCard()
    {
        if (Map3D.IsVisible) Toggle3D();
        ClosePhotoView();
        _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
        _kind = 0; _sub = 0; ResetTypeStep();
        _addOpen = true; _lastElemCount = _ed.Project.Elements.Count; _ed.Select(null); UpdatePanels();
    }

    // ───────────── file aperti di recente (riquadro «Inizia») ─────────────

    string? _recentSig;   // null = elenchi da rifare

    bool _startOverlay, _noDataChrome;

    /// <summary>Immagine di sfondo della schermata iniziale (Assets/sfondo_avvio.jpg, dentro il programma).</summary>
    void ShowStartBg(bool on)
    {
        if (on && StartBgImage.Source == null)
        {
            try
            {
                using var st = typeof(MainWindow).Assembly.GetManifestResourceStream("CicloCAD.Assets.sfondo_avvio.jpg");
                if (st != null) StartBgImage.Source = new Avalonia.Media.Imaging.Bitmap(st);
            }
            catch { }
        }
        StartBg.IsVisible = on;
    }
    object? _overlayData;

    /// <summary>File → Nuovo progetto: con un progetto aperto (dopo aver chiesto delle modifiche non salvate) mostra sopra la mappa la pagina «Nuovo progetto».</summary>
    async Task NewProjectFromMenu()
    {
        if (_ed.Data == null) { ShowStartPage(true); return; }
        if (HasUnsavedChanges)
        {
            var r = await AskUnsaved();
            if (r == 0) return;
            if (r == 2 && !await SaveProject(direct: true)) return;
        }
        _startOverlay = true;
        _overlayData = _ed.Data;
        UpdateRecentList();
        ShowStartPage(true);
        StartCard.IsVisible = StartVeil.IsVisible = true;
        LayersFoundCard.IsVisible = false;   // non deve coprire «Nuovo progetto»: torna se si annulla
    }

    /// <summary>Mappa appena aperta: c'è ancora da confermare il riepilogo dei livelli riconosciuti.</summary>
    bool ShowLayersFoundCard => _ed.Data != null && _layersFound && !_layersConfirmed;

    void CloseStartOverlay()
    {
        if (!_startOverlay) return;
        _startOverlay = false;
        StartVeil.IsVisible = false;
        StartCard.IsVisible = _ed.Data == null;
        LayersFoundCard.IsVisible = ShowLayersFoundCard;
        ShowStartPage(false);
    }

    void ShowStartPage(bool newProject)
    {
        if (newProject) ShowClipsPage(); else ShowOnly(StartMainPage);
    }

    /// <summary>Elenchi della schermata di avvio: i progetti (.ciclo) nella prima pagina, gli ultimi ritagli e mappe (.gpkg) in «Crea nuovo progetto».</summary>
    void UpdateRecentList()
    {
        var all = RecentFiles.Visible();
        var sig = string.Join("|", all.Select(e => e.Path + e.Pinned + File.Exists(e.Path)));
        if (sig == _recentSig) return;
        _recentSig = sig;
        var proj = all.Where(e => e.Kind != "geopackage" && e.Path.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase)).ToList();
        RecentEmpty.IsVisible = proj.Count == 0;
        FillRecent(RecentList, proj);
        var clips = all.Where(e => e.Kind == "geopackage").ToList();
        RecentClipsEmpty.IsVisible = clips.Count == 0;
        FillRecent(RecentClipsList, clips);
    }

    void FillRecent(StackPanel panel, List<RecentFiles.Entry> list)
    {
        panel.Children.Clear();
        IBrush R(string k) => (IBrush)this.FindResource(k)!;
        foreach (var e in list)
        {
            var en = e;
            bool exists = File.Exists(e.Path);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
            var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(8, 5), Opacity = exists ? 1 : 0.5 };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            row.Children.Add(new PathIcon
            {
                Data = (Avalonia.Media.Geometry)this.FindResource(e.Kind == "geopackage" ? "IconMap" : "IconFile")!, Width = 15, Height = 15,
                Foreground = R(e.Kind == "geopackage" ? "LineABrush" : "AccentBrush"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = Path.GetFileName(e.Path), FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock
            {
                Text = exists ? Path.GetDirectoryName(e.Path) : "file non trovato · " + Path.GetDirectoryName(e.Path),
                FontSize = 11, Foreground = R("TextTertiary"), TextTrimming = TextTrimming.PrefixCharacterEllipsis
            });
            Grid.SetColumn(txt, 1); row.Children.Add(txt);
            open.Content = row;
            ToolTip.SetTip(open, e.Path);
            open.Click += async (_, _) => await OpenRecent(en);
            g.Children.Add(open);
            var pin = new Button
            {
                Classes = { "transparent" }, Padding = new Avalonia.Thickness(7, 5), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(e.Pinned ? "IconPin" : "IconPinOutline")!, Width = 14, Height = 14, Foreground = e.Pinned ? R("AccentBrush") : R("TextTertiary") }
            };
            ToolTip.SetTip(pin, e.Pinned ? "Togli la puntina" : "Fissa in alto all'elenco");
            pin.Click += (_, _) => { RecentFiles.TogglePin(en.Path); _recentSig = null; UpdateRecentList(); };
            Grid.SetColumn(pin, 1); g.Children.Add(pin);
            panel.Children.Add(g);
        }
    }

    /// <summary>File → Progetti recenti: si rifà ogni volta che si apre il menu.</summary>
    void FillRecentMenu()
    {
        RecentMenu.Items.Clear();
        foreach (var e in RecentFiles.Projects())
        {
            var en = e; bool exists = File.Exists(e.Path);
            var txt = new StackPanel { MaxWidth = 460, Opacity = exists ? 1 : 0.5 };
            txt.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(e.Path), TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock
            {
                Text = (exists ? "" : "file non trovato · ") + Path.GetDirectoryName(e.Path), FontSize = 11,
                Foreground = (IBrush)this.FindResource("TextTertiary")!, TextTrimming = TextTrimming.PrefixCharacterEllipsis
            });
            var it = new MenuItem { Header = txt };
            it.Click += async (_, _) =>
            {
                if (!await LeaveOptimize()) return;
                if (File.Exists(en.Path) && _ed.Data != null && HasUnsavedChanges)
                {
                    var r = await AskUnsaved();
                    if (r == 0 || r == 2 && !await SaveProject(direct: true)) return;
                }
                CloseStartOverlay();
                await OpenRecent(en);
            };
            RecentMenu.Items.Add(it);
        }
        if (RecentMenu.Items.Count == 0) RecentMenu.Items.Add(new MenuItem { Header = "Nessun progetto recente", IsEnabled = false });
    }

    async Task OpenRecent(RecentFiles.Entry e)
    {
        if (!File.Exists(e.Path))
        {
            ShowError("File non trovato", $"Non trovo «{e.Path}»: forse è stato spostato o cancellato. L'ho tolto dall'elenco.");
            RecentFiles.Remove(e.Path); _recentSig = null; UpdateRecentList();
            return;
        }
        if (e.Kind == "geopackage")
        {
            if (new FileInfo(e.Path).Length > LargeFileBytes) OpenClip(new[] { e.Path });
            else LoadGpkg(e.Path);
        }
        else await OpenProjectPath(e.Path);
    }


    /// <summary>«Converti in poligono»: avviso che non si torna indietro, poi conversione.</summary>
    async Task ConvertToPolygon()
    {
        if (_ed.Selected is not { } e) return;
        if (_ed.PolygonConversionBlocker() is { } why) { Fail(why); return; }
        var linked = _ed.LinkedToSelected();
        var text = $"Una volta convertito in poligono, «{e.Name}» non potrà più tornare un tracciato: larghezza, variatori di sezione, " +
                   "strisce di mezzeria e lato non saranno più modificabili. Resteranno il tipo, il nome e la forma attuale, e potrai spostare i vertici del contorno.";
        if (linked.Count > 0)
            text += $"\n\n{string.Join(", ", linked.Select(l => "«" + l.Name + "»"))} {(linked.Count == 1 ? "è agganciato" : "sono agganciati")} a questo elemento: {(linked.Count == 1 ? "resterà" : "resteranno")} dove {(linked.Count == 1 ? "è" : "sono")} ma non lo {(linked.Count == 1 ? "seguirà" : "seguiranno")} più.";
        if (!await AskConfirm("Convertire in poligono?", text, "Converti in poligono")) return;
        _ed.ConvertSelectedToPolygon();
    }

    /// <summary>Finestra di conferma con Annulla (predefinito) e il pulsante dell'azione.</summary>
    async Task<bool> AskConfirm(string title, string text, string okText)
    {
        bool ok = false;
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var yes = new Button { Content = okText, Classes = { "primary" }, MinWidth = 110, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var no = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true, IsDefault = true };
        yes.Click += (_, _) => { ok = true; dlg.Close(); };
        no.Click += (_, _) => dlg.Close();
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
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { no, yes } }
                }
            }
        };
        await dlg.ShowDialog(this);
        return ok;
    }



    /// <summary>Apre Street View nel browser, nel punto della mappa, guardando verso l'alto dello schermo.</summary>
    async Task OpenStreetView(V2 w, double heading)
    {
        if (_ed.Data == null) return;
        var ll = Wgs84.FromLocal(_ed.Data, w);
        if (ll == null) { _ed.Message = $"Street View: non so convertire in latitudine e longitudine il sistema di riferimento del GeoPackage ({_ed.Data.Crs})."; _ed.NotifyAll(); return; }
        var url = Wgs84.StreetViewUrl(ll.Value.lat, ll.Value.lon, heading);
        _ed.Message = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Street View in {0:0.000000}, {1:0.000000}: si apre nel browser (se in quel punto non c'è una foto, Google mostra la più vicina).", ll.Value.lat, ll.Value.lon);
        _ed.NotifyAll();
        try
        {
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            bool ok = launcher != null && await launcher.LaunchUriAsync(new Uri(url));
            if (!ok) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { _ed.Message = "Non riesco ad aprire il browser: " + ex.Message; _ed.NotifyAll(); }
    }
}
