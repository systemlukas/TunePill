using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TunePill;

sealed class Settings
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TunePill");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "TunePill";

    public double OffsetX { get; set; }
    public bool SongPeek { get; set; } = true;
    public bool Lyrics { get; set; } = true;
    /// <summary>App ID of the only player to follow, e.g. "spotifast.exe"; null follows every player.</summary>
    public string? OnlyPlayer { get; set; }

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }

    public static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\""); else k.DeleteValue(RunName, false);
        }
    }

    public static void Log(Exception e)
    {
        Directory.CreateDirectory(Folder);
        File.AppendAllText(Path.Combine(Folder, "error.log"), $"{DateTime.Now:s} {e}\n\n");
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length == 2 && args[0] == "--snapshot") { Snapshot(args[1]); return; }

        using var single = new Mutex(true, "TunePill.SingleInstance", out bool first);
        if (!first) return;

        app.DispatcherUnhandledException += (_, e) => { Settings.Log(e.Exception); e.Handled = true; };
        app.Startup += async (_, _) =>
        {
            var settings = Settings.Load();
            var media = new MediaService(settings);
            var island = new IslandWindow(media, settings);
            CreateTray(app, island, media, settings);
            await media.StartAsync();
            island.Begin();
        };
        app.Run();
    }

    static void CreateTray(Application app, IslandWindow island, MediaService media, Settings settings)
    {
        var menu = new Forms.ContextMenuStrip();
        var startup = new Forms.ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
        startup.Click += (_, _) => Settings.StartsWithWindows = startup.Checked;
        menu.Opening += (_, _) => startup.Checked = Settings.StartsWithWindows;
        menu.Items.Add(startup);
        var players = new Forms.ToolStripMenuItem("Show music from");
        void ListPlayers()
        {
            players.DropDownItems.Clear();
            void Add(string text, string? id)
            {
                var item = new Forms.ToolStripMenuItem(text.Replace("&", "&&")) { Checked = string.Equals(id, settings.OnlyPlayer, StringComparison.OrdinalIgnoreCase) };
                item.Click += (_, _) => { settings.OnlyPlayer = id; settings.Save(); island.PlayerChanged(); };
                players.DropDownItems.Add(item);
            }
            Add("All apps", null);
            players.DropDownItems.Add(new Forms.ToolStripSeparator());
            var apps = media.Players();
            // The chosen app stays listed while it is closed.
            if (settings.OnlyPlayer is { } only && !apps.Contains(only, StringComparer.OrdinalIgnoreCase)) apps.Add(only);
            foreach (var (name, id) in apps.Select(id => (Native.AppName(id), id)).OrderBy(a => a.Item1, StringComparer.CurrentCultureIgnoreCase)) Add(name, id);
            if (apps.Count == 0) players.DropDownItems.Add(new Forms.ToolStripMenuItem("Play something to see its app here") { Enabled = false });
        }
        ListPlayers();
        menu.Opening += (_, _) => ListPlayers();
        menu.Items.Add(players);
        var peek = new Forms.ToolStripMenuItem("Show title on song change") { CheckOnClick = true, Checked = settings.SongPeek };
        peek.Click += (_, _) => { settings.SongPeek = peek.Checked; settings.Save(); };
        menu.Items.Add(peek);
        var lyrics = new Forms.ToolStripMenuItem("Lyrics (from lrclib.net)") { CheckOnClick = true, Checked = settings.Lyrics };
        lyrics.Click += (_, _) => { settings.Lyrics = lyrics.Checked; settings.Save(); island.SettingsChanged(); };
        menu.Items.Add(lyrics);
        menu.Items.Add("Move to centre", null, (_, _) => { settings.OffsetX = 0; settings.Save(); island.Place(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => { island.Close(); app.Shutdown(); });

        using var bitmap = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new System.Drawing.Pen(System.Drawing.Color.Black, 16) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawLine(pen, 9, 16, 23, 16);
            int[] heights = { 5, 9, 6 };
            using var bar = new System.Drawing.Pen(System.Drawing.Color.FromArgb(120, 220, 255), 3);
            for (int i = 0; i < 3; i++) g.DrawLine(bar, 10 + i * 6, 16 - heights[i] / 2f, 10 + i * 6, 16 + heights[i] / 2f);
        }
        var tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.FromHandle(bitmap.GetHicon()), Text = "TunePill", ContextMenuStrip = menu, Visible = true };
        island.MenuRequested += () => menu.Show(Forms.Cursor.Position);
        app.Exit += (_, _) => tray.Dispose();
    }

    /// <summary>Renders the island's states to PNG files and checks the media and audio hooks, without showing anything.</summary>
    static void Snapshot(string folder)
    {
        Directory.CreateDirectory(folder);
        var sample = new Settings { Lyrics = false };
        var media = new MediaService(sample);
        var island = new IslandWindow(media, sample);
        island.Content = null;
        var stage = new System.Windows.Controls.Grid { Width = 474, Height = 290, Background = new LinearGradientBrush(Color.FromRgb(0x7F, 0x9C, 0xB8), Color.FromRgb(0xD9, 0xC7, 0xB0), 40) };
        System.Windows.Documents.TextElement.SetFontFamily(stage, island.FontFamily);
        stage.Children.Add(island.Root);
        double[] loud = { 0.9, 0.55, 1, 0.7, 0.35 }, none = new double[5];

        void Shot(string name, double open, double hover, double[] bars, double peek = 0, double volume = 0, string lyrics = "")
        {
            island.Pose(open, hover, bars, peek, volume, lyrics);
            // Let the 160-240 ms icon fades finish.
            var frame = new DispatcherFrame();
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            wait.Tick += (_, _) => { wait.Stop(); frame.Continue = false; };
            wait.Start();
            Dispatcher.PushFrame(frame);
            stage.Measure(new Size(474, 290));
            stage.Arrange(new Rect(0, 0, 474, 290));
            stage.UpdateLayout();
            var target = new RenderTargetBitmap(948, 580, 192, 192, PixelFormats.Pbgra32);
            target.Render(stage);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }

        var art = SampleArt();
        media.LoadSample(art, true, "Midnight Drive", "The Sample Band");
        Shot("1-compact", 0, 0, loud);
        Shot("1-compact", 0, 0, loud); // the very first render has no animation clock yet
        Shot("2-hover", 0, 1, loud);
        Shot("3-halfway", 0.5, 0, loud);
        Shot("4-open", 1, 0, loud);
        const string lrc = "[00:10.00]An earlier line\n[01:00.00]This is the line being sung right now\n[03:00.00]And the next one is already waiting below";
        Shot("7-peek", 0, 0, loud, peek: 1);
        Shot("8-volume", 0, 1, loud, volume: 1);
        Shot("9-lyrics", 1, 0, loud, lyrics: lrc);
        Shot("91-lyrics-volume", 1, 0, loud, volume: 1, lyrics: lrc);
        media.LoadSample(null, false, "A very long song title that cannot possibly fit in here", "Some Artist, Another Artist & A Third One");
        Shot("5-paused-no-cover", 1, 0, none);
        Shot("6-paused-compact", 0, 0, none);

        var live = new MediaService(Settings.Load());
        var done = new DispatcherFrame();
        var report = "";
        async void Check()
        {
            try { await live.StartAsync(); report += $"session={live.HasSession} source={live.Source} playing={live.IsPlaying} titleKnown={live.Title != ""} art={live.Art?.PixelWidth} duration={live.Duration} seek={live.CanSeek} prev={live.CanPrevious} next={live.CanNext}\n"; foreach (var id in live.Players()) report += $"player {id} = {Native.AppName(id)}\n"; }
            catch (Exception e) { report += "media: " + e + "\n"; }
            using var audio = new AudioSpectrum();
            audio.Ensure(true);
            report += $"loopback running={audio.Running} error={audio.LastError}\n";
            try
            {
                var lines = await LyricsService.FindAsync(live.Title, live.Artist, live.Album, (int)Math.Round(live.Duration.TotalSeconds), default);
                var known = await LyricsService.FindAsync("Bohemian Rhapsody - Remastered 2011", "Queen; Someone Else", "", 355, default);
                report += $"known song: lines={known.Count} ordered={System.Linq.Enumerable.SequenceEqual(known, System.Linq.Enumerable.OrderBy(known, l => l.At))} last={(known.Count > 0 ? known[^1].At : null)}\n";
                var shorter = await LyricsService.FindAsync("Engel", "Ufo361", "", 287, default); // listed as 292 s
                var other = await LyricsService.FindAsync("Engel", "Ufo361", "", 200, default);
                report += $"length differs by 5 s: lines={shorter.Count}, by 92 s: lines={other.Count}\n";
                report += $"lyrics lines={lines.Count} first={(lines.Count > 0 ? lines[0].At : null)} last={(lines.Count > 0 ? lines[^1].At : null)}\n";
            }
            catch (Exception e) { report += "lyrics: " + e.Message + "\n"; }
            using var volume = new VolumeService();
            volume.Ensure();
            double before = volume.Level;
            int events = 0;
            volume.Changed += () => events++;
            volume.Step(-1);
            double lower = volume.Level;
            volume.Step(1);
            await System.Threading.Tasks.Task.Delay(200);
            report += $"volume {before:0.00} -> {lower:0.00} -> {volume.Level:0.00}, events={events}\n";
            done.Continue = false;
        }
        Dispatcher.CurrentDispatcher.BeginInvoke(Check);
        Dispatcher.PushFrame(done);
        File.WriteAllText(Path.Combine(folder, "report.txt"), report);
    }

    static BitmapSource SampleArt()
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x10, 0x55), Color.FromRgb(0xFF, 0x5E, 0x7E), 90), null, new Rect(0, 0, 256, 256));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x6B)), null, new Point(128, 130), 58, 58);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x0B, 0x38)), null, new Rect(0, 176, 256, 80));
        }
        var b = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
