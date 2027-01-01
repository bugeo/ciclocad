using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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
}
