using System.Globalization;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Riquadro «Livelli»: i livelli del file, uno per riga con nome, codice, 3D e ostacolo; un clic lo accende o lo spegne sulla mappa.</summary>
public partial class MainWindow
{
    string _layerSig = ""; GpkgData? _layersOf;

    void UpdateLayerRows(GpkgData d)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        LCntLayers.Text = $"({d.Layers.Count})";
        string sig = string.Join("|", d.Layers.Select(l => l.Name + l.Settings));
        if (sig == _layerSig && ReferenceEquals(d, _layersOf)) return;   // riaperto lo stesso file, i livelli sono altri oggetti
        _layerSig = sig; _layersOf = d;
        LayerRows.Children.Clear();
        var it = CultureInfo.GetCultureInfo("it-IT");
        foreach (var l in d.Layers)
        {
            bool on = l.Visible && l.Drawable;
            var info = new List<string>();
            if (l.Title != l.Name) info.Add(l.Name);
            if (l.Is3D) info.Add(l.IsPoints ? "3D" : l.HeightFromFile ? "3D dal file" : $"3D {l.Height3D.ToString("0.##", it)} m");
            if (l.Obstacle) info.Add("ostacolo");
            if (!l.Drawable) info.Add("punti, non si disegnano");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10 };
            row.Children.Add(new TextBlock { Text = l.Title, FontSize = 13, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, Foreground = Res(on ? "TextPrimary" : "TextTertiary") });
            if (info.Count > 0)
            {
                var t = new TextBlock { Text = string.Join(" · ", info), FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Res(on ? "TextSecondary" : "TextTertiary") };
                Grid.SetRow(t, 1); row.Children.Add(t);
            }
            var eye = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(on ? "IconEye" : "IconEyeOff")!, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center,
                Foreground = on ? new SolidColorBrush(Color.Parse("#FF5EE09A")) : Res("TextTertiary") };
            Grid.SetColumn(eye, 1); Grid.SetRowSpan(eye, 2); row.Children.Add(eye);
            var b = new Button { Classes = { "wide" }, Content = row, Padding = new Thickness(12, 6), IsEnabled = l.Drawable,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => { l.Visible = !l.Visible; UpdatePanels(); };   // la mappa si ridisegna da sola
            LayerRows.Children.Add(b);
        }
    }

    // ───────────── «Edit livelli»: griglia in basso, ordine trascinando la maniglia ─────────────

    readonly ObservableCollection<GpkgLayer> _layerItems = new();
    GpkgLayer? _layerDrag; Point _layerDragAt; DispatcherTimer? _layerScroll;

    void SyncLayerList(GpkgData d)
    {
        if (_layerDrag != null) return;
        if (ReferenceEquals(LayersList.ItemsSource, _layerItems) && _layerItems.SequenceEqual(d.Layers)) return;
        _layerItems.Clear(); foreach (var l in d.Layers) _layerItems.Add(l);
        LayersList.ItemsSource = _layerItems;
    }

    /// <summary>Quante schede ci stanno in larghezza; l'elenco occupa al massimo due quinti della mappa, che resta in vista sopra.</summary>
    void FitLayerGrid()
    {
        LayersScroll.MaxHeight = Math.Max(130, Map.Bounds.Height * 0.4);
        double w = LayersScroll.Bounds.Width - 14;   // posto per la barra di scorrimento
        if (w > 0 && LayersList.ItemsPanelRoot is WrapPanel p) p.ItemWidth = Math.Floor(w / Math.Max(1, Math.Floor(w / 280)));
    }

    void InitLayerDrag()
    {
        LayersScroll.SizeChanged += (_, _) => FitLayerGrid();
        Map.SizeChanged += (_, _) => FitLayerGrid();
        EditLayersHost.SizeChanged += (_, e) => { if (EditLayersOpen) Map.Covered = new Thickness(0, 56, 0, e.NewSize.Height + 12); };
        static Border? Grip(object? o) => (o as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("layergrip"));
        LayersList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (Grip(e.Source) is not { DataContext: GpkgLayer l } g || !e.GetCurrentPoint(g).Properties.IsLeftButtonPressed) return;
            e.Handled = true; g.Focus();
            _layerDragAt = e.GetPosition(LayersScroll); _layerDrag = l; l.Dragging = true;
            e.Pointer.Capture(LayersList);
            _layerScroll = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => ScrollLayerDrag());
            _layerScroll.Start();
        }, RoutingStrategies.Tunnel);
        LayersList.PointerMoved += (_, e) => { if (_layerDrag == null) return; _layerDragAt = e.GetPosition(LayersScroll); PlaceLayerDrag(); };
        LayersList.PointerReleased += (_, e) => { if (_layerDrag == null) return; EndLayerDrag(); e.Pointer.Capture(null); };
        LayersList.PointerCaptureLost += (_, _) => EndLayerDrag();
        LayersList.AddHandler(KeyDownEvent, (_, e) =>
        {
            int step = e.Key is Key.Left or Key.Up ? -1 : e.Key is Key.Right or Key.Down ? 1 : 0;
            if (step == 0 || _layerDrag != null || Grip(e.Source) is not { DataContext: GpkgLayer l }) return;
            e.Handled = true;
            int i = _layerItems.IndexOf(l), to = i + step;
            if (to < 0 || to >= _layerItems.Count) return;
            _layerItems.Move(i, to); CommitLayerOrder();
            LayersScroll.UpdateLayout();
            if (LayersList.ContainerFromIndex(to) is { } c) { c.BringIntoView(); c.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("layergrip"))?.Focus(); }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Il livello preso va al posto della scheda sotto il puntatore, o della più vicina.</summary>
    void PlaceLayerDrag()
    {
        if (_layerDrag == null) return;
        var q = _layerDragAt + LayersScroll.Offset;
        int from = _layerItems.IndexOf(_layerDrag), to = -1; double best = double.MaxValue;
        for (int i = 0; i < _layerItems.Count; i++)
        {
            if (LayersList.ContainerFromIndex(i) is not { } c) continue;
            var b = c.Bounds;
            double dx = Math.Max(0, Math.Max(b.Left - q.X, q.X - b.Right)), dy = Math.Max(0, Math.Max(b.Top - q.Y, q.Y - b.Bottom)), d = dx * dx + 9 * dy * dy;   // prima la fila giusta
            if (d < best) { best = d; to = i; }
        }
        if (from >= 0 && to >= 0 && from != to) { _layerItems.Move(from, to); LayersScroll.UpdateLayout(); }
    }

    /// <summary>Vicino al bordo della griglia si scorre da soli.</summary>
    void ScrollLayerDrag()
    {
        if (_layerDrag == null) return;
        double view = LayersScroll.Viewport.Height, top = LayersScroll.Offset.Y, max = Math.Max(0, LayersScroll.Extent.Height - view);
        double to = Math.Clamp(top + (_layerDragAt.Y < 24 ? -10 : _layerDragAt.Y > view - 24 ? 10 : 0), 0, max);
        if (to == top) return;
        LayersScroll.Offset = new Vector(0, to); PlaceLayerDrag();
    }

    void EndLayerDrag()
    {
        if (_layerDrag is not { } l) return;
        _layerDrag = null; l.Dragging = false; _layerScroll?.Stop(); _layerScroll = null;
        CommitLayerOrder();
    }

    void CommitLayerOrder()
    {
        if (_ed.Data is not { } d || _layerItems.SequenceEqual(d.Layers)) return;
        d.Layers = _layerItems.ToList(); d.HiddenVersion++;
        Map.InvalidateBackground(); UpdatePanels();
    }
}
