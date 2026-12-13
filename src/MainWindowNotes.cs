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

/// <summary>Finestra principale: note a mano libera e di testo.</summary>
public partial class MainWindow
{
    // ───────────── note: penna e testo ─────────────

    static readonly string[] NoteColorList = { "#E53935", "#FB8C00", "#FDD835", "#43A047", "#1E88E5", "#8E24AA", "#212121", "#FFFFFF" };
    static readonly double[] PenSizes = { 2, 4, 8 };
    static readonly double[] TextSizes = { 12, 16, 24 };
    Annotation? _editingNote;
    V2 _noteAt;

    void SetupNoteTools()
    {
        PenBtn.Click += (_, _) => SetNoteTool(PenBtn.IsChecked == true ? MapCanvas.NoteTool.Pen : MapCanvas.NoteTool.None);
        TextBtn.Click += (_, _) => SetNoteTool(TextBtn.IsChecked == true ? MapCanvas.NoteTool.Text : MapCanvas.NoteTool.None);
        EraserBtn.Click += (_, _) => SetNoteTool(EraserBtn.IsChecked == true ? MapCanvas.NoteTool.Eraser : _lastNoteTool);
        Map.TextRequested += (w, sp, existing) =>
        {
            CommitNoteText();
            _editingNote = existing; _noteAt = w;
            if (existing != null) { Map.NoteColor = existing.Color; Map.TextSize = existing.Size; BuildNoteBar(); }
            NoteTextBox.Text = existing?.Text ?? "";
            NoteTextBox.FontSize = Map.TextSize;
            NoteTextBox.Foreground = new SolidColorBrush(Color.Parse(Map.NoteColor == "#FFFFFF" ? "#212121" : Map.NoteColor));
            Canvas.SetLeft(NoteTextBox, sp.X - 5); Canvas.SetTop(NoteTextBox, sp.Y - 3);
            NoteTextBox.IsVisible = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { NoteTextBox.Focus(); NoteTextBox.SelectAll(); });
        };
        NoteTextBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) { CommitNoteText(); Map.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _editingNote = null; NoteTextBox.IsVisible = false; Map.Focus(); e.Handled = true; }
        };
        NoteTextBox.LostFocus += (_, _) => CommitNoteText();
        BuildNoteBar();
    }

    MapCanvas.NoteTool _lastNoteTool = MapCanvas.NoteTool.Pen;

    void SetNoteTool(MapCanvas.NoteTool t)
    {
        CommitNoteText();
        if (t is MapCanvas.NoteTool.Pen or MapCanvas.NoteTool.Text) _lastNoteTool = t;
        if (t != MapCanvas.NoteTool.None && _ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else _ed.CancelDraft(); }
        if (t != MapCanvas.NoteTool.None) { _ed.Select(null); }
        Map.Tool = t;
        PenBtn.IsChecked = t == MapCanvas.NoteTool.Pen || (t == MapCanvas.NoteTool.Eraser && _lastNoteTool == MapCanvas.NoteTool.Pen);
        TextBtn.IsChecked = t == MapCanvas.NoteTool.Text || (t == MapCanvas.NoteTool.Eraser && _lastNoteTool == MapCanvas.NoteTool.Text);
        EraserBtn.IsChecked = t == MapCanvas.NoteTool.Eraser;
        NoteBar.IsVisible = t != MapCanvas.NoteTool.None;
        BuildNoteBar();
        Map.Focus();
    }

    /// <summary>Menu sopra penna e testo: colori e dimensioni (del tratto o del testo).</summary>
    void BuildNoteBar()
    {
        bool text = _lastNoteTool == MapCanvas.NoteTool.Text;
        NoteColors.Children.Clear();
        foreach (var c in NoteColorList)
        {
            var cc = c; bool on = string.Equals(Map.NoteColor, c, StringComparison.OrdinalIgnoreCase);
            var b = new Button { Width = 20, Height = 20, Padding = new Avalonia.Thickness(0), CornerRadius = new Avalonia.CornerRadius(10),
                Background = new SolidColorBrush(Color.Parse(c)), BorderThickness = new Avalonia.Thickness(on ? 2.5 : 1),
                BorderBrush = on ? Brushes.White : new SolidColorBrush(Color.Parse("#66FFFFFF")) };
            b.Click += (_, _) => { Map.NoteColor = cc; if (_editingNote != null || NoteTextBox.IsVisible) NoteTextBox.Foreground = new SolidColorBrush(Color.Parse(cc == "#FFFFFF" ? "#212121" : cc)); BuildNoteBar(); };
            NoteColors.Children.Add(b);
        }
        NoteSizes.Children.Clear();
        var sizes = text ? TextSizes : PenSizes;
        foreach (var sz in sizes)
        {
            var s = sz; bool on = Math.Abs((text ? Map.TextSize : Map.PenSize) - sz) < 0.01;
            object content = text
                ? new TextBlock { Text = "A", FontSize = sz * 0.75 + 4, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
                : new Avalonia.Controls.Shapes.Ellipse { Width = sz * 1.3 + 3, Height = sz * 1.3 + 3, Fill = Brushes.White };
            var b = new Button { Width = 28, Height = 28, Padding = new Avalonia.Thickness(0), Content = content,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Background = on ? new SolidColorBrush(Color.Parse("#FF3A414C")) : Brushes.Transparent, BorderThickness = new Avalonia.Thickness(on ? 1.5 : 0), BorderBrush = (IBrush)this.FindResource("AccentBrush")! };
            ToolTip.SetTip(b, text ? $"Testo {sz:0} px" : $"Tratto {sz:0} px");
            b.Click += (_, _) =>
            {
                if (text) { Map.TextSize = s; if (NoteTextBox.IsVisible) NoteTextBox.FontSize = s; } else Map.PenSize = s;
                BuildNoteBar();
            };
            NoteSizes.Children.Add(b);
        }
    }

    void CommitNoteText()
    {
        if (!NoteTextBox.IsVisible) return;
        NoteTextBox.IsVisible = false;
        var txt = (NoteTextBox.Text ?? "").TrimEnd();
        var n = _editingNote; _editingNote = null;
        if (n != null)
        {
            if (txt.Length == 0) _ed.Project.Annotations.Remove(n);
            else { n.Text = txt; n.Color = Map.NoteColor; n.Size = Map.TextSize; }
        }
        else if (txt.Length > 0)
            _ed.Project.Annotations.Add(new Annotation { IsText = true, Pts = new() { _noteAt }, Text = txt, Color = Map.NoteColor, Size = Map.TextSize });
        else return;
        _ed.NotifyAll();
    }

    /// <summary>Scheda della colonna di sinistra: 0 gruppi, 1 fotoinserimenti, 2 sezioni, 3 elementi.</summary>
    /// <summary>Ricerca nelle schede di sinistra: il testo è contenuto nel nome (senza badare a maiuscole e accenti).</summary>
    static bool Match(string? name, string q) =>
        q.Length == 0 || System.Globalization.CultureInfo.GetCultureInfo("it-IT").CompareInfo.IndexOf(name ?? "", q,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    int _leftTab = 0;   // all'avvio si apre il tab Gruppi
    int? _lastSecTab;
    public void SetLeftTab(int t) { _leftTab = t; UpdatePanels(); }

    string _groupSig = "";
    /// <summary>Gruppo di cui si sta scrivendo il nome (0 = nessuno).</summary>
    int _editGroupId;
}
