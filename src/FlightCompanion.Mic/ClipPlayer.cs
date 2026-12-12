using NAudio.Wave;

namespace FlightCompanion.Mic;

/// <summary>
/// Debug helper: plays an in-memory clip through the default output device so you can hear
/// what the microphone captured. Safe to delete if you do not need it.
/// </summary>
public sealed class ClipPlayer : IDisposable
{
    private WaveOutEvent? _output;
    private RawSourceWaveStream? _stream;

    public event Action? Finished;

    public void Play(AudioClip clip)
    {
        Stop();
        var stream = new RawSourceWaveStream(new MemoryStream(clip.Pcm16), new WaveFormat(clip.SampleRate, 16, clip.Channels));
        var output = new WaveOutEvent();
        output.PlaybackStopped += (_, _) => Finished?.Invoke();
        output.Init(stream);
        output.Play();
        _stream = stream;
        _output = output;
    }

    public void Stop()
    {
        var output = _output;
        var stream = _stream;
        _output = null;
        _stream = null;
        output?.Dispose();
        stream?.Dispose();
    }

    public void Dispose() => Stop();
}
