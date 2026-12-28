using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace TunePill;

/// <summary>Windows' main volume on whichever output is the default right now.</summary>
sealed class VolumeService : IDisposable
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    MMDevice? _device;

    public double Level { get; private set; }
    /// <summary>Raised on every change, also from the keyboard or other apps.</summary>
    public event Action? Changed;

    /// <summary>Follows the default output. Safe to call often.</summary>
    public void Ensure()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) { Release(); return; }
            var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_device?.ID == device.ID) { device.Dispose(); return; }
            Release();
            _device = device;
            device.AudioEndpointVolume.OnVolumeNotification += OnChange;
            Level = Read(device);
        }
        catch (COMException) { Release(); }
    }

    static double Read(MMDevice d) => d.AudioEndpointVolume.Mute ? 0 : d.AudioEndpointVolume.MasterVolumeLevelScalar;

    void OnChange(AudioVolumeNotificationData e)
    {
        double level = e.Muted ? 0 : e.MasterVolume;
        _ui.BeginInvoke(() => { Level = level; Changed?.Invoke(); });
    }

    /// <summary>One notch is two percent.</summary>
    public void Step(double notches)
    {
        Ensure();
        if (_device is null) return;
        try
        {
            var v = _device.AudioEndpointVolume;
            double from = Math.Round(v.MasterVolumeLevelScalar * 100);
            if (notches > 0 && v.Mute) v.Mute = false;
            v.MasterVolumeLevelScalar = (float)Math.Clamp((from + notches * 2) / 100, 0, 1);
            Level = Read(_device);
            Changed?.Invoke();
        }
        catch (COMException) { Release(); }
    }

    void Release()
    {
        if (_device is null) return;
        try { _device.AudioEndpointVolume.OnVolumeNotification -= OnChange; _device.Dispose(); }
        catch (COMException) { /* unplugged */ }
        _device = null;
    }

    public void Dispose() => Release();
}
