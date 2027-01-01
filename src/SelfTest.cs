using System.Globalization;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Prove senza interfaccia: ritaglio, esportazione 3D, fotoinserimento (le prove del disegno sono in <see cref="Regression"/>).</summary>
public static class SelfTest
{

    /// <summary>CicloCAD --clip-test uscita.gpkg sorgente1 [sorgente2 ...] : ritaglia sull'estensione dell'ultimo .shp (o del primo livello).</summary>
    public static int RunClip(string[] a)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var layers = a.Skip(1).SelectMany(SourceData.Open).ToList();
        Console.WriteLine($"Aperti {layers.Count} livelli in {sw.ElapsedMilliseconds} ms");
        var shp = layers.LastOrDefault(l => l.Kind == SourceKind.Shp) ?? layers[0];
        var b = shp.Extent;
        Console.WriteLine($"Area: estensione di {shp.Name}: {b.MinX:0.0} {b.MinY:0.0} – {b.MaxX:0.0} {b.MaxY:0.0}");
        var want = (Environment.GetEnvironmentVariable("CD_LAYERS") ?? "EDIFC_CR_EDF_IS,AC_PED,AC_VEI,AC_CIC,EL_STR,PT_QUO").Split(',');
        var sel = layers.Where(l => l.Kind == SourceKind.Shp || want.Contains(l.Table)).ToList();
        var opt = new ClipOptions
        {
            Area = new List<V2> { new(b.MinX, b.MinY), new(b.MaxX, b.MinY), new(b.MaxX, b.MaxY), new(b.MinX, b.MaxY) },
            Margin = 20, Cut = Environment.GetEnvironmentVariable("CD_CUT") == "1", KeepBuildingsWhole = true,
            DefaultSrs = layers.FirstOrDefault(l => l.Srs is { Id: > 0 })?.Srs
        };
        sw.Restart();
        foreach (var l in sel) Console.WriteLine($"  {l.Name}: {GpkgClipper.CountInside(l, opt, default)} di {l.Count} nell'area  (indice: {(l.RtreeTable != null ? "sì" : "no")})");
        Console.WriteLine($"Conteggio in {sw.ElapsedMilliseconds} ms");
        sw.Restart();
        var res = GpkgClipper.Write(a[0], sel, opt, new Progress<string>(m => { }), default);
        Console.WriteLine($"Scritto {res.Path}: {res.Bytes / 1024.0:0} KB in {sw.ElapsedMilliseconds} ms");
        foreach (var r in res.Layers) Console.WriteLine($"  {r.OutName}: {r.Features}");
        var d = GpkgReader.Load(a[0]);
        Console.WriteLine($"Riaperto: CRS {d.Crs}; " + string.Join(", ", d.Layers.Select(l => $"{l.Name}={l.Look}{(l.Obstacle ? "+ostacolo" : "")}")));
        return 0;
    }

    /// <summary>CicloCAD --photo-test dati.gpkg progetto.ciclo foto.png punti.json cartella_uscita</summary>
    public static int RunPhoto(string[] a)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var dto = ProjectFile.Read(a[1]);
        var data = GpkgReader.Load(a[0], dto.Origin is { Length: 2 } o ? new V2(o[0], o[1]) : null);
        var project = ProjectFile.ToProject(dto, data.Origin);
        var photo = Rgba.Load(a[2]);
        var pf = PhotoInsertFile.Load(a[3]);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var res = CameraSolver.Solve(pf.Pairs, data.Origin, photo.W, photo.H, pf.CameraHeightHint);
        if (res == null) { Console.WriteLine("Punti insufficienti"); return 1; }
        var c = res.Camera;
        Console.WriteLine($"Fotocamera in {sw.ElapsedMilliseconds} ms: E {c.X + data.Origin.X:0.00} N {c.Y + data.Origin.Y:0.00} quota {c.Z:0.00} m, " +
                          $"direzione {c.Yaw:0.0}°, inclinazione {c.Pitch:0.0}°, rollio {c.Roll:0.0}°, focale {c.F:0} px (campo {c.HFov:0}°), errore medio {res.Rms:0.0} px {res.Warning}");
        for (int i = 0; i < pf.Pairs.Count; i++) Console.WriteLine($"  punto {i + 1} ({pf.Pairs[i].Kind}, {pf.Pairs[i].Note}): {res.PairResiduals[i]:0.0} px");
        Rgba? mask = pf.Mask != null && File.Exists(Path.Combine(Path.GetDirectoryName(a[3])!, pf.Mask)) ? Rgba.Load(Path.Combine(Path.GetDirectoryName(a[3])!, pf.Mask)) : null;
        Directory.CreateDirectory(a[4]);
        if (a.Length > 5 && a[5] == "--auto" && CarRemoval.FindModels() is { } md)
        {
            sw.Restart();
            var cr = CarRemoval.Run(photo, c, project, md, new Progress<string>(Console.WriteLine));
            foreach (var d in cr.Detections) Console.WriteLine($"  {d.Kind,-8} {d.Score:0.00} [{d.X0:0},{d.Y0:0},{d.X1:0},{d.Y1:0}] appoggio nel progetto {d.Inside}/{d.Contacts} -> {(d.Remove ? "RIMOSSA" : "resta")}");
            Console.WriteLine($"Rimozione auto in {sw.ElapsedMilliseconds} ms");
            CarRemoval.Overlay(photo, cr).SavePng(Path.Combine(a[4], "rilevamento.jpg"));
            cr.Clean.SavePng(Path.Combine(a[4], "senza_auto.png"));
            photo = cr.Clean;
            mask ??= new Rgba(photo.W, photo.H);
            for (int i = 0; i < photo.W * photo.H; i++) { if (cr.Front[i]) mask.Px[4 * i + 3] = 255; if (cr.Removed[i]) mask.Px[4 * i + 3] = 0; }
        }
        sw.Restart();
        var r = PhotoRender.Render(c, photo, mask, project, data, new PhotoRenderOptions());
        Console.WriteLine($"Fotoinserimento in {sw.ElapsedMilliseconds} ms");
        Directory.CreateDirectory(a[4]);
        r.Composite.SavePng(Path.Combine(a[4], "fotoinserimento.png"));
        r.Layer.SavePng(Path.Combine(a[4], "progetto_livello.png"));
        pf.Camera = PhotoCamera.FromArray(new[] { c.X + data.Origin.X, c.Y + data.Origin.Y, c.Z, c.Yaw, c.Pitch, c.Roll, c.F }, c.W, c.H);
        pf.Save(Path.Combine(a[4], "punti_risolti.json"));
        return 0;
    }
}
