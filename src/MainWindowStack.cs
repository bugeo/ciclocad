using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.Controls;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Stack: scelta degli elementi con i «+», riquadro a destra e popup «Ottimizza».</summary>
public partial class MainWindow
{
    void InitStack()
    {
        Map.StackAddRequested += (side, index) =>
        {
            if (_ed.CurrentStack is not { } st) return;
            OpenTypePicker($"Aggiungi a «{st.Name}»: che elemento?", Editor.StackTypeOk, t => { _ed.AddToStack(st, side, index, t); Map.Focus(); }, null);
        };
        MapOptimizeBtn.Click += async (_, _) => await ShowOptimize();
        StackOptimizeBtn.Click += async (_, _) => await ShowOptimize();
        OptimizeStackMenu.Click += async (_, _) => await ShowOptimize();
        StackOptionalCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedOptional(StackOptionalCheck.IsChecked == true); };
        SelectStackBtn.Click += (_, _) => { if (_ed.CurrentStack is { } st) _ed.Select(st); Map.Focus(); };
        foreach (var b in new[] { DeltaMinusBox, DeltaPlusBox })
        {
            b.LostFocus += (_, _) => ApplyDeltas();
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyDeltas(); e.Handled = true; } };
        }
    }

    /// <summary>Numero scritto con la virgola o con il punto; vuoto = null. false = non è un numero.</summary>
    static bool ReadNum(string? s, out double? v)
    {
        v = null; s = (s ?? "").Trim().Replace("m", "").Trim();
        if (s.Length == 0) return true;
        if (!double.TryParse(s.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) return false;
        v = d; return true;
    }

    static string NumText(double? v) => v is { } d ? d.ToString("0.00", It) : "";

    void ApplyDeltas()
    {
        if (_updating || _ed.Selected is not { InStack: true }) return;
        if (ReadNum(DeltaMinusBox.Text, out var m) && ReadNum(DeltaPlusBox.Text, out var p)) _ed.SetSelectedDeltas(m is { } a ? Math.Abs(a) : null, p is { } b ? Math.Abs(b) : null);
        UpdatePanels();
    }

    void UpdateStackPanels(Element s)
    {
        StackItemPanel.IsVisible = s.InStack; StackPanelInfo.IsVisible = s.IsStack;
        if (s.InStack)
        {
            if (!DeltaMinusBox.IsFocused) DeltaMinusBox.Text = NumText(s.DeltaMinus);
            if (!DeltaPlusBox.IsFocused) DeltaPlusBox.Text = NumText(s.DeltaPlus);
            bool opt = _ed.CurrentStack is { Optimized: true };
            StackOptionalCheck.IsChecked = s.Optional;
            var am = s.AllMetrics; double full = _ed.CurrentStack?.Stack?.Length ?? 0;
            StackItemInfo.Text = opt ? s.Error != null ? "" : $"Larghezza effettiva: da {M(am.WMin)} a {M(am.WMax)}." + (s.StackPresent < full - 0.01 ? $" Presente per {M(s.StackPresent)} su {M(full)}: altrove non c'è spazio." : "") : "Lo stack non è ancora ottimizzato: l'elemento ha la larghezza indicata.";
        }
        if (s.IsStack)
        {
            int n = StackCalc.Items(_ed.Project, s).Count;
            StackInfo.Text = (s.Stack is { } l ? $"Largo da {M(l.WMin)} a {M(l.WMax)} · " : "") + (n == 0 ? "vuoto: premi un «+» su uno dei bordi per aggiungere un elemento."
                : $"{n} element{(n == 1 ? "o" : "i")} · {(s.Optimized ? "ottimizzato" : "da ottimizzare")}. Con i «+» ne aggiungi altri; doppio clic su un bordo viola per modificarne le linee.");
            StackWarn.Text = Editor.StackProblem(s) ?? ""; StackWarn.IsVisible = StackWarn.Text.Length > 0;
            StackOptimizeBtn.IsEnabled = n > 0;
        }
    }

    /// <summary>Lo stack da ottimizzare: quello su cui si lavora, o l'unico del progetto (null se non c'è o è vuoto).</summary>
    Element? StackToOptimize()
    {
        bool Full(Element e) => e.IsStack && _ed.Project.Elements.Any(x => x.StackId == e.Id);
        if (_ed.CurrentStack is { } c) return Full(c) ? c : null;
        var all = _ed.Project.Shown.Where(Full).Take(2).ToList();
        return all.Count == 1 ? all[0] : null;
    }

    async Task ShowOptimize()
    {
        if (_ed.Mode != Mode.Idle) return;
        if (StackToOptimize() is not { } st) { _ed.Message = "Seleziona sulla mappa lo stack da ottimizzare (deve avere almeno un elemento)."; _ed.NotifyAll(); return; }
        if (st.Stack is not { } lay) { _ed.Message = $"{st.Name} ha un errore: correggi prima il suo tracciato."; _ed.NotifyAll(); return; }
        await BuildOptimizeDialog(st, lay).ShowDialog(this);
        Map.Focus();
    }

    /// <summary>Popup «Ottimizza»: lo schema dello stack e una riga per elemento, da sinistra a destra, con il risultato aggiornato mentre si scrive.</summary>
    internal Window BuildOptimizeDialog(Element st, StackLayout lay)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        var kids = StackCalc.Items(_ed.Project, st);
        var dlg = new Window { Title = "Ottimizza stack", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var rows = new List<(Element e, TextBox w, TextBox minus, TextBox plus, CheckBox opt, TextBlock res)>();
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("250,96,96,96,72,150"), ColumnSpacing = 8, RowSpacing = 6 };
        void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); table.Children.Add(c); }
        void Row() => table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Row();
        string[] heads = { "Elemento (da sinistra a destra)", "Larghezza", "Delta −", "Delta +", "Opzionale", "Risultato" };
        for (int i = 0; i < heads.Length; i++)
            Put(new TextBlock { Text = heads[i], Foreground = Res("TextSecondary"), FontSize = 12, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center }, 0, i);
        foreach (var e in kids)
        {
            Row(); int r = table.RowDefinitions.Count - 1;
            Put(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Brush.Parse(MapCanvas.Hex(e.Type)), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = e.Name, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 224, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            }, r, 0);
            TextBox Box(double? v, string? hint) => new() { Text = NumText(v), PlaceholderText = hint, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            var row = (e, w: Box(e.Width, null), minus: Box(e.DeltaMinus, "libero"), plus: Box(e.DeltaPlus, "libero"),
                opt: new CheckBox { IsChecked = e.Optional, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) },
                res: new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontWeight = FontWeight.SemiBold });
            ToolTip.SetTip(row.opt, "Dove non c'è spazio per tutti, questo elemento viene soppresso (solo in quel tratto)");
            Put(row.w, r, 1); Put(row.minus, r, 2); Put(row.plus, r, 3); Put(row.opt, r, 4); Put(row.res, r, 5);
            rows.Add(row);
        }

        var strip = new Grid { Height = 46, ClipToBounds = true };
        var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left };
        var go = new Button { Content = "Ottimizza", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        go.Classes.Add("primary");

        List<(int id, double w, double? minus, double? plus, bool opt)>? Read()
        {
            var res = new List<(int, double, double?, double?, bool)>(); bool ok = true;
            foreach (var (e, w, m, p, o, _) in rows)
            {
                bool a = ReadNum(w.Text, out var vw) && vw is >= 0.05 and <= 200, b = ReadNum(m.Text, out var vm), c = ReadNum(p.Text, out var vp);
                w.Classes.Set("bad", !a); m.Classes.Set("bad", !b); p.Classes.Set("bad", !c);
                foreach (var (box, good) in new[] { (w, a), (m, b), (p, c) }) if (good) box.ClearValue(TextBox.ForegroundProperty); else box.Foreground = Brushes.IndianRed;
                ok &= a && b && c;
                if (ok) res.Add((e.Id, vw!.Value, vm is { } q ? Math.Abs(q) : null, vp is { } z ? Math.Abs(z) : null, o.IsChecked == true));   // «-0,5» nel delta − vale 0,5
            }
            return ok ? res : null;
        }

        void Refresh()
        {
            var v = Read(); go.IsEnabled = v != null;
            if (v == null) { msg.Text = "Controlla i numeri in rosso."; msg.Foreground = Brushes.IndianRed; return; }
            var plan = StackCalc.Plan(lay, v.Select(x => StackItem.Of(x.w, x.minus, x.plus, x.opt)).ToList(), true);
            double miss = -plan.Gap.Append(0).Min(), exc = plan.Gap.Append(0).Max();
            strip.ColumnDefinitions.Clear(); strip.Children.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var (mn, mx, len) = plan.Range[i]; bool part = len < lay.Length - 0.01;
                rows[i].res.Text = len <= 0 ? "mai: non c'è spazio" : (mx - mn < 0.01 ? M(mx) : $"{mn.ToString("0.00", It)} – {M(mx)}")
                    + (part ? $"\nper {len.ToString("0.0", It)} m su {lay.Length.ToString("0.0", It)}" : "");
                strip.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0.05, (mn + mx) / 2), GridUnitType.Star));
                var cell = new Border { Background = Brush.Parse(MapCanvas.Hex(kids[i].Type)), BorderBrush = Brushes.White, BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0), ClipToBounds = true,
                    Child = new TextBlock { Text = ((mn + mx) / 2).ToString("0.0", It), Foreground = Brushes.Black, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                if (part) cell.Opacity = len <= 0 ? 0.25 : 0.6;   // non c'è dappertutto
                ToolTip.SetTip(cell, kids[i].Name);
                Grid.SetColumn(cell, i); strip.Children.Add(cell);
            }
            bool bad = miss > 0.005 || exc > 0.005;
            msg.Foreground = bad ? Brushes.IndianRed : Brushes.SeaGreen;
            int nCut = plan.Range.Count(q => q.len < lay.Length - 0.01);
            msg.Text = !bad ? "✓ Gli elementi riempiono tutto lo stack rispettando i delta" + (nCut > 0 ? ", con gli opzionali soppressi dove non c'è spazio." : ".")
                : "✕ I delta non bastano dappertutto: " + string.Join(" e ", new[] { miss > 0.005 ? $"in alcuni punti mancano fino a {M(miss)}" : null, exc > 0.005 ? $"in alcuni punti avanzano fino a {M(exc)}" : null }.Where(x => x != null))
                  + ". I delta restano rispettati e quei tratti saranno evidenziati sulla mappa.";
        }

        // frecce su e giù: stessa colonna, riga sopra o sotto; entrando in una casella si seleziona tutto
        for (int i = 0; i < rows.Count; i++)
        {
            var bx = new[] { rows[i].w, rows[i].minus, rows[i].plus };
            for (int c = 0; c < 3; c++)
            {
                int ri = i, ci = c;
                if (c == 0) rows[i].opt.IsCheckedChanged += (_, _) => Refresh();
                bx[c].TextChanged += (_, _) => Refresh();
                bx[c].GotFocus += (s, _) => ((TextBox)s!).SelectAll();
                bx[c].AddHandler(KeyDownEvent, (_, ke) =>
                {
                    int to = ke.Key == Key.Down ? ri + 1 : ke.Key == Key.Up ? ri - 1 : -1;
                    if (to < 0 || to >= rows.Count) return;
                    (ci == 0 ? rows[to].w : ci == 1 ? rows[to].minus : rows[to].plus).Focus(); ke.Handled = true;
                }, RoutingStrategies.Tunnel);
            }
        }
        go.Click += (_, _) => { if (Read() is { } v) { _ed.ApplyStack(st, v, true); dlg.Close(); } };
        var back = new Button { Content = "Usa le larghezze indicate", IsVisible = st.Optimized };
        ToolTip.SetTip(back, "Toglie l'ottimizzazione: ogni elemento torna alla larghezza indicata, a partire dal suo bordo");
        back.Click += (_, _) => { if (Read() is { } v) { _ed.ApplyStack(st, v, false); dlg.Close(); } };
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        cancel.Click += (_, _) => dlg.Close();
        var foot = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, go } };
        DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right);
        back.HorizontalAlignment = HorizontalAlignment.Left; foot.Children.Add(back);
        dlg.Content = new Border
        {
            Padding = new Thickness(24, 20),
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = $"Ottimizza «{st.Name}»", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = (lay.WMax - lay.WMin < 0.01 ? $"Largo {M(lay.WMax)}" : $"Largo da {M(lay.WMin)} a {M(lay.WMax)}") + $", lungo {M(lay.Length)}. Misure in metri.", Foreground = Res("TextSecondary") },
                    strip,
                    new ScrollViewer { MaxHeight = 430, Content = table },
                    new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left,
                        Text = "Delta vuoto = può cambiare quanto serve. 0 = in quella direzione non cambia.\nOpzionale = l'elemento sparisce solo nei tratti in cui non stanno tutti alla larghezza indicata, meno il delta − se c'è.", Foreground = Res("TextSecondary"), FontSize = 12 },
                    msg, foot
                }
            }
        };
        Refresh();
        dlg.Opened += (_, _) => rows[0].w.Focus();
        return dlg;
    }
}
