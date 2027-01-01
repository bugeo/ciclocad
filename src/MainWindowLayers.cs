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
        LayerRowsScroll.IsVisible = _layersConfirmed;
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

    // ───────────── «Modifica»: ordine dei livelli, trascinando la maniglia ─────────────

    readonly ObservableCollection<GpkgLayer> _layerItems = new();
    GpkgLayer? _layerDrag; double _layerDragY; DispatcherTimer? _layerScroll;

    void SyncLayerList(GpkgData d)
    {
        if (_layerDrag != null) return;
        if (ReferenceEquals(LayersList.ItemsSource, _layerItems) && _layerItems.SequenceEqual(d.Layers)) return;
        _layerItems.Clear(); foreach (var l in d.Layers) _layerItems.Add(l);
        LayersList.ItemsSource = _layerItems;
    }

    void InitLayerDrag()
    {
        static Border? Grip(object? o) => (o as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("layergrip"));
        LayersList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (Grip(e.Source) is not { DataContext: GpkgLayer l } g || !e.GetCurrentPoint(g).Properties.IsLeftButtonPressed) return;
            e.Handled = true; g.Focus();
            _layerDragY = e.GetPosition(LayersScroll).Y; _layerDrag = l; l.Dragging = true;
            e.Pointer.Capture(LayersList);
            // righe ridotte al nome, così l'elenco intero sta quasi tutto in vista; quella presa resta sotto il puntatore
            LayersList.Classes.Add("sorting");
            LayersList.Margin = new Thickness(0, LayersScroll.Viewport.Height);
            LayersScroll.UpdateLayout();
            if (LayersList.ContainerFromItem(l) is { } c) LayersScroll.Offset = new Vector(0, LayersScroll.Viewport.Height + c.Bounds.Center.Y - _layerDragY);
            _layerScroll = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => ScrollLayerDrag());
            _layerScroll.Start();
        }, RoutingStrategies.Tunnel);
        LayersList.PointerMoved += (_, e) => { if (_layerDrag == null) return; _layerDragY = e.GetPosition(LayersScroll).Y; PlaceLayerDrag(); };
        LayersList.PointerReleased += (_, e) => { if (_layerDrag == null) return; EndLayerDrag(); e.Pointer.Capture(null); };
        LayersList.PointerCaptureLost += (_, _) => EndLayerDrag();
        LayersList.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || _layerDrag != null || Grip(e.Source) is not { DataContext: GpkgLayer l }) return;
            e.Handled = true;
            int i = _layerItems.IndexOf(l), to = i + (e.Key == Key.Up ? -1 : 1);
            if (to < 0 || to >= _layerItems.Count) return;
            _layerItems.Move(i, to); CommitLayerOrder();
            LayersScroll.UpdateLayout();
            if (LayersList.ContainerFromIndex(to) is { } c) { c.BringIntoView(); c.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("layergrip"))?.Focus(); }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Il livello preso va al posto della riga sotto il puntatore.</summary>
    void PlaceLayerDrag()
    {
        if (_layerDrag == null || LayersList.ContainerFromIndex(0) is not { Bounds.Height: > 1 } c) return;
        double y = _layerDragY + LayersScroll.Offset.Y - LayersList.Margin.Top;
        int from = _layerItems.IndexOf(_layerDrag), to = Math.Clamp((int)Math.Floor(y / c.Bounds.Height), 0, _layerItems.Count - 1);
        if (from >= 0 && from != to) { _layerItems.Move(from, to); LayersScroll.UpdateLayout(); }
    }

    /// <summary>Vicino al bordo dell'elenco si scorre da soli, fino alla prima o all'ultima riga.</summary>
    void ScrollLayerDrag()
    {
        if (_layerDrag == null) return;
        double view = LayersScroll.Viewport.Height, top = LayersScroll.Offset.Y, first = LayersList.Margin.Top, last = first + LayersList.Bounds.Height;
        double step = _layerDragY < 40 && top > first ? -Math.Min(12, top - first) : _layerDragY > view - 40 && top + view < last ? Math.Min(12, last - top - view) : 0;
        if (step == 0) return;
        LayersScroll.Offset = new Vector(0, top + step); PlaceLayerDrag();
    }

    void EndLayerDrag()
    {
        if (_layerDrag is not { } l) return;
        _layerDrag = null; l.Dragging = false; _layerScroll?.Stop(); _layerScroll = null;
        LayersList.Classes.Remove("sorting"); LayersList.Margin = default;
        LayersScroll.UpdateLayout();
        if (LayersList.ContainerFromItem(l) is { } c) LayersScroll.Offset = new Vector(0, Math.Max(0, c.Bounds.Center.Y - _layerDragY));
        CommitLayerOrder();
    }

    void CommitLayerOrder()
    {
        if (_ed.Data is not { } d || _layerItems.SequenceEqual(d.Layers)) return;
        d.Layers = _layerItems.ToList(); d.HiddenVersion++;
        Map.InvalidateBackground(); UpdatePanels();
    }
}
