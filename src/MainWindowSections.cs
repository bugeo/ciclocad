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

/// <summary>Finestra principale: sezioni trasversali.</summary>
public partial class MainWindow
{
    // ───────────── Sezioni ─────────────

    string _secListSig = "", _secTableSig = "";

    void RenameSection()
    {
        if (_ed.SelectedSection is { } s && !string.IsNullOrWhiteSpace(SectionNameBox.Text) && SectionNameBox.Text.Trim() != s.Name)
        { s.Name = SectionNameBox.Text.Trim(); _ed.NotifyAll(); }
    }

    void UpdateSections()
    {
        var p = _ed.Project;
        NoSectionText.IsVisible = p.Sections.Count == 0;
        NewSectionBtn.IsEnabled = _ed.Data != null && (_ed.Mode == Mode.Idle || _ed.Mode == Mode.PickSection);
        NewSectionBtn.Classes.Set("primary", _ed.Mode == Mode.PickSection);

        // elenco nel riquadro a sinistra
        var sq = (SectionSearch.Text ?? "").Trim();
        var sig = sq + "§" + (_ed.SelectedSection?.Id ?? -1) + "#" + string.Join("|", p.Sections.Select(s => $"{s.Id},{s.Name},{s.Length:0.0}"));
        if (sig != _secListSig)
        {
            _secListSig = sig;
            SectionList.Children.Clear();
            foreach (var s in p.Sections.Where(x => Match(x.Name, sq)))
            {
                var ss = s;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
                var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(6, 4) };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
                row.Children.Add(new Border { Width = 14, Height = 3, Background = Brushes.White, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                var nm = new TextBlock { Text = s.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                Grid.SetColumn(nm, 1); row.Children.Add(nm);
                var ln = new TextBlock { Text = M(s.Length), FontSize = 11.5, Foreground = (IBrush)this.FindResource("TextSecondary")!, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                Grid.SetColumn(ln, 2); row.Children.Add(ln);
                open.Content = row;
                if (ss == _ed.SelectedSection) { open.Background = (IBrush)this.FindResource("SelectedBackground")!; nm.FontWeight = FontWeight.SemiBold; }
                open.Click += (_, _) => { _ed.SelectSection(ss); Map.Focus(); };
                g.Children.Add(open);
                var del = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 12, Height = 12, Foreground = (IBrush)this.FindResource("TextTertiary")! } };
                ToolTip.SetTip(del, "Elimina la sezione");
                del.Click += (_, _) => _ed.DeleteSection(ss);
                Grid.SetColumn(del, 1); g.Children.Add(del);
                SectionList.Children.Add(g);
            }
        }

        // disegno in sezione
        var sec = _ed.SelectedSection;
        SectionPanel.IsVisible = sec != null && !PhotoHost.IsVisible;
        SectionPanel.Margin = new Avalonia.Thickness(12, 0, RightPanel.IsVisible ? 384 : 12, 12);
        ViewToggles.Margin = new Avalonia.Thickness(14, 0, 0, SectionPanel.IsVisible ? 334 : 14);
        Map.ScaleBarLift = ViewToggles.IsVisible && !SectionPanel.IsVisible ? 46 : 0;
        if (sec == null) return;
        if (!SectionNameBox.IsFocused && SectionNameBox.Text != sec.Name) SectionNameBox.Text = sec.Name;
        var r = SectionCalc.Compute(sec, p, _ed.Data);
        SectionDrawing.Section = sec; SectionDrawing.Result = r; SectionDrawing.InvalidateVisual();
        var (lft, rgt) = sec.Flip ? ("B", "A") : ("A", "B");
        SectionInfo.Text = $"linea di {M(sec.Length)} · vista con {lft} a sinistra e {rgt} a destra";
        var tsig = sec.Id + "|" + string.Join(";", r.Pieces.Select(x => $"{x.Element!.Id},{x.Element.Name},{x.Element.Type},{x.Width:0.00},{x.Inside?.Id}")) + "|" + r.BetweenBuildings;
        if (tsig == _secTableSig) return;
        _secTableSig = tsig;
        SectionTable.Children.Clear();
        int n = 0;
        foreach (var x in r.Pieces)
        {
            n++;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8 };
            var badge = new Border { Width = 18, Height = 18, CornerRadius = new Avalonia.CornerRadius(9), Background = (IBrush)this.FindResource("AccentBrush")!,
                Child = new TextBlock { Text = n.ToString(), FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } };
            g.Children.Add(badge);
            var sw = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(2), Background = MapCanvas.Colors(x.Element!.Type, 255).fill, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetColumn(sw, 1); g.Children.Add(sw);
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = x.Element.Name, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = Element.TypeLabel(x.Element.Type) + (x.Inside is { } ins ? $" · dentro {ins.Name}" : ""), FontSize = 11, Foreground = (IBrush)this.FindResource("TextSecondary")!, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(txt, 2); g.Children.Add(txt);
            var wd = new TextBlock { Text = M(x.Width), FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetColumn(wd, 3); g.Children.Add(wd);
            SectionTable.Children.Add(g);
        }
        if (n > 0)
        {
            SectionTable.Children.Add(new Avalonia.Controls.Shapes.Rectangle { Height = 1, Fill = (IBrush)this.FindResource("CardBorder")!, Margin = new Avalonia.Thickness(0, 4) });
            SectionTable.Children.Add(TotRow("Larghezza complessiva degli elementi", M(r.ElementsWidth), true));
            if (r.BetweenBuildings is { } bb) SectionTable.Children.Add(TotRow("Tra gli edifici", M(bb), false));
        }
        else SectionTable.Children.Add(new TextBlock { Classes = { "note" }, Text = "La linea non attraversa nessun elemento: spostane i capi A e B trascinandoli sulla mappa." });

        Grid TotRow(string label, string value, bool bold)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (IBrush)this.FindResource(bold ? "TextPrimary" : "TextSecondary")!, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap });
            var v = new TextBlock { Text = value, FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = (IBrush)this.FindResource(bold ? "AccentBrush" : "TextPrimary")! };
            Grid.SetColumn(v, 1); g.Children.Add(v);
            return g;
        }
    }


    /// <summary>Immagine PNG della sezione su fondo bianco: titolo, disegno (con pedoni, ciclisti e auto) e legenda con le misure e la somma.</summary>
    async Task SaveSectionPng()
    {
        if (_ed.SelectedSection is not { } sec || SectionDrawing.Result is not { } r) return;
        var path = await PickSave("Salva sezione come immagine", "Immagine PNG", "png", (string.IsNullOrWhiteSpace(sec.Name) ? "sezione" : sec.Name) + ".png");
        if (path == null) return;
        try
        {
            var bmp = RenderSectionImage(sec, r);
            bmp.Save(path);
            Ok("Sezione salvata in " + path);
        }
        catch (Exception ex) { Fail("Non riesco a salvare l'immagine: " + ex.Message); }
    }

    public Avalonia.Media.Imaging.RenderTargetBitmap RenderSectionImage(CrossSection sec, SectionResult r)
    {
        var (page, size) = BuildSectionPage(sec, r);
        // a 96 dpi (scala 1): con scale diverse alcune primitive del disegno uscivano fuori posto
        var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height)), new Avalonia.Vector(96, 96));
        bmp.Render(page);
        return bmp;
    }

    /// <summary>Pagina della sezione (titolo, disegno, legenda) pronta da disegnare, con la sua misura.</summary>
    (Control page, Avalonia.Size size) BuildSectionPage(CrossSection sec, SectionResult r)
    {
        const double W = 2200;
        IBrush ink = Brushes.Black, grey = new SolidColorBrush(Color.Parse("#FF5E6672")), line = new SolidColorBrush(Color.Parse("#FFD5D9DE"));
        var root = new StackPanel { Spacing = 14, Width = W };
        root.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(sec.Name) ? "Sezione" : sec.Name, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = ink });
        root.Children.Add(new SectionView { Light = true, TextScale = 1.7, Result = r, Section = sec, Height = 560, Width = W });
        // legenda: numero, colore, nome, tipo, larghezza; poi la somma
        var legend = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto"), ColumnSpacing = 12, RowSpacing = 6, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, MinWidth = 420 };
        int row = 0, n = 0;
        void Add(Control c, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); legend.Children.Add(c); }
        foreach (var x in r.Pieces)
        {
            n++;
            legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Add(new Border { Width = 24, Height = 24, CornerRadius = new Avalonia.CornerRadius(12), Background = new SolidColorBrush(Color.Parse("#FF00E676")),
                Child = new TextBlock { Text = n.ToString(), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } }, 0);
            Add(new Border { Width = 18, Height = 18, CornerRadius = new Avalonia.CornerRadius(3), Background = MapCanvas.Colors(x.Element!.Type, 255).fill, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 1);
            Add(new TextBlock { Text = x.Element.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = ink, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 2);
            Add(new TextBlock { Text = Element.TypeLabel(x.Element.Type) + (x.Inside is { } ins ? $" · dentro {ins.Name}" : ""), FontSize = 15, Foreground = grey, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 3);
            Add(new TextBlock { Text = M(x.Width), FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = ink, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 4);
            row++;
        }
        legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var sep = new Avalonia.Controls.Shapes.Rectangle { Height = 1, Fill = line, Margin = new Avalonia.Thickness(0, 4) };
        Grid.SetColumnSpan(sep, 5); Add(sep, 0); row++;
        void Tot(string label, string value, bool bold)
        {
            legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, FontSize = 16, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = bold ? ink : grey };
            Grid.SetColumnSpan(l, 4); Add(l, 0);
            Add(new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = ink, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right }, 4);
            row++;
        }
        Tot($"Totale ({n} {(n == 1 ? "elemento" : "elementi")})", M(r.ElementsWidth), true);
        if (r.BetweenBuildings is { } bb) Tot("Tra gli edifici", M(bb), false);
        root.Children.Add(legend);
        var page = new Border { Background = Brushes.White, Padding = new Avalonia.Thickness(32), Child = root };
        page.Measure(new Avalonia.Size(W + 64, double.PositiveInfinity));
        page.Arrange(new Avalonia.Rect(page.DesiredSize));
        return (page, page.DesiredSize);
    }
}
