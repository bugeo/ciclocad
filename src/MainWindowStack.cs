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
        foreach (var b in new[] { StackMinBox, StackMaxBox })
        {
            b.LostFocus += (_, _) => ApplyLimits();
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyLimits(); e.Handled = true; } };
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

    /// <summary>Il minimo da scrivere nella casella: quello indicato, o quello del tipo se ne ha uno.</summary>
    static string MinText(double w, double? minus, ElementType t, double typeMin, IReadOnlyDictionary<ElementType, double> mins) =>
        minus is { } m ? NumText(Math.Max(StackItem.MinFree, w - m)) : Element.MinWidth(t) != null || mins.ContainsKey(t) ? NumText(typeMin) : "";

    void ApplyLimits()
    {
        if (_updating || _ed.Selected is not { InStack: true } s) return;
        string why = "";
        if (!ReadNum(StackMinBox.Text, out var min) || !ReadNum(StackMaxBox.Text, out var max) || min is < 0 || max is < 0) why = "Min e Max: scrivi una larghezza in metri.";
        else if (StackCalc.Limits(s.Width, min, max, _ed.Project.StackMin(s)) is { } d) _ed.SetSelectedDeltas(d.minus, d.plus);
        else why = $"Min non può superare la larghezza di {s.Name} ({M(s.Width)}) e Max non può essere più piccolo.";
        if (why.Length > 0) { _ed.Message = why; _ed.NotifyAll(); }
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
            if (!StackStartBox.IsFocused) StackStartBox.Text = NumText(s.WidthStart);
            if (!StackEndBox.IsFocused) StackEndBox.Text = NumText(s.WidthEnd);
            StackStraightCheck.IsChecked = s.Straight;
            bool opt = _ed.CurrentStack is { Optimized: true };
            StackOptionalCheck.IsChecked = s.Optional; StackCushionCheck.IsChecked = s.Cushion;
            var am = s.AllMetrics; double min = _ed.Project.StackMin(s);
            if (!StackMinBox.IsFocused) StackMinBox.Text = MinText(s.Width, s.DeltaMinus, s.Type, min, _ed.Project.StackMins);
            if (!StackMaxBox.IsFocused) StackMaxBox.Text = NumText(s.DeltaPlus is { } dp ? s.Width + dp : null);
            StackMinBox.PlaceholderText = min.ToString("0.00", It);
            StackMinBox.Classes.Set("bad", s.DeltaMinus is { } dm && StackCalc.Below(Math.Max(StackItem.MinFree, s.Width - dm), min));
            StackItemWarn.IsVisible = s.Error == null && StackCalc.Below(am.WMin, min);
            StackItemWarn.Text = $"⚠ Scende a {M(am.WMin)}: il minimo per questo tipo è {M(min)}.";
            double full = _ed.CurrentStack?.Stack?.Length ?? 0;
            StackItemInfo.Text = opt ? s.Error != null ? "" : (am.WMax - am.WMin < 0.005 ? $"Larghezza effettiva: {M(am.WMax)}." : $"Larghezza effettiva: da {M(am.WMin)} a {M(am.WMax)}.") + (!s.Cushion ? "" : s.StackFixed ? $" Spazio vuoto a ogni lato: da {M(s.StackPad.min)} a {M(s.StackPad.max)}." : " Riempie lo spazio lasciato dagli altri.") + (s.StackPresent < full - 0.01 ? $" Presente per {M(s.StackPresent)} su {M(full)}: altrove non c'è spazio." : "") + (s.Straight && s.Error == null ? " " + StraightText(s.StackBends) : "") : "Lo stack non è ancora ottimizzato: l'elemento ha la larghezza indicata."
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
        public TextBox W = null!, Lo = null!, Hi = null!;
        /// <summary>Larghezza variabile: solo così Min e Max si possono scrivere.</summary>
        /// <summary>Elemento nuovo: il suo id nell'anteprima sulla mappa (0 = non ancora creato).</summary>
        public int NewId;
        public bool Var; public double? Low; public Action<bool> SetVar = null!; public Control Mode = null!;
        public CheckBox Opt = null!, Cus = null!, Str = null!;
        public double Min(IReadOnlyDictionary<ElementType, double> mins) => Project.StackMin(mins, T, E?.IsOneWay ?? false);
        public TextBlock Res = null!;
        public Control Title = null!; public Border Grip = null!; public Button Del = null!;
        public IEnumerable<Control> Cells => new Control[] { Grip, Title, W, Mode, Lo, Hi, Opt, Cus, Str, Res, Del };
    }

    static readonly IBrush Amber = Brush.Parse("#E0A030");

    /// <summary>
    /// Popup «Ottimizza»: una riga per elemento, da sinistra a destra, con il risultato aggiornato mentre si
    /// scrive, qui e sulla mappa. Con i «+», il cestino e la maniglia si cambia anche il contenuto. Tutto vale solo con «Conferma», in un passo solo.
    /// </summary>
    internal Window BuildOptimizeDialog(Element st, StackLayout lay)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        PathIcon Icon(string k, double s) => new() { Data = (Avalonia.Media.Geometry)this.FindResource(k)!, Width = s, Height = s };
        const double Wide = 1120;
        var mins = new Dictionary<ElementType, double>(_ed.Project.StackMins);
        var kids = StackCalc.Items(_ed.Project, st);
        var dlg = new Window { Title = $"Ottimizza «{st.Name}»", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var rows = new List<OptRow>(); var gaps = new List<Border>();
        (OptRow row, int at)? removed = null; int dragFrom = -1, dragTo = -1;
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("28,214,86,164,78,78,68,76,54,160,34"), ColumnSpacing = 8, RowSpacing = 2 };
        var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = Wide, HorizontalAlignment = HorizontalAlignment.Left };
        var warn = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = Wide, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Amber, IsVisible = false };
        var go = new Button { Content = "Conferma", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        go.Classes.Add("primary");
        var back = new Button { Content = "Usa le larghezze indicate", IsVisible = st.Optimized, HorizontalAlignment = HorizontalAlignment.Left };
        var putBack = new Button { IsVisible = false, VerticalAlignment = VerticalAlignment.Center }; putBack.Classes.Add("link");
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        var page = new StackPanel { Spacing = 12 };
        RecordHistory();
        var preview = new StackPreview(this, st.Id); preview.Start();
        var pickPage = new StackPanel { Spacing = 10, Width = Wide, IsVisible = false };

        string? order = null;   // minimo e massimo che non stanno attorno alla larghezza
        List<Editor.StackRow>? Read()
        {
            var res = new List<Editor.StackRow>(); bool ok = true; order = null;
            foreach (var q in rows)
            {
                bool a = ReadNum(q.W.Text, out var vw) && vw is >= 0.05 and <= 200, b = ReadNum(q.Lo.Text, out var lo) && lo is null or >= 0 and <= 200, c = ReadNum(q.Hi.Text, out var hi) && hi is null or > 0 and <= 200;
                double tm = q.Min(mins); (double? minus, double? plus) lim = (0, 0);
                if (!q.Var) b = c = true;
                else if (a && b && c)
                {
                    if (StackCalc.Limits(vw!.Value, lo, hi, tm) is { } l) lim = l;
                    else { order ??= $"{q.Name}: Min non può superare la larghezza e Max non può essere più piccolo."; c = !(hi < vw!.Value); b = !c; }
                }
                q.Low = q.Var && b && lo is { } lv && StackCalc.Below(Math.Max(lv, 0.001), tm) ? lv : null;
                foreach (var (box, good) in new[] { (q.W, a), (q.Lo, b && q.Low == null), (q.Hi, c) }) box.Classes.Set("bad", !good);   // sotto il minimo del tipo: rossa, ma si può fare
                ok &= a && b && c;
                if (ok) res.Add(new(q.E?.Id ?? q.NewId, q.T, vw!.Value, lim.minus, lim.plus, q.Opt.IsChecked == true, q.Cus.IsChecked == true, q.Var ? q.E?.WidthStart : null, q.Var ? q.E?.WidthEnd : null, q.Str.IsChecked == true));
            }
            return ok ? res : null;
        }

        void Refresh()
        {
            foreach (var q in rows) { q.Lo.PlaceholderText = q.Var ? q.Min(mins).ToString("0.00", It) : q.W.Text; q.Hi.PlaceholderText = q.Var ? "libero" : q.W.Text; }
            var v = Read(); go.IsEnabled = back.IsEnabled = v != null; warn.IsVisible = false;
            // con numeri che non valgono sulla mappa resta l'ultima anteprima buona
            if (v != null && (rows.Count > 0 || kids.Count > 0)) preview.Later(() => Read() is { } now ? (now, new(mins)) : null, ids =>
            {
                if (ids.Count == rows.Count) for (int i = 0; i < ids.Count; i++) if (rows[i].E == null) rows[i].NewId = ids[i];
            });
            if (v == null) { msg.Text = order ?? "Controlla i numeri in rosso."; msg.Foreground = Brushes.IndianRed; return; }
            if (rows.Count == 0)
            {
                go.IsEnabled = kids.Count > 0;   // confermando si svuota lo stack
                msg.Text = "Lo stack è vuoto: premi «+» per aggiungere un elemento."; msg.Foreground = Res("TextSecondary"); return;
            }
            var plan = StackCalc.Plan(lay, v.Select((x, i) => StackItem.Of(x.W, x.Minus, x.Plus, x.Opt, rows[i].Min(mins), x.Cushion, x.Start, x.End, x.Straight)).ToList(), true);
            double miss = -plan.Gap.Append(0).Min(), exc = plan.Gap.Append(0).Max();
            for (int i = 0; i < rows.Count; i++)
            {
                var (mn, mx, len) = plan.Range[i]; bool part = len < lay.Length - 0.01; var (pMin, pMax) = plan.PadRange(i);
                rows[i].Res.Text = len <= 0 ? "mai: non c'è spazio" : (mx - mn < 0.01 ? M(mx) : $"{mn.ToString("0.00", It)} – {M(mx)}")
                    + (v[i].Cushion && rows[i].Var ? "\nirregolare" : v[i].Cushion ? "\n+ vuoto " + (pMax - pMin < 0.01 ? M(pMax) : $"{pMin.ToString("0.00", It)} – {M(pMax)}") : plan.Changes(i, v[i].W) is > 0 and var nv ? $"\n{nv} variator{(nv == 1 ? "e" : "i")}" : "")
                    + (v[i].Straight && len > 0 ? "\n" + (plan.Bends[i] switch { 0 => "dritto", < 0 => "non può stare dritto", 1 => "dritto con 1 piega", var nb => $"dritto con {nb} pieghe" }) : "")
                    + (v[i].Start is { } ws ? $"\nall'inizio {M(ws)}" : "") + (v[i].End is { } we ? $"\nalla fine {M(we)}" : "")   // indicate nel riquadro dell'elemento
                    + (part ? $"\nper {len.ToString("0.0", It)} m su {lay.Length.ToString("0.0", It)}" : "");
            }
            // sotto il minimo del tipo si scende solo se lo dicono la larghezza o il Min scritti: si fa, ma si avvisa
            var low = Enumerable.Range(0, rows.Count).Where(i => StackCalc.Below(plan.Range[i].min, rows[i].Min(mins))).ToList();
            var warned = Enumerable.Range(0, rows.Count).Where(i => rows[i].Low != null || low.Contains(i)).ToList();
            for (int i = 0; i < rows.Count; i++) if (low.Contains(i)) rows[i].Res.Foreground = Amber; else rows[i].Res.ClearValue(TextBlock.ForegroundProperty);
            warn.IsVisible = warned.Count > 0;
            warn.Text = "⚠ Sotto il minimo del tipo: " + string.Join(", ", warned.Select(i => $"{rows[i].Name} {M(rows[i].Low ?? plan.Range[i].min)} (minimo {M(rows[i].Min(mins))})")) + ".";
            bool bad = miss > 0.005 || exc > 0.005;
            msg.Foreground = bad ? Brushes.IndianRed : Brushes.SeaGreen;
            int nCut = plan.Range.Count(q => q.len < lay.Length - 0.01);
            msg.Text = !bad ? (plan.PadL != null ? "✓ Gli elementi stanno nello stack rispettando minimi e massimi, con spazio vuoto attorno ai cuscinetti costanti" : "✓ Gli elementi riempiono tutto lo stack rispettando minimi e massimi") + (nCut > 0 ? ", con gli opzionali soppressi dove non c'è spazio." : ".")
                : "✕ Minimi e massimi non bastano dappertutto: " + string.Join(" e ", new[] { miss > 0.005 ? $"in alcuni punti mancano fino a {M(miss)}" : null, exc > 0.005 ? $"in alcuni punti avanzano fino a {M(exc)}" : null }.Where(x => x != null))
                  + ". I limiti restano rispettati e quei tratti saranno evidenziati sulla mappa." + (exc > 0.005 && v.Where((x, i) => x.Cushion && rows[i].Var).Any() ? " " + Editor.CushionHint : "")
                  + (rows.All(q => !q.Var) ? " Tutti gli elementi hanno larghezza costante: rendine variabile almeno uno" + (miss > 0.005 ? "." : ", o metti la spunta Cuscinetto per lasciare spazio vuoto attorno.") : "");
        }

        // ── righe ──
        void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); table.Children.Add(c); }
        void Rebuild()
        {
            table.Children.Clear(); table.RowDefinitions.Clear(); gaps.Clear();
            for (int i = 0; i < 2 + 2 * rows.Count; i++) table.RowDefinitions.Add(new RowDefinition(GridLength.Auto) { MinHeight = i > 0 && i % 2 == 0 ? 34 : 0 });
            (string name, string tip)[] heads =
            {
                ("Elemento (da sinistra a destra)", "Gli elementi dello stack, dal bordo sinistro al destro. Con «+» ne aggiungi uno in quel punto, con la maniglia lo sposti, con il cestino lo togli."),
                ("Larghezza", "La larghezza che vuoi per l'elemento, in metri. Se è costante vale in ogni punto; se è variabile è quella di partenza."),
                ("Costante o variabile", "Costante: la larghezza resta quella indicata in ogni punto.\nVariabile: si adatta allo spazio, tra Min e Max."),
                ("Min", "La larghezza minima consentita. All'inizio c'è già il minimo del suo tipo, se ne ha uno: con un valore più piccolo la casella diventa rossa."),
                ("Max", "La larghezza massima consentita. Vuoto: si allarga quanto serve."),
                ("Opzionale", "L'elemento sparisce nei tratti in cui gli altri dovrebbero scendere sotto il minimo del loro tipo."),
                ("Cuscinetto", "Assorbe lo spazio che gli altri lasciano; gli altri restano alla larghezza indicata finché basta.\nSe è variabile si allarga e si stringe lui. Se è costante non cambia: lo spazio che resta è vuoto, ai suoi due lati.\nPiù cuscinetti si dividono lo spazio in proporzione alle larghezze."),
                ("Dritto", "L'elemento resta una linea sola da un capo all'altro: si adattano gli altri, prima i cuscinetti."),
                ("Risultato", "La larghezza che l'elemento ha davvero lungo lo stack, dalla più piccola alla più grande. In arancione se scende sotto il minimo del suo tipo.\n«+ vuoto» è lo spazio libero a ciascun lato di un cuscinetto costante.")
            };
            for (int i = 0; i < heads.Length; i++)
            {
                // fondo trasparente: il suggerimento esce su tutta l'intestazione, non solo sulle lettere
                var h = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 2), Child = new TextBlock { Text = heads[i].name, Foreground = Res("TextSecondary"), FontSize = 12, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center } };
                ToolTip.SetTip(h, heads[i].tip); ToolTip.SetShowDelay(h, 200);
                Put(h, 0, i + 1);
            }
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
            q.W = Box(e?.Width ?? Element.DefaultWidth(t), null); q.Lo = Box(null, null); q.Hi = Box(e?.DeltaPlus is { } dp ? e.Width + dp : null, "libero");
            q.Lo.Text = MinText(e?.Width ?? 0, e?.DeltaMinus, t, q.Min(mins), mins);
            ToolTip.SetTip(q.Lo, "Larghezza minima consentita. Rossa se è più piccola del minimo del tipo"); ToolTip.SetTip(q.Hi, "Larghezza massima consentita. Vuoto = quanto serve");
            Button Half(string text, string tag, string tip, CornerRadius r)
            {
                var b = new Button { Content = text, Tag = tag, Width = 82, MinWidth = 0, Padding = new Thickness(0, 7), FontSize = 12.5, CornerRadius = r, HorizontalContentAlignment = HorizontalAlignment.Center };
                ToolTip.SetTip(b, tip); return b;
            }
            var fix = Half("Costante", "fix", "La larghezza resta quella indicata in ogni punto. Con «Cuscinetto» lo spazio che resta è vuoto, ai suoi due lati", new CornerRadius(4, 0, 0, 4));
            var vary = Half("Variabile", "var", "La larghezza si adatta allo spazio, tra Min e Max", new CornerRadius(0, 4, 4, 0));
            q.Mode = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { fix, vary } };
            string? keepLo = null, keepHi = null;   // i valori scritti tornano se l'elemento ridiventa variabile
            q.SetVar = on =>
            {
                if (!on && q.Var) { keepLo = q.Lo.Text; keepHi = q.Hi.Text; }
                bool back = on && !q.Var;
                q.Var = on;
                fix.Classes.Set("primary", !on); vary.Classes.Set("primary", on);
                q.Lo.IsEnabled = q.Hi.IsEnabled = on;
                if (!on) q.Lo.Text = q.Hi.Text = "";
                else if (back) { q.Lo.Text = keepLo ?? MinText(0, null, t, q.Min(mins), mins); q.Hi.Text = keepHi; }
            };
            fix.Click += (_, _) => { q.SetVar(false); Refresh(); }; vary.Click += (_, _) => { q.SetVar(true); Refresh(); };
            q.Opt = new CheckBox { IsChecked = e?.Optional ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Opt, "Dove non c'è spazio per tutti, questo elemento viene soppresso (solo in quel tratto)");
            q.Cus = new CheckBox { IsChecked = e?.Cushion ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Cus, "Tracciato irregolare che riempie lo spazio tra i vicini. Gli altri restano regolari e, dove non basta, si stringono con pochi variatori di sezione. Se sono più di uno, si dividono lo spazio in proporzione alle larghezze indicate. Se la larghezza è costante non cambia: lo spazio che resta è vuoto, ai suoi due lati");
            q.Str = new CheckBox { IsChecked = e?.Straight ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(q.Str, "Resta una linea sola da un capo all'altro dello stack, senza seguire le irregolarità dei bordi: si adattano gli altri, prima i cuscinetti. Dove lo spazio non lo permette fa meno pieghe possibile");
            // costante = non può cambiare in nessuna direzione, senza altro che la cambi
            q.Var = true; q.SetVar(e is not { StackFixed: true, WidthStart: null, WidthEnd: null });
            if (!q.Var) keepLo = keepHi = null;   // era costante: da variabile parte dal minimo del tipo, senza massimo
            // un cuscinetto non può essere anche opzionale o dritto
            q.Cus.IsCheckedChanged += (_, _) => { if (q.Cus.IsChecked == true) q.Opt.IsChecked = q.Str.IsChecked = false; };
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
            static TextBox[] Boxes(OptRow o) => new[] { o.W, o.Lo, o.Hi };
            var bx = Boxes(q);
            for (int c = 0; c < bx.Length; c++)
            {
                int ci = c;
                bx[c].TextChanged += (_, _) => Refresh();
                bx[c].GotFocus += (s, _) => Avalonia.Threading.Dispatcher.UIThread.Post(((TextBox)s!).SelectAll);   // dopo il clic, che altrimenti toglie la selezione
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
                var auto = rows.Where(q => q.Var && q.Lo.Text == NumText(q.Min(mins))).ToList();   // chi seguiva il minimo del tipo lo segue ancora
                mins.Clear();
                for (int i = 0; i < types.Count; i++) if (Math.Abs(vals[i]!.Value - Project.DefaultStackMin(types[i])) > 1e-6) mins[types[i]] = vals[i]!.Value;
                foreach (var q in auto) q.Lo.Text = NumText(q.Min(mins));
                ShowPick(false); Refresh();
            };
            var reset = new Button { Content = "Rimetti i predefiniti", HorizontalAlignment = HorizontalAlignment.Left };
            reset.Click += (_, _) => { for (int i = 0; i < types.Count; i++) boxes[i].Text = NumText(Project.DefaultStackMin(types[i])); };
            var bar = new DockPanel(); var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { no, done } };
            DockPanel.SetDock(r, Dock.Right); bar.Children.Add(r); bar.Children.Add(reset);
            pickPage.Children.Clear();
            pickPage.Children.Add(new TextBlock { Text = "Larghezze minime per tipo (m)", FontSize = 16, FontWeight = FontWeight.SemiBold });
            pickPage.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("TextSecondary"), FontSize = 12,
                Text = "È il Min proposto per ogni elemento: se ne scrivi uno più piccolo la casella diventa rossa. Valgono per tutti gli stack di questo progetto. I predefiniti sono indicativi: controllali con la norma che si applica alla tua strada." });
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
        go.Click += (_, _) => { if (Read() is { } v) { preview.End(v, true, mins); dlg.Close(); } };
        ToolTip.SetTip(back, "Toglie l'ottimizzazione: ogni elemento torna alla larghezza indicata, a partire dal suo bordo");
        back.Click += (_, _) => { if (Read() is { } v) { preview.End(v, false, mins); dlg.Close(); } };
        cancel.Click += (_, _) => dlg.Close();
        dlg.Closed += (_, _) => preview.End(null, false, null);   // chiuso senza confermare: torna tutto com'era
        ToolTip.SetTip(go, "Tiene i cambiamenti che vedi sulla mappa. Se chiudi senza confermare tornano i valori di prima");
        var foot = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, go } };
        DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right);
        foot.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { back, minBtn, putBack } });
        page.Children.Add(new ScrollViewer { MaxHeight = Math.Clamp(Bounds.Height - 430, 180, 480), Content = table });
        // spazio fisso per i messaggi: il popup non si sposta mentre si scrive
        page.Children.Add(new StackPanel { Spacing = 4, MinHeight = 44, Children = { msg, warn } }); page.Children.Add(foot);
        dlg.Content = new Border { Padding = new Thickness(24, 20), Child = new Panel { Children = { page, pickPage } } };
        foreach (var e in kids) rows.Add(NewRow(e, e.Type));
        Rebuild();
        // in basso sulla finestra, così sopra si vede lo stack che cambia; se lo si sposta resta dov'è
        PixelPoint? put = null; bool opened = false;
        void PlaceLow()
        {
            if (!opened || put is { } was && dlg.Position != was) return;
            double sc = RenderScaling; var size = dlg.FrameSize ?? dlg.ClientSize;
            var o = this.PointToScreen(new Point(0, 0)); var end = this.PointToScreen(new Point(Bounds.Width, Bounds.Height));
            put = dlg.Position = new PixelPoint((o.X + end.X - (int)(size.Width * sc)) / 2, Math.Max(o.Y, end.Y - (int)((size.Height + 6) * sc)));
        }
        dlg.SizeChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(PlaceLow);
        dlg.Opened += (_, _) =>
        {
            opened = true; PlaceLow(); if (rows.Count > 0) rows[0].W.Focus();
            // con la cornice già misurata
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                PlaceLow();
                preview.Reveal((Map.PointToScreen(new Point(0, Map.Bounds.Height)).Y - dlg.Position.Y) / RenderScaling);
            }, Avalonia.Threading.DispatcherPriority.Background);
        };
        return dlg;
    }
}
