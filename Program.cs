using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace NowPlayingCard;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "NowPlayingCard.SingleInstance", out var isNew);
        if (!isNew) return;

        ApplicationConfiguration.Initialize();
        var settings = Settings.Load();
        var np = new NowPlaying { Source = settings.Source, Config = settings };
        var server = new Server(np, settings);
        int port;
        try { port = server.Start(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Now Playing Card"); return; }

        Application.Run(new TrayApp(settings, np, $"http://localhost:{port}"));
        server.Stop();
    }
}

/// <summary>No window: just a tray icon with a small menu.</summary>
class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;

    public TrayApp(Settings settings, NowPlaying np, string baseUrl)
    {
        var obsUrl = baseUrl + "/now?obs";

        var startup = new ToolStripMenuItem("Start with Windows") { Checked = StartupEntry.IsOn(), CheckOnClick = true };
        startup.CheckedChanged += (sender, e) => StartupEntry.Set(startup.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Copy OBS address", null, (sender, e) => Copy(obsUrl)));
        menu.Items.Add(new ToolStripMenuItem("Preview in browser", null, (sender, e) => Process.Start(new ProcessStartInfo(baseUrl + "/now") { UseShellExecute = true })));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(RadioMenu("Background", settings.Background, new[] { ("transparent", "Transparent"), ("static", "Album color"), ("animated", "Album color, animated") },
            id => { settings.Background = id; settings.Save(); }));
        menu.Items.Add(RadioMenu("Source", settings.Source, new[] { ("apple", "Apple Music"), ("spotify", "Spotify"), ("any", "Any media app") },
            id => { settings.Source = id; np.Source = id; settings.Save(); }));
        var motion = new ToolStripMenuItem("Animated cover art") { Checked = settings.AnimatedArt, CheckOnClick = true };
        motion.CheckedChanged += (sender, e) => { settings.AnimatedArt = motion.Checked; settings.Save(); };
        menu.Items.Add(motion);
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (sender, e) => Quit()));

        _icon = new NotifyIcon { Icon = MakeIcon(), Text = "Now Playing Card (double-click to copy the OBS address)", Visible = true, ContextMenuStrip = menu };
        _icon.DoubleClick += (sender, e) => Copy(obsUrl);

        if (!settings.Welcomed)
        {
            settings.Welcomed = true; settings.Save();
            _icon.ShowBalloonTip(8000, "Now Playing Card is running",
                "Double-click this tray icon to copy the OBS address. Right-click it to change the background or switch between Apple Music and Spotify.", ToolTipIcon.Info);
        }
    }

    /// <summary>A submenu where exactly one entry is ticked; picking one calls onPick with its id.</summary>
    private static ToolStripMenuItem RadioMenu(string title, string current, (string Id, string Label)[] choices, Action<string> onPick)
    {
        var parent = new ToolStripMenuItem(title);
        var items = new List<(string Id, ToolStripMenuItem Item)>();
        foreach (var (id, label) in choices)
        {
            var item = new ToolStripMenuItem(label) { Checked = id == current };
            var myId = id;
            item.Click += (sender, e) =>
            {
                onPick(myId);
                foreach (var (otherId, other) in items) other.Checked = otherId == myId;
            };
            items.Add((id, item));
            parent.DropDownItems.Add(item);
        }
        return parent;
    }

    private void Copy(string text)
    {
        try { Clipboard.SetText(text); _icon.ShowBalloonTip(2500, "Copied", text, ToolTipIcon.None); } catch { }
    }

    private void Quit() { _icon.Visible = false; _icon.Dispose(); ExitThread(); }

    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pink = new SolidBrush(Color.FromArgb(255, 45, 149));
            using var white = new SolidBrush(Color.White);
            g.FillRectangle(pink, 2, 2, 28, 28);
            g.FillRectangle(white, 8, 14, 3, 10);
            g.FillRectangle(white, 14, 8, 3, 16);
            g.FillRectangle(white, 20, 11, 3, 13);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

static class StartupEntry
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "NowPlayingCard";

    public static bool IsOn()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) != null; }
        catch { return false; }
    }

    public static void Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, true);
            if (k == null) return;
            if (on) k.SetValue(Name, "\"" + Environment.ProcessPath + "\"");
            else k.DeleteValue(Name, false);
        }
        catch { }
    }
}
