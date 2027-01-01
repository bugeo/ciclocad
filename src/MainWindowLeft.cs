using Avalonia;
using Avalonia.Controls;

namespace CicloCAD;

/// <summary>
/// Linguette sul bordo sinistro della mappa: ognuna apre accanto a sé un riquadro verticale con il solo suo contenuto, sopra la mappa, che resta
/// ferma. Il riquadro si chiude con ✕, Esc o un altro clic sulla linguetta, e lascia il posto alle sezioni e al disegno.
/// </summary>
public partial class MainWindow
{
    /// <summary>Riquadro aperto: 0 gruppi, 1 fotoinserimenti, 2 sezioni, 3 elementi, 4 livelli; −1 nessuno.</summary>
    int _leftBox = -1;

    bool LeftShown => _ed.Data != null && !PhotoHost.IsVisible && !_ed.Previewing;
    /// <summary>Finché i livelli non sono confermati il loro riquadro resta aperto.</summary>
    bool LeftBoxOpen => LeftShown && !ShowLayersFoundCard && (!_layersConfirmed || _leftBox >= 0);

    /// <summary>Altezza della mappa coperta in basso da un riquadro, o dai pulsanti.</summary>
    double BottomSpace => OptimizeHost.IsVisible ? OptimizeHost.Bounds.Height + 12 : SectionOpen ? SectionSpace : 64;
    /// <summary>Larghezza della mappa coperta a sinistra dalle linguette e dal riquadro aperto.</summary>
    double LeftSpace => LeftBoxOpen ? LeftBox.Margin.Left + LeftBox.Width : 0;

    Button[] RailTabs => new[] { RailTab0, RailTab1, RailTab2, RailTab3, RailTab4 };

    void InitLeftBox()
    {
        foreach (var b in RailTabs)
            b.Click += (_, _) => { int t = int.Parse((string)b.Tag!); if (_leftBox == t) CloseLeftBox(); else OpenLeftBox(t); };
        LeftBoxClose.Click += (_, _) => CloseLeftBox();
        LeftBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape && _leftBox >= 0) { CloseLeftBox(); e.Handled = true; } };   // anche dalla casella di ricerca
    }

    void OpenLeftBox(int tab)
    {
        // un riquadro alla volta
        if (_ed.ShownSection != null) { _ed.PinnedSection = null; _ed.SelectSection(null); }
        _addOpen = false; _leftBox = tab;
        UpdatePanels();
    }

    void CloseLeftBox()
    {
        if (LeftBox.IsKeyboardFocusWithin) Map.Focus();   // un nome in corso di scrittura si conferma
        _leftBox = -1;
        UpdatePanels();
    }

    /// <summary>Aprendo una sezione o disegnando il riquadro lascia il posto.</summary>
    void YieldLeftBox()
    {
        if (_leftBox >= 0 && (_ed.Data == null || SectionOpen || _addOpen || _ed.Mode is not (Model.Mode.Idle or Model.Mode.HideFeatures))) _leftBox = -1;
    }

    void ApplyLeftBox()
    {
        int tab = _layersConfirmed ? _leftBox : 4;
        LeftBox.IsVisible = LeftBoxOpen;
        // accanto alle linguette; sotto restano in vista i pulsanti e la scala. Scegliendo i ruoli le linguette non ci sono ancora
        LeftBox.Margin = _layersConfirmed ? new Thickness(78, 14, 0, 112) : new Thickness(12, 14, 0, 60);
        LeftBox.Width = _layersConfirmed ? 300 : 360;
        LeftBoxClose.IsVisible = _layersConfirmed;
        SetActive(LeftBoxCard, !_layersConfirmed);
        var boxes = new Control[] { GroupsBox, PhotosBox, SectionsBox, ElementsBox, LayersCard };
        for (int i = 0; i < boxes.Length; i++) { boxes[i].IsVisible = i == tab; RailTabs[i].Classes.Set("on", i == tab); }
        LeftRail.IsVisible = LeftShown && _layersConfirmed;
    }

    /// <summary>Le coordinate restano visibili sopra il riquadro della sezione, se arriva fin lì.</summary>
    void LiftCoords() =>
        CoordBox.RenderTransform = SectionOpen && !RightPanel.IsVisible ? new Avalonia.Media.TranslateTransform(0, 48 - BottomSpace) : null;
}
