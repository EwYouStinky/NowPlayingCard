using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace NowPlayingCard;

/// <summary>Tiny local web server: the card page, /api/now and /art.</summary>
public class Server
{
    private HttpListener? _listener;
    private readonly NowPlaying _np;
    private readonly Settings _settings;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public Server(NowPlaying np, Settings settings) { _np = np; _settings = settings; }

    public int Start()
    {
        for (var port = 8765; port < 8775; port++)
        {
            try
            {
                var l = new HttpListener();
                l.Prefixes.Add($"http://localhost:{port}/");
                l.Start();
                _listener = l;
                _ = Task.Run(LoopAsync);
                return port;
            }
            catch (HttpListenerException) { /* port busy, try the next */ }
        }
        throw new InvalidOperationException("No free port between 8765 and 8774.");
    }

    public void Stop() { try { _listener?.Stop(); } catch { } }

    private async Task LoopAsync()
    {
        while (_listener is { IsListening: true })
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    /// <summary>A nowplaying.html next to the .exe (or in %AppData%\NowPlayingCard) replaces the built-in page.</summary>
    private static string LoadHtml()
    {
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
        foreach (var dir in new[] { exeDir, Settings.Folder })
        {
            var p = Path.Combine(dir, "nowplaying.html");
            if (File.Exists(p)) return File.ReadAllText(p, Encoding.UTF8);
        }
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("nowplaying.html")!;
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    private static byte[]? Resource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            byte[] body; string mime = "text/plain"; int code = 200; string cache = "no-store";
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            if (path == "/" || path == "/now") { body = Encoding.UTF8.GetBytes(LoadHtml()); mime = "text/html; charset=utf-8"; }
            else if (path.StartsWith("/fonts/") && System.Text.RegularExpressions.Regex.IsMatch(path, @"^/fonts/[a-z0-9-]+\.woff2$"))
            {
                var data = Resource(path.Substring(1));
                if (data == null) { code = 404; body = Array.Empty<byte>(); } else { body = data; mime = "font/woff2"; cache = "public, max-age=86400"; }
            }
            else if (path == "/api/now") { body = JsonSerializer.SerializeToUtf8Bytes(await _np.GetAsync(), Json); mime = "application/json"; }
            else if (path == "/art")
            {
                var art = _np.GetArt(ctx.Request.QueryString["k"] ?? "");
                if (art == null) { code = 404; body = Array.Empty<byte>(); } else { body = art.Data; mime = art.Mime; }
            }
            else if (path == "/motion")
            {
                var id = ctx.Request.QueryString["k"] ?? "";
                var file = System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-f0-9]{16}$") ? _np.GetMotionFile(id) : null;
                if (file == null || !File.Exists(file)) { code = 404; body = Array.Empty<byte>(); }
                else
                {
                    // Browsers ask for the video in pieces (Range), so answer those properly.
                    var all = await File.ReadAllBytesAsync(file); mime = "video/mp4"; cache = "public, max-age=3600";
                    var range = System.Text.RegularExpressions.Regex.Match(ctx.Request.Headers["Range"] ?? "", @"^bytes=(\d*)-(\d*)$");
                    if (range.Success)
                    {
                        long start, end;
                        if (range.Groups[1].Value.Length == 0) { start = Math.Max(0, all.Length - long.Parse(range.Groups[2].Value)); end = all.Length - 1; }
                        else { start = long.Parse(range.Groups[1].Value); end = range.Groups[2].Value.Length == 0 ? all.Length - 1 : Math.Min(long.Parse(range.Groups[2].Value), all.Length - 1); }
                        if (start > end || start >= all.Length) { code = 416; body = Array.Empty<byte>(); ctx.Response.Headers["Content-Range"] = $"bytes */{all.Length}"; }
                        else { code = 206; body = all.AsSpan((int)start, (int)(end - start + 1)).ToArray(); ctx.Response.Headers["Content-Range"] = $"bytes {start}-{end}/{all.Length}"; }
                    }
                    else body = all;
                    ctx.Response.Headers["Accept-Ranges"] = "bytes";
                }
            }
            else if (path == "/api/debug")
            {
                body = JsonSerializer.SerializeToUtf8Bytes(new { animatedArt = _settings.AnimatedArt, motionLog = MotionArt.Log }, Json); mime = "application/json";
            }
            else { code = 404; body = Array.Empty<byte>(); }

            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = mime;
            ctx.Response.Headers["Cache-Control"] = cache;
            ctx.Response.ContentLength64 = body.Length;
            await ctx.Response.OutputStream.WriteAsync(body);
        }
        catch { /* client went away */ }
        finally { try { ctx.Response.Close(); } catch { } }
    }
}
