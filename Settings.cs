using System.Text.Json;

namespace NowPlayingCard;

public class Settings
{
    public string Source { get; set; } = "apple";   // apple, spotify or any
    public bool Welcomed { get; set; }
    public string Background { get; set; } = "animated";   // transparent, static or animated
    public bool AnimatedArt { get; set; } = true;           // play Apple Music's animated cover when the album has one

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NowPlayingCard");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Folder); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); }
        catch { }
    }
}
