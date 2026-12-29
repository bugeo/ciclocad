using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>
/// Colonna di sinistra: sta sempre sopra la mappa, che non si sposta quando la colonna si apre o si chiude.
/// Con la puntina resta aperta; senza, si riduce a una striscia con i nomi delle schede, si apre con un clic e si
/// richiude al primo clic fuori.
/// </summary>
public partial class MainWindow
{
    /// <summary>Senza puntina: la colonna è aperta per il momento.</summary>
    bool _leftOpen;
    /// <summary>Puntina quando l'utente non l'ha mai toccata: spenta sugli schermi piccoli.</summary>
    bool _leftPinDefault = true;
    bool LeftPinned => _settings.LeftPinned ?? _leftPinDefault;

    /// <summary>Larghezza della mappa coperta in modo stabile: la colonna fissata o la striscia.</summary>
    double LeftSpace => _ed.Data == null || PhotoHost.IsVisible ? 0 : LeftPinned || !_layersConfirmed ? LeftColumn.Width : LeftRail.Width;

    void InitLeftColumn()
    {
        // i margini negativi le tolgono dallo spazio della finestra: la mappa passa sotto
        foreach (var c in new[] { LeftRail, LeftColumn }) { c.Margin = new Thickness(0, 0, -c.Width, 0); c.ZIndex = 10; }
        foreach (var b in new[] { RailTab0, RailTab1, RailTab2, RailTab3 })
            b.Click += (_, _) => { _leftTab = int.Parse((string)b.Tag!); OpenLeftColumn(); UpdatePanels(); };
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

    void OpenLeftColumn() { _leftOpen = true; ApplyLeftColumn(); }

    void CloseLeftColumn()
    {
        if (LeftColumn.IsKeyboardFocusWithin) Map.Focus();   // un nome in corso di scrittura si conferma
        _leftOpen = false;
        ApplyLeftColumn();
    }

    void ApplyLeftColumn()
    {
        bool shown = _ed.Data != null && !PhotoHost.IsVisible;   // non c'è nella schermata iniziale e nel fotoinserimento
        bool docked = LeftPinned || !_layersConfirmed;           // i livelli da confermare stanno nella colonna
        LeftColumn.IsVisible = shown && (docked || _leftOpen);
        LeftRail.IsVisible = shown && !LeftColumn.IsVisible;
        MapOverlay.Margin = new Thickness(LeftSpace, 0, 0, 0);
        MainStatusBar.Padding = new Thickness(LeftSpace + 12, 4, 12, 4);
        Map.Covered = new Thickness(LeftSpace, Map.Covered.Top, Map.Covered.Right, Map.Covered.Bottom);
        Map.InvalidateVisual();   // la scala si sposta con lo spazio coperto
        LeftPinBtn.IsVisible = _layersConfirmed;
        LeftPinBtn.IsChecked = LeftPinned;
        LeftPinIcon.Data = (Avalonia.Media.Geometry)this.FindResource(LeftPinned ? "IconPin" : "IconPinOutline")!;
        ToolTip.SetTip(LeftPinBtn, LeftPinned ? "La colonna resta aperta: clic per farla richiudere da sola" : "Tieni aperta la colonna");
    }
}
