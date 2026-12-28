using System;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace TunePill;

/// <summary>Listens to what the PC is playing (loopback, never the microphone) and turns it into bar heights.</summary>
sealed class AudioSpectrum : IDisposable
{
    public const int Bands = 5;
    const int Size = 2048, Log2 = 11;
    static readonly double[] Edges = { 45, 130, 350, 1000, 3200, 11000 };

    // Treble carries far less energy than bass, so it gets a lower noise floor.
    static readonly double[] Floor = { 3e-4, 2e-4, 8e-5, 3e-5, 1.2e-5 };

    readonly float[] _ring = new float[Size];
    readonly Complex[] _fft = new Complex[Size];
    readonly double[] _peak = new double[Bands];
    readonly object _lock = new();
    WasapiLoopbackCapture? _capture;
    string _device = "";
    int _write, _rate = 48000;
    long _lastData;

    public string? LastError { get; private set; }
    public bool Running => _capture is not null;

    /// <summary>Starts, stops, or moves to a new default output device. Safe to call often.</summary>
    public void Ensure(bool wanted)
    {
        if (!wanted) { Stop(); return; }
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) { Stop(); return; }
            var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_capture is not null && device.ID == _device) return;
            Stop();
            var capture = new WasapiLoopbackCapture(device);
            _rate = capture.WaveFormat.SampleRate;
            capture.DataAvailable += OnData;
            capture.RecordingStopped += (s, e) =>
            {
                if (e.Exception is not null && ReferenceEquals(s, _capture)) { LastError = e.Exception.Message; _device = ""; }
            };
            capture.StartRecording();
            (_capture, _device, LastError) = (capture, device.ID, null);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            LastError = ex.Message; // device busy or unplugged: bars rest, next call retries
            Stop();
        }
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        var format = ((WasapiCapture)sender!).WaveFormat;
        if (format.BitsPerSample != 32) return; // Windows mixes in 32-bit float
        int channels = format.Channels, frame = channels * 4;
        lock (_lock)
        {
            for (int i = 0; i + frame <= e.BytesRecorded; i += frame)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += BitConverter.ToSingle(e.Buffer, i + c * 4);
                _ring[_write] = sum / channels;
                _write = (_write + 1) % Size;
            }
            _lastData = Environment.TickCount64;
        }
    }

    /// <summary>Fills <paramref name="levels"/> with 0..1 per band.</summary>
    public void Read(double[] levels)
    {
        Array.Clear(levels);
        lock (_lock)
        {
            if (_capture is null || Environment.TickCount64 - _lastData > 120) return;
            for (int i = 0; i < Size; i++)
            {
                _fft[i].X = _ring[(_write + i) % Size] * (float)FastFourierTransform.HannWindow(i, Size);
                _fft[i].Y = 0;
            }
        }
        FastFourierTransform.FFT(true, Log2, _fft);
        for (int b = 0; b < Bands; b++)
        {
            int from = Math.Max(1, (int)(Edges[b] * Size / _rate));
            int to = Math.Min(Size / 2, Math.Max(from + 1, (int)(Edges[b + 1] * Size / _rate)));
            double energy = 0;
            for (int i = from; i < to; i++) energy += _fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y;
            double level = Math.Sqrt(energy);
            // Each band is measured against its own recent peak, so quiet volumes still move.
            _peak[b] = Math.Max(Math.Max(_peak[b] * 0.996, level), Floor[b]);
            levels[b] = Math.Pow(level / _peak[b], 0.85);
        }
    }

    void Stop()
    {
        var old = _capture;
        _capture = null;
        _device = "";
        if (old is null) return;
        old.DataAvailable -= OnData;
        old.Dispose();
    }

    public void Dispose() => Stop();
}
