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

/// <summary>Finestra principale: fotoinserimenti.</summary>
public partial class MainWindow
{
    // ───────────── Fotoinserimenti ─────────────

    PhotoView? _photoView;
    PhotoInsertRef? _photoRef;
    string _photoSig = "";
    public bool PhotoViewOpen => PhotoHost.IsVisible;
    public PhotoView? CurrentPhotoView => _photoView;

    async Task NewPhoto()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage o un progetto."); return; }
        var path = await PickOpenImage();
        if (path == null) return;
        var r = EnsurePhotoRef(path);
        await OpenPhotoRef(r);
        await AskPhotoHeightIfNew();
    }

    /// <summary>Foto nuova: per prima cosa da che altezza è stata scattata (tre pulsanti; il clic chiude).</summary>
    public async Task AskPhotoHeightIfNew()
    {
        if (_photoView is not { } pv || !pv.IsNewPhoto) return;
        int k = await ChooseOne("Da che altezza è stata scattata la foto?", "a piedi\n1,7 m", "da Street View\n2,5 m", "da una finestra\n6 m");
        if (k >= 0) pv.SetHeightHintIndex(k);
    }

    async Task<string?> PickOpenImage()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Nuovo fotoinserimento: scegli la foto",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Foto") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.JPG", "*.JPEG", "*.PNG" } } }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public PhotoInsertRef EnsurePhotoRef(string path)
    {
        var full = Path.GetFullPath(path);
        var r = _ed.Project.Photos.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.Path), full, StringComparison.OrdinalIgnoreCase));
        if (r == null)
        {
            r = new PhotoInsertRef { Path = full, Name = Path.GetFileNameWithoutExtension(full) };
            _ed.Project.Photos.Add(r);
            _ed.Message = $"Fotoinserimento «{r.Name}» aggiunto al progetto. Punti, fotocamera e maschera si salvano accanto alla foto; salva il progetto per ritrovarlo nell'elenco.";
        }
        if (_ed.Data != null) ProjectFile.RefreshPhoto(r, _ed.Data.Origin);
        _ed.NotifyAll();
        Map.InvalidateVisual();
        return r;
    }

    /// <summary>Apre il fotoinserimento al posto della mappa centrale (la colonna di sinistra resta).</summary>
    public async Task OpenPhotoRef(PhotoInsertRef r)
    {
        SetLeftTab(1);
        if (_ed.Data == null) return;
        if (_photoRef == r && PhotoHost.IsVisible) { _photoView?.Focus(); return; }
        if (!File.Exists(r.Path)) { Fail($"Non trovo la foto «{r.Path}»."); r.Missing = true; UpdatePhotoList(); return; }
        if (_ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); else _ed.CancelDraft(); }
        ClosePhotoView();
        // il fotoinserimento è uno stato a sé: si chiudono l'aggiunta e le selezioni
        _addOpen = false;
        _ed.Selected = null; _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
        _lastSelKey = null;
        _ed.NotifyAll();
        var v = new PhotoView(_ed);
        _photoView = v; _photoRef = r;
        // se nel fotoinserimento si apre un'altra foto, diventa un altro fotoinserimento del progetto
        v.PhotoOpened += path =>
        {
            if (_photoRef != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_photoRef.Path), StringComparison.OrdinalIgnoreCase)) return;
            _photoRef = EnsurePhotoRef(path);
        };
        v.Saved += _ => { if (_ed.Data != null && _photoRef != null) ProjectFile.RefreshPhoto(_photoRef, _ed.Data.Origin); _photoSig = ""; UpdatePhotoList(); };
        v.CloseRequested += ClosePhotoView;
        PhotoHost.Child = v;
        PhotoHost.IsVisible = true;
        LeftColumn.IsVisible = false;   // il fotoinserimento prende tutta la larghezza
        MainStatusBar.IsVisible = false; // e non serve la riga di stato
        _photoSig = ""; UpdatePhotoList(); UpdateState();
        await v.OpenPhoto(r.Path);
        v.Focus();
    }

    /// <summary>Chiude il fotoinserimento e torna alla mappa (punti, fotocamera e maschera sono già salvati accanto alla foto).</summary>
    public void ClosePhotoView()
    {
        if (_photoView == null) return;
        var r = _photoRef;
        PhotoHost.Child = null; PhotoHost.IsVisible = false;
        LeftColumn.IsVisible = true;
        MainStatusBar.IsVisible = true;
        _photoView = null; _photoRef = null;
        if (r != null && _ed.Data != null) ProjectFile.RefreshPhoto(r, _ed.Data.Origin);
        _photoSig = ""; UpdatePhotoList(); UpdateState();
        Map.InvalidateVisual(); Map.Focus();
    }

    void RemovePhotoRef(PhotoInsertRef r)
    {
        _ed.Project.Photos.Remove(r);
        if (_photoRef == r) ClosePhotoView();
        _ed.Message = $"«{r.Name}» tolto dall'elenco del progetto (la foto e i suoi file restano dove sono).";
        _ed.NotifyAll();
        Map.InvalidateVisual();
    }

    /// <summary>«Adatta vista»: tutta la piantina visibile (livelli mostrati, elementi visibili, sezioni) al massimo
    /// ingrandimento, nell'area della mappa non coperta da pulsanti e riquadri.</summary>
    void FitView()
    {
        IEnumerable<V2> Pts()
        {
            if (_ed.Data is { } d)
                foreach (var l in d.Layers)
                    if (l.Visible && l.Role != 0)
                        foreach (var r in l.Rings) { yield return new V2(r.Box.MinX, r.Box.MinY); yield return new V2(r.Box.MaxX, r.Box.MaxY);
                                                     if (Math.Abs(_ed.Project.ViewRotation) > 1e-9) foreach (var q in r.Pts) yield return q; }
            foreach (var e in _ed.Project.Shown) foreach (var q in e.Polygon) yield return q;
            foreach (var ed in _ed.Project.Edges) if (_ed.Project.IsShown(ed)) foreach (var q in ed.Points) yield return q;
            foreach (var sc in _ed.Project.Sections) { yield return sc.A; yield return sc.B; }
        }
        double right = RightPanel.IsVisible ? RightPanel.Bounds.Width + 24 : 16;
        if (!Map.FitPoints(Pts(), new Avalonia.Thickness(16, 64, right, 64))) Map.ZoomTo(_ed.Extent());
    }
}
