using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TunePill;

sealed record LyricLine(TimeSpan At, string Text);

/// <summary>Time-synced lyrics from lrclib.net. Sends title, artist, album and length of the song, nothing else.</summary>
sealed class LyricsService
{
    static readonly IReadOnlyList<LyricLine> None = Array.Empty<LyricLine>();
    static readonly HttpClient Http = MakeClient();
    readonly Dictionary<string, IReadOnlyList<LyricLine>> _cache = new();
    CancellationTokenSource? _pending;
    string _key = "";

    public IReadOnlyList<LyricLine> Lines { get; private set; } = None;
    public event Action? Changed;

    static HttpClient MakeClient()
    {
        var c = new HttpClient { BaseAddress = new Uri("https://lrclib.net/api/"), Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("TunePill/1.1");
        return c;
    }

    /// <summary>Call whenever the song may have changed; does nothing when it hasn't.</summary>
    public async void Follow(MediaService media, bool enabled)
    {
        int seconds = (int)Math.Round(media.Duration.TotalSeconds);
        bool usable = enabled && media.HasSession && media.Title != "" && media.Artist != "" && seconds > 0;
        string key = usable ? $"{media.Title}\n{media.Artist}\n{seconds}" : "";
        if (key == _key) return;
        _key = key;
        _pending?.Cancel();
        if (key == "") { Set(None); return; }
        if (_cache.TryGetValue(key, out var known)) { Set(known); return; }
        Set(None);
        var cancel = _pending = new CancellationTokenSource();
        try
        {
            await Task.Delay(700, cancel.Token); // title, artist and length arrive one by one, and people skip
            var lines = await FindAsync(media.Title, media.Artist, media.Album, seconds, cancel.Token);
            if (_cache.Count > 200) _cache.Clear();
            _cache[key] = lines;
            if (key == _key) Set(lines);
        }
        catch (OperationCanceledException) { if (!cancel.IsCancellationRequested) _key = ""; } // timed out: may retry
        catch (Exception e) when (e is HttpRequestException or JsonException) { /* offline: this song goes without */ }
    }

    void Set(IReadOnlyList<LyricLine> lines)
    {
        if (ReferenceEquals(lines, Lines)) return;
        Lines = lines;
        Changed?.Invoke();
    }

    public static async Task<IReadOnlyList<LyricLine>> FindAsync(string title, string artist, string album, int seconds, CancellationToken cancel)
    {
        static string E(string s) => Uri.EscapeDataString(s);
        using (var exact = await Http.GetAsync($"get?track_name={E(title)}&artist_name={E(artist)}&album_name={E(album)}&duration={seconds}", cancel))
        {
            if (exact.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await exact.Content.ReadAsStringAsync(cancel));
                var lines = Synced(json.RootElement);
                if (lines.Count > 0) return lines;
            }
        }
        // Drop "(feat. …)" and "- Remastered 2011", keep only the first artist, and accept nearly the same length:
        // releases of one song often differ by a few seconds at the end.
        string plain = Regex.Replace(title, @"\s*[\(\[](feat|ft|with|prod)\b.*?[\)\]]|\s+-\s+.*(remaster|version|edit|mono|stereo).*$", "", RegexOptions.IgnoreCase).Trim();
        string first = Regex.Split(artist, @"\s*[,;]\s*|\s+(?:feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase)[0];
        using var search = await Http.GetAsync($"search?track_name={E(plain)}&artist_name={E(first)}", cancel);
        if (!search.IsSuccessStatusCode) return None;
        using var results = JsonDocument.Parse(await search.Content.ReadAsStringAsync(cancel));
        return results.RootElement.EnumerateArray()
            .Select(r => (Off: Math.Abs(r.GetProperty("duration").ValueKind == JsonValueKind.Number ? r.GetProperty("duration").GetDouble() - seconds : 999), Lines: Synced(r), SameSong: Same(r, "trackName", plain) && Same(r, "artistName", first)))
            .Where(r => r.Lines.Count > 0 && r.Lines[^1].At.TotalSeconds <= seconds && (r.Off <= 3 || (r.Off <= 8 && r.SameSong)))
            .OrderBy(r => r.Off).Select(r => r.Lines).FirstOrDefault() ?? None;
    }

    /// <summary>Compares letters and digits only, so punctuation and extra artists don't matter.</summary>
    static bool Same(JsonElement e, string field, string wanted)
    {
        static string Plain(string t) => new(t.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return Plain(wanted) is { Length: > 0 } w && e.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String && Plain(v.GetString()!).StartsWith(w, StringComparison.Ordinal);
    }

    static IReadOnlyList<LyricLine> Synced(JsonElement e) =>
        e.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? Parse(s.GetString()!) : None;

    public static IReadOnlyList<LyricLine> Parse(string lrc)
    {
        var lines = new List<LyricLine>();
        foreach (string row in lrc.Split('\n'))
        {
            var stamps = Regex.Matches(row, @"\[(\d+):(\d+(?:\.\d+)?)\]");
            if (stamps.Count == 0) continue;
            string text = Regex.Replace(row, @"\[[^\]]*\]|<\d+:[\d.]+>", "").Trim();
            foreach (Match m in stamps)
                lines.Add(new(TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)), text == "" ? "♪" : text));
        }
        return lines.OrderBy(l => l.At).ToArray();
    }

    /// <summary>Index of the line being sung, -1 before the first.</summary>
    public int IndexAt(TimeSpan position)
    {
        int low = 0, high = Lines.Count;
        while (low < high) { int mid = (low + high) / 2; if (Lines[mid].At <= position) low = mid + 1; else high = mid; }
        return low - 1;
    }

    public string TextAt(int index) => index < 0 ? (index == -1 && Lines.Count > 0 ? "♪" : "") : index < Lines.Count ? Lines[index].Text : "";

    public void LoadSample(string lrc) => Set(Parse(lrc));
}
