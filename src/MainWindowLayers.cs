using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Riquadro «Livelli»: i livelli base con i livelli gpkg associati; un clic accende o spegne sulla mappa tutti quelli di un livello base.</summary>
public partial class MainWindow
{
    string _baseSig = ""; GpkgData? _baseOf;

    void UpdateBaseLevels(GpkgData d)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        LCntLayers.Text = $"({BaseLevels.All.Count(b => d.Layers.Any(l => l.BaseIndex == (int)b))})";
        BaseLevelsScroll.IsVisible = _layersConfirmed;
        string sig = string.Join("|", d.Layers.Select(l => $"{l.Name}:{l.BaseIndex}{(l.Visible ? "+" : "-")}"));
        if (sig == _baseSig && ReferenceEquals(d, _baseOf)) return;   // riaperto lo stesso file, i livelli sono altri oggetti
        _baseSig = sig; _baseOf = d;
        BaseLevelsList.Children.Clear();
        foreach (var level in BaseLevels.All)
        {
            var layers = d.Layers.Where(l => l.BaseIndex == (int)level).ToList();
            int on = layers.Count(l => l.Visible);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 2 };
            row.Children.Add(new TextBlock { Text = BaseLevels.Name(level), FontSize = 13, FontWeight = FontWeight.Medium, Foreground = on > 0 ? Res("TextPrimary") : Res("TextTertiary") });
            // sotto al nome, i livelli gpkg associati
            var names = new TextBlock { FontSize = 11, Foreground = on > 0 ? Res("TextSecondary") : Res("TextTertiary"), TextWrapping = TextWrapping.Wrap,
                Text = layers.Count == 0 ? "nessun livello gpkg" : string.Join(", ", layers.Select(l => l.Name + (on > 0 && !l.Visible ? " (spento)" : ""))) };
            Grid.SetRow(names, 1); row.Children.Add(names);
            var b = new Button { Classes = { "wide" }, Content = row, Padding = new Thickness(12, 8), IsEnabled = layers.Count > 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (layers.Count > 0)
            {
                var eye = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(on > 0 ? "IconEye" : "IconEyeOff")!, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = on > 0 ? new SolidColorBrush(Color.Parse("#FF5EE09A")) : Res("TextTertiary") };
                Grid.SetColumn(eye, 1); Grid.SetRowSpan(eye, 2); row.Children.Add(eye);
                // che cosa contengono i codici del DBGT
                var known = layers.Select(l => (l.Name, what: DbgtNames.Of(l.Name))).Where(x => x.what.Length > 0).Select(x => $"{x.Name}: {x.what}").ToList();
                if (known.Count > 0) ToolTip.SetTip(b, string.Join("\n", known));
            }
            b.Click += (_, _) =>
            {
                bool show = !layers.Any(l => l.Visible);
                foreach (var l in layers) l.Visible = show;   // la mappa si ridisegna da sola
                UpdatePanels();
            };
            BaseLevelsList.Children.Add(b);
        }
        int unused = d.Layers.Count(l => l.BaseIndex == 0);
        if (unused > 0) BaseLevelsList.Children.Add(new TextBlock { Classes = { "note" }, FontSize = 11, Margin = new Thickness(2, 2, 0, 0),
            Text = unused == 1 ? "1 livello gpkg non usato" : $"{unused} livelli gpkg non usati" });
    }
}
