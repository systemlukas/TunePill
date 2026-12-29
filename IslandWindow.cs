using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace TunePill;

sealed class IslandWindow : Window
{
    // Compact and expanded pill sizes; every element glides between two layouts.
    const double CompactW = 200, CompactH = 40, OpenW = 384, OpenH = 178, Gap = 8;
    const double LyricsH = 54, PeekW = 132;
    const double WinW = OpenW + 90, WinH = OpenH + LyricsH + 70;

    readonly MediaService _media;
    readonly Settings _settings;
    /// <summary>How long the island stays after a pause; 2 s bridges song changes.</summary>
    TimeSpan IdleAfter => TimeSpan.FromSeconds(_settings.HideOnPause || _media.SoundOnly ? 2 : 30);
    readonly AudioSpectrum _audio = new();
    readonly VolumeService _volume = new();
    readonly LyricsService _lyrics = new();
    readonly double[] _levels = new double[AudioSpectrum.Bands];

    readonly Spring _open = new(0, 270, 25), _hover = new(0, 420, 26), _press = new(0, 700, 38);
    readonly Spring _reveal = new(0, 210, 23), _art = new(1, 300, 20);
    readonly Spring _peek = new(0, 230, 24), _volumeShown = new(0, 380, 36), _volumeLevel = new(0, 520, 42), _lyricsRoom = new(0, 230, 26);

    readonly Grid _root = new();
    readonly Border _shadow = new() { Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    readonly Border _pill = new() { Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
    readonly Border _rim = new() { BorderThickness = new Thickness(1), IsHitTestVisible = false };
    readonly Canvas _canvas = new();
    readonly RectangleGeometry _clip = new();
    readonly Rectangle _ambient = new() { IsHitTestVisible = false }, _ambientFade = new() { IsHitTestVisible = false };
    readonly Border _cover = new() { IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5) };
    readonly ScaleTransform _coverScale = new(1, 1), _rootScale = new(1, 1);
    readonly TranslateTransform _rootMove = new();
    readonly Path _note = new() { Data = Geometry.Parse("M9,3 L19,1 L19,14 A3,3 0 1 1 17,11.2 L17,5.4 L11,6.6 L11,16 A3,3 0 1 1 9,13.2 Z"), Fill = Brushes.White, Opacity = 0.75, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly BarsView _bars = new() { IsHitTestVisible = false };
    readonly MarqueeText _title = new(16, FontWeights.SemiBold, Brushes.White);
    readonly MarqueeText _artist = new(13, FontWeights.Normal, new SolidColorBrush(Color.FromArgb(0xA8, 255, 255, 255)));
    readonly Canvas _details = new(), _buttons = new(), _volumeBar = new() { IsHitTestVisible = false };
    readonly LyricsView _lines = new();
    readonly StackPanel _peekText = new() { IsHitTestVisible = false };
    readonly TextBlock _peekTitle = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _peekArtist = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(0xA8, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, -1, 0, 0) };
    readonly Border _volumeTrack = new() { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) };
    readonly Border _volumeFill = new() { CornerRadius = new CornerRadius(3), Background = Brushes.White };
    readonly TextBlock _volumeText = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextAlignment = TextAlignment.Right };
    readonly Path _speaker = new() { Data = Geometry.Parse("M1,5.5 L4,5.5 L8.5,1.5 L8.5,14.5 L4,10.5 L1,10.5 Z M11,4.6 A5,5 0 0 1 11,11.4 L10.2,10.4 A3.6,3.6 0 0 0 10.2,5.6 Z M13,2.4 A8,8 0 0 1 13,13.6 L12.2,12.6 A6.6,6.6 0 0 0 12.2,3.4 Z"), Fill = Brushes.White, Stretch = Stretch.Uniform };
    readonly TextBlock _elapsed = TimeLabel(TextAlignment.Left), _remaining = TimeLabel(TextAlignment.Right);
    readonly Grid _seek = new() { Background = Brushes.Transparent, Height = 22, Cursor = Cursors.Hand };
    readonly Border _track = new() { Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
    readonly Border _fill = new() { Height = 5, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
    readonly IconButton _previous = new("Previous", "M2,1 L4.5,1 L4.5,15 L2,15 Z M15,1.4 L15,14.6 L5.2,8 Z");
    readonly IconButton _play = new("Play or pause", "M3,1 L15,8 L3,15 Z", "M3,1 L6.6,1 L6.6,15 L3,15 Z M9.4,1 L13,1 L13,15 L9.4,15 Z");
    readonly IconButton _next = new("Next", "M11.5,1 L14,1 L14,15 L11.5,15 Z M1,1.4 L10.8,8 L1,14.6 Z");

    IntPtr _handle;
    bool _looping, _down, _dragging, _seeking, _watching;
    Forms.ContextMenuStrip? _menu; // while it is open
    double _seekTo;
    Native.POINT _downAt;
    double _grab; // from the island's middle to the cursor, in DIPs
    Display? _display;
    double _middle; // of the island, in physical pixels
    TimeSpan _lastFrame;
    DateTime _awakeUntil;
    int _polls, _line = int.MinValue;
    double _seekRest = 1;
    DateTime _peekUntil, _volumeUntil;

    public event Action? MenuRequested;

    static TextBlock TimeLabel(TextAlignment align) => new() { FontSize = 11, Width = 40, TextAlignment = align, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), IsHitTestVisible = false };

    public IslandWindow(MediaService media, Settings settings)
    {
        (_media, _settings) = (media, settings);
        _awakeUntil = DateTime.UtcNow + IdleAfter;
        Title = "TunePill";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        (Width, Height) = (WinW, WinH);
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        SnapsToDevicePixels = false;
        BuildTree();
        BuildInput();
        media.Changed += OnMedia;
        media.ArtChanged += OnArt;
        media.TrackChanged += OnTrack;
        _lyrics.Changed += OnLyrics;
        _volume.Changed += OnVolume;
        OnArt();
        ApplyLayout();
    }

    public UIElement Root => _root;

    void BuildTree()
    {
        _shadow.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.45 };
        _shadow.Margin = _pill.Margin = new Thickness(0, Gap, 0, 0);
        _root.RenderTransformOrigin = new Point(0.5, 0);
        _root.RenderTransform = new TransformGroup { Children = { _rootScale, _rootMove } };
        _root.Children.Add(_shadow);
        _root.Children.Add(_pill);
        _pill.Child = _canvas;
        _canvas.Clip = _clip;
        _ambientFade.Fill = new LinearGradientBrush(Color.FromArgb(0x59, 0, 0, 0), Color.FromArgb(0xE0, 0, 0, 0), 90);
        RenderOptions.SetBitmapScalingMode(_ambient, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
        _cover.RenderTransform = _coverScale;
        _cover.Child = _note;

        _seek.Children.Add(_track);
        _seek.Children.Add(_fill);
        foreach (UIElement e in new UIElement[] { _title, _artist, _elapsed, _remaining, _seek, _lines }) _details.Children.Add(e);
        Put(_title, 100, 27, 208, 24);
        Put(_artist, 100, 51, 208, 20);
        Put(_lines, 20, 96, LyricsView.Room, LyricsH - 4);
        _peekText.Children.Add(_peekTitle);
        _peekText.Children.Add(_peekArtist);
        foreach (UIElement e in new UIElement[] { _volumeTrack, _volumeFill, _volumeText, _speaker }) _volumeBar.Children.Add(e);
        foreach (UIElement e in new UIElement[] { _previous, _play, _next }) _buttons.Children.Add(e);

        foreach (UIElement e in new UIElement[] { _ambient, _ambientFade, _cover, _details, _bars, _peekText, _buttons, _volumeBar, _rim }) _canvas.Children.Add(e);
        Content = _root;
    }

    static void Put(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w); e.Height = Math.Max(0, h);
    }

    void BuildInput()
    {
        _previous.Click += _media.Previous;
        _play.Click += _media.PlayPause;
        _next.Click += _media.Next;

        _pill.MouseEnter += (_, _) => { _hover.Target = 1; Wake(); };
        _pill.MouseLeave += (_, _) => { if (!_down) { _hover.Target = 0; Wake(); } };
        _pill.MouseWheel += (_, e) => { e.Handled = true; _volume.Step(e.Delta / 120.0); };
        _pill.MouseRightButtonUp += (_, _) => MenuRequested?.Invoke();
        _pill.MouseLeftButtonDown += (_, _) =>
        {
            Native.GetCursorPos(out _downAt);
            (_down, _dragging, _grab) = (true, false, (_downAt.X - _middle) / (_display?.Scale ?? 1));
            _press.Target = 1;
            _pill.CaptureMouse();
            Wake();
        };
        _pill.MouseMove += (_, _) =>
        {
            if (!_down) return;
            Native.GetCursorPos(out var p);
            if (!_dragging && Math.Abs(p.X - _downAt.X) < 6 * (_display?.Scale ?? 1) && _display?.Bounds.Contains(p.X, p.Y) != false) return;
            _dragging = true;
            DragTo(p);
        };
        _pill.MouseLeftButtonUp += (_, _) =>
        {
            if (!_down) return;
            bool click = !_dragging;
            _pill.ReleaseMouseCapture();
            if (click) SetOpen(_open.Target < 0.5);
        };
        _pill.LostMouseCapture += (_, _) =>
        {
            if (_dragging) _settings.Save();
            _down = _dragging = false;
            _press.Target = 0;
            _hover.Target = _pill.IsMouseOver ? 1 : 0;
            Wake();
        };

        _seek.MouseEnter += (_, _) => Thicken(8);
        _seek.MouseLeave += (_, _) => { if (!_seeking) Thicken(5); };
        _seek.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (!_media.CanSeek) return; _seeking = true; _seek.CaptureMouse(); Scrub(e); };
        _seek.MouseMove += (_, e) => { if (_seeking) { e.Handled = true; Scrub(e); } };
        _seek.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_seeking) { _media.Seek(_seekTo); _seek.ReleaseMouseCapture(); } };
        _seek.LostMouseCapture += (_, e) => { e.Handled = true; _seeking = false; Thicken(_seek.IsMouseOver ? 8 : 5); };
    }

    void Scrub(MouseEventArgs e) { _seekTo = Math.Clamp(e.GetPosition(_seek).X / _seek.Width, 0, 1); UpdateTime(); Wake(); }

    void Thicken(double to)
    {
        if (!_media.CanSeek) return;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140));
        _track.BeginAnimation(HeightProperty, a);
        _fill.BeginAnimation(HeightProperty, a);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        Native.MakeOverlay(_handle);
        HwndSource.FromHwnd(_handle).AddHook(OnMessage);
        Place();
    }

    /// <summary>Opens or closes the card. The mouse is only watched outside the island while the card or the menu is open.</summary>
    void SetOpen(bool open)
    {
        _open.Target = open ? 1 : 0;
        WatchMouse();
        Wake();
    }

    void WatchMouse()
    {
        bool watch = _open.Target > 0.5 || _menu is not null;
        if (watch != _watching) Native.WatchMouse(_handle, _watching = watch);
    }

    /// <summary>Closes the menu on a click elsewhere; it cannot notice one itself because the island never has focus.</summary>
    public void Watch(Forms.ContextMenuStrip menu)
    {
        menu.Opened += (_, _) => { _menu = menu; WatchMouse(); };
        menu.Closed += (_, _) => { if (_menu == menu) _menu = null; WatchMouse(); };
    }

    static bool CursorOn(Forms.ToolStripDropDown menu) => menu.Visible && (menu.Bounds.Contains(Forms.Cursor.Position)
        || menu.Items.OfType<Forms.ToolStripMenuItem>().Any(i => i.HasDropDownItems && CursorOn(i.DropDown)));

    IntPtr OnMessage(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        // The island never has focus, so a click elsewhere is only noticed this way.
        if (message == Native.WM_INPUT && Native.IsMousePress(l))
        {
            if (_menu is { } menu && !CursorOn(menu)) menu.Close();
            if (_open.Target > 0.5 && !CursorOnPill()) SetOpen(false);
        }
        return IntPtr.Zero;
    }

    bool CursorOnPill()
    {
        Native.GetCursorPos(out var p);
        return _pill.InputHitTest(_pill.PointFromScreen(new Point(p.X, p.Y))) is not null;
    }

    /// <summary>Creates the window handle and starts watching; the island appears once something is playing.</summary>
    public void Begin()
    {
        new WindowInteropHelper(this).EnsureHandle();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) => Poll();
        timer.Start();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Poll();
    }

    public void Place()
    {
        if (_handle == IntPtr.Zero || Display.Find(_settings.Monitor) is not { } d) return;
        _display = d;
        _middle = d.Work.Left + d.Work.Width / 2.0 + Within(d, _settings.OffsetX) * d.Scale;
        Native.MoveTo(_handle, (int)Math.Round(_middle - WinW * d.Scale / 2), d.Work.Top, (int)Math.Round(WinW * d.Scale), (int)Math.Round(WinH * d.Scale));
    }

    /// <summary>Limits an offset so that the opened card still fits on the monitor.</summary>
    static double Within(Display d, double offset)
    {
        double limit = Math.Max(0, d.Work.Width / d.Scale / 2 - OpenW / 2 - 8);
        return Math.Clamp(offset, -limit, limit);
    }

    /// <summary>Follows the cursor, also onto another monitor.</summary>
    void DragTo(Native.POINT p)
    {
        if ((Display.At(p.X, p.Y) ?? _display) is not { } d) return;
        double x = (p.X - d.Work.Left - d.Work.Width / 2.0) / d.Scale - _grab;
        _settings.OffsetX = Math.Abs(x) < 18 ? 0 : Within(d, x); // snaps to the middle
        _settings.Monitor = d.Id;
        Place();
    }

    /// <summary>The monitor the island is on, which is the main one while the chosen one is not connected.</summary>
    public string? DisplayId => Display.Find(_settings.Monitor)?.Id;

    /// <summary>Moves the island to the middle of a monitor and shows it there for a moment.</summary>
    public void MoveTo(Display d)
    {
        (_settings.Monitor, _settings.OffsetX) = (d.Id, 0);
        _settings.Save();
        Place();
        _awakeUntil = Max(_awakeUntil, DateTime.UtcNow + TimeSpan.FromSeconds(5));
    }

    /// <summary>Whether the cursor touches the top screen edge above the island.</summary>
    bool CursorAtEdge()
    {
        Native.GetCursorPos(out var p);
        if (_display is not { } d || !d.Bounds.Contains(p.X, p.Y) || Math.Abs(p.X - _middle) >= CompactW / 2 * d.Scale) return false;
        // With another monitor above, the cursor does not stop at the edge, so the strip is taller.
        double strip = Display.At(p.X, d.Bounds.Top - 1) is null ? 1 : 8;
        return p.Y <= d.Work.Top + strip * d.Scale;
    }

    void Poll()
    {
        var now = DateTime.UtcNow;
        bool fullscreen = Native.FullscreenOn(_handle);
        if (_media.IsPlaying || _pill.IsMouseOver || _down || _seeking) _awakeUntil = Max(_awakeUntil, now + IdleAfter);

        // Touching the top edge brings a sleeping island back.
        if (_reveal.Target < 0.5 && CursorAtEdge())
            _awakeUntil = Max(_awakeUntil, now + TimeSpan.FromSeconds(5));

        bool show = _media.HasSession && !fullscreen && now < _awakeUntil;
        if (show != _reveal.Target > 0.5)
        {
            _reveal.Target = show ? 1 : 0;
            if (show) { if (!IsVisible) Show(); Place(); }
            else SetOpen(false);
            Wake();
        }
        double peek = now < _peekUntil && _open.Target < 0.5 ? 1 : 0, volume = now < _volumeUntil ? 1 : 0;
        if (peek != _peek.Target || volume != _volumeShown.Target) { (_peek.Target, _volumeShown.Target) = (peek, volume); Wake(); }
        if (++_polls % 5 == 0)
        {
            _volume.Ensure();
            _audio.Ensure(show && _media.IsPlaying);
            if (show) Native.KeepOnTop(_handle);
            if (show && !_down) Place(); // monitors and taskbars come and go
            if (show && _open.Target > 0.5) UpdateTime();
        }
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    void OnMedia()
    {
        _play.Show(_media.IsPlaying ? 1 : 0);
        _previous.IsEnabled = _media.CanPrevious;
        _next.IsEnabled = _media.CanNext;
        _play.IsEnabled = !_media.SoundOnly;
        _title.Text = _media.Title;
        _artist.Text = _media.Artist;
        _art.Target = _media.IsPlaying ? 1 : 0.9;
        UpdateTime();
        _lyrics.Follow(_media, _settings.Lyrics && !_media.SoundOnly);
        Wake();
    }

    /// <summary>Applies a changed menu setting right away.</summary>
    public void SettingsChanged() => OnMedia();

    /// <summary>Applies changed app choices right away.</summary>
    public async void AppsChanged() => await _media.AppsChangedAsync();

    void OnTrack()
    {
        (_peekTitle.Text, _peekArtist.Text) = (_media.Title, _media.Artist);
        if (_settings.SongPeek && _media.IsPlaying) _peekUntil = DateTime.UtcNow + TimeSpan.FromSeconds(2.8);
    }

    void OnVolume()
    {
        _volumeLevel.Target = _volume.Level;
        if (_volumeShown.Value < 0.02) _volumeLevel.Value = _volume.Level;
        _volumeText.Text = Math.Round(_volume.Level * 100).ToString();
        _speaker.Opacity = _volume.Level > 0 ? 1 : 0.4;
        _volumeUntil = DateTime.UtcNow + TimeSpan.FromSeconds(1.3);
        _volumeShown.Target = 1;
        Wake();
    }

    void OnLyrics()
    {
        _line = int.MinValue;
        _lyricsRoom.Target = _lyrics.Lines.Count > 0 ? 1 : 0;
        if (_open.Value < 0.05) _lyricsRoom.Value = _lyricsRoom.Target;
        UpdateLyrics();
        ApplyLayout();
        Wake();
    }

    void UpdateLyrics()
    {
        if (_lyrics.Lines.Count == 0) return;
        var at = _seeking ? _media.Duration * _seekTo : _media.Position;
        int line = _lyrics.IndexAt(at + TimeSpan.FromSeconds(0.2)); // slightly early feels in time
        if (line == _line) return;
        _lines.Show(_lyrics.TextAt(line), _lyrics.TextAt(line + 1), _line != int.MinValue && _open.Value > 0.5);
        _line = line;
    }

    void OnArt()
    {
        var palette = Palette.From(_media.Art);
        _note.Visibility = _media.Art is null ? Visibility.Visible : Visibility.Collapsed;
        _cover.Background = _media.Art is null
            ? new LinearGradientBrush(Color.FromRgb(0x3A, 0x3F, 0x4B), Color.FromRgb(0x20, 0x23, 0x2B), 60)
            : new ImageBrush(_media.Art) { Stretch = Stretch.UniformToFill };
        _ambient.Fill = palette.Ambient is null ? null : new ImageBrush(palette.Ambient) { Stretch = Stretch.UniformToFill };
        var bars = new LinearGradientBrush(palette.Second, palette.Accent, 90);
        // One gradient across all bars rather than one per bar.
        bars.MappingMode = BrushMappingMode.Absolute;
        (bars.StartPoint, bars.EndPoint) = (new Point(0, 0), new Point(0, 26));
        bars.Freeze();
        _bars.Fill = bars;
        _bars.InvalidateVisual();
        _fill.Background = new LinearGradientBrush(palette.Accent, palette.Second, 0);
        _rim.BorderBrush = new LinearGradientBrush(Color.FromArgb(0x14, 255, 255, 255), Color.FromArgb(0x3C, palette.Accent.R, palette.Accent.G, palette.Accent.B), 90);
        _art.Velocity += 3.2; // little pop on a new cover
        Wake();
    }

    void UpdateTime()
    {
        bool known = _media.Duration > TimeSpan.Zero;
        _seekRest = known ? 1 : 0.35;
        _seek.Opacity = _seekRest * (1 - Math.Clamp(_volumeShown.Value, 0, 1));
        double total = _media.Duration.TotalSeconds;
        double at = _seeking ? _seekTo * total : _media.Position.TotalSeconds;
        _elapsed.Text = known ? Clock(at) : "–:––";
        _remaining.Text = known ? "-" + Clock(total - at) : "–:––";
        _fill.Width = known ? Math.Clamp(at / total, 0, 1) * _seek.Width : 0;
        _seek.Cursor = _media.CanSeek ? Cursors.Hand : Cursors.Arrow;
    }

    static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ---- animation loop: runs only while something moves ----

    void Wake()
    {
        if (_looping || !IsVisible) return;
        _looping = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame == TimeSpan.Zero) _lastFrame = time - TimeSpan.FromMilliseconds(16);
        double dt = (time - _lastFrame).TotalSeconds;
        if (dt < 0.0145) return; // about 60 fps is plenty, also on fast monitors
        _lastFrame = time;
        dt = Math.Min(dt, 0.05);

        bool still = true;
        foreach (var s in new[] { _open, _hover, _press, _reveal, _art, _peek, _volumeShown, _volumeLevel, _lyricsRoom }) { still &= s.Settled; s.Step(dt); }

        if (_media.IsPlaying) _audio.Read(_levels); else Array.Clear(_levels);
        bool quiet = true, moved = false;
        for (int i = 0; i < _levels.Length; i++)
        {
            double old = _bars.Levels[i], rate = _levels[i] > old ? 26 : 9;
            double next = old + (_levels[i] - old) * (1 - Math.Exp(-rate * dt));
            if (next < 0.004) next = 0;
            moved |= next != old;
            quiet &= next == 0;
            _bars.Levels[i] = next;
        }
        if (moved) _bars.InvalidateVisual();
        if (!still) ApplyLayout();
        if (_open.Value > 0.5) { _title.Advance(dt); _artist.Advance(dt); }
        if (_open.Target > 0.5 || _open.Value > 0.05)
        {
            UpdateLyrics();
            if (!_lines.Roll.Settled) { _lines.Roll.Step(dt); _lines.Arrange(); }
        }

        if (_reveal.Target < 0.5 && _reveal.Settled) { StopLoop(); Hide(); }
        else if (still && quiet && !_media.IsPlaying && _open.Target < 0.5) { ApplyLayout(); StopLoop(); }
    }

    void StopLoop() { CompositionTarget.Rendering -= Frame; _looping = false; }

    static double Mix(double a, double b, double t) => a + (b - a) * t;

    void ApplyLayout()
    {
        double p = _open.Value, near = Math.Clamp(1 - p, 0, 1), grow = _hover.Value * near;
        double room = _lyricsRoom.Value * LyricsH, peek = Math.Clamp(_peek.Value, 0, 1.1) * near, vol = Math.Clamp(_volumeShown.Value, 0, 1);
        double cw = CompactW + grow * 12 + peek * PeekW, ch = CompactH + grow * 4;
        double w = Math.Max(60, Mix(cw, OpenW, p)), h = Math.Max(24, Mix(ch, OpenH + room, p));
        double radius = Math.Min(h / 2, Mix(ch / 2, 36, Math.Clamp(p, 0, 1)));

        foreach (var b in new[] { _shadow, _pill, _rim }) { b.Width = w; b.Height = h; b.CornerRadius = new CornerRadius(radius); }
        _clip.Rect = new Rect(0, 0, w, h);
        _clip.RadiusX = _clip.RadiusY = radius;
        Put(_ambient, 0, 0, w, h);
        Put(_ambientFade, 0, 0, w, h);
        _ambient.Opacity = _ambientFade.Opacity = Math.Clamp(p, 0, 1);

        double size = Mix(28, 68, p);
        Put(_cover, Mix(6 + grow, 20, p), Mix((ch - 28) / 2, 18, p), size, size);
        _cover.CornerRadius = new CornerRadius(Mix(14, 16, Math.Clamp(p, 0, 1)));
        _note.Width = _note.Height = Math.Max(0, size * 0.46);
        _coverScale.ScaleX = _coverScale.ScaleY = _art.Value;

        Put(_bars, Mix(44 + grow * 2, OpenW - 64, p), Mix((ch - 18) / 2, 39, p), Mix(34, 42, p), Mix(18, 26, p));

        double mid = OpenW / 2, cy = Mix(ch / 2, 146 + room, p), button = Mix(30, 44, p);
        _previous.Place(Mix(cw - 84 - grow, mid - 66, p), cy, button, Mix(11, 17, p));
        _play.Place(Mix(cw - 52 - grow, mid, p), cy, Mix(30, 48, p), Mix(13, 20, p));
        _next.Place(Mix(cw - 20 - grow, mid + 66, p), cy, button, Mix(11, 17, p));
        _play.Rest = 0.13 * Math.Clamp(p, 0, 1);

        // Volume takes the place of the buttons when compact, and of the progress bar when open.
        _buttons.Opacity = 1 - vol * near;
        _buttons.IsHitTestVisible = _buttons.Opacity > 0.5;
        _bars.Opacity = 1 - Math.Clamp(Math.Max(vol, _peek.Value) * near, 0, 1);
        Put(_peekText, 42 + grow, (ch - 32) / 2, Math.Max(20, cw - 42 - 104), 34);
        _peekText.Opacity = Math.Clamp((_peek.Value - 0.35) / 0.5, 0, 1) * near * (1 - vol);
        double row = 109 + room, vx = Mix(46 + grow, 60, p), vw = Math.Max(10, Mix(cw - 46 - 50, OpenW - 120, p)), vy = Mix(ch / 2, row, p);
        Put(_volumeTrack, vx, vy - 3, vw, 6);
        Put(_volumeFill, vx, vy - 3, vw * Math.Clamp(_volumeLevel.Value, 0, 1), 6);
        Put(_volumeText, Mix(cw - 46, OpenW - 54, p), vy - 8, 32, 17);
        Put(_speaker, 24, vy - 8, 16, 16);
        _speaker.Visibility = p > 0.5 ? Visibility.Visible : Visibility.Hidden;
        _volumeBar.Opacity = vol;
        _volumeBar.Visibility = vol > 0 ? Visibility.Visible : Visibility.Hidden;
        Put(_elapsed, 20, row - 8, 40, 16);
        Put(_remaining, OpenW - 60, row - 8, 40, 16);
        Put(_seek, 60, row - 11, OpenW - 120, 22);
        _elapsed.Opacity = _remaining.Opacity = 1 - vol;
        _seek.Opacity = _seekRest * (1 - vol);
        _lines.Opacity = Math.Clamp(_lyricsRoom.Value, 0, 1);

        double details = Math.Clamp((p - 0.62) / 0.34, 0, 1);
        _details.Opacity = details;
        _details.IsHitTestVisible = details > 0.6;
        _details.Visibility = details > 0 ? Visibility.Visible : Visibility.Hidden;

        double r = _reveal.Value, squeeze = 1 - 0.035 * _press.Value;
        _rootScale.ScaleX = _rootScale.ScaleY = Mix(0.7, 1, r) * squeeze;
        _rootMove.Y = -(1 - r) * (h + Gap + 30);
    }

    /// <summary>Puts the island in a fixed state for --snapshot.</summary>
    public void Pose(double open, double hover, double[] bars, double peek = 0, double volume = 0, string lyrics = "")
    {
        (_peekTitle.Text, _peekArtist.Text, _volumeText.Text) = (_media.Title, _media.Artist, "62");
        (_peek.Value, _volumeShown.Value, _volumeLevel.Value) = (peek, volume, 0.62);
        _lyrics.LoadSample(lyrics);
        _lyricsRoom.Value = _lyricsRoom.Target;
        (_open.Value, _hover.Value, _reveal.Value, _art.Value) = (open, hover, 1, _media.IsPlaying ? 1 : 0.9);
        Array.Copy(bars, _bars.Levels, bars.Length);
        _bars.InvalidateVisual();
        ApplyLayout();
        _title.Advance(0);
        _artist.Advance(0);
    }

    protected override void OnClosed(EventArgs e) { _audio.Dispose(); _volume.Dispose(); base.OnClosed(e); }
}
