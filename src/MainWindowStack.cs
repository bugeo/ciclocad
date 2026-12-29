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
        StackSplitBtn.Click += (_, _) => { if (_ed.Selected is { IsStack: true } st) _ed.SplitStack(st); Map.Focus(); };
        OptimizeStackMenu.Click += async (_, _) => await ShowOptimize();
        StackOptionalCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedOptional(StackOptionalCheck.IsChecked == true); };
        StackCushionCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedCushion(StackCushionCheck.IsChecked == true); };
        StackStraightCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedStraight(StackStraightCheck.IsChecked == true); };
        foreach (var b in new[] { StackStartBox, StackEndBox })
        {
            b.LostFocus += (_, _) => ApplyEnds();
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyEnds(); e.Handled = true; } };
        }
        MinCheckBox.LostFocus += (_, _) => ApplyMinWidth();
        MinCheckBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyMinWidth(); e.Handled = true; } };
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

    void ApplyMinWidth()
    {
        if (_updating || _ed.Selected is not { HasMinWidth: true }) return;
        if (ReadNum(MinCheckBox.Text, out var w) && w is null or >= 0 and <= 100) _ed.SetSelectedMinWidth(w);
        UpdatePanels();
    }

    /// <summary>Tracciato irregolare: la larghezza minima e se è rispettata.</summary>
    void UpdateMinWidth(Element s)
    {
        MinCheckPanel.IsVisible = s.HasMinWidth;
        if (!s.HasMinWidth) return;
        if (!MinCheckBox.IsFocused) MinCheckBox.Text = NumText(s.MinWidthSet);
        MinCheckBox.PlaceholderText = _ed.Project.TypeMinWidth(s) is { } t ? t.ToString("0.00", It) : "nessuna";
        var c = _ed.Project.CheckWidth(s);
        MinCheckText.IsVisible = s.Error == null;
        MinCheckText.Text = c == null ? "Nessun minimo da controllare."
            : c.Ok ? $"✓ Rispettata: nel punto più stretto è {M(c.Narrowest)}."
            : $"⚠ Non rispettata: scende a {M(c.Narrowest)}" + (c.BadLength >= 0.05 ? $", sotto il minimo per {M(c.BadLength)}." : ".");
        MinCheckText.Foreground = c == null ? (IBrush)this.FindResource("TextSecondary")! : c.Ok ? Brushes.SeaGreen : (IBrush)this.FindResource("ErrorBrush")!;
    }

    void ApplyEnds()
    {
        if (_updating || _ed.Selected is not { InStack: true }) return;
        if (ReadNum(StackStartBox.Text, out var a) && ReadNum(StackEndBox.Text, out var b) && a is null or >= 0.05 and <= 200 && b is null or >= 0.05 and <= 200) _ed.SetSelectedEnds(a, b);
        UpdatePanels();
    }

    /// <summary>Che cosa è riuscito a fare un elemento «dritto».</summary>
    static string StraightText(int bends) => bends == 0 ? "Dritto da un capo all'altro." : bends > 0 ? $"Dritto a tratti, con {bends} pieg{(bends == 1 ? "a" : "he")}: una linea sola non ci sta."
        : "Non può restare dritto: segue i vicini. Serve spazio che si adatti su tutti e due i lati (per esempio due cuscinetti).";

    void UpdateStackPanels(Element s)
    {
        UpdateMinWidth(s);
        StackItemPanel.IsVisible = s.InStack; StackPanelInfo.IsVisible = s.IsStack;
        if (s.InStack)
        {
            if (!DeltaMinusBox.IsFocused) DeltaMinusBox.Text = NumText(s.DeltaMinus);
            if (!DeltaPlusBox.IsFocused) DeltaPlusBox.Text = NumText(s.DeltaPlus);
            if (!StackStartBox.IsFocused) StackStartBox.Text = NumText(s.WidthStart);
            if (!StackEndBox.IsFocused) StackEndBox.Text = NumText(s.WidthEnd);
            StackStraightCheck.IsChecked = s.Straight;
            bool opt = _ed.CurrentStack is { Optimized: true };
            StackOptionalCheck.IsChecked = s.Optional; StackCushionCheck.IsChecked = s.Cushion;
            var am = s.AllMetrics; double min = _ed.Project.StackMin(s);
            DeltaMinusBox.PlaceholderText = $"min {min.ToString("0.00", It)}";
            StackItemWarn.IsVisible = s.Error == null && StackCalc.Below(am.WMin, min);
            StackItemWarn.Text = $"⚠ Scende a {M(am.WMin)}: il minimo per questo tipo è {M(min)}.";
            double full = _ed.CurrentStack?.Stack?.Length ?? 0;
            StackItemInfo.Text = opt ? s.Error != null ? "" : (am.WMax - am.WMin < 0.005 ? $"Larghezza effettiva: {M(am.WMax)}." : $"Larghezza effettiva: da {M(am.WMin)} a {M(am.WMax)}.") + (s.Cushion ? " Riempie lo spazio lasciato dagli altri." : "") + (s.StackPresent < full - 0.01 ? $" Presente per {M(s.StackPresent)} su {M(full)}: altrove non c'è spazio." : "") + (s.Straight && s.Error == null ? " " + StraightText(s.StackBends) : "") : "Lo stack non è ancora ottimizzato: l'elemento ha la larghezza indicata."
                + (s.Straight || s.WidthStart != null || s.WidthEnd != null ? " Larghezze di inizio e fine e «Dritto» valgono dopo aver premuto «Ottimizza»." : "");
        }
        if (s.IsStack)
        {
            int n = StackCalc.Items(_ed.Project, s).Count;
            StackInfo.Text = (s.Stack is { } l ? $"Largo da {M(l.WMin)} a {M(l.WMax)} · " : "") + (n == 0 ? "vuoto: premi un «+» su uno dei bordi per aggiungere un elemento."
                : $"{n} element{(n == 1 ? "o" : "i")} · {(s.Optimized ? "ottimizzato" : "da ottimizzare")}. Con i «+» ne aggiungi altri; doppio clic su un bordo viola per modificarne le linee.");
            StackWarn.Text = Editor.StackProblem(s) ?? ""; StackWarn.IsVisible = StackWarn.Text.Length > 0;
            StackSplitBtn.IsEnabled = n > 0 && s.Error == null;
        }
    }

    /// <summary>Lo stack da ottimizzare: quello su cui si lavora, o l'unico del progetto con degli elementi.</summary>
    Element? StackToOptimize()
    {
        bool Full(Element e) => e.IsStack && _ed.Project.Elements.Any(x => x.StackId == e.Id);
        if (_ed.CurrentStack is { } c) return c;   // anche vuoto: gli elementi si aggiungono nel popup
        var all = _ed.Project.Shown.Where(Full).Take(2).ToList();
        return all.Count == 1 ? all[0] : null;
    }

    async Task ShowOptimize()
    {
        if (_ed.Mode != Mode.Idle) return;
        if (StackToOptimize() is not { } st) { _ed.Message = "Seleziona sulla mappa lo stack da ottimizzare."; _ed.NotifyAll(); return; }
        if (st.Stack is not { } lay) { _ed.Message = $"{st.Name} ha un errore: correggi prima il suo tracciato."; _ed.NotifyAll(); return; }
        await BuildOptimizeDialog(st, lay).ShowDialog(this);
        Map.Focus();
    }

    /// <summary>Una riga del popup «Ottimizza»: un elemento dello stack o uno nuovo, non ancora creato.</summary>
    sealed class OptRow
    {
        public Element? E; public ElementType T; public string Name = "";
        public TextBox W = null!, Minus = null!, Plus = null!;
        /// <summary>Larghezza variabile: solo così i delta si possono scrivere. Costante = delta 0 e 0.</summary>
        public bool Var; public Action<bool> SetVar = null!; public Control Mode = null!;
        public CheckBox Opt = null!, Cus = null!, Str = null!;
        public double Min(IReadOnlyDictionary<ElementType, double> mins) => Project.StackMin(mins, T, E?.IsOneWay ?? false);
        public TextBlock Res = null!;
        public Control Title = null!; public Border Grip = null!; public Button Del = null!;
        public IEnumerable<Control> Cells => new Control[] { Grip, Title, W, Mode, Minus, Plus, Opt, Cus, Str, Res, Del };
    }

    static readonly IBrush Amber = Brush.Parse("#E0A030");

    /// <summary>
    /// Popup «Ottimizza»: lo schema dello stack e una riga per elemento, da sinistra a destra, con il risultato aggiornato mentre si
    /// scrive. Con i «+», il cestino e la maniglia si cambia anche il contenuto. Tutto vale solo quando si conferma, in un passo solo.
    /// </summary>
    internal Window BuildOptimizeDialog(Element st, StackLayout lay)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        PathIcon Icon(string k, double s) => new() { Data = (Avalonia.Media.Geometry)this.FindResource(k)!, Width = s, Height = s };
        const double Wide = 1120;
        var mins = new Dictionary<ElementType, double>(_ed.Project.StackMins);
        var kids = StackCalc.Items(_ed.Project, st);
        var dlg = new Window { Title = "Ottimizza stack", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var rows = new List<OptRow>(); var gaps = new List<Border>();
        (OptRow row, int at)? removed = null; int dragFrom = -1, dragTo = -1;
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("28,214,86,164,78,78,68,76,54,160,34"), ColumnSpacing = 8, RowSpacing = 2 };
        var strip = new Grid { Height = 46, ClipToBounds = true };
        var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = Wide, HorizontalAlignment = HorizontalAlignment.Left };
        var warn = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = Wide, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Amber, IsVisible = false };
        var go = new Button { Content = "Ottimizza", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        go.Classes.Add("primary");
        var back = new Button { Content = "Usa le larghezze indicate", IsVisible = st.Optimized, HorizontalAlignment = HorizontalAlignment.Left };
        var putBack = new Button { IsVisible = false, VerticalAlignment = VerticalAlignment.Center }; putBack.Classes.Add("link");
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        var page = new StackPanel { Spacing = 14 };
        var pickPage = new StackPanel { Spacing = 10, Width = Wide, IsVisible = false };

        List<Editor.StackRow>? Read()
        {
            var res = new List<Editor.StackRow>(); bool ok = true;
            foreach (var q in rows)
            {
                bool a = ReadNum(q.W.Text, out var vw) && vw is >= 0.05 and <= 200, b = ReadNum(q.Minus.Text, out var vm), c = ReadNum(q.Plus.Text, out var vp);
                if (!q.Var) { b = c = true; vm = vp = 0; }
                foreach (var (box, good) in new[] { (q.W, a), (q.Minus, b), (q.Plus, c) })
                {
                    box.Classes.Set("bad", !good);
                    if (good) box.ClearValue(TextBox.ForegroundProperty); else box.Foreground = Brushes.IndianRed;
                }
                ok &= a && b && c;
                if (ok) res.Add(new(q.E?.Id ?? 0, q.T, vw!.Value, vm is { } m ? Math.Abs(m) : null, vp is { } z ? Math.Abs(z) : null, q.Opt.IsChecked == true, q.Cus.IsChecked == true, q.Var ? q.E?.WidthStart : null, q.Var ? q.E?.WidthEnd : null, q.Str.IsChecked == true));   // «-0,5» nel delta − vale 0,5
            }
            return ok ? res : null;
        }

        void Refresh()
        {
            foreach (var q in rows) q.Minus.PlaceholderText = !q.Var ? "0" : $"min {q.Min(mins).ToString("0.00", It)}";
            var v = Read(); go.IsEnabled = back.IsEnabled = v != null; warn.IsVisible = false;
            if (v == null) { msg.Text = "Controlla i numeri in rosso."; msg.Foreground = Brushes.IndianRed; return; }
            strip.ColumnDefinitions.Clear(); strip.Children.Clear();
            if (rows.Count == 0)
            {
                go.IsEnabled = kids.Count > 0;   // confermando si svuota lo stack
                msg.Text = "Lo stack è vuoto: premi «+» per aggiungere un elemento."; msg.Foreground = Res("TextSecondary"); return;
            }
            var plan = StackCalc.Plan(lay, v.Select((x, i) => StackItem.Of(x.W, x.Minus, x.Plus, x.Opt, rows[i].Min(mins), x.Cushion, x.Start, x.End, x.Straight)).ToList(), true);
            double miss = -plan.Gap.Append(0).Min(), exc = plan.Gap.Append(0).Max();
            for (int i = 0; i < rows.Count; i++)
            {
                var (mn, mx, len) = plan.Range[i]; bool part = len < lay.Length - 0.01;
                rows[i].Res.Text = len <= 0 ? "mai: non c'è spazio" : (mx - mn < 0.01 ? M(mx) : $"{mn.ToString("0.00", It)} – {M(mx)}")
                    + (v[i].Cushion ? "\nirregolare" : plan.Changes(i, v[i].W) is > 0 and var nv ? $"\n{nv} variator{(nv == 1 ? "e" : "i")}" : "")
                    + (v[i].Straight && len > 0 ? "\n" + (plan.Bends[i] switch { 0 => "dritto", < 0 => "non può stare dritto", 1 => "dritto con 1 piega", var nb => $"dritto con {nb} pieghe" }) : "")
                    + (v[i].Start is { } ws ? $"\nall'inizio {M(ws)}" : "") + (v[i].End is { } we ? $"\nalla fine {M(we)}" : "")   // indicate nel riquadro dell'elemento
                    + (part ? $"\nper {len.ToString("0.0", It)} m su {lay.Length.ToString("0.0", It)}" : "");
                strip.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0.05, (mn + mx) / 2), GridUnitType.Star));
                var cell = new Border { Background = Brush.Parse(MapCanvas.Hex(rows[i].T)), BorderBrush = Brushes.White, BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0), ClipToBounds = true,
                    Child = new TextBlock { Text = ((mn + mx) / 2).ToString("0.0", It), Foreground = Brushes.Black, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                if (part) cell.Opacity = len <= 0 ? 0.25 : 0.6;   // non c'è dappertutto
                ToolTip.SetTip(cell, rows[i].Name);
                Grid.SetColumn(cell, i); strip.Children.Add(cell);
            }
            // sotto il minimo del tipo si scende solo se lo dicono la larghezza o il delta − scritti: si fa, ma si avvisa
            var low = Enumerable.Range(0, rows.Count).Where(i => StackCalc.Below(plan.Range[i].min, rows[i].Min(mins))).ToList();
            for (int i = 0; i < rows.Count; i++) if (low.Contains(i)) rows[i].Res.Foreground = Amber; else rows[i].Res.ClearValue(TextBlock.ForegroundProperty);
            warn.IsVisible = low.Count > 0;
            warn.Text = "⚠ Sotto il minimo del tipo: " + string.Join(", ", low.Select(i => $"{rows[i].Name} {M(plan.Range[i].min)} (minimo {M(rows[i].Min(mins))})")) + ".";
            bool bad = miss > 0.005 || exc > 0.005;
            msg.Foreground = bad ? Brushes.IndianRed : Brushes.SeaGreen;
            int nCut = plan.Range.Count(q => q.len < lay.Length - 0.01);
            msg.Text = !bad ? "✓ Gli elementi riempiono tutto lo stack rispettando minimi e delta" + (nCut > 0 ? ", con gli opzionali soppressi dove non c'è spazio." : ".")
                : "✕ Minimi e delta non bastano dappertutto: " + string.Join(" e ", new[] { miss > 0.005 ? $"in alcuni punti mancano fino a {M(miss)}" : null, exc > 0.005 ? $"in alcuni punti avanzano fino a {M(exc)}" : null }.Where(x => x != null))
                  + ". I limiti restano rispettati e quei tratti saranno evidenziati sulla mappa." + (exc > 0.005 && v.Any(x => x.Cushion) ? " " + Editor.CushionHint : "")
                  + (rows.All(q => !q.Var) ? " Tutti gli elementi hanno larghezza costante: rendine variabile almeno uno." : "");
        }

        // ── righe ──
        void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); table.Children.Add(c); }
        void Rebuild()
        {
            table.Children.Clear(); table.RowDefinitions.Clear(); gaps.Clear();
            for (int i = 0; i < 2 + 2 * rows.Count; i++) table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            string[] heads = { "Elemento (da sinistra a destra)", "Larghezza", "Costante o variabile", "Delta −", "Delta +", "Opzionale", "Cuscinetto", "Dritto", "Risultato" };
            for (int i = 0; i < heads.Length; i++)
                Put(new TextBlock { Text = heads[i], Foreground = Res("TextSecondary"), FontSize = 12, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center }, 0, i + 1);
            for (int g = 0; g <= rows.Count; g++)
            {
                int at = g;
                var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = Res("TextSecondary"), Opacity = 0.2, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                gaps.Add(line); Put(line, 1 + 2 * g, 1); Grid.SetColumnSpan(line, 10);
                var add = new Button { Content = new PathIcon { Data = Avalonia.Media.Geometry.Parse("M19,13H13V19H11V13H5V11H11V5H13V11H19V13Z"), Width = 13, Height = 13, Foreground = Brushes.White },
                    Tag = "add", Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                add.Classes.Add("primary");
                ToolTip.SetTip(add, rows.Count == 0 ? "Aggiungi un elemento" : g == 0 ? "Aggiungi un elemento sul bordo sinistro" : g == rows.Count ? "Aggiungi un elemento sul bordo destro" : $"Aggiungi un elemento tra «{rows[g - 1].Name}» e «{rows[g].Name}»");
                add.Click += (_, _) => Pick(at);
                Put(add, 1 + 2 * g, 0);
                if (g < rows.Count) { int c = 0; foreach (var x in rows[g].Cells) Put(x, 2 + 2 * g, c++); }
            }
            putBack.IsVisible = removed != null; putBack.Content = $"Rimetti «{removed?.row.Name}»";
            Refresh();
        }
        void Move(int from, int gap)
        {
            if (gap == from || gap == from + 1 || gap < 0 || gap > rows.Count) return;
            var q = rows[from]; rows.RemoveAt(from); rows.Insert(gap > from ? gap - 1 : gap, q); Rebuild();
        }
        void ShowDrop(int gap)
        {
            dragTo = gap;
            for (int g = 0; g < gaps.Count; g++)
            {
                bool on = g == gap && dragFrom >= 0 && gap != dragFrom && gap != dragFrom + 1;
                gaps[g].Background = on ? Res("AccentBrush") : Res("TextSecondary"); gaps[g].Opacity = on ? 1 : 0.2; gaps[g].Height = on ? 4 : 2;
            }
        }
        void EndDrag(bool drop)
        {
            if (dragFrom < 0) return;
            int f = dragFrom, t = dragTo;
            foreach (var c in rows[f].Cells) c.Opacity = 1;
            ShowDrop(-1); dragFrom = -1;
            if (drop && t >= 0) Move(f, t);
        }
        OptRow NewRow(Element? e, ElementType t)
        {
            TextBox Box(double? v, string? hint) => new() { Text = NumText(v), PlaceholderText = hint, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            var q = new OptRow { E = e, T = t, Name = e?.Name ?? Element.TypeLabel(t) + " (nuovo)" };
            q.W = Box(e?.Width ?? Element.DefaultWidth(t), null); q.Minus = Box(e?.DeltaMinus, "libero"); q.Plus = Box(e?.DeltaPlus, "libero");
            Button Half(string text, string tag, string tip, CornerRadius r)
            {
                var b = new Button { Content = text, Tag = tag, Width = 82, MinWidth = 0, Padding = new Thickness(0, 7), FontSize = 12.5, CornerRadius = r, HorizontalContentAlignment = HorizontalAlignment.Center };
                ToolTip.SetTip(b, tip); return b;
            }
            var fix = Half("Costante", "fix", "La larghezza resta quella indicata in ogni punto: i delta sono bloccati", new CornerRadius(4, 0, 0, 4));
            var vary = Half("Variabile", "var", "La larghezza si adatta allo spazio, entro i delta", new CornerRadius(0, 4, 4, 0));
            q.Mode = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { fix, vary } };
            string? keepMinus = null, keepPlus = null;   // i delta scritti tornano se l'elemento ridiventa variabile
            q.SetVar = on =>
            {
                if (!on && q.Var) { keepMinus = q.Minus.Text; keepPlus = q.Plus.Text; }
                bool back = on && !q.Var;
                q.Var = on;
                fix.Classes.Set("primary", !on); vary.Classes.Set("primary", on);
                q.Minus.IsEnabled = q.Plus.IsEnabled = on; q.Plus.PlaceholderText = on ? "libero" : "0";
                if (!on) { q.Minus.Text = q.Plus.Text = ""; if (q.Cus != null) q.Cus.IsChecked = false; }
                else if (back) { q.Minus.Text = keepMinus; q.Plus.Text = keepPlus; }
            };
            fix.Click += (_, _) => { q.SetVar(false); Refresh(); }; vary.Click += (_, _) => { q.SetVar(true); Refresh(); };
            q.Opt = new CheckBox { IsChecked = e?.Optional ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Opt, "Dove non c'è spazio per tutti, questo elemento viene soppresso (solo in quel tratto)");
            q.Cus = new CheckBox { IsChecked = e?.Cushion ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Cus, "Tracciato irregolare che riempie lo spazio tra i vicini. Gli altri restano regolari e, dove non basta, si stringono con pochi variatori di sezione. Se sono più di uno, si dividono lo spazio in proporzione alle larghezze indicate");
            q.Str = new CheckBox { IsChecked = e?.Straight ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Str, "Resta una linea sola da un capo all'altro dello stack, senza seguire le irregolarità dei bordi: si adattano gli altri, prima i cuscinetti. Dove lo spazio non lo permette fa meno pieghe possibile");
            // costante = delta 0 e 0, senza altro che la cambi; un cuscinetto è sempre variabile
            q.Var = true; q.SetVar(e is not { DeltaMinus: 0, DeltaPlus: 0, Cushion: false, WidthStart: null, WidthEnd: null });
            if (!q.Var) keepMinus = keepPlus = null;   // era costante: da variabile parte con i delta liberi
            // un cuscinetto non può essere anche opzionale, dritto o costante
            q.Cus.IsCheckedChanged += (_, _) => { if (q.Cus.IsChecked == true) { q.Opt.IsChecked = q.Str.IsChecked = false; if (!q.Var) q.SetVar(true); } };
            q.Str.IsCheckedChanged += (_, _) => { if (q.Str.IsChecked == true) q.Cus.IsChecked = false; Refresh(); };
            q.Opt.IsCheckedChanged += (_, _) => { if (q.Opt.IsChecked == true) q.Cus.IsChecked = false; };
            q.Res = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontWeight = FontWeight.SemiBold };
            q.Title = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Brush.Parse(MapCanvas.Hex(t)), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = q.Name, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 204, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            };
            ToolTip.SetTip(q.Title, q.Name);

            // maniglia: si trascina la riga, o con la maniglia attiva si usano le frecce
            q.Grip = new Border { Background = Brushes.Transparent, Focusable = true, Cursor = new Cursor(StandardCursorType.SizeNorthSouth), Padding = new Thickness(5, 8), CornerRadius = new CornerRadius(4), Child = Icon("IconGrip", 16) };
            ToolTip.SetTip(q.Grip, "Trascina per spostare l'elemento");
            q.Grip.PointerPressed += (_, pe) =>
            {
                if (!pe.GetCurrentPoint(q.Grip).Properties.IsLeftButtonPressed) return;
                pe.Pointer.Capture(q.Grip); q.Grip.Focus(); dragFrom = rows.IndexOf(q); dragTo = -1;
                foreach (var c in q.Cells) c.Opacity = 0.45;
                pe.Handled = true;
            };
            q.Grip.PointerMoved += (_, pe) =>
            {
                if (dragFrom < 0) return;
                double y = pe.GetPosition(table).Y;
                int gap = rows.Count(r => r.W.Bounds.Center.Y < y);
                ShowDrop(gap); gaps[gap].BringIntoView();
            };
            q.Grip.PointerReleased += (_, pe) => { EndDrag(true); pe.Pointer.Capture(null); };
            q.Grip.PointerCaptureLost += (_, _) => EndDrag(false);
            q.Grip.KeyDown += (_, ke) =>
            {
                if (dragFrom >= 0 || ke.Key is not (Key.Up or Key.Down)) return;
                int i = rows.IndexOf(q); Move(i, ke.Key == Key.Up ? i - 1 : i + 2); q.Grip.Focus(); ke.Handled = true;
            };

            var dep = e == null ? null : _ed.StackItemBlocker(e);
            q.Del = new Button { Content = Icon("IconTrash", 16), Tag = "del", Padding = new Thickness(7), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsEnabled = dep == null };
            q.Del.Classes.Add("transparent"); ToolTip.SetTip(q.Del, dep ?? $"Togli «{q.Name}»"); ToolTip.SetShowOnDisabled(q.Del, true);
            q.Del.Click += (_, _) => { int i = rows.IndexOf(q); if (i < 0) return; rows.RemoveAt(i); removed = (q, i); Rebuild(); };

            // frecce su e giù: stessa colonna, riga sopra o sotto; entrando in una casella si seleziona tutto
            q.Opt.IsCheckedChanged += (_, _) => Refresh(); q.Cus.IsCheckedChanged += (_, _) => Refresh();
            static TextBox[] Boxes(OptRow o) => new[] { o.W, o.Minus, o.Plus };
            var bx = Boxes(q);
            for (int c = 0; c < bx.Length; c++)
            {
                int ci = c;
                bx[c].TextChanged += (_, _) => Refresh();
                bx[c].GotFocus += (s, _) => ((TextBox)s!).SelectAll();
                bx[c].AddHandler(KeyDownEvent, (_, ke) =>
                {
                    int i = rows.IndexOf(q), to = ke.Key == Key.Down ? i + 1 : ke.Key == Key.Up ? i - 1 : -1;
                    if (to < 0 || to >= rows.Count) return;
                    Boxes(rows[to])[ci].Focus(); ke.Handled = true;
                }, RoutingStrategies.Tunnel);
            }
            return q;
        }

        // ── scelta del tipo: lo stesso elenco dei «+» sulla mappa, al posto della tabella ──
        void ShowPick(bool on) { page.IsVisible = !on; pickPage.IsVisible = on; go.IsDefault = cancel.IsCancel = !on; }
        void Pick(int at)
        {
            var list = new StackPanel();
            RenderTypeGroups(list, ElementGroups.Select(g => (g.title, g.types.Where(Editor.StackTypeOk)
                .Select(t => (Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill, (Action)(() =>
                {
                    var q = NewRow(null, t); rows.Insert(Math.Min(at, rows.Count), q); ShowPick(false); Rebuild(); q.W.Focus();
                }))).ToList())).ToList(), null);
            var no = new Button { Content = "Indietro", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            no.Click += (_, _) => ShowPick(false);
            pickPage.Children.Clear();
            pickPage.Children.Add(new TextBlock { Text = $"Aggiungi a «{st.Name}»: che elemento?", FontSize = 16, FontWeight = FontWeight.SemiBold });
            pickPage.Children.Add(new ScrollViewer { MaxHeight = 600, Content = list }); pickPage.Children.Add(no);
            ShowPick(true);
        }
        // ── minimi per tipo ──
        void EditMins()
        {
            var types = ElementGroups.SelectMany(g => g.types).Where(Editor.StackTypeOk).Distinct().ToList();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("230,96,*"), ColumnSpacing = 12, RowSpacing = 6 };
            var boxes = new List<TextBox>();
            for (int i = 0; i < types.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var t = types[i]; double def = Project.DefaultStackMin(t);
                var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = {
                    new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Brush.Parse(MapCanvas.Hex(t)), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = Element.TypeLabel(t), VerticalAlignment = VerticalAlignment.Center } } };
                var box = new TextBox { Text = NumText(mins.TryGetValue(t, out var mv) ? mv : def), HorizontalContentAlignment = HorizontalAlignment.Center, MinWidth = 0 };
                var note = new TextBlock { Text = $"predefinito {M(def)}" + (t == ElementType.Carreggiata ? "; a senso unico vale il minimo della corsia" : ""), Foreground = Res("TextSecondary"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                foreach (var (c, col) in new (Control, int)[] { (name, 0), (box, 1), (note, 2) }) { Grid.SetRow(c, i); Grid.SetColumn(c, col); grid.Children.Add(c); }
                boxes.Add(box);
            }
            var no = new Button { Content = "Indietro", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
            no.Click += (_, _) => ShowPick(false);
            var done = new Button { Content = "Usa questi minimi", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center }; done.Classes.Add("primary");
            done.Click += (_, _) =>
            {
                var vals = boxes.Select(b => ReadNum(b.Text, out var x) && x is >= 0.05 and <= 50 ? x : null).ToList();
                for (int i = 0; i < boxes.Count; i++) if (vals[i] != null) boxes[i].ClearValue(TextBox.ForegroundProperty); else boxes[i].Foreground = Brushes.IndianRed;
                if (vals.Any(x => x == null)) return;
                mins.Clear();
                for (int i = 0; i < types.Count; i++) if (Math.Abs(vals[i]!.Value - Project.DefaultStackMin(types[i])) > 1e-6) mins[types[i]] = vals[i]!.Value;
                ShowPick(false); Refresh();
            };
            var reset = new Button { Content = "Rimetti i predefiniti", HorizontalAlignment = HorizontalAlignment.Left };
            reset.Click += (_, _) => { for (int i = 0; i < types.Count; i++) boxes[i].Text = NumText(Project.DefaultStackMin(types[i])); };
            var bar = new DockPanel(); var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { no, done } };
            DockPanel.SetDock(r, Dock.Right); bar.Children.Add(r); bar.Children.Add(reset);
            pickPage.Children.Clear();
            pickPage.Children.Add(new TextBlock { Text = "Larghezze minime per tipo (m)", FontSize = 16, FontWeight = FontWeight.SemiBold });
            pickPage.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("TextSecondary"), FontSize = 12,
                Text = "Con il delta − vuoto un elemento non si stringe oltre il minimo del suo tipo. Valgono per tutti gli stack di questo progetto. I predefiniti sono indicativi: controllali con la norma che si applica alla tua strada." });
            pickPage.Children.Add(new ScrollViewer { MaxHeight = 560, Content = grid }); pickPage.Children.Add(bar);
            ShowPick(true);
        }
        var minBtn = new Button { Content = "Minimi per tipo…", VerticalAlignment = VerticalAlignment.Center }; minBtn.Classes.Add("link");
        minBtn.Click += (_, _) => EditMins();

        dlg.AddHandler(KeyDownEvent, (_, ke) =>
        {
            if (ke.Key != Key.Escape) return;
            if (dragFrom >= 0) { EndDrag(false); ke.Handled = true; }
            else if (pickPage.IsVisible) { ShowPick(false); ke.Handled = true; }
        }, RoutingStrategies.Tunnel);

        putBack.Click += (_, _) => { if (removed is { } r) { removed = null; rows.Insert(Math.Min(r.at, rows.Count), r.row); Rebuild(); } };
        go.Click += (_, _) => { if (Read() is { } v) { _ed.ApplyStackRows(st, v, true, mins); dlg.Close(); } };
        ToolTip.SetTip(back, "Toglie l'ottimizzazione: ogni elemento torna alla larghezza indicata, a partire dal suo bordo");
        back.Click += (_, _) => { if (Read() is { } v) { _ed.ApplyStackRows(st, v, false, mins); dlg.Close(); } };
        cancel.Click += (_, _) => dlg.Close();
        var foot = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, go } };
        DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right);
        foot.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { back, minBtn, putBack } });
        page.Children.Add(new TextBlock { Text = $"Ottimizza «{st.Name}»", FontSize = 16, FontWeight = FontWeight.SemiBold });
        page.Children.Add(new TextBlock { Text = (lay.WMax - lay.WMin < 0.01 ? $"Largo {M(lay.WMax)}" : $"Largo da {M(lay.WMin)} a {M(lay.WMax)}") + $", lungo {M(lay.Length)}. Misure in metri.", Foreground = Res("TextSecondary") });
        page.Children.Add(strip);
        page.Children.Add(new ScrollViewer { MaxHeight = 480, Content = table });
        page.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = Wide, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Res("TextSecondary"), FontSize = 12,
            Text = "Costante = la larghezza indicata in ogni punto. Variabile = si adatta allo spazio, entro i delta.\nDelta − vuoto = si stringe fino al minimo del tipo. Delta + vuoto = si allarga quanto serve. 0 = in quella direzione non cambia.\nOpzionale = sparisce nei tratti in cui gli altri dovrebbero scendere sotto il minimo del loro tipo. Solo dopo valgono i delta − che vanno sotto il minimo.\nCuscinetto = riempie lo spazio tra gli altri (più cuscinetti se lo dividono in proporzione alle larghezze): gli altri restano alla larghezza indicata finché basta, poi cambiano con pochi variatori.\nDritto = una linea sola da un capo all'altro: si adattano gli altri, prima i cuscinetti." });
        page.Children.Add(msg); page.Children.Add(warn); page.Children.Add(foot);
        dlg.Content = new Border { Padding = new Thickness(24, 20), Child = new Panel { Children = { page, pickPage } } };
        foreach (var e in kids) rows.Add(NewRow(e, e.Type));
        Rebuild();
        dlg.Opened += (_, _) => { if (rows.Count > 0) rows[0].W.Focus(); };
        return dlg;
    }
}
