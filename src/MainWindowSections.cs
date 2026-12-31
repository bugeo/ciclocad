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
        if (_ed.ShownSection is { } s && !string.IsNullOrWhiteSpace(SectionNameBox.Text) && SectionNameBox.Text.Trim() != s.Name)
        { s.Name = SectionNameBox.Text.Trim(); _ed.NotifyAll(); }
    }

    /// <summary>Il riquadro della sezione è aperto: come «Ottimizza» prende la parte bassa della mappa, al posto dei pulsanti.</summary>
    bool SectionOpen => _ed.ShownSection != null && !PhotoHost.IsVisible && !_ed.Previewing;
    /// <summary>Altezza della mappa coperta dal riquadro della sezione, con il suo margine.</summary>
    double SectionSpace => SectionPanel.Height + 12;

    CrossSection? _revealed;
    (double, double, double)? _secView, _secMoved;   // la vista prima di aprire la sezione e quella scelta per farla vedere

    /// <summary>All'apertura porta la sezione nella parte di mappa libera, se non si vede già tutta; alla chiusura la mappa torna dov'era, se nessuno l'ha spostata.</summary>
    void RevealSection(CrossSection? sec)
    {
        if (ReferenceEquals(sec, _revealed)) return;
        _revealed = sec;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(sec, _revealed)) return;
            bool still = _secMoved is { } m && Map.View == m;
            if (sec == null) { if (still && _secView is { } v) Map.View = v; _secView = _secMoved = null; return; }
            if (!still) { _secView = Map.View; _secMoved = null; }
            var free = new Avalonia.Thickness(LeftSpace + 40, 60, Map.Covered.Right + 40, SectionSpace + 40);
            var room = new Avalonia.Rect(Map.Bounds.Size).Deflate(free);
            Avalonia.Point a = Map.ToScreen(sec.A), b = Map.ToScreen(sec.B);
            if (room.Width < 40 || room.Height < 40 || room.Contains(a) && room.Contains(b)) return;
            var box = new Avalonia.Rect(a, b).Normalize();
            if (box.Width > room.Width || box.Height > room.Height) Map.FitPoints(new[] { sec.A, sec.B }, free);
            else
            {
                double dx = Math.Min(0, box.Left - room.Left) + Math.Max(0, box.Right - room.Right), dy = Math.Min(0, box.Top - room.Top) + Math.Max(0, box.Bottom - room.Bottom);
                Map.PanBy(dx, dy);
            }
            _secMoved = Map.View;
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    void UpdateSections()
    {
        var p = _ed.Project;
        NoSectionText.IsVisible = p.Sections.Count == 0;
        NewSectionBtn.IsEnabled = _ed.Data != null && (_ed.Mode == Mode.Idle || _ed.Mode == Mode.PickSection);
        NewSectionBtn.Classes.Set("primary", _ed.Mode == Mode.PickSection && _ed.MovingSection == null);
        MoveSectionBtn.Classes.Set("primary", _ed.Mode == Mode.PickSection && _ed.MovingSection != null);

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
        var sec = _ed.ShownSection;
        if (PinSectionBtn.IsChecked != (_ed.PinnedSection != null)) { _secPinLock = true; PinSectionBtn.IsChecked = _ed.PinnedSection != null; _secPinLock = false; }
        SectionPanel.IsVisible = SectionOpen;
        SectionPanel.Margin = new Avalonia.Thickness(12, 0, RightPanel.IsVisible ? 384 : 12, 12);
        // le coordinate restano visibili sopra il disegno della sezione, se arriva fin lì
        CoordBox.RenderTransform = SectionPanel.IsVisible && !RightPanel.IsVisible ? new Avalonia.Media.TranslateTransform(0, -274) : null;
        RevealSection(SectionOpen ? sec : null);
        if (sec == null) return;
        if (!SectionNameBox.IsFocused && SectionNameBox.Text != sec.Name) SectionNameBox.Text = sec.Name;
        var r = SectionCalc.Compute(sec, p, _ed.Data);
        SectionDrawing.Section = sec; SectionDrawing.Result = r; SectionDrawing.InvalidateVisual();
        FillSectionRoad(sec);
        var (lft, rgt) = sec.Flip ? ("B", "A") : ("A", "B");
        SectionInfo.Text = $"linea di {M(sec.Length)} · vista con {lft} a sinistra e {rgt} a destra";
        var tsig = sec.Id + "|" + string.Join(";", r.Pieces.Select(x => $"{x.Element!.Id},{x.Element.Name},{x.Element.Type},{x.Width:0.00},{x.Inside?.Id}")) + "|" + r.BetweenBuildings + "|" + string.Join(";", sec.Issues.Select(i => i.Element?.Id));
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
            bool bad = sec.Issues.Any(i => i.Alarm && i.Element == x.Element);   // larghezza fuori norma
            var wd = new TextBlock { Text = (bad ? "⚠ " : "") + M(x.Width), FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Foreground = (IBrush)this.FindResource(bad ? "ErrorBrush" : "TextPrimary")! };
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


    bool _secRoadLock, _secPinLock;

    /// <summary>Puntina: tiene aperto il riquadro della sezione anche mentre si selezionano o modificano gli elementi.</summary>
    void PinSection(bool on)
    {
        if (_secPinLock) return;
        _ed.PinnedSection = on ? _ed.ShownSection : null;
        if (on && _ed.PinnedSection is { } s) _ed.Message = $"{s.Name} resta aperta mentre lavori sugli elementi: togli la puntina per chiuderla con il resto.";
        _ed.NotifyAll();
    }
    bool _secRoadInit, _roadInit;

    /// <summary>Scheda Opzioni della strada: tipo, limite, senso unico, bus, ZTL.</summary>
    void FillRoadRules(Element s)
    {
        if (!_roadInit)
        {
            _roadInit = true;
            RoadCatBox.ItemsSource = Enum.GetValues<RoadCategory>().Select(SectionCheck.CategoryLabel).ToList();
            RoadSpeedBox.ItemsSource = SectionCheck.Speeds.Select(v => $"{v} km/h").ToList();
            void Changed(Action<Element> set)
            {
                if (_updating || _ed.Selected is not { IsRoad: true } e) return;
                set(e); _ed.NotifyAll();
            }
            RoadCatBox.SelectionChanged += (_, _) => Changed(e =>
            {
                e.RoadCategory = Enum.GetValues<RoadCategory>()[Math.Max(0, RoadCatBox.SelectedIndex)];
                if (e.RoadCategory == RoadCategory.Ebis && e.RoadSpeed > 30) e.RoadSpeed = 30;   // strada urbana ciclabile: 30 km/h
            });
            RoadSpeedBox.SelectionChanged += (_, _) => Changed(e => e.RoadSpeed = SectionCheck.Speeds[Math.Max(0, RoadSpeedBox.SelectedIndex)]);
            RoadOneWayCheck.IsCheckedChanged += (_, _) => Changed(e => e.RoadOneWay = RoadOneWayCheck.IsChecked == true);
            RoadBusCheck.IsCheckedChanged += (_, _) => Changed(e => e.RoadBus = RoadBusCheck.IsChecked == true);
            RoadZtlCheck.IsCheckedChanged += (_, _) => Changed(e => e.RoadZtl = RoadZtlCheck.IsChecked == true);
        }
        RoadCatBox.SelectedIndex = Array.IndexOf(Enum.GetValues<RoadCategory>(), s.RoadCategory);
        int si = Array.IndexOf(SectionCheck.Speeds, s.RoadSpeed);
        RoadSpeedBox.SelectedIndex = si >= 0 ? si : Array.IndexOf(SectionCheck.Speeds, 50);
        RoadOneWayCheck.IsChecked = s.RoadOneWay; RoadBusCheck.IsChecked = s.RoadBus; RoadZtlCheck.IsChecked = s.RoadZtl;
    }
    string? _secIssuesSig;

    /// <summary>Tipo di strada, limite, senso unico, bus e ZTL della sezione aperta, e l'esito della verifica delle larghezze.</summary>
    void FillSectionRoad(CrossSection sec)
    {
        if (!_secRoadInit)
        {
            _secRoadInit = true;
            SectionCatBox.ItemsSource = Enum.GetValues<RoadCategory>().Select(SectionCheck.CategoryLabel).ToList();
            SectionSpeedBox.ItemsSource = SectionCheck.Speeds.Select(v => $"{v} km/h").ToList();
            // dentro una strada le caratteristiche sono della strada: si cambiano lì (valgono per tutta la strada)
            void Changed(Action<CrossSection> set)
            {
                if (_secRoadLock || _ed.ShownSection is not { } s) return;
                set(s);
                if (s.Road is { } rd) { rd.RoadCategory = s.Category; rd.RoadSpeed = s.Speed; rd.RoadOneWay = s.OneWay; rd.RoadBus = s.Bus; rd.RoadZtl = s.Ztl; }
                _ed.NotifyAll();
            }
            SectionCatBox.SelectionChanged += (_, _) => Changed(s =>
            {
                s.Category = Enum.GetValues<RoadCategory>()[Math.Max(0, SectionCatBox.SelectedIndex)];
                if (s.Category == RoadCategory.Ebis && s.Speed > 30) s.Speed = 30;   // strada urbana ciclabile: 30 km/h
            });
            SectionSpeedBox.SelectionChanged += (_, _) => Changed(s => s.Speed = SectionCheck.Speeds[Math.Max(0, SectionSpeedBox.SelectedIndex)]);
            SectionOneWayCheck.IsCheckedChanged += (_, _) => Changed(s => s.OneWay = SectionOneWayCheck.IsChecked == true);
            SectionBusCheck.IsCheckedChanged += (_, _) => Changed(s => s.Bus = SectionBusCheck.IsChecked == true);
            SectionZtlCheck.IsCheckedChanged += (_, _) => Changed(s => s.Ztl = SectionZtlCheck.IsChecked == true);
        }
        _secRoadLock = true;
        SectionCatBox.SelectedIndex = Array.IndexOf(Enum.GetValues<RoadCategory>(), sec.Category);
        int si = Array.IndexOf(SectionCheck.Speeds, sec.Speed);
        SectionSpeedBox.SelectedIndex = si >= 0 ? si : Array.IndexOf(SectionCheck.Speeds, 50);
        SectionOneWayCheck.IsChecked = sec.OneWay; SectionBusCheck.IsChecked = sec.Bus; SectionZtlCheck.IsChecked = sec.Ztl;
        _secRoadLock = false;
        SectionRoadNote.IsVisible = sec.Road != null;
        SectionRoadNote.Text = sec.Road is { } road ? $"Dalla strada «{road.Name}»: se le cambi qui, cambiano per tutta la strada." : "";

        var sig = sec.Id + "|" + string.Join(";", sec.Issues.Select(i => i.Alarm + i.Text));
        if (sig == _secIssuesSig) return;
        _secIssuesSig = sig;
        SectionIssues.Children.Clear();
        if (sec.Issues.Count == 0)
        {
            SectionIssues.Children.Add(new TextBlock { Text = "✓ Larghezze a norma", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = (IBrush)this.FindResource("OkBrush")! });
            return;
        }
        foreach (var i in sec.Issues.OrderByDescending(i => i.Alarm))
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
            g.Children.Add(new TextBlock { Text = i.Alarm ? "⚠" : "ℹ", FontSize = 13, Foreground = (IBrush)this.FindResource(i.Alarm ? "ErrorBrush" : "WarnBrush")! });
            var t = new TextBlock { Text = i.Text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource(i.Alarm ? "TextPrimary" : "TextSecondary")! };
            Grid.SetColumn(t, 1); g.Children.Add(t);
            SectionIssues.Children.Add(g);
        }
    }

    /// <summary>Immagine PNG della sezione su fondo bianco: titolo, disegno (con pedoni, ciclisti e auto) e legenda con le misure e la somma.</summary>
    async Task SaveSectionPng()
    {
        if (_ed.ShownSection is not { } sec || SectionDrawing.Result is not { } r) return;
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
        root.Children.Add(new TextBlock { Text = SectionCheck.Describe(sec), FontSize = 16, Foreground = grey, Margin = new Avalonia.Thickness(0, -8, 0, 0) });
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
        // esito della verifica delle larghezze
        var red = new SolidColorBrush(Color.Parse("#FFD32F2F"));
        if (sec.Issues.Count == 0) root.Children.Add(new TextBlock { Text = "✓ Larghezze a norma", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#FF2E7D32")) });
        foreach (var i in sec.Issues.OrderByDescending(i => i.Alarm))
            root.Children.Add(new TextBlock { Text = (i.Alarm ? "⚠ " : "ℹ ") + i.Text, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = i.Alarm ? red : grey });
        var page = new Border { Background = Brushes.White, Padding = new Avalonia.Thickness(32), Child = root };
        page.Measure(new Avalonia.Size(W + 64, double.PositiveInfinity));
        page.Arrange(new Avalonia.Rect(page.DesiredSize));
        return (page, page.DesiredSize);
    }
}
