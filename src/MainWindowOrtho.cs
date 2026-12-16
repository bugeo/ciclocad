using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.IO;

namespace CicloCAD;

/// <summary>Mappe di sfondo da internet: pulsante «OSM» e pulsante del satellite con il riquadro delle ortofoto.</summary>
public partial class MainWindow
{
    readonly List<OrthoSource> _orthoAll = new();
    object? _orthoData;

    void InitOrtho()
    {
        _orthoAll.AddRange(OrthoSource.Builtins());
        foreach (var l in _settings.OrthoLinks)
            _orthoAll.Add(new OrthoSource { Id = l.Id, Name = l.Name, Url = l.Url, Credit = l.Name });

        OsmBtn.IsChecked = _settings.OsmOn;
        Map.OsmOn = _settings.OsmOn;
        OsmBtn.IsCheckedChanged += (_, _) =>
        {
            Map.OsmOn = _settings.OsmOn = OsmBtn.IsChecked == true;
            _settings.Save();
            UpdateOsmTip();
        };
        OrthoBtn.IsCheckedChanged += (_, _) =>
        {
            OrthoPanel.IsVisible = OrthoBtn.IsChecked == true;
            if (OrthoPanel.IsVisible) { OrthoLinkMsg.IsVisible = false; BuildOrthoList(); }
            else _settings.Save();
        };
        OrthoCloseBtn.Click += (_, _) => OrthoBtn.IsChecked = false;
        OrthoOpacity.Value = Math.Clamp(_settings.OrthoOpacity, 0.2, 1);
        Map.OrthoOpacity = OrthoOpacity.Value;
        OrthoOpacityText.Text = $"{OrthoOpacity.Value * 100:0}%";
        OrthoOpacity.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            Map.OrthoOpacity = _settings.OrthoOpacity = OrthoOpacity.Value;
            OrthoOpacityText.Text = $"{OrthoOpacity.Value * 100:0}%";
        };
        OrthoAddBtn.Click += (_, _) => AddOrthoLink();
        OrthoLinkBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { AddOrthoLink(); e.Handled = true; } };
        WebBase.StatusChanged += () => { if (OrthoPanel.IsVisible) BuildOrthoList(); UpdateOsmTip(); };
        ApplyOrtho();
    }

    /// <summary>Da chiamare quando cambia il progetto aperto: il livello e il sistema delle immagini dipendono dalla zona.</summary>
    void OrthoCheckData()
    {
        if (ReferenceEquals(_orthoData, _ed.Data)) return;
        _orthoData = _ed.Data;
        foreach (var s in _orthoAll) { s.Layer = null; s.Error = null; }
        ApplyOrtho();
        if (OrthoPanel.IsVisible) BuildOrthoList();
    }

    void UpdateOsmTip()
    {
        ToolTip.SetTip(OsmBtn, Map.OsmError is { } e && Map.OsmOn
            ? "OpenStreetMap: " + e
            : "Mappa OpenStreetMap sotto il disegno: clic per accenderla o spegnerla");
    }

    (double lat, double lon)? ProjectLatLon()
    {
        var d = _ed.Data;
        if (d == null || d.Box.IsEmpty) return null;
        return Wgs84.FromLocal(d, new V2((d.Box.MinX + d.Box.MaxX) / 2, (d.Box.MinY + d.Box.MaxY) / 2));
    }

    /// <summary>Passa alla mappa le ortofoto accese (caricando la descrizione dei servizi che ancora mancano).</summary>
    void ApplyOrtho()
    {
        Map.OrthoLayers.Clear();
        foreach (var s in _orthoAll.Where(s => _settings.OrthoOn.Contains(s.Id)))
        {
            if (s.Caps == null) { _ = LoadOrthoCaps(s); continue; }
            if (s.Layer == null) ChooseOrthoLayer(s);
            if (s.Layer != null) Map.OrthoLayers.Add(s);
        }
        OrthoDot.IsVisible = _settings.OrthoOn.Count > 0;
        WebBase.NotifyChanged();
    }

    async Task LoadOrthoCaps(OrthoSource s)
    {
        if (s.Loading) return;
        s.Loading = true; s.Error = null;
        if (OrthoPanel.IsVisible) BuildOrthoList();
        try
        {
            s.Caps = await TileFetcher.Caps(s.Url);
            if (!s.Builtin && s.Name == HostOf(s.Url) && s.Caps.Title.Length > 0)
            {
                s.Name = s.Credit = s.Caps.Title;
                if (_settings.OrthoLinks.FirstOrDefault(l => l.Id == s.Id) is { } link) { link.Name = s.Name; _settings.Save(); }
            }
        }
        catch (Exception e) { s.Error = e.Message; }
        s.Loading = false;
        ApplyOrtho();
        if (OrthoPanel.IsVisible) BuildOrthoList();
    }

    void ChooseOrthoLayer(OrthoSource s)
    {
        if (s.Caps == null || _ed.Data == null) return;
        var ll = ProjectLatLon() ?? (0, 0);
        s.Layer = _settings.OrthoLayer.TryGetValue(s.Id, out var n) ? s.Caps.Layers.FirstOrDefault(l => l.Name == n) : null;
        s.Layer ??= s.Caps.DefaultLayer(s.LayerHint, ll.lat, ll.lon);
        s.Crs = WmsCaps.PickCrs(s.Layer, new GeoRef(_ed.Data));
    }

    static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    void AddOrthoLink()
    {
        var url = OrthoSource.CleanUrl(OrthoLinkBox.Text ?? "");
        OrthoLinkMsg.IsVisible = false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
        {
            OrthoLinkMsg.Text = "Il link deve iniziare con http:// o https://";
            OrthoLinkMsg.IsVisible = true;
            return;
        }
        var id = "link-" + TileFetcher.Hash(url);
        var s = _orthoAll.FirstOrDefault(x => x.Id == id || x.Url == url);
        if (s == null)
        {
            s = new OrthoSource { Id = id, Name = u.Host, Url = url, Credit = u.Host };
            _orthoAll.Add(s);
            _settings.OrthoLinks.Add(new AppSettings.OrthoLink { Id = id, Name = s.Name, Url = url });
        }
        if (!_settings.OrthoOn.Contains(s.Id)) _settings.OrthoOn.Add(s.Id);
        _settings.Save();
        OrthoLinkBox.Text = "";
        ApplyOrtho();
        BuildOrthoList();
    }

    void SetOrthoOn(OrthoSource s, bool on)
    {
        _settings.OrthoOn.Remove(s.Id);
        if (on) _settings.OrthoOn.Add(s.Id);   // l'ultima accesa sta sopra alle altre
        if (on && s.Caps == null) s.Error = null;
        _settings.Save();
        ApplyOrtho();
        BuildOrthoList();
    }

    void RemoveOrthoLink(OrthoSource s)
    {
        _orthoAll.Remove(s);
        _settings.OrthoOn.Remove(s.Id);
        _settings.OrthoLinks.RemoveAll(l => l.Id == s.Id);
        _settings.OrthoLayer.Remove(s.Id);
        _settings.Save();
        ApplyOrtho();
        BuildOrthoList();
    }

    // ───────────── riquadro ─────────────

    void BuildOrthoList()
    {
        OrthoList.Children.Clear();
        var ll = ProjectLatLon();
        var builtin = _orthoAll.Where(s => s.Builtin).ToList();
        var links = _orthoAll.Except(builtin).ToList();
        Section("LINK AGGIUNTI", links);
        if (ll is { } p)
        {
            var here = builtin.Where(s => s.Area != null && s.Covers(p.lat, p.lon)).ToList();
            var italy = builtin.Where(s => s.Area == null).ToList();
            var other = builtin.Except(here).Except(italy).ToList();
            Section("NELLA ZONA DEL PROGETTO", here.Concat(italy));
            Section("ALTRE REGIONI", other);
        }
        else Section("SERVIZI", builtin);
    }

    void Section(string title, IEnumerable<OrthoSource> list)
    {
        var l = list.ToList();
        if (l.Count == 0) return;
        OrthoList.Children.Add(new TextBlock { Text = title, Classes = { "step" }, Margin = new Thickness(0, OrthoList.Children.Count == 0 ? 0 : 10, 0, 4) });
        foreach (var s in l) OrthoList.Children.Add(OrthoRow(s));
    }

    Control OrthoRow(OrthoSource s)
    {
        bool on = _settings.OrthoOn.Contains(s.Id);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
        var eye = new ToggleButton
        {
            Classes = { "layerflag" }, IsChecked = on, VerticalAlignment = VerticalAlignment.Top,
            Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(on ? "IconEye" : "IconEyeOff")!, Width = 16, Height = 16 },
        };
        ToolTip.SetTip(eye, on ? "Nascondi" : "Mostra sulla mappa");
        eye.IsCheckedChanged += (_, _) => SetOrthoOn(s, eye.IsChecked == true);
        g.Children.Add(eye);

        var txt = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        txt.Children.Add(new TextBlock { Text = s.Name, FontSize = 13, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (IBrush)this.FindResource(on ? "TextPrimary" : "TextSecondary")! });
        if (s.Loading)
            txt.Children.Add(new TextBlock { Text = "collegamento al servizio…", FontSize = 11, Foreground = (IBrush)this.FindResource("TextTertiary")! });
        else if (s.Error is { } err && on)
            txt.Children.Add(new TextBlock { Text = "⚠ " + err, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("WarnBrush")! });
        else if (on && s.Caps is { } caps && caps.Layers.Count(x => x.Leaf) > 1)
        {
            var leaves = caps.Layers.Where(x => x.Leaf).ToList();
            var cb = new ComboBox { ItemsSource = leaves, SelectedItem = s.Layer, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28, Padding = new Thickness(8, 2) };
            cb.SelectionChanged += (_, _) =>
            {
                if (cb.SelectedItem is not WmsLayer wl || ReferenceEquals(wl, s.Layer) || _ed.Data == null) return;
                s.Layer = wl; s.Crs = WmsCaps.PickCrs(wl, new GeoRef(_ed.Data)); s.Error = null;
                _settings.OrthoLayer[s.Id] = wl.Name; _settings.Save();
                WebBase.NotifyChanged();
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
            del.Click += (_, _) => RemoveOrthoLink(s);
            Grid.SetColumn(del, 2);
            g.Children.Add(del);
        }
        return new Border { Child = g, Padding = new Thickness(2, 3), CornerRadius = new CornerRadius(6) };
    }
}
