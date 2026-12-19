using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NowPlayingCard;

public record Snapshot(string Title, string Artist, string Album, double Pos, double Dur, bool Playing, IRandomAccessStreamReference? Thumb);
public record Art(byte[] Data, string Mime);

/// <summary>Reads the current track from Windows' media controls (what the Apple Music and Spotify apps publish).</summary>
public class MediaReader
{
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    /// <summary>"apple", "spotify" or "any" (whatever app Windows says is playing).</summary>
    public string Source { get; set; } = "apple";

    public async Task<Snapshot?> ReadAsync()
    {
        _mgr ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        GlobalSystemMediaTransportControlsSession? s = null;
        foreach (var x in _mgr.GetSessions())
        {
            if (Source != "any" && x.SourceAppUserModelId.Contains(Source, StringComparison.OrdinalIgnoreCase)) { s = x; break; }
        }
        if (s == null && Source == "any") s = _mgr.GetCurrentSession();
        if (s == null) return null;

        var props = await s.TryGetMediaPropertiesAsync();
        var tl = s.GetTimelineProperties();
        var playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        double pos = (tl.Position - tl.StartTime).TotalSeconds;
        double dur = (tl.EndTime - tl.StartTime).TotalSeconds;
        double age = tl.LastUpdatedTime.Year > 2000 ? (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds : -1;
        if (playing && age >= 0) pos += Math.Max(0, age);
        if (dur > 0) pos = Math.Min(pos, dur);
        return new Snapshot(props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "", pos, dur, playing, props.Thumbnail);
    }

    public static async Task<Art?> ReadArtAsync(IRandomAccessStreamReference thumb)
    {
        using var stream = await thumb.OpenReadAsync();
        var size = (uint)stream.Size;
        if (size == 0) return null;
        using var reader = new DataReader(stream);
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        var mime = bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == 0x50 ? "image/png" : "image/jpeg";
        return new Art(bytes, mime);
    }
}
