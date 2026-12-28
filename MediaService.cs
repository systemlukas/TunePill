using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace TunePill;

/// <summary>A row in the app picker.</summary>
sealed record ListedApp(string Key, string Name, string Location, bool Open, bool HasMedia, bool Playing);

/// <summary>Follows whatever Windows considers "now playing". All state lives on the UI thread.</summary>
sealed class MediaService(Settings settings)
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly List<Session> _hooked = new();
    SessionManager? _manager;
    Session? _session;
    string _key = "", _artHash = "";
    bool _busy, _again, _propsDirty = true;
    int _artRetries;
    TimeSpan _position;
    DateTimeOffset _positionAt;

    public event Action? Changed;
    public event Action? ArtChanged;
    /// <summary>A different song started (not raised for the first one after launch).</summary>
    public event Action? TrackChanged;

    public bool HasSession { get; private set; }
    public bool IsPlaying { get; private set; }
    /// <summary>The app only makes sound: no song, no controls.</summary>
    public bool SoundOnly { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanSeek { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public string Source { get; private set; } = "";
    public BitmapSource? Art { get; private set; }
    public TimeSpan Duration { get; private set; }

    public TimeSpan Position
    {
        get
        {
            var p = _position;
            if (IsPlaying) p += DateTimeOffset.UtcNow - _positionAt;
            return p < TimeSpan.Zero ? TimeSpan.Zero : p > Duration ? Duration : p;
        }
    }

    public async Task StartAsync()
    {
        _manager = await SessionManager.RequestAsync();
        _manager.SessionsChanged += (_, _) => Post(() => { Hook(); _ = RefreshAsync(); });
        _manager.CurrentSessionChanged += (_, _) => Post(() => _ = RefreshAsync());
        Hook();
        await RefreshAsync();
        // Some players forget to raise events, so look once a second as well.
        var poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        poll.Tick += (_, _) => _ = RefreshAsync();
        poll.Start();
    }

    /// <summary>Every app with sound output or media controls, plus those with a saved choice.</summary>
    public async Task<List<ListedApp>> AppsAsync()
    {
        var apps = settings.Apps.ToDictionary(a => a.Key, a => new ListedApp(a.Key, a.Value.Name, a.Value.Location, false, false, false));
        foreach (var a in await SoundApps.ScanAsync())
        {
            apps[a.Key] = new ListedApp(a.Key, a.Name, a.Location, true, false, a.Playing);
            // Programs move when they update; remember where the icon is now.
            if (settings.Apps.TryGetValue(a.Key, out var choice)) settings.Apps[a.Key] = choice with { Name = a.Name, Location = a.Location };
        }
        try
        {
            if (_manager is not null)
                foreach (var s in _manager.GetSessions())
                {
                    string id = s.SourceAppUserModelId, key = SoundApps.KeyOf(id);
                    bool playing = s.GetPlaybackInfo()?.PlaybackStatus == Status.Playing;
                    apps[key] = apps.TryGetValue(key, out var a)
                        ? a with { Open = true, HasMedia = true, Playing = a.Playing || playing }
                        : new ListedApp(key, Native.AppName(id), @"shell:AppsFolder\" + id, true, true, playing);
                }
        }
        catch (System.Runtime.InteropServices.COMException) { /* a player closed mid-read */ }
        return apps.Values.ToList();
    }

    /// <summary>Applies changed app choices.</summary>
    public Task AppsChangedAsync() => RefreshAsync();

    SoundApp? _sound;
    DateTime _heardAt;

    /// <summary>A chosen app without media controls that is making sound, or did a moment ago.</summary>
    async Task<SoundApp?> FindSoundAsync(HashSet<string> withMedia)
    {
        bool Wanted(string key) => settings.Shows(key, false) && !withMedia.Contains(key);
        if (!settings.Apps.Keys.Any(Wanted)) return _sound = null;
        var heard = (await SoundApps.ScanAsync()).Where(a => a.Playing && Wanted(a.Key)).ToList();
        if (heard.Count > 0)
        {
            _sound = heard.FirstOrDefault(a => a.Key == _sound?.Key) ?? heard[0];
            _heardAt = DateTime.UtcNow;
        }
        // Stays a little longer, so the pill slides away before its content changes.
        else if (_sound is not null && (!Wanted(_sound.Key) || DateTime.UtcNow - _heardAt > TimeSpan.FromSeconds(6))) _sound = null;
        return _sound;
    }

    void ShowSound(SoundApp app)
    {
        _session = null;
        HasSession = SoundOnly = true;
        IsPlaying = DateTime.UtcNow - _heardAt < TimeSpan.FromSeconds(2.5); // bridges short silences
        CanPrevious = CanNext = CanSeek = false;
        Duration = _position = TimeSpan.Zero;
        Source = app.Key;
        string key = app.Key + "\nsound";
        bool changed = key != _key, first = _key == "";
        if (changed)
        {
            _key = key;
            (Title, Artist, Album) = (app.Name, "Playing sound", "");
            _artHash = key;
            Art = Native.AppIcon(app.Location);
        }
        Changed?.Invoke();
        if (!changed) return;
        ArtChanged?.Invoke();
        if (!first) TrackChanged?.Invoke();
    }

    void Post(Action a) => _ui.BeginInvoke(a);

    void Hook()
    {
        foreach (var s in _hooked)
        {
            s.PlaybackInfoChanged -= OnPlayback;
            s.TimelinePropertiesChanged -= OnTimeline;
            s.MediaPropertiesChanged -= OnProperties;
        }
        _hooked.Clear();
        foreach (var s in _manager!.GetSessions())
        {
            s.PlaybackInfoChanged += OnPlayback;
            s.TimelinePropertiesChanged += OnTimeline;
            s.MediaPropertiesChanged += OnProperties;
            _hooked.Add(s);
        }
    }

    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => Post(() => _ = RefreshAsync());
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => Post(() => _ = RefreshAsync());
    void OnProperties(Session s, MediaPropertiesChangedEventArgs e) => Post(() => { _propsDirty = true; _ = RefreshAsync(); });

    async Task RefreshAsync()
    {
        if (_busy) { _again = true; return; }
        _busy = true;
        try
        {
            do
            {
                _again = false;
                try { await RefreshCoreAsync(); }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or InvalidOperationException or NotSupportedException or FileFormatException)
                {
                    // The player went away mid-read; the next poll picks up the new state.
                }
            } while (_again);
        }
        finally { _busy = false; }
    }

    async Task RefreshCoreAsync()
    {
        var all = _manager!.GetSessions().Select(s => (Session: s, Key: SoundApps.KeyOf(s.SourceAppUserModelId))).ToList();
        var sessions = all.Where(a => settings.Shows(a.Key, true)).Select(a => a.Session).ToList();
        var current = _manager.GetCurrentSession();
        if (current is null || !settings.Shows(SoundApps.KeyOf(current.SourceAppUserModelId), true)) current = sessions.FirstOrDefault();
        static bool Playing(Session? s) => s?.GetPlaybackInfo()?.PlaybackStatus == Status.Playing;
        var pick = Playing(current) ? current : sessions.FirstOrDefault(Playing) ?? current;

        if (Playing(pick)) _sound = null;
        else if (await FindSoundAsync(all.Select(a => a.Key).ToHashSet()) is { } sound) { ShowSound(sound); return; }
        SoundOnly = false;

        if (pick is null)
        {
            _session = null;
            HasSession = IsPlaying = false;
            Changed?.Invoke();
            return;
        }
        if (_session?.SourceAppUserModelId != pick.SourceAppUserModelId) _propsDirty = true;
        _session = pick;
        Source = pick.SourceAppUserModelId;

        var info = pick.GetPlaybackInfo();
        HasSession = true;
        IsPlaying = info.PlaybackStatus == Status.Playing;
        CanPrevious = info.Controls.IsPreviousEnabled;
        CanNext = info.Controls.IsNextEnabled;
        CanSeek = info.Controls.IsPlaybackPositionEnabled;

        var line = pick.GetTimelineProperties();
        Duration = line.EndTime - line.StartTime;
        _position = line.Position - line.StartTime;
        var age = DateTimeOffset.UtcNow - line.LastUpdatedTime;
        _positionAt = age > TimeSpan.Zero && age < TimeSpan.FromHours(12) ? line.LastUpdatedTime : DateTimeOffset.UtcNow;
        Changed?.Invoke();

        var props = await pick.TryGetMediaPropertiesAsync();
        if (props is null) return;
        string key = $"{Source}\n{props.Title}\n{props.Artist}";
        bool newTrack = key != _key;
        if (newTrack)
        {
            bool first = _key == "";
            _key = key;
            _artRetries = 0;
            Album = props.AlbumTitle ?? "";
            Title = string.IsNullOrWhiteSpace(props.Title) ? "Unknown title" : props.Title;
            Artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist ?? "" : props.Artist;
            Changed?.Invoke();
            if (!first) TrackChanged?.Invoke();
        }
        if (!newTrack && !_propsDirty && (Art is not null || _artRetries >= 5)) return;
        _propsDirty = false;
        _artRetries++;
        await LoadArtAsync(props);
    }

    async Task LoadArtAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        byte[] bytes = Array.Empty<byte>();
        if (props.Thumbnail is not null)
        {
            using var stream = await props.Thumbnail.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory);
            bytes = memory.ToArray();
        }
        string hash = bytes.Length == 0 ? "" : Convert.ToHexString(SHA256.HashData(bytes));
        if (hash == _artHash) return;
        _artHash = hash;
        Art = null;
        if (bytes.Length > 0)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 256;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            Art = image;
        }
        ArtChanged?.Invoke();
    }

    public void PlayPause() => Send(s => s.TryTogglePlayPauseAsync().AsTask());
    public void Next() => Send(s => s.TrySkipNextAsync().AsTask());
    public void Previous() => Send(s => s.TrySkipPreviousAsync().AsTask());
    public void Seek(double fraction)
    {
        if (!CanSeek || Duration <= TimeSpan.Zero || _session is null) return;
        var target = Duration * Math.Clamp(fraction, 0, 1);
        var start = _session.GetTimelineProperties().StartTime;
        _position = target;
        _positionAt = DateTimeOffset.UtcNow;
        Send(s => s.TryChangePlaybackPositionAsync((start + target).Ticks).AsTask());
    }

    async void Send(Func<Session, Task<bool>> command)
    {
        if (_session is null) return;
        try { await command(_session); }
        catch (System.Runtime.InteropServices.COMException) { /* player closed */ }
        await RefreshAsync();
    }

    /// <summary>Fixed sample data for --snapshot.</summary>
    public void LoadSample(BitmapSource? art, bool playing, string title, string artist)
    {
        HasSession = CanPrevious = CanNext = CanSeek = true;
        IsPlaying = playing;
        (Title, Artist, Art) = (title, artist, art);
        Duration = TimeSpan.FromSeconds(220);
        _position = TimeSpan.FromSeconds(72);
        _positionAt = DateTimeOffset.UtcNow;
        Changed?.Invoke();
        ArtChanged?.Invoke();
    }
}
