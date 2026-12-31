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

/// <summary>Finestra principale: annulla e ripeti.</summary>
public partial class MainWindow
{
    // ───────────── Annulla / Ripeti ─────────────
    // Dopo ogni modifica completata si tiene una copia del progetto (come quando si salva): Annulla torna alla copia precedente.

    readonly List<string> _undo = new(), _redo = new();
    string? _histSnap;
    bool _restoring;
    const int MaxHistory = 100;

    void ResetHistory()
    {
        _undo.Clear(); _redo.Clear();
        _histSnap = _ed.Data != null ? Snapshot() : null;
        UpdateUndoMenu();
    }

    bool _histPending;
    /// <summary>Le notifiche dello stesso momento diventano un solo passo: si registra appena l'operazione è finita.</summary>
    void ScheduleHistory()
    {
        if (_restoring || _ed.Previewing || _ed.Data == null || _histPending) return;
        _histPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { _histPending = false; RecordHistory(); }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Se il progetto è cambiato (e non si sta disegnando), la versione precedente va nella cronologia.</summary>
    void RecordHistory()
    {
        if (_restoring || _ed.Previewing || _ed.Data == null || _ed.Mode is not (Mode.Idle or Mode.HideFeatures)) return;
        var snap = Snapshot();
        if (_histSnap == null) { _histSnap = snap; UpdateUndoMenu(); return; }
        if (snap == _histSnap) return;
        _undo.Add(_histSnap);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
        _histSnap = snap;
        UpdateUndoMenu();
    }

    public void Undo()
    {
        if (_ed.Data == null) return;
        if (_ed.Mode is not (Mode.Idle or Mode.HideFeatures)) { CancelCurrent(); return; }   // prima si annulla il disegno in corso (nascondendo oggetti si annulla l'ultimo)
        RecordHistory();
        if (_undo.Count == 0) { _ed.Message = "Niente da annullare."; _ed.NotifyAll(); return; }
        _redo.Add(_histSnap!);
        var prev = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Restore(prev);
        _ed.Message = $"Annullato. ({_undo.Count} {(_undo.Count == 1 ? "passo" : "passi")} ancora da annullare)";
        _ed.NotifyAll();
    }

    public void Redo()
    {
        if (_ed.Data == null || _ed.Mode != Mode.Idle) return;
        RecordHistory();
        if (_redo.Count == 0) { _ed.Message = "Niente da ripetere."; _ed.NotifyAll(); return; }
        _undo.Add(_histSnap!);
        var next = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        Restore(next);
        _ed.Message = "Ripetuto.";
        _ed.NotifyAll();
    }

    /// <summary>Annulla e Ripeti dal menu o da tastiera. Con modifiche in «Ottimizza» Annulla scarta quelle, come interrompe un disegno in corso.</summary>
    async Task UndoRedo(bool redo)
    {
        if (_ed.Previewing)
        {
            bool changed = _optimizeChanged?.Invoke() == true;
            if (!await LeaveOptimize(discard: true) || changed && !redo) return;
        }
        if (redo) Redo(); else Undo();
    }

    void CancelCurrent()
    {
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
        else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
        else _ed.CancelDraft();
    }

    static bool SameHidden(Dictionary<string, List<string>>? a, Dictionary<string, List<string>>? b)
    {
        if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
        if (a == null || b == null) return true;
        foreach (var (k, v) in a) if (!b.TryGetValue(k, out var w) || !v.OrderBy(x => x).SequenceEqual(w.OrderBy(x => x))) return false;
        return true;
    }

    /// <summary>Rimette il progetto com'era in quella copia, tenendo selezionato (se c'è ancora) lo stesso elemento o la stessa sezione.</summary>
    void Restore(string json)
    {
        if (_ed.Data is not { } d) return;
        _restoring = true;
        try
        {
            int? selId = _ed.Selected?.Id, secId = _ed.SelectedSection?.Id;
            var dto = ProjectFile.FromJson(json);
            var proj = ProjectFile.ToProject(dto, d.Origin);
            ProjectFile.LoadPhotos(dto, proj, _projectPath ?? Path.Combine(Path.GetTempPath(), "progetto.ciclo"), d.Origin);
            ProjectFile.ApplyLayerFlags(dto, d);
            if (!SameHidden(d.HiddenFeatures(), dto.HiddenFeatures)) d.ApplyHidden(dto.HiddenFeatures);
            _ed.Project = proj;
            _ed.ClearPick();
            _ed.Selected = selId is { } si ? proj.Find(si) : null;
            _ed.SelectedSection = secId is { } ci ? proj.Sections.FirstOrDefault(s => s.Id == ci) : null;
            if (_photoRef != null && !proj.Photos.Any(p => string.Equals(p.Path, _photoRef.Path, StringComparison.OrdinalIgnoreCase))) ClosePhotoView();
            _histSnap = json;
            Map.InvalidateBackground();
            UpdateUndoMenu();
        }
        finally { _restoring = false; }
    }

    void UpdateUndoMenu()
    {
        UndoMenu.IsEnabled = _undo.Count > 0 || _ed.Previewing || _ed.Mode != Mode.Idle;
        RedoMenu.IsEnabled = _redo.Count > 0;
    }
}
