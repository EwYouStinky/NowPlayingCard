using System.Diagnostics;

namespace NowPlayingCard;

/// <summary>Combines the media session and cover art into the JSON the card page polls.</summary>
public class NowPlaying
{
    private readonly MediaReader _reader = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _artKey; private Art? _art;

    // Some players never report a moving position. If so we run our own clock instead.
    private string? _estKey; private double _estPos, _estLast; private long _estT; private bool _estReported;

    public Settings? Config { get; set; }
    private object Cfg => new { background = Config?.Background ?? "animated" };

    public string Source { get => _reader.Source; set => _reader.Source = value; }

    public Art? GetArt(string key) => key == _artKey ? _art : null;

    public async Task<object> GetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Snapshot? s;
            try { s = await _reader.ReadAsync(); } catch { s = null; }
            if (s == null || string.IsNullOrEmpty(s.Title)) return new { active = false, cfg = Cfg };

            var key = $"{s.Artist}|{s.Title}|{s.Album}";
            var now = Stopwatch.GetTimestamp();
            if (key != _estKey)
            {
                _estKey = key; _estPos = s.Pos; _estLast = s.Pos; _estT = now; _estReported = s.Pos > 0.5;
            }
            else
            {
                if (Math.Abs(s.Pos - _estLast) > 0.01 && s.Pos > 0.5) _estReported = true;
                _estLast = s.Pos;
                if (s.Playing) _estPos += Stopwatch.GetElapsedTime(_estT, now).TotalSeconds;
                _estT = now;
            }
            var pos = _estReported ? s.Pos : _estPos;

            if (key != _artKey)
            {
                Art? art = null;
                if (s.Thumb != null) { try { art = await MediaReader.ReadArtAsync(s.Thumb); } catch { } }
                _artKey = key; _art = art;
            }

            return new
            {
                active = true, cfg = Cfg, key, title = s.Title, artist = s.Artist, album = s.Album,
                pos, dur = s.Dur, playing = s.Playing,
                art = _art != null ? "/art?k=" + Uri.EscapeDataString(key) : ""
            };
        }
        finally { _gate.Release(); }
    }
}
