using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>
/// Colonna di sinistra: sta sempre sopra la mappa, che non si sposta quando la colonna si apre o si chiude.
/// Con la puntina resta aperta; senza, al suo posto ci sono cinque linguette sul bordo della mappa: si apre con un clic e si
/// richiude al primo clic fuori.
/// </summary>
public partial class MainWindow
{
    /// <summary>Senza puntina: la colonna è aperta per il momento.</summary>
    bool _leftOpen;
    /// <summary>Puntina quando l'utente non l'ha mai toccata: spenta sugli schermi piccoli.</summary>
    bool _leftPinDefault = true;
    bool LeftPinned => _settings.LeftPinned ?? _leftPinDefault;

    /// <summary>Larghezza della mappa coperta in modo stabile: la colonna fissata.</summary>
    double LeftSpace => LeftShown && (LeftPinned || !_layersConfirmed) ? LeftColumn.Width : 0;
    /// <summary>Non c'è nella schermata iniziale, nel fotoinserimento e con «Ottimizza» aperto.</summary>
    bool LeftShown => _ed.Data != null && !PhotoHost.IsVisible && !_ed.Previewing;

    void InitLeftColumn()
    {
        // il margine negativo la toglie dallo spazio della finestra: la mappa passa sotto
        LeftColumn.Margin = new Thickness(0, 0, -LeftColumn.Width, 0); LeftColumn.ZIndex = 10;
        foreach (var b in new[] { RailTab0, RailTab1, RailTab2, RailTab3 })
            b.Click += (_, _) => { _leftTab = int.Parse((string)b.Tag!); OpenLeftColumn(); UpdatePanels(); };
        RailTab4.Click += (_, _) => { OpenLeftColumn(layers: true); UpdatePanels(); };
        LeftPinBtn.Click += (_, _) =>
        {
            _settings.LeftPinned = LeftPinBtn.IsChecked == true;
            _settings.Save();
            _leftOpen = true;   // tolta la puntina, la colonna si chiude al primo clic fuori
            ApplyLeftColumn();
        };
        // il clic fuori chiude la colonna e arriva comunque a quello che c'è sotto
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!_leftOpen || LeftPinned || e.Source is not Visual v) return;
            if (TopLevel.GetTopLevel(v) != this || v == LeftColumn || LeftColumn.IsVisualAncestorOf(v)) return;   // menu e tendine sono finestre a parte
            CloseLeftColumn();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Opened += (_, _) =>
        {
            _leftPinDefault = !ScreenSize.IsSmall(ScreenSize.Inches(this));
            ApplyLeftColumn();
        };
    }

    /// <summary>Colonna aperta dalla linguetta «Livelli»: si vede solo quel riquadro. Fissata con la puntina torna intera.</summary>
    bool _leftLayers;
    bool LayersOnly => _leftLayers && _leftOpen && !LeftPinned && _layersConfirmed;

    void OpenLeftColumn(bool layers = false) { _leftOpen = true; _leftLayers = layers; ApplyLeftColumn(); }

    /// <summary>Confermati, i livelli di base stanno in fondo; mentre si scelgono i ruoli, o aperti dalla loro linguetta, prendono tutta la colonna.</summary>
    void LayoutLeftColumn()
    {
        bool only = LayersOnly, bottom = _layersConfirmed && !only || !LayersCard.IsVisible;
        LeftScroll.IsVisible = !only;
        LeftGrid.RowDefinitions[0].Height = bottom ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        LeftGrid.RowDefinitions[1].Height = bottom ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        LayersCard.VerticalAlignment = only ? Avalonia.Layout.VerticalAlignment.Top : Avalonia.Layout.VerticalAlignment.Stretch;
        LayersCard.Margin = new Thickness(16, only ? 52 : 8, 16, 14);   // sopra resta la puntina
    }

    void CloseLeftColumn()
    {
        if (LeftColumn.IsKeyboardFocusWithin) Map.Focus();   // un nome in corso di scrittura si conferma
        _leftOpen = false;
        ApplyLeftColumn();
    }

    void ApplyLeftColumn()
    {
        bool shown = LeftShown;
        bool docked = LeftPinned || !_layersConfirmed;           // i livelli da confermare stanno nella colonna
        LeftColumn.IsVisible = shown && (docked || _leftOpen);
        LeftRail.IsVisible = shown && !LeftColumn.IsVisible;
        LayoutLeftColumn();
        MapOverlay.Margin = new Thickness(LeftSpace, 0, 0, 0);
        Map.Covered = new Thickness(LeftSpace, Map.Covered.Top, Map.Covered.Right, Map.Covered.Bottom);
        Map.InvalidateVisual();   // la scala si sposta con lo spazio coperto
        LeftPinBtn.IsVisible = _layersConfirmed;
        LeftPinBtn.IsChecked = LeftPinned;
        LeftPinIcon.Data = (Avalonia.Media.Geometry)this.FindResource(LeftPinned ? "IconPin" : "IconPinOutline")!;
        ToolTip.SetTip(LeftPinBtn, LeftPinned ? "La colonna resta aperta: clic per farla richiudere da sola" : "Tieni aperta la colonna");
    }
}
