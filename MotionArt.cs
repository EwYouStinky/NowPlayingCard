using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NowPlayingCard;

/// <summary>
/// Finds Apple Music's looping animated cover for an album and caches it as an .mp4.
/// Apple has no official API for this, so it reads the public album web page. If anything
/// fails the card just keeps the still cover, and the reason is kept in <see cref="Log"/>.
/// </summary>
public class MotionArt
{
    // Overridable so the logic can be tested against a local fake server.
    public static string SearchUrl = "https://itunes.apple.com/search";
    public static string? CacheFolder;

    private static readonly HttpClient Http = MakeClient();
    private static readonly List<string> LogLines = new();
    private readonly Dictionary<string, string?> _done = new();      // album id -> file path (null = no animated cover)
    private readonly HashSet<string> _running = new();
    private readonly object _lock = new();

    public static string[] Log { get { lock (LogLines) return LogLines.ToArray(); } }

    private static HttpClient MakeClient()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(25) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        return h;
    }

    private static void L(string msg)
    {
        lock (LogLines) { LogLines.Add(DateTime.Now.ToString("HH:mm:ss ") + msg); if (LogLines.Count > 60) LogLines.RemoveAt(0); }
    }

    /// <summary>Stable id for an album: the same album on different tracks maps to the same file.</summary>
    public static string AlbumId(string artist, string album)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(Norm(artist) + "|" + Norm(album)));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    /// <summary>The cached file for an album if its animated cover is ready; otherwise null.</summary>
    public string? Ready(string id) { lock (_lock) return _done.TryGetValue(id, out var p) ? p : null; }

    /// <summary>Starts a background lookup for this album (once per album per session).</summary>
    public void Request(string artist, string album)
    {
        // The Apple Music app can report the artist as "Artist — Album".
        if (string.IsNullOrWhiteSpace(album) && artist.Contains(" — ")) { var i = artist.IndexOf(" — ", StringComparison.Ordinal); album = artist[(i + 3)..]; artist = artist[..i]; }
        else if (artist.Contains(" — ")) artist = artist[..artist.IndexOf(" — ", StringComparison.Ordinal)];
        if (string.IsNullOrWhiteSpace(album) || string.IsNullOrWhiteSpace(artist)) return;

        var id = AlbumId(artist, album);
        lock (_lock) { if (_done.ContainsKey(id) || !_running.Add(id)) return; }
        var a = artist; var b = album;
        _ = Task.Run(async () =>
        {
            string? path = null;
            try { path = await FindAsync(id, a, b); }
            catch (Exception ex) { L($"[{b}] failed: {ex.Message}"); }
            lock (_lock) { _done[id] = path; _running.Remove(id); }
        });
    }

    /// <summary>The whole lookup. Throws or returns null when there is nothing to show.</summary>
    public async Task<string?> FindAsync(string id, string artist, string album)
    {
        var folder = CacheFolder ?? Path.Combine(Settings.Folder, "motion");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, id + ".mp4");
        if (File.Exists(file) && new FileInfo(file).Length > 10_000) { L($"[{album}] using cached copy"); return file; }

        // 1. Find the album in Apple's catalog.
        var pageUrl = await FindAlbumPageAsync(artist, album);
        if (pageUrl == null) { L($"[{album}] not found in Apple's catalog"); return null; }
        L($"[{album}] album page: {pageUrl}");

        // 2. Read its page for the animated cover.
        var html = await Http.GetStringAsync(pageUrl);
        var m3u8 = FindVideoUrl(html);
        if (m3u8 == null) { L($"[{album}] this album has no animated cover"); return null; }
        L($"[{album}] playlist: {m3u8}");

        // 3. Download the video and keep it as one .mp4 file.
        var data = await DownloadHlsAsync(m3u8, album);
        var tmp = file + ".part";
        await File.WriteAllBytesAsync(tmp, data);
        File.Move(tmp, file, true);
        L($"[{album}] saved {data.Length / 1024} KB");
        return file;
    }

    // ---------------------------------------------------------------- catalog lookup

    private async Task<string?> FindAlbumPageAsync(string artist, string album)
    {
        var countries = new List<string>();
        try { var rc = RegionInfo.CurrentRegion.TwoLetterISORegionName.ToLowerInvariant(); if (rc.Length == 2 && rc != "iv") countries.Add(rc); } catch { }
        if (!countries.Contains("us")) countries.Add("us");

        foreach (var cc in countries)
        {
            var url = $"{SearchUrl}?term={Uri.EscapeDataString(artist + " " + album)}&entity=album&limit=10&country={cc}";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var results)) continue;
            var wantAlbum = Norm(album); var wantArtist = Norm(artist);
            foreach (var r in results.EnumerateArray())
            {
                var name = Norm(r.TryGetProperty("collectionName", out var n) ? n.GetString() : "");
                var by = Norm(r.TryGetProperty("artistName", out var a) ? a.GetString() : "");
                var link = r.TryGetProperty("collectionViewUrl", out var u) ? u.GetString() : null;
                if (link == null || name.Length == 0) continue;
                var albumOk = name == wantAlbum || name.StartsWith(wantAlbum) || wantAlbum.StartsWith(name);
                var artistOk = by.Length > 0 && (by.Contains(wantArtist) || wantArtist.Contains(by));
                if (albumOk && artistOk) return link;
            }
        }
        return null;
    }

    /// <summary>Lowercase letters and digits only, without "- Single", "(Deluxe)" and similar.</summary>
    public static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = Regex.Replace(s, @"\s*[\(\[].*?[\)\]]", "");
        s = Regex.Replace(s, @"\s+-\s+(single|ep)\s*$", "", RegexOptions.IgnoreCase);
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- album page

    /// <summary>Finds the animated-cover playlist (.m3u8) in the album page, or null.</summary>
    public static string? FindVideoUrl(string html)
    {
        // The page carries its data as JSON in a script tag. The album's own cover is in the first section
        // (data[0].data.sections[0]); later sections hold other albums, whose covers must not be used.
        var m = Regex.Match(html, "<script[^>]*id=\"serialized-server-data\"[^>]*>(.*?)</script>", RegexOptions.Singleline);
        if (m.Success)
        {
            try
            {
                using var doc = JsonDocument.Parse(WebUtility.HtmlDecode(m.Groups[1].Value));
                var scope = doc.RootElement;
                if (TryPath(doc.RootElement, out var header, "data", 0, "data", "sections", 0)) scope = header;
                var best = Search(scope);
                if (best != null) return best;
            }
            catch { /* fall through to the text search */ }
        }
        // Fallback for an older page layout: the first playlist address shortly after the "editorialVideo" key.
        var i = html.IndexOf("editorialVideo", StringComparison.Ordinal);
        if (i < 0) return null;
        var chunk = html.Substring(i, Math.Min(4000, html.Length - i)).Replace("\\/", "/");
        var u = Regex.Match(chunk, @"https:[^""'\s\\]+?\.m3u8[^""'\s\\]*");
        return u.Success ? u.Value : null;
    }

    private static bool TryPath(JsonElement e, out JsonElement result, params object[] path)
    {
        result = e;
        foreach (var step in path)
        {
            if (step is string key) { if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(key, out result)) return false; }
            else if (step is int idx) { if (result.ValueKind != JsonValueKind.Array || result.GetArrayLength() <= idx) return false; result = result[idx]; }
        }
        return true;
    }

    /// <summary>The first square motion video in this part of the page. The tall ("motionDetailTall") one is never used.</summary>
    private static string? Search(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in e.EnumerateObject())
            {
                if ((p.Name == "motionDetailSquare" || p.Name == "motionSquareVideo1x1" || p.Name == "motionSquare") &&
                    p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("video", out var v) && v.ValueKind == JsonValueKind.String &&
                    (v.GetString() ?? "").Contains(".m3u8"))
                    return v.GetString();
                var r = Search(p.Value);
                if (r != null) return r;
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in e.EnumerateArray()) { var r = Search(x); if (r != null) return r; }
        }
        return null;
    }

    // ---------------------------------------------------------------- HLS

    public record Variant(string Url, int Width, int Height, long Bandwidth, string Codecs);
    public record Part(string Url, long? Length, long? Offset);

    /// <summary>Picks an H.264 version near 720p from a master playlist.</summary>
    public static Variant? PickVariant(string master, Uri baseUri)
    {
        var list = new List<Variant>();
        var lines = master.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length - 1; i++)
        {
            if (!lines[i].StartsWith("#EXT-X-STREAM-INF:")) continue;
            var attrs = lines[i].Substring(18);
            var uri = lines[i + 1].Trim();
            if (uri.Length == 0 || uri.StartsWith('#')) continue;
            int w = 0, h = 0;
            var res = Regex.Match(attrs, @"RESOLUTION=(\d+)x(\d+)");
            if (res.Success) { w = int.Parse(res.Groups[1].Value); h = int.Parse(res.Groups[2].Value); }
            long bw = 0; var b = Regex.Match(attrs, @"(?<![A-Z-])BANDWIDTH=(\d+)"); if (b.Success) bw = long.Parse(b.Groups[1].Value);
            var codecs = Regex.Match(attrs, "CODECS=\"([^\"]*)\"").Groups[1].Value;
            list.Add(new Variant(new Uri(baseUri, uri).ToString(), w, h, bw, codecs));
        }
        if (list.Count == 0) return null;
        // Prefer H.264 (avc1): browsers inside OBS may not decode HEVC.
        var h264 = list.Where(v => v.Codecs.Length == 0 || v.Codecs.Contains("avc1", StringComparison.OrdinalIgnoreCase)).ToList();
        if (h264.Count == 0) return null;
        var fit = h264.Where(v => v.Height <= 800).OrderByDescending(v => v.Height).ThenBy(v => v.Bandwidth).ToList();
        return fit.Count > 0 ? fit[0] : h264.OrderBy(v => v.Height).First();
    }

    /// <summary>Parses a media playlist into the initialisation part (if any) and the segments, in order.</summary>
    public static (Part? Init, List<Part> Segments) ParseMedia(string media, Uri baseUri)
    {
        Part? init = null; var segs = new List<Part>();
        long? nextLen = null, nextOff = null; var lastEnd = new Dictionary<string, long>();
        foreach (var raw in media.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXT-X-MAP:"))
            {
                var uri = Regex.Match(line, "URI=\"([^\"]+)\"").Groups[1].Value;
                var br = Regex.Match(line, "BYTERANGE=\"(\\d+)(?:@(\\d+))?\"");
                var full = new Uri(baseUri, uri).ToString();
                long? len = null, off = null;
                if (br.Success) { len = long.Parse(br.Groups[1].Value); off = br.Groups[2].Success ? long.Parse(br.Groups[2].Value) : 0; lastEnd[full] = off.Value + len.Value; }
                init = new Part(full, len, off);
            }
            else if (line.StartsWith("#EXT-X-BYTERANGE:"))
            {
                var m = Regex.Match(line, @"#EXT-X-BYTERANGE:(\d+)(?:@(\d+))?");
                nextLen = long.Parse(m.Groups[1].Value); nextOff = m.Groups[2].Success ? long.Parse(m.Groups[2].Value) : null;
            }
            else if (line.Length > 0 && !line.StartsWith('#'))
            {
                var full = new Uri(baseUri, line).ToString();
                if (nextLen != null)
                {
                    var off = nextOff ?? (lastEnd.TryGetValue(full, out var e) ? e : 0);
                    segs.Add(new Part(full, nextLen, off)); lastEnd[full] = off + nextLen.Value;
                }
                else segs.Add(new Part(full, null, null));
                nextLen = null; nextOff = null;
            }
        }
        return (init, segs);
    }

    private async Task<byte[]> DownloadHlsAsync(string m3u8, string album)
    {
        var masterUri = new Uri(m3u8);
        var text = await Http.GetStringAsync(masterUri);
        Uri mediaUri = masterUri;
        if (text.Contains("#EXT-X-STREAM-INF"))
        {
            var v = PickVariant(text, masterUri) ?? throw new Exception("no H.264 version of the animated cover");
            L($"[{album}] using {v.Width}x{v.Height} ({v.Codecs})");
            mediaUri = new Uri(v.Url);
            text = await Http.GetStringAsync(mediaUri);
        }
        var (init, segs) = ParseMedia(text, mediaUri);
        if (segs.Count == 0) throw new Exception("playlist has no segments");
        if (init == null && segs[0].Url.Contains(".ts", StringComparison.OrdinalIgnoreCase)) throw new Exception("video uses .ts segments, which the card cannot play");

        using var ms = new MemoryStream();
        var parts = new List<Part>(); if (init != null) parts.Add(init); parts.AddRange(segs);
        foreach (var p in parts)
        {
            var bytes = await FetchPartAsync(p);
            ms.Write(bytes);
            if (ms.Length > 80_000_000) throw new Exception("video is too large");
        }
        return ms.ToArray();
    }

    private static async Task<byte[]> FetchPartAsync(Part p)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, p.Url);
        if (p.Length != null) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(p.Offset ?? 0, (p.Offset ?? 0) + p.Length.Value - 1);
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        var bytes = await res.Content.ReadAsByteArrayAsync();
        // A server that ignores Range sends the whole file (200): cut out our piece.
        if (p.Length != null && res.StatusCode == HttpStatusCode.OK && bytes.Length > p.Length.Value)
            return bytes.AsSpan((int)(p.Offset ?? 0), (int)p.Length.Value).ToArray();
        return bytes;
    }
}
