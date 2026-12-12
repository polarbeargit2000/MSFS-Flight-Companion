using FlightCompanion.Core;
using NAudio.Wave;

namespace FlightCompanion.Input;

/// <summary>
/// Records 16 kHz mono 16-bit PCM from a chosen microphone into memory while PTT is held.
/// Nothing touches disk. Recordings stop automatically at MaxSeconds.
/// </summary>
public sealed class MicRecorder : IDisposable
{
    public const int SampleRate = 16000;

    private readonly object _lock = new();
    private WaveInEvent? _in;
    private MemoryStream? _buffer;
    private int _maxBytes;

    public double MaxSeconds { get; set; } = 20;

    /// <summary>-1 selects the Windows default recording device.</summary>
    public int DeviceNumber { get; set; } = -1;

    public bool IsRecording { get { lock (_lock) return _in is not null; } }

    public event Action<AudioClip>? Recorded;
    public event Action<float>? Level;      // peak 0..1 per buffer
    public event Action<string>? Error;

    public static IReadOnlyList<string> DeviceNames()
    {
        var names = new List<string>();
        for (var i = 0; i < WaveInEvent.DeviceCount; i++) names.Add(WaveInEvent.GetCapabilities(i).ProductName);
        return names;
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_in is not null) return;
            try
            {
                _buffer = new MemoryStream();
                _maxBytes = (int)(MaxSeconds * SampleRate * 2);
                _in = new WaveInEvent
                {
                    DeviceNumber = DeviceNumber,
                    WaveFormat = new WaveFormat(SampleRate, 16, 1),
                    BufferMilliseconds = 50
                };
                _in.DataAvailable += OnData;
                _in.RecordingStopped += OnStopped;
                _in.StartRecording();
            }
            catch (Exception ex)
            {
                _in?.Dispose();
                _in = null;
                _buffer?.Dispose();
                _buffer = null;
                Error?.Invoke(ex.Message);
            }
        }
    }

    public void Stop()
    {
        WaveInEvent? w;
        lock (_lock) w = _in;
        w?.StopRecording();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var full = false;
        lock (_lock)
        {
            if (_buffer is null) return;
            var room = Math.Max(0, _maxBytes - (int)_buffer.Length);
            _buffer.Write(e.Buffer, 0, Math.Min(e.BytesRecorded, room));
            full = _buffer.Length >= _maxBytes;
        }

        float peak = 0;
        for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
        {
            var v = Math.Abs((int)BitConverter.ToInt16(e.Buffer, i)) / 32768f;
            if (v > peak) peak = v;
        }
        Level?.Invoke(peak);
        if (full) Stop();
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        AudioClip? clip = null;
        WaveInEvent? w;
        lock (_lock)
        {
            w = _in;
            _in = null;
            if (_buffer is not null)
            {
                clip = new AudioClip(_buffer.ToArray(), SampleRate, 1);
                _buffer.Dispose();
                _buffer = null;
            }
        }
        w?.Dispose();
        Level?.Invoke(0);
        if (e.Exception is not null) Error?.Invoke(e.Exception.Message);
        else if (clip is not null) Recorded?.Invoke(clip);
    }

    public void Dispose() => Stop();
}
