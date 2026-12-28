using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;

namespace TunePill;

/// <summary>An app with sound output. Key is its program file name, or its app ID if it is a Store app.</summary>
sealed record SoundApp(string Key, string Name, string Location, bool Playing);

/// <summary>Finds every app that has sound output, on all output devices.</summary>
static class SoundApps
{
    static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase);

    public static Task<List<SoundApp>> ScanAsync() => Task.Run(Scan);

    static List<SoundApp> Scan()
    {
        var found = new Dictionary<string, SoundApp>();
        var pids = new Dictionary<string, uint>();
        Dictionary<uint, (uint Parent, string File)>? tree = null;
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        uint pid = session.GetProcessID;
                        if (pid == 0 || pid == Environment.ProcessId || session.IsSystemSoundsSession) continue;
                        if (Identify(pid, ref tree) is not { } app) continue;
                        bool playing = session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive
                            && session.AudioMeterInformation.MasterPeakValue > 0.0005f;
                        if (!found.TryGetValue(app.Key, out var known)) (found[app.Key], pids[app.Key]) = (app with { Playing = playing }, pid);
                        else if (playing) found[app.Key] = known with { Playing = true };
                    }
                }
                catch (COMException) { /* device or app went away mid-scan */ }
                finally { device.Dispose(); }
            }
        }
        catch (COMException) { /* no sound service right now */ }

        // A windowless helper belongs to the app that started it. Games started by a launcher have a window and stay separate.
        tree ??= Native.ProcessTree();
        foreach (var (key, pid) in pids)
        {
            if (!tree.TryGetValue(pid, out var entry)) continue;
            string owner = pids.FirstOrDefault(p => p.Value == entry.Parent).Key ?? "";
            if (owner == "" || owner == key || !found.ContainsKey(owner) || HasWindow(pid)) continue;
            if (found[key].Playing) found[owner] = found[owner] with { Playing = true };
            found.Remove(key);
        }
        return found.Values.ToList();
    }

    static bool HasWindow(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.MainWindowHandle != IntPtr.Zero; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; } // already closed
    }

    static SoundApp? Identify(uint pid, ref Dictionary<uint, (uint Parent, string File)>? tree)
    {
        string? path = Native.ProcessPath(pid, out string? appId);
        // An embedded web view plays on behalf of the app around it.
        for (int up = 0; up < 5 && path is not null && Path.GetFileName(path).Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase); up++)
        {
            tree ??= Native.ProcessTree();
            if (!tree.TryGetValue(pid, out var entry)) break;
            pid = entry.Parent;
            path = Native.ProcessPath(pid, out appId) ?? path;
        }
        if (appId is not null) return new(appId.ToLowerInvariant(), Names.GetOrAdd(appId, Native.AppName), @"shell:AppsFolder\" + appId, false);
        if (path is null) return null;
        string file = Path.GetFileName(path).ToLowerInvariant();
        if (file == "audiodg.exe") return null; // Windows' own mixer
        return new(file, Names.GetOrAdd(path, ProgramName), path, false);
    }

    static string ProgramName(string path)
    {
        try
        {
            string? name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(name)) return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Native.Readable(path);
    }

    /// <summary>Translates a media session's app ID to the key its sound output has.</summary>
    public static string KeyOf(string id) => Keys.GetOrAdd(id, static id =>
    {
        if (id.Contains('!')) return id.ToLowerInvariant();
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(id).ToLowerInvariant();
        if (id.StartsWith("com.squirrel.", StringComparison.OrdinalIgnoreCase)) return id[(id.LastIndexOf('.') + 1)..].ToLowerInvariant() + ".exe";
        string target = Path.GetFileName(Native.ShortcutTarget(id) ?? "").ToLowerInvariant();
        // Web apps start through a helper; they keep their own ID so each gets its own switch.
        if (target.EndsWith("_proxy.exe")) return id.ToLowerInvariant();
        if (target.EndsWith(".exe")) return target;
        // Browser profiles add a suffix, e.g. "Chrome.UserData.Profile1".
        string first = id.Split('.')[0];
        var running = first == "" ? Array.Empty<Process>() : Process.GetProcessesByName(first);
        foreach (var p in running) p.Dispose();
        return (running.Length > 0 ? first + ".exe" : id).ToLowerInvariant();
    });
}
