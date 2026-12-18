using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Pulsante «WMS»: servizi tematici delle Regioni (catasto, carte tecniche…) sopra le ortofoto, o link incollati.</summary>
public partial class MainWindow
{
    readonly List<OrthoSource> _wmsAll = new();
    object? _wmsData;

    void InitWms()
    {
        _wmsAll.AddRange(WmsCatalog.Builtins());
        foreach (var l in _settings.WmsLinks)
            _wmsAll.Add(new OrthoSource { Id = l.Id, Name = l.Name, Url = l.Url, Credit = l.Name, Overlay = true });

        WmsBtn.IsCheckedChanged += (_, _) =>
        {
            WmsPanel.IsVisible = WmsBtn.IsChecked == true;
            if (WmsPanel.IsVisible)
            {
                OrthoBtn.IsChecked = false;   // un riquadro alla volta
                WmsLinkMsg.IsVisible = false;
                BuildWmsList();
            }
            else _settings.Save();
        };
        OrthoBtn.IsCheckedChanged += (_, _) => { if (OrthoBtn.IsChecked == true) WmsBtn.IsChecked = false; };
        WmsCloseBtn.Click += (_, _) => WmsBtn.IsChecked = false;
        WmsOpacity.Value = Math.Clamp(_settings.WmsOpacity, 0.2, 1);
        WebBase.OverlayOpacity = WmsOpacity.Value;
        WmsOpacityText.Text = $"{WmsOpacity.Value * 100:0}%";
        WmsOpacity.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            WebBase.OverlayOpacity = _settings.WmsOpacity = WmsOpacity.Value;
            WmsOpacityText.Text = $"{WmsOpacity.Value * 100:0}%";
        };
        WmsAddBtn.Click += (_, _) => AddWmsLink();
        WmsLinkBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { AddWmsLink(); e.Handled = true; } };
        WebBase.StatusChanged += () => { if (WmsPanel.IsVisible) BuildWmsList(); };
        ApplyWms();
    }

    /// <summary>Da chiamare quando cambia il progetto aperto: livello e sistema delle immagini dipendono dalla zona.</summary>
    void WmsCheckData()
    {
        if (ReferenceEquals(_wmsData, _ed.Data)) return;
        _wmsData = _ed.Data;
        foreach (var s in _wmsAll) { s.Layer = null; s.Error = null; }
        ApplyWms();
        if (WmsPanel.IsVisible) BuildWmsList();
    }

    /// <summary>Passa alla mappa i servizi accesi (caricando la descrizione di quelli che ancora mancano).</summary>
    void ApplyWms()
    {
        WebBase.OverlayLayers.Clear();
        foreach (var s in _wmsAll.Where(s => _settings.WmsOn.Contains(s.Id)))
        {
            if (s.Caps == null) { _ = LoadWmsCaps(s); continue; }
            if (s.Layer == null) ChooseWmsLayer(s);
            if (s.Layer != null) WebBase.OverlayLayers.Add(s);
        }
        WmsDot.IsVisible = _settings.WmsOn.Count > 0;
        WebBase.NotifyChanged();
    }

    async Task LoadWmsCaps(OrthoSource s)
    {
        if (s.Loading) return;
        s.Loading = true; s.Error = null;
        if (WmsPanel.IsVisible) BuildWmsList();
        try
        {
            s.Caps = await TileFetcher.Caps(s.Url);
            if (!s.Builtin && s.Name == HostOf(s.Url) && s.Caps.Title.Length > 0)
            {
                s.Name = s.Credit = s.Caps.Title;
                if (_settings.WmsLinks.FirstOrDefault(l => l.Id == s.Id) is { } link) { link.Name = s.Name; _settings.Save(); }
            }
        }
        catch (Exception e) { s.Error = e.Message; }
        s.Loading = false;
        ApplyWms();
        if (WmsPanel.IsVisible) BuildWmsList();
    }

    void ChooseWmsLayer(OrthoSource s)
    {
        if (s.Caps == null || _ed.Data == null) return;
        s.Layer = _settings.WmsLayer.TryGetValue(s.Id, out var n) ? s.Caps.Layers.FirstOrDefault(l => l.Name == n) : null;
        s.Layer ??= s.Caps.OverlayLayer(s.LayerHint);
        s.Crs = WmsCaps.PickCrs(s.Layer, new GeoRef(_ed.Data));
    }

    void AddWmsLink()
    {
        var url = OrthoSource.CleanUrl(WmsLinkBox.Text ?? "");
        WmsLinkMsg.IsVisible = false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
        {
            WmsLinkMsg.Text = "Il link deve iniziare con http:// o https://";
            WmsLinkMsg.IsVisible = true;
            return;
        }
        var id = "wmslink-" + TileFetcher.Hash(url);
        var s = _wmsAll.FirstOrDefault(x => x.Id == id || x.Url == url);
        if (s == null)
        {
            s = new OrthoSource { Id = id, Name = u.Host, Url = url, Credit = u.Host, Overlay = true };
            _wmsAll.Add(s);
            _settings.WmsLinks.Add(new AppSettings.OrthoLink { Id = id, Name = s.Name, Url = url });
        }
        if (!_settings.WmsOn.Contains(s.Id)) _settings.WmsOn.Add(s.Id);
        _settings.Save();
        WmsLinkBox.Text = "";
        ApplyWms();
        BuildWmsList();
    }

    void SetWmsOn(OrthoSource s, bool on)
    {
        _settings.WmsOn.Remove(s.Id);
        if (on) _settings.WmsOn.Add(s.Id);   // l'ultimo acceso sta sopra agli altri
        if (on && s.Caps == null) s.Error = null;
        _settings.Save();
        ApplyWms();
        BuildWmsList();
    }

    void RemoveWmsLink(OrthoSource s)
    {
        _wmsAll.Remove(s);
        _settings.WmsOn.Remove(s.Id);
        _settings.WmsLinks.RemoveAll(l => l.Id == s.Id);
        _settings.WmsLayer.Remove(s.Id);
        _settings.Save();
        ApplyWms();
        BuildWmsList();
    }

    // ───────────── riquadro ─────────────

    void BuildWmsList()
    {
        WmsList.Children.Clear();
        var ll = ProjectLatLon();
        var builtin = _wmsAll.Where(s => s.Builtin).ToList();
        var links = _wmsAll.Except(builtin).ToList();
        WmsSection("LINK AGGIUNTI", links, false);
        var italy = builtin.Where(s => s.Area == null).ToList();
        if (ll is { } p)
        {
            var here = builtin.Where(s => s.Area != null && s.Covers(p.lat, p.lon)).ToList();
            WmsSection("NELLA ZONA DEL PROGETTO", here.Concat(italy), here.Select(s => s.Region).Distinct().Count() > 1);
            var other = builtin.Except(here).Except(italy).ToList();
            foreach (var g in other.GroupBy(s => s.Region)) WmsSection(g.Key.ToUpperInvariant(), g, false);
        }
        else foreach (var g in builtin.GroupBy(s => s.Region)) WmsSection(g.Key.ToUpperInvariant(), g, false);
    }

    void WmsSection(string title, IEnumerable<OrthoSource> list, bool withRegion)
    {
        var l = list.ToList();
        if (l.Count == 0) return;
        WmsList.Children.Add(new TextBlock { Text = title, Classes = { "step" }, Margin = new Thickness(0, WmsList.Children.Count == 0 ? 0 : 10, 0, 4) });
        foreach (var s in l) WmsList.Children.Add(WmsRow(s, withRegion || s.Region == "Italia"));
    }

    Control WmsRow(OrthoSource s, bool withRegion)
    {
        bool on = _settings.WmsOn.Contains(s.Id);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
        var eye = new ToggleButton
        {
            Classes = { "layerflag" }, IsChecked = on, VerticalAlignment = VerticalAlignment.Top,
            Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(on ? "IconEye" : "IconEyeOff")!, Width = 16, Height = 16 },
        };
        ToolTip.SetTip(eye, on ? "Nascondi" : "Mostra sulla mappa");
        eye.IsCheckedChanged += (_, _) => SetWmsOn(s, eye.IsChecked == true);
        g.Children.Add(eye);

        var txt = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var name = withRegion && s.Region.Length > 0 ? $"{s.Region} – {s.Name}" : s.Name;
        txt.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (IBrush)this.FindResource(on ? "TextPrimary" : "TextSecondary")! });
        ToolTip.SetTip(txt, s.Url);
        if (s.Loading)
            txt.Children.Add(new TextBlock { Text = "collegamento al servizio…", FontSize = 11, Foreground = (IBrush)this.FindResource("TextTertiary")! });
        else if (s.Error is { } err && on)
            txt.Children.Add(new TextBlock { Text = "⚠ " + err, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("WarnBrush")! });
        else if (on && s.Caps is { } caps && caps.Layers.Count > 1)
        {
            // tutti i livelli con un nome: anche i gruppi, che mostrano insieme i livelli che contengono
            var cb = new ComboBox { ItemsSource = caps.Layers, SelectedItem = s.Layer, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28, Padding = new Thickness(8, 2) };
            cb.SelectionChanged += (_, _) =>
            {
                if (cb.SelectedItem is not WmsLayer wl || ReferenceEquals(wl, s.Layer) || _ed.Data == null) return;
                s.Layer = wl; s.Crs = WmsCaps.PickCrs(wl, new GeoRef(_ed.Data)); s.Error = null;
                _settings.WmsLayer[s.Id] = wl.Name; _settings.Save();
                ApplyWms();
            };
            txt.Children.Add(cb);
        }
        else if (s.Credit.Length > 0 && s.Credit != s.Name)
            txt.Children.Add(new TextBlock { Text = s.Credit, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (IBrush)this.FindResource("TextTertiary")! });
        Grid.SetColumn(txt, 1);
        g.Children.Add(txt);

        if (!s.Builtin)
        {
            var del = new Button { Content = "✕", Padding = new Thickness(7, 2), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top,
                Foreground = (IBrush)this.FindResource("TextTertiary")! };
            ToolTip.SetTip(del, "Togli questo link");
            del.Click += (_, _) => RemoveWmsLink(s);
            Grid.SetColumn(del, 2);
            g.Children.Add(del);
        }
        return new Border { Child = g, Padding = new Thickness(2, 3), CornerRadius = new CornerRadius(6) };
    }
}
