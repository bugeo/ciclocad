namespace CicloCAD;

/// <summary>
/// Stato «Inizio»: in un progetto ancora senza elementi il pulsante «Inizia a disegnare» apre al centro un riquadro che chiede come
/// cominciare, con il disegno libero o con uno stack. Dal primo elemento in poi ci sono «+ Elemento» e «+ Stack».
/// </summary>
public partial class MainWindow
{
    /// <summary>Riquadro aperto con «Inizia a disegnare».</summary>
    bool _begin;

    bool BeginOpen => _begin && _ed.Data != null && _layersConfirmed && !_startOverlay && _ed.Project.Elements.Count == 0
        && _ed.Mode == Model.Mode.Idle && !_addOpen && _leftBox < 0 && !_ed.HasPick && _ed.AssignGroup == 0 && Map.Tool == Controls.MapCanvas.NoteTool.None
        && !Map3D.IsVisible && !PhotoHost.IsVisible && !_ed.Previewing;

    void InitBegin()
    {
        MapBeginBtn.Click += (_, _) => { SetNoteTool(Controls.MapCanvas.NoteTool.None); _leftBox = -1; _begin = true; UpdatePanels(); };
        BeginFreeBtn.Click += (_, _) => OpenAddCard();
        BeginStackBtn.Click += (_, _) => StartNewStack();
        BeginCloseBtn.Click += (_, _) => CloseBegin();
    }

    void CloseBegin() { _begin = false; Map.Focus(); UpdatePanels(); }

    /// <summary>Come «+ Elemento» › Stack: resta da scegliere solo se regolare o irregolare.</summary>
    void StartNewStack() { OpenAddCard(); ChooseType(Model.ElementType.Stack); }

    /// <summary>Appena si fa altro (si disegna, si apre una linguetta, il 3D, la penna…) il riquadro si chiude.</summary>
    void UpdateBegin() => _begin = BeginCard.IsVisible = BeginFreeAnim.Playing = BeginStackAnim.Playing = BeginOpen;
}
