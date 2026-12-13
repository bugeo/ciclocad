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

/// <summary>Finestra principale: gruppi di elementi.</summary>
public partial class MainWindow
{
    /// <summary>
    /// Clic sul gruppo nell'elenco: diventa il gruppo corrente, sulla mappa si vedono solo i bordi dei suoi elementi e la
    /// vista lo inquadra per intero. Un secondo clic lo toglie (tornano i bordi di tutti i gruppi).
    /// </summary>
    public void SelectGroup(ElementGroup g)
    {
        if (_ed.CurrentGroup == g.Id) { _ed.CurrentGroup = 0; _groupSig = ""; UpdateGroups(); Map.InvalidateVisual(); return; }
        _ed.CurrentGroup = g.Id;
        if (!g.Visible) _ed.SetGroupVisible(g, true);
        var pts = _ed.Project.Elements.Where(e => e.Group == g.Id && e.Polygon.Count >= 3).SelectMany(e => e.Polygon).ToList();
        if (pts.Count > 0)
        {
            double right = RightPanel.IsVisible ? RightPanel.Bounds.Width + 24 : 16;
            Map.FitPoints(pts, new Avalonia.Thickness(40, 80, right + 24, 80));
        }
        _groupSig = ""; UpdateGroups(); Map.InvalidateVisual();
    }

    /// <summary>Elenco dei blocchi: occhio (mostra/nascondi), nome modificabile, numero di elementi, nuova versione, elimina.
    /// Clic sulla riga = blocco corrente (i nuovi elementi ci entrano).</summary>
    // trascinamento dei gruppi per cambiarne l'ordine
    readonly List<(ElementGroup g, Border b)> _groupRows = new();
    ElementGroup? _dragGroup;
    bool _dragging;
    double _dragY;
    int _dropAt = -1;

    /// <summary>Posizione d'inserimento (0 = prima della prima riga, n = dopo l'ultima) per un punto dell'elenco.</summary>
    int DropSlot(double y)
    {
        for (int i = 0; i < _groupRows.Count; i++)
        {
            var b = _groupRows[i].b;
            var top = Avalonia.VisualExtensions.TranslatePoint(b, new Avalonia.Point(0, 0), GroupList)?.Y ?? 0;
            if (y < top + b.Bounds.Height / 2) return i;
        }
        return _groupRows.Count;
    }

    /// <summary>Linea colorata dove andrà il gruppo trascinato (-1 = nessuna).</summary>
    void ShowDropSlot(int slot)
    {
        var accent = (IBrush)this.FindResource("AccentBrush")!;
        for (int i = 0; i < _groupRows.Count; i++)
        {
            var b = _groupRows[i].b;
            bool top = slot == i, bottom = slot == _groupRows.Count && i == _groupRows.Count - 1;
            b.BorderBrush = accent;
            b.BorderThickness = new Avalonia.Thickness(0, top ? 2 : 0, 0, bottom ? 2 : 0);
        }
    }

    void UpdateGroups()
    {
        var p = _ed.Project;
        if (_ed.FindGroup(_ed.CurrentGroup) == null) _ed.CurrentGroup = 0;
        var gq = (GroupSearch.Text ?? "").Trim();
        var sig = gq + "§" + _ed.CurrentGroup + "/" + _ed.AssignGroup + "#" + string.Join("|", p.Groups.Select(g => $"{g.Id},{g.Name},{g.Visible},{g.Color},{p.Elements.Count(e => e.Group == g.Id)},{p.Elements.Where(e => e.Group == g.Id).Sum(e => e.StallCount)}"));
        if (sig == _groupSig) return;
        // mentre si scrive il nome non si ricostruisce l'elenco (finita la modifica, _editGroupId torna 0 e si ridisegna subito)
        if (_editGroupId != 0 && GroupList.Children.OfType<Border>().Select(b => b.Child).OfType<Grid>().SelectMany(x => x.Children).OfType<TextBox>().Any(t => t.IsFocused)) return;
        _groupSig = sig;
        GroupList.Children.Clear();
        _groupRows.Clear();
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        Avalonia.Media.Geometry Ico(string k) => (Avalonia.Media.Geometry)this.FindResource(k)!;
        Button IconBtn(string icon, string tip, IBrush fg, Action click)
        {
            var b = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(5, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = Ico(icon), Width = 14, Height = 14, Foreground = fg } };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        TextBox? last = null;
        foreach (var g in p.Groups.Where(x => Match(x.Name, gq)))
        {
            var gg = g;
            bool cur = g.Id == _ed.CurrentGroup;
            // due righe: 1) occhio, colore, nome  2) elementi (E3), posti auto (P10) e comandi
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 2 };
            // maniglia: trascinando la riga in su o in giù si cambia la posizione del gruppo
            var grip = new TextBlock { Text = "⠿", FontSize = 14, Foreground = Res("TextTertiary"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Avalonia.Thickness(4, 0, 6, 0), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth) };
            ToolTip.SetTip(grip, "Trascina in su o in giù per cambiare la posizione del gruppo");
            Grid.SetColumn(grip, 3); row.Children.Add(grip);
            var border = new Border { CornerRadius = new Avalonia.CornerRadius(6), Padding = new Avalonia.Thickness(2, 2, 2, 3), Child = row,
                Background = cur ? Res("SelectedBackground") : Brushes.Transparent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            // clic = seleziona il gruppo; trascinando su o giù si cambia la sua posizione nell'elenco
            border.PointerPressed += (_, e) =>
            {
                if (e.Source is TextBox || (e.Source is Avalonia.Visual sv && (sv is Button || Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(sv) != null))) return;
                if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
                // doppio clic sul nome: modifica del nome
                if (e.ClickCount >= 2 && e.Source is TextBlock { Tag: "groupName" })
                {
                    _editGroupId = gg.Id; _groupSig = "";
                    Avalonia.Threading.Dispatcher.UIThread.Post(UpdateGroups);
                    e.Handled = true; return;
                }
                _dragGroup = gg; _dragging = false; _dragY = e.GetPosition(GroupList).Y;
                e.Pointer.Capture(border);
                e.Handled = true;
            };
            border.PointerMoved += (_, e) =>
            {
                if (_dragGroup != gg) return;
                double y = e.GetPosition(GroupList).Y;
                if (!_dragging && Math.Abs(y - _dragY) < 6) return;
                if (!_dragging) { _dragging = true; border.Opacity = 0.45; GroupList.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth); }
                _dropAt = DropSlot(y);
                ShowDropSlot(_dropAt);
            };
            border.PointerReleased += (_, e) =>
            {
                if (_dragGroup != gg) return;
                bool moved = _dragging;
                _dragGroup = null; _dragging = false;   // prima di rilasciare: il rilascio fa scattare PointerCaptureLost
                e.Pointer.Capture(null);
                border.Opacity = 1; GroupList.Cursor = null;
                ShowDropSlot(-1);
                if (!moved) { SelectGroup(gg); return; }
                // posizione tra le righe visibili (con la ricerca alcune possono mancare) → posizione nell'elenco completo
                var vis = _groupRows.Select(r => r.g).ToList();
                var all = _ed.Project.Groups;
                int target = _dropAt >= vis.Count ? all.IndexOf(vis[^1]) + 1 : all.IndexOf(vis[_dropAt]);
                int from = all.IndexOf(gg);
                if (from < target) target--;
                _ed.MoveGroup(gg, target);
            };
            border.PointerCaptureLost += (_, _) =>
            {
                if (_dragGroup != gg) return;
                _dragGroup = null; _dragging = false; border.Opacity = 1; GroupList.Cursor = null; ShowDropSlot(-1);
            };
            _groupRows.Add((gg, border));
            row.Children.Add(IconBtn(g.Visible ? "IconEye" : "IconEyeOff", g.Visible ? "Nascondi il gruppo" : "Mostra il gruppo",
                g.Visible ? Res("AccentBrush") : Res("TextTertiary"), () => _ed.SetGroupVisible(gg, !gg.Visible)));
            var dot = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(6), Margin = new Avalonia.Thickness(2, 0),
                Background = new SolidColorBrush(Color.Parse(g.Color)), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            ToolTip.SetTip(dot, "Colore del gruppo: il bordo dei suoi elementi sulla mappa");
            Grid.SetColumn(dot, 1); row.Children.Add(dot);
            Control nameCell;
            if (_editGroupId == g.Id)
            {
                var name = new TextBox { Text = g.Name, FontSize = 12, Padding = new Avalonia.Thickness(4, 3), MinHeight = 0, MinWidth = 120,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
                bool done = false;
                void Commit(bool keep)
                {
                    if (done) return; done = true;
                    if (keep && !string.IsNullOrWhiteSpace(name.Text)) _ed.RenameGroup(gg, name.Text!);
                    _editGroupId = 0; _groupSig = ""; UpdateGroups();
                }
                name.LostFocus += (_, _) => Commit(true);
                name.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter) { Commit(true); Map.Focus(); e.Handled = true; }
                    else if (e.Key == Avalonia.Input.Key.Escape) { Commit(false); Map.Focus(); e.Handled = true; }
                };
                nameCell = name;
                last = name;
            }
            else
                nameCell = new TextBlock { Tag = "groupName", Text = g.Name, FontSize = 12.5, Padding = new Avalonia.Thickness(4, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = g.Visible ? Res("TextPrimary") : Res("TextTertiary"),
                    FontWeight = cur ? FontWeight.SemiBold : FontWeight.Medium };
            Grid.SetColumn(nameCell, 2); row.Children.Add(nameCell);

            // seconda riga, allineata sotto il nome
            var line2 = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), ColumnSpacing = 4, Margin = new Avalonia.Thickness(0, 0, 0, 0) };
            Grid.SetRow(line2, 1); Grid.SetColumn(line2, 2); Grid.SetColumnSpan(line2, 2); row.Children.Add(line2);
            Border Badge(string text, string bg, string tip)
            {
                var bd = new Border { CornerRadius = new Avalonia.CornerRadius(4), Padding = new Avalonia.Thickness(5, 1), Background = new SolidColorBrush(Color.Parse(bg)),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(4, 0, 0, 0),
                    Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Res("TextPrimary") } };
                ToolTip.SetTip(bd, tip);
                return bd;
            }
            int nEl = p.Elements.Count(e => e.Group == g.Id);
            line2.Children.Add(Badge($"E{nEl}", "#33808A99", nEl == 1 ? "1 elemento nel gruppo" : $"{nEl} elementi nel gruppo"));
            // posti auto dei parcheggi del gruppo: P1, P10…
            int stalls = p.Elements.Where(e => e.Group == g.Id).Sum(e => e.StallCount);
            if (stalls > 0)
            {
                var park = Badge($"P{stalls}", "#336E9BC9", stalls == 1 ? "1 posto auto nei parcheggi del gruppo" : $"{stalls} posti auto nei parcheggi del gruppo");
                Grid.SetColumn(park, 1); line2.Children.Add(park);
            }
            Button Small(Button b) { b.Padding = new Avalonia.Thickness(4, 2); ((PathIcon)b.Content!).Width = 12; ((PathIcon)b.Content!).Height = 12; return b; }
            var pen = Small(IconBtn("IconPencil", "Rinomina il gruppo", Res("TextSecondary"), () => { _editGroupId = gg.Id; _groupSig = ""; UpdateGroups(); }));
            Grid.SetColumn(pen, 3); line2.Children.Add(pen);
            bool assigning = _ed.AssignGroup == g.Id;
            // «+» attiva soltanto la modifica del gruppo; si esce con «Salva gruppo» in alto (o Esc)
            var add = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new TextBlock { Text = "+", FontSize = 14, FontWeight = FontWeight.Bold }, IsEnabled = !assigning };
            ToolTip.SetTip(add, "Modifica il gruppo: clic sugli elementi della mappa per aggiungerli o toglierli");
            add.Click += (_, _) => { if (_ed.AssignGroup != gg.Id) _ed.ToggleAssign(gg); Map.Focus(); };
            Grid.SetColumn(add, 4); line2.Children.Add(add);
            var dup = Small(IconBtn("IconCopy", "Nuova versione: copia il gruppo e nasconde questo", Res("TextSecondary"), () => _ed.DuplicateGroup(gg)));
            Grid.SetColumn(dup, 5); line2.Children.Add(dup);
            var del = Small(IconBtn("IconTrash", "Elimina il gruppo (gli elementi restano, senza gruppo)", Res("TextTertiary"), () => _ed.DeleteGroup(gg)));
            Grid.SetColumn(del, 6); line2.Children.Add(del);
            // sottile riga di separazione tra un gruppo e l'altro
            if (GroupList.Children.Count > 0)
                GroupList.Children.Add(new Border { Height = 1, Background = Res("CardBorder"), Margin = new Avalonia.Thickness(6, 2) });
            GroupList.Children.Add(border);
        }
        if (last != null)
        {
            var t = last;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { t.Focus(); t.SelectAll(); }, Avalonia.Threading.DispatcherPriority.Background);
        }
    }
}
