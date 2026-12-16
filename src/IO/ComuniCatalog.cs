using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace CicloCAD.IO;

/// <summary>Un comune di cui è pronto il GeoPackage da scaricare (una riga di comuni.csv).</summary>
public sealed record ComuneEntry(string Istat, string Comune, string Provincia, string Regione, DateTime? Data, string Url, double Mb, string Sha256, string Licenza, string Rilievo = "")
{
    /// <summary>Nome del file sul PC (quello del link).</summary>
    public string FileName
    {
        get
        {
            var n = Uri.TryCreate(Url, UriKind.Absolute, out var u) ? Path.GetFileName(Uri.UnescapeDataString(u.AbsolutePath)) : "";
            if (string.IsNullOrWhiteSpace(n)) n = $"{Istat}_{ComuniCatalog.Key(Comune).Replace(' ', '_')}.gpkg";
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n;
        }
    }
    public string LocalPath => Path.Combine(ComuniCatalog.DownloadDir, FileName);
    public bool Downloaded => File.Exists(LocalPath);
}

/// <summary>
/// Elenco dei comuni pronti (comuni.csv nel repository ciclocad-dati): si scarica all'avvio e si tiene una copia sul PC,
/// così funziona anche senza internet con l'ultimo elenco visto.
/// </summary>
public static class ComuniCatalog
{
    public const string DefaultUrl = "https://raw.githubusercontent.com/bugeo/ciclocad-dati/main/comuni.csv";
    /// <summary>Indirizzo dell'elenco (CICLOCAD_COMUNI_URL per provarlo con un altro server).</summary>
    public static string IndexUrl => Environment.GetEnvironmentVariable("CICLOCAD_COMUNI_URL") is { Length: > 0 } u ? u : DefaultUrl;

    static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CicloCAD", "comuni.csv");

    /// <summary>Cartella dove finiscono i comuni scaricati: Documenti\CicloCAD\Comuni.</summary>
    public static string DownloadDir
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(docs)) docs = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(docs, "CicloCAD", "Comuni");
        }
    }

    public static List<ComuneEntry> Items { get; private set; } = new();
    /// <summary>Elenco letto dalla copia sul PC perché internet non ha risposto.</summary>
    public static bool FromCache { get; private set; }
    public static string? Error { get; private set; }
    public static bool Loading { get; private set; }
    public static event Action? Loaded;

    public static async Task Load()
    {
        if (Loading) return;
        Loading = true; Error = null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CicloCAD");
            var text = await http.GetStringAsync(IndexUrl);
            Items = Parse(text);
            FromCache = false;
            try { Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!); await File.WriteAllTextAsync(CachePath, text); } catch { }
        }
        catch (Exception e)
        {
            Error = e is HttpRequestException or TaskCanceledException ? "elenco dei comuni non raggiungibile" : e.Message;
            try
            {
                if (File.Exists(CachePath)) { Items = Parse(await File.ReadAllTextAsync(CachePath)); FromCache = true; }
            }
            catch { }
        }
        Loading = false;
        Loaded?.Invoke();
    }

    /// <summary>CSV con intestazione (separatore virgola o punto e virgola, campi tra virgolette ammessi).</summary>
    public static List<ComuneEntry> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();
        var res = new List<ComuneEntry>();
        if (lines.Count < 2) return res;
        char sep = lines[0].Count(c => c == ';') > lines[0].Count(c => c == ',') ? ';' : ',';
        var head = Split(lines[0].TrimStart('﻿'), sep).Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) { foreach (var n in names) { int i = head.IndexOf(n); if (i >= 0) return i; } return -1; }
        int cI = Col("istat", "codice_istat"), cC = Col("comune", "nome"), cP = Col("provincia"), cR = Col("regione"),
            cD = Col("data", "aggiornamento", "data_aggiornamento"), cU = Col("url", "link"), cM = Col("mb", "dimensione_mb"), cS = Col("sha256"), cL = Col("licenza"), cA = Col("rilievo", "anno_rilievo");
        if (cC < 0 || cU < 0) throw new Exception("comuni.csv senza le colonne «comune» e «url»");
        foreach (var l in lines.Skip(1))
        {
            var f = Split(l, sep);
            string G(int i) => i >= 0 && i < f.Count ? f[i].Trim() : "";
            if (G(cC).Length == 0 || G(cU).Length == 0) continue;
            DateTime? d = DateTime.TryParseExact(G(cD), new[] { "yyyy-MM-dd", "dd/MM/yyyy", "yyyyMMdd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd) ? dd : null;
            double mb = double.TryParse(G(cM).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : 0;
            res.Add(new ComuneEntry(G(cI), G(cC), G(cP), G(cR), d, G(cU), mb, G(cS).ToLowerInvariant(), G(cL), G(cA)));
        }
        return res.OrderBy(e => e.Comune, StringComparer.Create(new CultureInfo("it-IT"), true)).ToList();
    }

    static List<string> Split(string line, char sep)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == sep) { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    /// <summary>Nome confrontabile: minuscolo, senza accenti, apostrofi e trattini.</summary>
    public static string Key(string s)
    {
        var n = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in n)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Comuni che corrispondono alla ricerca: prima quelli che iniziano con il testo, poi quelli che lo contengono.</summary>
    public static List<ComuneEntry> Search(string q, int max = 60)
    {
        var k = Key(q);
        if (k.Length == 0) return Items.Take(max).ToList();
        return Items.Select(e => (e, key: Key(e.Comune)))
            .Where(x => x.key.Contains(k) || Key(x.e.Provincia) == k || x.e.Istat == q.Trim())
            .OrderBy(x => x.key.StartsWith(k) ? 0 : x.key.Contains(k) ? 1 : 2)
            .Select(x => x.e).Take(max).ToList();
    }

    /// <summary>Scarica il GeoPackage del comune in Documenti\CicloCAD\Comuni (controllando che sia arrivato intero).</summary>
    public static async Task<string> Download(ComuneEntry e, IProgress<(long done, long total)>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(DownloadDir);
        var dest = e.LocalPath;
        var part = dest + ".part";
        using var http = new HttpClient { Timeout = TimeSpan.FromHours(1) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CicloCAD");
        try
        {
            using (var resp = await http.GetAsync(e.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!resp.IsSuccessStatusCode) throw new IOException($"Download non riuscito ({(int)resp.StatusCode} {resp.ReasonPhrase}).");
                long total = resp.Content.Headers.ContentLength ?? (long)(e.Mb * 1024 * 1024);
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(part);
                var buf = new byte[1 << 16];
                long got = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    progress?.Report((got, total));
                }
            }
            if (e.Sha256.Length == 64)
            {
                string hash;
                await using (var fs = File.OpenRead(part)) hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
                if (hash != e.Sha256) throw new IOException("Il file scaricato è danneggiato: riprova.");
            }
            File.Move(part, dest, true);
            return dest;
        }
        finally { try { if (File.Exists(part)) File.Delete(part); } catch { } }
    }
}
