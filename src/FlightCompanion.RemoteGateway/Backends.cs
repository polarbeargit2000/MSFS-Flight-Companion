using FlightCompanion.Core;

namespace FlightCompanion.RemoteGateway;

public sealed record LlmRequest(string Text, bool Think, TelemetrySnapshot? Telemetry, int? HeadingTarget);

public interface ISttBackend
{
    Task<string> TranscribeAsync(byte[] pcm16, int sampleRate, CancellationToken ct);
}

public interface ILlmBackend
{
    /// <summary>Returns the raw model text; the pipeline strips any reasoning before speaking it.</summary>
    Task<string> ReplyAsync(LlmRequest request, CancellationToken ct);
}

public interface ITtsBackend
{
    Task<byte[]> SynthesizeWavAsync(string text, CancellationToken ct);
}

// ---- Fakes: stand-ins until whisper.cpp, Ollama and Piper are installed on the Model PC ----

public sealed class FakeStt : ISttBackend
{
    public Task<string> TranscribeAsync(byte[] pcm16, int sampleRate, CancellationToken ct) =>
        Task.FromResult($"[fake transcript of {pcm16.Length / (sampleRate * 2.0):F1} s of audio]");
}

public sealed class FakeLlm(TimeSpan thinkDelay, TimeSpan quickDelay, string? fixedReply = null) : ILlmBackend
{
    private int _calls;
    public int Calls => _calls;
    public volatile bool LastThink;

    public async Task<string> ReplyAsync(LlmRequest request, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        LastThink = request.Think;
        await Task.Delay(request.Think ? thinkDelay : quickDelay, ct);
        return fixedReply ?? $"Fake reply, thinking {(request.Think ? "on" : "off")}. You said: {request.Text}";
    }
}

/// <summary>Returns a beep whose length follows the text length, so playback and timing can be tested.</summary>
public sealed class FakeTts : ITtsBackend
{
    public Task<byte[]> SynthesizeWavAsync(string text, CancellationToken ct) =>
        Task.FromResult(WavFile.Beep(Math.Clamp(0.25 + text.Length * 0.03, 0.4, 3.0)));
}
