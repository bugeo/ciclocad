using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Riquadro «Livelli»: i livelli del GeoPackage raggruppati per tipo; un clic accende o spegne sulla mappa tutti quelli di un tipo.</summary>
public partial class MainWindow
{
    string _layerTypesSig = ""; GpkgData? _layerTypesOf;

    void UpdateLayerTypes(GpkgData d)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        var groups = LayerTypes.Group(d.Layers);
        LCntLayers.Text = $"({groups.Count})";
        LayerTypesScroll.IsVisible = _layersConfirmed;
        string sig = string.Join("|", groups.Select(g => g.Type + ":" + string.Join(",", g.Layers.Select(l => l.Name + (l.Visible ? "+" : "-")))));
        if (sig == _layerTypesSig && ReferenceEquals(d, _layerTypesOf)) return;   // riaperto lo stesso file, i livelli sono altri oggetti
        _layerTypesSig = sig; _layerTypesOf = d;
        LayerTypesList.Children.Clear();
        foreach (var (type, layers) in groups)
        {
            int on = layers.Count(l => l.Visible);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
            row.Children.Add(new TextBlock { Text = type, FontSize = 13, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Foreground = on > 0 ? Res("TextPrimary") : Res("TextTertiary") });
            var count = new TextBlock { FontSize = 11.5, Foreground = Res("TextSecondary"), VerticalAlignment = VerticalAlignment.Center,
                Text = on > 0 && on < layers.Count ? $"{on} di {layers.Count} accesi" : layers.Count == 1 ? "1 livello" : $"{layers.Count} livelli" };
            Grid.SetColumn(count, 1); row.Children.Add(count);
            var eye = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(on > 0 ? "IconEye" : "IconEyeOff")!, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center,
                Foreground = on > 0 ? new SolidColorBrush(Color.Parse("#FF5EE09A")) : Res("TextTertiary") };
            Grid.SetColumn(eye, 2); row.Children.Add(eye);
            var b = new Button { Classes = { "wide" }, Content = row, Padding = new Thickness(12, 9), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(b, (on > 0 ? "Clic per spegnere" : "Clic per accendere") + ":\n" + string.Join("\n", layers.Select(l =>
                (layers.Count > 1 && on > 0 && !l.Visible ? "(spento) " : "") + l.Name + (DbgtNames.Of(l.Name) is { Length: > 0 } s ? " · " + s : ""))));
            b.Click += (_, _) =>
            {
                bool show = !layers.Any(l => l.Visible);
                foreach (var l in layers) l.Visible = show;   // la mappa si ridisegna da sola
                UpdatePanels();
            };
            LayerTypesList.Children.Add(b);
        }
    }
}
