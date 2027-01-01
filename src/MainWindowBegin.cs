namespace CicloCAD;

/// <summary>
/// Stato «Inizio»: in un progetto dove non c'è ancora niente, al posto della navigazione un riquadro al centro chiede come cominciare,
/// con il disegno libero o con uno stack.
/// </summary>
public partial class MainWindow
{
    /// <summary>Progetto in cui il riquadro è stato chiuso con ✕: lì non torna più.</summary>
    Model.Project? _beginClosed;

    static bool NothingDrawn(Model.Project p) => p.Elements.Count == 0 && p.Markings.Count == 0 && p.Driveways.Count == 0 && p.Maneuvers.Count == 0
        && p.Sections.Count == 0 && p.Photos.Count == 0 && p.Annotations.Count == 0;

    bool BeginOpen => _ed.Data != null && _layersConfirmed && !_startOverlay && !ReferenceEquals(_beginClosed, _ed.Project) && NothingDrawn(_ed.Project)
        && _ed.Mode == Model.Mode.Idle && !_addOpen && _leftBox < 0 && !_ed.HasPick && _ed.AssignGroup == 0 && Map.Tool == Controls.MapCanvas.NoteTool.None
        && !Map3D.IsVisible && !PhotoHost.IsVisible && !_ed.Previewing;

    void InitBegin()
    {
        BeginFreeBtn.Click += (_, _) => OpenAddCard();
        BeginStackBtn.Click += (_, _) => StartNewStack();
        BeginCloseBtn.Click += (_, _) => { _beginClosed = _ed.Project; Map.Focus(); UpdatePanels(); };
    }

    /// <summary>Come «+ Elemento» › Stack: resta da scegliere solo se regolare o irregolare.</summary>
    void StartNewStack() { OpenAddCard(); ChooseType(Model.ElementType.Stack); }

    void UpdateBegin() => BeginCard.IsVisible = BeginFreeAnim.Playing = BeginStackAnim.Playing = BeginOpen;
}
