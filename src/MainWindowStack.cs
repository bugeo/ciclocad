using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Stack: scelta degli elementi con i «+», riquadro a destra e «Ottimizza», in basso sulla mappa.</summary>
public partial class MainWindow
{
    void InitStack()
    {
        Map.StackAddRequested += (side, index) =>
        {
            if (_ed.CurrentStack is not { } st) return;
            OpenTypePicker($"Aggiungi a «{st.Name}»: che elemento?", Editor.StackTypeOk, t => { _ed.AddToStack(st, side, index, t); Map.Focus(); }, null);
        };
        // freccia a un capo: come Aggiungi › Stack, ma alla fine il contenuto si ripete
        Map.StackContinueRequested += end =>
        {
            if (_ed.Selected is not { IsStack: true } st) return;
            _chosenType = ElementType.Stack; _typeChosen = true; _kind = 1; _sub = 4; _drawStarted = true;
            _ed.StartContinueStack(st, end); Map.Focus(); UpdatePanels();
        };
        MapOptimizeBtn.Click += (_, _) => ShowOptimize();
        StackOptimizeBtn.Click += (_, _) => ShowOptimize();
        StackSplitBtn.Click += (_, _) => { if (_ed.Selected is { IsStack: true } st) _ed.SplitStack(st); Map.Focus(); };
        OptimizeStackMenu.Click += (_, _) => ShowOptimize();
        StackOptionalCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedOptional(StackOptionalCheck.IsChecked == true); };
        StackCushionCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedCushion(StackCushionCheck.IsChecked == true); };
        StackStraightCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedStraight(StackStraightCheck.IsChecked == true); };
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

    /// <summary>Che cosa è riuscito a fare un elemento «dritto».</summary>
    static string StraightText(int bends) => bends == 0 ? "Dritto da un capo all'altro." : bends > 0 ? $"Dritto a tratti, con {bends} pieg{(bends == 1 ? "a" : "he")}: una linea sola non ci sta."
        : "Non può restare dritto: segue i vicini. Serve spazio che si adatti su tutti e due i lati (per esempio due cuscinetti).";

    void UpdateStackPanels(Element s)
    {
        UpdateMinWidth(s);
        StackItemPanel.IsVisible = s.InStack; StackPanelInfo.IsVisible = s.IsStack;
        if (s.InStack)
        {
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
            StackItemInfo.Text = opt ? s.Error != null ? "" : (am.WMax - am.WMin < 0.005 ? $"Larghezza effettiva: {M(am.WMax)}." : $"Larghezza effettiva: da {M(am.WMin)} a {M(am.WMax)}.") + (!s.Cushion ? "" : s.StackFixed ? $" Spazio vuoto a ogni lato: da {M(s.StackPad.min)} a {M(s.StackPad.max)}." : s.StackPad.max >= 0.01 ? $" Riempie lo spazio lasciato dagli altri; vuoto a ogni lato: da {M(s.StackPad.min)} a {M(s.StackPad.max)}." : " Riempie lo spazio lasciato dagli altri.") + (s.StackPresent < full - 0.01 ? $" Presente per {M(s.StackPresent)} su {M(full)}: altrove non c'è spazio." : "") + (s.Straight && s.Error == null ? " " + StraightText(s.StackBends) : "") : "Lo stack non è ancora ottimizzato: l'elemento ha la larghezza indicata."
                + (s.Straight ? " «Dritto» vale dopo aver premuto «Ottimizza»." : "");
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
        if (_ed.CurrentStack is { } c) return c;   // anche vuoto: gli elementi si aggiungono nel riquadro
        var all = _ed.Project.Shown.Where(Full).Take(2).ToList();
        return all.Count == 1 ? all[0] : null;
    }

    /// <summary>Chiude «Ottimizza» senza confermare; null = non è aperto.</summary>
    Action? _closeOptimize;
    /// <summary>I tasti che «Ottimizza» usa per sé (Esc durante un trascinamento o nelle pagine interne).</summary>
    Func<KeyEventArgs, bool>? _optimizeKey;

    /// <summary>Lo stack che si vede è diverso da com'era prima di aprire «Ottimizza».</summary>
    Func<bool>? _optimizeChanged;
    /// <summary>Conferma «Ottimizza»; false se un valore non è valido.</summary>
    Func<bool>? _confirmOptimize;
    /// <summary>I valori scritti in «Ottimizza» si possono confermare.</summary>
    Func<bool>? _optimizeValid;

    /// <summary>
    /// Prima di un comando che usa il progetto (salva, apri, esporta…) chiude «Ottimizza»: senza modifiche subito, altrimenti chiede se
    /// confermarle o scartarle. Con discard si possono solo scartare. false = si torna al riquadro e il comando non parte.
    /// </summary>
    async Task<bool> LeaveOptimize(bool discard = false)
    {
        if (!_ed.Previewing || _closeOptimize == null) return true;
        if (_optimizeChanged?.Invoke() != true) { _closeOptimize(); return true; }
        bool can = !discard && _optimizeValid?.Invoke() == true;
        int c = can ? await AskChoiceOr("Torna indietro", "Confermi le modifiche allo stack?", "In «Ottimizza stack» ci sono modifiche non ancora confermate.", "Conferma", "Scarta")
            : await AskChoiceOr("Torna indietro", "Scarti le modifiche allo stack?", discard ? "Lo stack torna com'era prima di aprire «Ottimizza stack»." : "In «Ottimizza stack» c'è un valore non valido: scarta le modifiche, oppure torna indietro e correggilo.", "Scarta");
        if (c < 0) return false;
        if (can && c == 0) return _confirmOptimize?.Invoke() == true;
        _closeOptimize?.Invoke(); return true;
    }

    /// <summary>Tastiera con «Ottimizza» aperto: niente comandi sul disegno, che si perderebbero alla chiusura. Invio conferma ed Esc chiude (pulsanti predefiniti).</summary>
    void OptimizeKey(KeyEventArgs e)
    {
        if (_optimizeKey?.Invoke(e) == true) { e.Handled = true; return; }
        bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (!cmd) return;
        if (e.Key is Key.O or Key.N or Key.S) { e.Handled = true; _ = Go(e.Key); }
        else if (e.Key is Key.Z or Key.Y && FocusManager?.GetFocusedElement() is not TextBox) { e.Handled = true; _ = UndoRedo(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)); }

        async Task Go(Key k)
        {
            if (!await LeaveOptimize()) return;
            if (k == Key.O) await OpenProject(); else if (k == Key.N) await NewProjectFromMenu(); else await SaveProject(direct: true);
        }
    }

    void ShowOptimize()
    {
        if (_ed.Mode != Mode.Idle || _ed.Previewing || PhotoHost.IsVisible) return;
        if (StackToOptimize() is not { } st) { _ed.Message = "Seleziona sulla mappa lo stack da ottimizzare."; _ed.NotifyAll(); return; }
        if (st.Stack is not { } lay) { _ed.Message = $"{st.Name} ha un errore: correggi prima il suo tracciato."; _ed.NotifyAll(); return; }
        if (Map3D.IsVisible) Toggle3D();   // l'anteprima è sulla mappa
        SetNoteTool(MapCanvas.NoteTool.None); OrthoBtn.IsChecked = WmsBtn.IsChecked = false;
        OpenOptimize(st, lay);
    }

    /// <summary>Una riga di «Ottimizza»: un elemento dello stack o uno nuovo, non ancora creato.</summary>
    sealed class OptRow
    {
        public Element? E; public ElementType T; public string Name = "";
        /// <summary>Larghezza con i pulsanti − e + ai lati.</summary>
        public Control WCell = null!; public RepeatButton Less = null!, More = null!;
        public TextBox W = null!, Lo = null!, Hi = null!;
        /// <summary>Larghezza variabile: solo così Min e Max si possono scrivere.</summary>
        /// <summary>Elemento nuovo: il suo id nell'anteprima sulla mappa (0 = non ancora creato).</summary>
        public int NewId;
        public bool Var; public double? Low; public Action<bool> SetVar = null!; public Control Mode = null!;
        public CheckBox Opt = null!, Cus = null!, Str = null!;
        public double Min(IReadOnlyDictionary<ElementType, double> mins) => Project.StackMin(mins, T, E?.IsOneWay ?? false);
        public TextBlock Res = null!;
        public Control Title = null!; public Border Grip = null!; public Button Del = null!;
        public IEnumerable<Control> Cells => new Control[] { Grip, Title, WCell, Mode, Lo, Hi, Opt, Cus, Res, Del };
    }

    static readonly IBrush Amber = Brush.Parse("#E0A030");

    /// <summary>
    /// «Ottimizza», nella parte bassa della mappa: una riga per elemento, da sinistra a destra, con il risultato aggiornato mentre si
    /// scrive, qui e sulla mappa. Con i «+», il cestino e la maniglia si cambia anche il contenuto. Tutto vale solo con «Conferma», in un passo solo.
    /// </summary>
    void OpenOptimize(Element st, StackLayout lay)
    {
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        PathIcon Icon(string k, double s) => new() { Data = (Avalonia.Media.Geometry)this.FindResource(k)!, Width = s, Height = s };
        var mins = new Dictionary<ElementType, double>(_ed.Project.StackMins);
        var kids = StackCalc.Items(_ed.Project, st);
        var rows = new List<OptRow>(); var gaps = new List<Border>();
        (OptRow row, int at)? removed = null; int dragFrom = -1, dragTo = -1;
        // le intestazioni stanno in una griglia a parte, con le stesse colonne: restano ferme mentre le righe scorrono
        Grid Columns() => new() { ColumnDefinitions = new ColumnDefinitions("28,*,118,152,70,70,68,72,164,34"), ColumnSpacing = 6, RowSpacing = 0, Background = Brushes.Transparent };
        var table = Columns(); var head = Columns();
        var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left };
        var warn = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Amber, IsVisible = false };
        var go = new Button { Content = "Conferma", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        go.Classes.Add("primary");
        var back = new Button { Content = "Usa le larghezze indicate", IsVisible = st.Optimized, VerticalAlignment = VerticalAlignment.Center };
        var putBack = new Button { IsVisible = false, VerticalAlignment = VerticalAlignment.Center }; putBack.Classes.Add("link");
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        var page = new StackPanel { Spacing = 6 };
        RecordHistory();
        double dist = st.NodeDist; var (inner, outer) = (st.Inner, st.Outer);
        var distBox = new TextBox { Text = NumText(dist), Tag = "nodes", Width = 58, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var preview = new StackPreview(this, st.Id); preview.Start();
        double room = Math.Clamp(Map.Bounds.Height * 0.5 - 70, 150, 420);   // la metà alta resta alla mappa; il resto della tabella scorre
        var pickPage = new StackPanel { Spacing = 8, IsVisible = false };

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
                if (ok) res.Add(new(q.E?.Id ?? q.NewId, q.T, vw!.Value, lim.minus, lim.plus, q.Opt.IsChecked == true, q.Cus.IsChecked == true, q.Str.IsChecked == true));
            }
            bool nd = ReadNum(distBox.Text, out var dv) && dv is >= 0 and <= StackNodes.MaxDist; distBox.Classes.Set("bad", !nd);
            if (nd && dv != dist) { dist = dv!.Value; lay = StackCalc.Frame(inner, outer, dist); }
            return ok && nd ? res : null;
        }

        // la larghezza dopo un clic su − o +: 10 cm, senza superare Min e Max; null = non si può
        double? Step(OptRow q, int dir)
        {
            if (!ReadNum(q.W.Text, out var w) || w is not { } v) return null;
            double lo = 0.05, hi = 200;
            if (q.Var && ReadNum(q.Lo.Text, out var a) && a is { } mn) lo = Math.Max(lo, mn);
            if (q.Var && ReadNum(q.Hi.Text, out var b) && b is { } mx) hi = Math.Min(hi, mx);
            double to = Math.Round(dir < 0 ? Math.Max(v - 0.1, lo) : Math.Min(v + 0.1, hi), 2);
            return dir < 0 ? to < v - 1e-6 ? to : null : to > v + 1e-6 ? to : null;
        }
        // la riga sotto il mouse e il suo elemento sulla mappa
        var bands = new List<Border>(); int lit = -1;
        void Light(int i)
        {
            if (i >= rows.Count) i = -1;
            if (i != lit) for (int k = 0; k < bands.Count; k++) bands[k].Background = k == i ? new SolidColorBrush(Color.Parse("#1CFFFFFF")) : null;
            lit = i; Map.HighlightId = i < 0 ? 0 : rows[i].E?.Id ?? rows[i].NewId;
        }
        table.PointerMoved += (_, pe) =>
        {
            if (dragFrom >= 0) return;   // trascinando resta in evidenza l'elemento che si sposta
            double y = pe.GetPosition(table).Y;
            int at = bands.FindIndex(b => y >= b.Bounds.Top && y <= b.Bounds.Bottom);
            Light(at);
        };
        table.PointerExited += (_, _) => { if (dragFrom < 0) Light(-1); };

        // le larghezze nel punto sotto il mouse, sulla traversa più vicina dell'anteprima
        V2? here = null;
        void ShowHere()
        {
            var now = _ed.Project.Find(st.Id); StackPlan? plan = null; int j = -1, j2 = -1; double f = 0; var cuts = new List<(V2, V2, string)>();
            if (here is { } m && now?.Stack is { Plan: { } pl } l)
            {
                var r = l.Rungs; double best = 1;   // fuori dallo stack di più di un metro: niente
                for (int k = 0; k < r.Count; k++)
                {
                    var (a, b) = (r[k].P, r[k].Q); var d = b - a; double t = d.Len < 1e-9 ? 0 : Math.Clamp(V2.Dot(m - a, d) / (d.Len * d.Len), 0, 1), dist = V2.Dist(m, a + d * t);
                    if (dist < best) { best = dist; j = k; }
                }
                if (j >= 0)
                {
                    // tra due traverse si interpola: linea e larghezze seguono il mouse senza scatti
                    plan = pl; j2 = j; double Off(int k) => V2.Cross((r[k].Q - r[k].P).Norm(), m - r[k].P);
                    foreach (int k in new[] { j - 1, j + 1 })
                        if (k >= 0 && k < r.Count && Off(j) is var o && Off(k) is var q && o * q < 0) { j2 = k; f = o / (o - q); break; }
                }
            }
            var items = plan == null ? new() : StackCalc.Items(_ed.Project, now!);
            if (plan != null && items.Count == plan.W.GetLength(0))
            {
                // per ogni elemento la linea su cui si misura: da un suo bordo all'altro, per la via più breve
                var r = now!.Stack!.Rungs; double Mix(double a, double b) => a + (b - a) * f;
                V2 p = r[j].P + (r[j2].P - r[j].P) * f, q = r[j].Q + (r[j2].Q - r[j].Q) * f; double w = Mix(r[j].W, r[j2].W);
                double W(int i) => Mix(plan.W[i, j], plan.W[i, j2]);
                double Pad(double[,]? v, int i) => v == null ? 0 : Mix(v[i, j], v[i, j2]);
                double All(int i) => W(i) + Pad(plan.PadL, i) + Pad(plan.PadR, i);
                for (int i = 0; i < items.Count && w > 1e-6; i++)
                {
                    if (plan.Cut[i, j] >= 1) continue;
                    // il centro dell'elemento, contando dal bordo a cui è agganciato
                    bool left = items[i].StackSide >= 0;
                    double at = left ? Enumerable.Range(0, i).Sum(All) + Pad(plan.PadL, i) + W(i) / 2 : w - Enumerable.Range(i + 1, items.Count - i - 1).Sum(All) - Pad(plan.PadR, i) - W(i) / 2;
                    var mid = p + (q - p) * (at / w);
                    var part = (items[i].Parts ?? new()).Prepend(items[i]).Where(e => e.Error == null && e.Inner.Count >= 2 && e.Outer.Count >= 2).MinBy(e => PL.Project(e.Inner, mid).Distance);
                    if (part == null) continue;
                    var near = PL.Project(part.Inner, mid).Point; cuts.Add((near, PL.Project(part.Outer, near).Point, M(Mix(plan.Shown(i, j), plan.Shown(i, j2)))));
                }
            }
            Map.HereLines = cuts;
        }
        void Moved(V2? w) { here = w; ShowHere(); }

        void Refresh()
        {
            foreach (var q in rows)
            {
                q.Less.IsEnabled = Step(q, -1) != null; q.More.IsEnabled = Step(q, 1) != null;
                ToolTip.SetTip(q.Less, q.Less.IsEnabled ? "10 cm in meno" : "È già al Min: per scendere cambia Min"); ToolTip.SetTip(q.More, q.More.IsEnabled ? "10 cm in più" : "È già al Max: per salire cambia Max");
            }
            foreach (var q in rows) { q.Lo.PlaceholderText = q.Var ? q.Min(mins).ToString("0.00", It) : q.W.Text; q.Hi.PlaceholderText = q.Var ? "libero" : q.W.Text; }
            var v = Read(); go.IsEnabled = back.IsEnabled = v != null; warn.IsVisible = false;
            // con numeri che non valgono sulla mappa resta l'ultima anteprima buona
            if (v != null && (rows.Count > 0 || kids.Count > 0)) preview.Later(() => Read() is { } now ? (now, new(mins), dist) : null, ids =>
            {
                if (ids.Count == rows.Count) for (int i = 0; i < ids.Count; i++) if (rows[i].E == null) rows[i].NewId = ids[i];
                ShowHere();
            });
            if (v == null) { msg.Text = order ?? "Controlla i numeri in rosso."; msg.Foreground = Brushes.IndianRed; return; }
            if (rows.Count == 0)
            {
                go.IsEnabled = kids.Count > 0;   // confermando si svuota lo stack
                msg.Text = "Lo stack è vuoto: premi «+» per aggiungere un elemento."; msg.Foreground = Res("TextSecondary"); return;
            }
            var plan = StackCalc.Plan(lay, v.Select((x, i) => StackItem.Of(x.W, x.Minus, x.Plus, x.Opt, rows[i].Min(mins), x.Cushion, x.Straight)).ToList(), true);
            double miss = -plan.Gap.Append(0).Min(), exc = plan.Gap.Append(0).Max();
            for (int i = 0; i < rows.Count; i++)
            {
                var (mn, mx, len) = plan.Range[i]; bool part = len < lay.Length - 0.01; var (pMin, pMax) = plan.PadRange(i);
                rows[i].Res.Text = len <= 0 ? "mai: non c'è spazio" : (mx - mn < 0.01 ? M(mx) : $"{mn.ToString("0.00", It)} – {M(mx)}")
                    + (plan.Changes(i) is > 0 and var nv ? $"\n{nv} variator{(nv == 1 ? "e" : "i")}" : "")
                    + (pMax >= 0.01 ? "\n+ vuoto " + (pMax - pMin < 0.01 ? M(pMax) : $"{pMin.ToString("0.00", It)} – {M(pMax)}") : "")
                    + (v[i].Straight && len > 0 ? "\n" + (plan.Bends[i] switch { 0 => "dritto", < 0 => "non può stare dritto", 1 => "dritto con 1 piega", var nb => $"dritto con {nb} pieghe" }) : "")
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
            msg.Text = !bad ? (Enumerable.Range(0, rows.Count).Any(i => plan.PadRange(i).max >= 0.01) ? "✓ Gli elementi stanno nello stack rispettando minimi e massimi, con spazio vuoto uguale ai due lati dove indicato" : "✓ Gli elementi riempiono tutto lo stack rispettando minimi e massimi") + (nCut > 0 ? ", con gli opzionali soppressi dove non c'è spazio." : ".")
                    + (lay.Trim >= 0.01 ? $" Ai bordi restano vuoti fino a {M(lay.Trim)} per non seguirne le sporgenze." : "")
                : "✕ Minimi e massimi non bastano dappertutto: " + string.Join(" e ", new[] { miss > 0.005 ? $"in alcuni punti mancano fino a {M(miss)}" : null, exc > 0.005 ? $"in alcuni punti avanzano fino a {M(exc)}" : null }.Where(x => x != null))
                  + ". I limiti restano rispettati e quei tratti saranno evidenziati sulla mappa."
                  + (rows.All(q => !q.Var) ? " Tutti gli elementi hanno larghezza costante: rendine variabile almeno uno" + (miss > 0.005 ? "." : ", o metti la spunta Cuscinetto per lasciare spazio vuoto attorno.") : "");
        }

        int IdOf(int i) => i < 0 || i >= rows.Count ? 0 : rows[i].E?.Id ?? rows[i].NewId;
        void Between(int gap) => Map.HighlightGap = (st.Id, IdOf(gap - 1), IdOf(gap));

        // ── righe ──
        void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); table.Children.Add(c); }
        void Rebuild()
        {
            head.Children.Clear(); table.Children.Clear(); table.RowDefinitions.Clear(); gaps.Clear(); Light(-1); bands.Clear();
            for (int i = 0; i < 2 + 2 * rows.Count; i++) table.RowDefinitions.Add(new RowDefinition(GridLength.Auto) { MinHeight = i > 0 && i % 2 == 0 ? 36 : 0 });
            (string name, string tip)[] heads =
            {
                ("Elemento (da sinistra a destra)", "Gli elementi dello stack, dal bordo sinistro al destro. Con «+» ne aggiungi uno in quel punto, con la maniglia lo sposti, con il cestino lo togli."),
                ("Larghezza", "La larghezza che vuoi per l'elemento, in metri. Se è costante vale in ogni punto; se è variabile è quella di partenza."),
                ("Costante o variabile", "Costante: la larghezza resta quella indicata in ogni punto.\nVariabile: si adatta allo spazio, tra Min e Max."),
                ("Min", "La larghezza minima consentita. All'inizio c'è già il minimo del suo tipo, se ne ha uno: con un valore più piccolo la casella diventa rossa."),
                ("Max", "La larghezza massima consentita. Vuoto: si allarga quanto serve."),
                ("Opzionale", "L'elemento sparisce nei tratti in cui gli altri dovrebbero scendere sotto il minimo del loro tipo."),
                ("Cuscinetto", "Assorbe lo spazio che gli altri lasciano; gli altri restano alla larghezza indicata finché basta.\nSe è variabile si allarga e si stringe lui, tra Min e Max. Se è costante, o è arrivato al Max, lo spazio che resta è vuoto: metà a destra e metà a sinistra.\nPiù cuscinetti si dividono lo spazio in proporzione alle larghezze."),
                ("Risultato", "La larghezza che l'elemento ha davvero lungo lo stack, dalla più piccola alla più grande. In arancione se scende sotto il minimo del suo tipo.\n«+ vuoto» è lo spazio libero a ciascun lato dell'elemento.")
            };
            for (int i = 0; i < heads.Length; i++)
            {
                // fondo trasparente: il suggerimento esce su tutta l'intestazione, non solo sulle lettere
                var h = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 2), Child = new TextBlock { Text = heads[i].name, Foreground = Res("TextSecondary"), FontSize = 12, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center } };
                ToolTip.SetTip(h, heads[i].tip); ToolTip.SetShowDelay(h, 200);
                Grid.SetColumn(h, i + 1); head.Children.Add(h);
            }
            for (int g = 0; g <= rows.Count; g++)
            {
                int at = g;
                var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = Res("TextSecondary"), Opacity = 0.2, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                gaps.Add(line); Put(line, 1 + 2 * g, 1); Grid.SetColumnSpan(line, 9);
                var add = new Button { Content = new PathIcon { Data = Avalonia.Media.Geometry.Parse("M19,13H13V19H11V13H5V11H11V5H13V11H19V13Z"), Width = 13, Height = 13, Foreground = Brushes.White },
                    Tag = "add", Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                add.Classes.Add("primary");
                ToolTip.SetTip(add, rows.Count == 0 ? "Aggiungi un elemento" : g == 0 ? "Aggiungi un elemento sul bordo sinistro" : g == rows.Count ? "Aggiungi un elemento sul bordo destro" : $"Aggiungi un elemento tra «{rows[g - 1].Name}» e «{rows[g].Name}»");
                // sulla mappa: i due bordi tra cui entrerà, anche mentre si sceglie il tipo
                add.PointerEntered += (_, _) => { if (dragFrom < 0) { Light(-1); Between(at); } };
                add.PointerExited += (_, _) => { if (!pickPage.IsVisible) Map.HighlightGap = null; };
                add.Click += (_, _) => { Pick(at); Between(at); };
                Put(add, 1 + 2 * g, 0);
                if (g < rows.Count)
                {
                    var band = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(-4, 0), IsHitTestVisible = false };
                    bands.Add(band); Put(band, 2 + 2 * g, 0); Grid.SetColumnSpan(band, 10);
                    int c = 0; foreach (var x in rows[g].Cells) Put(x, 2 + 2 * g, c++);
                }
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
            RepeatButton Plus(string text, int dir)
            {
                // senza fuoco: si continua a scrivere nella casella, e Invio conferma
                var b = new RepeatButton { Content = text, Tag = dir < 0 ? "less" : "more", Width = 24, Height = 26, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), FontSize = 15, Focusable = false, Delay = 450, Interval = 110,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetShowOnDisabled(b, true);
                b.Click += (_, _) => { if (Step(q, dir) is { } to) q.W.Text = NumText(to); };
                return b;
            }
            q.Less = Plus("−", -1); q.More = Plus("+", 1); q.W.Width = 62;
            q.WCell = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { q.Less, q.W, q.More } };
            q.Lo.Text = MinText(e?.Width ?? 0, e?.DeltaMinus, t, q.Min(mins), mins);
            ToolTip.SetTip(q.Lo, "Larghezza minima consentita. Rossa se è più piccola del minimo del tipo"); ToolTip.SetTip(q.Hi, "Larghezza massima consentita. Vuoto = quanto serve");
            Button Half(string text, string tag, string tip, CornerRadius r)
            {
                var b = new Button { Content = text, Tag = tag, Width = 76, MinWidth = 0, Padding = new Thickness(0, 7), FontSize = 12.5, CornerRadius = r, HorizontalContentAlignment = HorizontalAlignment.Center };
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
            ToolTip.SetTip(q.Cus, "Riempie lo spazio tra i vicini, con variatori di sezione lunghi almeno 5 m. Gli altri si stringono solo dove non basta. Se sono più di uno, si dividono lo spazio in proporzione alle larghezze indicate. Se la larghezza è costante, o arriva al Max, lo spazio che resta è vuoto: metà a destra e metà a sinistra");
            // non si vede nella tabella: tiene la scelta fatta nel riquadro dell'elemento
            q.Str = new CheckBox { IsChecked = e?.Straight ?? false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            // costante = non può cambiare in nessuna direzione
            q.Var = true; q.SetVar(e is not { StackFixed: true });
            if (!q.Var) keepLo = keepHi = null;   // era costante: da variabile parte dal minimo del tipo, senza massimo
            // un cuscinetto non può essere anche opzionale o dritto
            q.Cus.IsCheckedChanged += (_, _) => { if (q.Cus.IsChecked == true) q.Opt.IsChecked = q.Str.IsChecked = false; };
            q.Str.IsCheckedChanged += (_, _) => { if (q.Str.IsChecked == true) q.Cus.IsChecked = false; Refresh(); };
            q.Opt.IsCheckedChanged += (_, _) => { if (q.Opt.IsChecked == true) q.Cus.IsChecked = false; };
            q.Res = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontWeight = FontWeight.SemiBold };
            var label = new TextBlock { Text = q.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(label, 1);
            q.Title = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Brush.Parse(MapCanvas.Hex(t)), VerticalAlignment = VerticalAlignment.Center },
                    label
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
                int gap = rows.Count(r => r.WCell.Bounds.Center.Y < y);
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
        void ShowPick(bool on) { Light(-1); Map.HighlightGap = null; page.IsVisible = !on; pickPage.IsVisible = on; go.IsDefault = cancel.IsCancel = !on; }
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
            pickPage.Children.Add(new ScrollViewer { MaxHeight = room, Content = list }); pickPage.Children.Add(no);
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
            pickPage.Children.Add(new ScrollViewer { MaxHeight = room - 30, Content = grid }); pickPage.Children.Add(bar);
            ShowPick(true);
        }
        var minBtn = new Button { Content = "Minimi per tipo…", VerticalAlignment = VerticalAlignment.Center }; minBtn.Classes.Add("link");
        minBtn.Click += (_, _) => EditMins();
        distBox.TextChanged += (_, _) => Refresh();
        var distCell = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = {
            new TextBlock { Text = "Distanza min. nodi", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }, distBox, new TextBlock { Text = "m", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center } } };
        ToolTip.SetTip(distCell, "Distanza minima, sull'interasse, tra due punti in cui gli elementi cambiano direzione o larghezza.\nPiù è grande, meno gli elementi seguono le sporgenze dei bordi (e più spazio può restare vuoto). 0 = seguono i bordi in ogni punto.\nNelle curve dolci i punti restano più fitti. Vale per questo stack.");

        _optimizeKey = ke =>
        {
            if (ke.Key != Key.Escape) return false;
            if (dragFrom >= 0) EndDrag(false); else if (pickPage.IsVisible) ShowPick(false); else return false;
            return true;
        };
        // chiude il riquadro: con v restano i valori confermati, senza torna tutto com'era
        void Done(List<Editor.StackRow>? v, bool optimize)
        {
            if (_closeOptimize == null) return;
            _closeOptimize = null; _optimizeKey = null; _optimizeChanged = null; _confirmOptimize = null; _optimizeValid = null; Map.HighlightId = 0; Map.HighlightGap = null; Map.HereLines = new List<(V2, V2, string)>();
            Map.PointerWorldMoved -= Moved; OptimizeHost.SizeChanged -= Sized; OptimizeHost.IsVisible = false; OptimizeHost.Child = null;
            preview.End(v, optimize, v == null ? null : mins, v == null ? null : dist);
            UpdatePanels(); Map.Focus();
        }
        void Sized(object? _, SizeChangedEventArgs e) => Map.Covered = new Thickness(0, 56, 0, e.NewSize.Height + 12);
        _closeOptimize = () => Done(null, false);
        _optimizeValid = () => go.IsEnabled && Read() != null;
        _optimizeChanged = () => Read() == null || preview.Changed();
        _confirmOptimize = () => { if (Read() is not { } v) return false; Done(v, true); return true; };

        putBack.Click += (_, _) => { if (removed is { } r) { removed = null; rows.Insert(Math.Min(r.at, rows.Count), r.row); Rebuild(); } };
        go.Click += (_, _) => { if (Read() is { } v) Done(v, true); };
        ToolTip.SetTip(back, "Toglie l'ottimizzazione: ogni elemento torna alla larghezza indicata, a partire dal suo bordo");
        back.Click += (_, _) => { if (Read() is { } v) Done(v, false); };
        cancel.Click += (_, _) => Done(null, false);
        ToolTip.SetTip(go, "Tiene i cambiamenti che vedi sulla mappa. Se chiudi senza confermare tornano i valori di prima");
        var foot = new DockPanel { MinHeight = 38 };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { cancel, go } };
        DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right);
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = { back, distCell, minBtn, putBack } };
        DockPanel.SetDock(left, Dock.Left); foot.Children.Add(left);
        // il messaggio sta tra i pulsanti: una riga in meno sopra la mappa
        foot.Children.Add(new StackPanel { Spacing = 2, Margin = new Thickness(16, 0), VerticalAlignment = VerticalAlignment.Center, Children = { msg, warn } });
        page.Children.Add(new StackPanel { Children = { head, new ScrollViewer { MaxHeight = room - 20, Content = table } } }); page.Children.Add(foot);
        var card = new Border { Margin = new Thickness(0), Padding = new Thickness(14, 10), Child = new Panel { MaxWidth = 1400, Children = { page, pickPage } } };
        card.Classes.Add("card");
        foreach (var e in kids) rows.Add(NewRow(e, e.Type));
        Rebuild();
        Map.PointerWorldMoved += Moved; OptimizeHost.SizeChanged += Sized; OptimizeHost.Child = card; OptimizeHost.IsVisible = true;
        UpdatePanels();
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_closeOptimize == null) return;
            if (rows.Count > 0) rows[0].W.Focus();
            preview.Reveal(OptimizeHost.Bounds.Height + 12);
        }, Avalonia.Threading.DispatcherPriority.Background);
    }
}
