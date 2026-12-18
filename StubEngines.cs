using System.Text.Json;
using FlightCompanion.Model;

namespace FlightCompanion.ModelHost.Engines;

// Stand-ins that need no model, so the whole path (companion -> service -> companion) can be tested and tuned first.

public sealed class StubSpeechToText(SttConfig config) : ISpeechToText
{
    public EngineStatus Status => new("stub", true, "returns a fixed transcript from config");

    public Task<string> TranscribeAsync(byte[] wav, CancellationToken ct) => Task.FromResult(config.StubTranscript);
}

public sealed class StubClearanceParser : IClearanceParser
{
    public EngineStatus Status => new("stub", true, "returns a fixed sample clearance");

    public Task<ClearanceResult> ParseAsync(string transcript, ParseContext context, CancellationToken ct)
    {
        var clearance = new
        {
            schemaVersion = 1,
            callsign = string.IsNullOrWhiteSpace(context.Callsign) ? "N250JD" : context.Callsign,
            source = "speech",
            rawText = transcript,
            attitude = new
            {
                headingDeg = 270,
                turn = "right",
                level = new { feet = 5000, kind = "altitude" },
                levelAction = "climb"
            }
        };
        return Task.FromResult(new ClearanceResult(JsonSerializer.Serialize(clearance, ModelApi.Json), Array.Empty<string>()));
    }
}

public sealed class StubDialogueModel(IClearanceParser parser) : IDialogueModel
{
    public async Task<(Understanding, IReadOnlyList<string>)> UnderstandAsync(string transcript, ParseContext context, CancellationToken ct)
    {
        var parsed = await parser.ParseAsync(transcript, context, ct);
        return (new([UtteranceIntent.Instruction], true, VoiceRole.Instructor, parsed.Json, [], null), parsed.Errors);
    }

    public Task<string> ReplyAsync(ReplyRequest request, CancellationToken ct) =>
        Task.FromResult("Stub reply. Outcome: " + request.OutcomeJson);
}

public sealed class StubNarrator : INarrator
{
    public Task<string> NarrateAsync(NarrateRequest request, CancellationToken ct) =>
        Task.FromResult($"Stub narration for {request.Kind}.");
}

/// <summary>Speaks a short beep instead of words: the length follows the text, the pitch follows the voice role.</summary>
public sealed class StubTextToSpeech(TtsConfig config) : ITextToSpeech
{
    public EngineStatus Status => new("stub", true, "plays a tone instead of speech");

    public Task<byte[]> SynthesizeAsync(string text, VoiceRole role, CancellationToken ct)
    {
        var rate = config.SampleRate;
        var seconds = Math.Clamp(text.Length * 0.06, 0.4, 4.0);
        var hz = role == VoiceRole.Atc ? 440.0 : 660.0;
        var count = (int)(seconds * rate);
        var fade = 0.02 * rate;
        var pcm = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            var envelope = Math.Min(1.0, Math.Min(i / fade, (count - i) / fade));
            var sample = (short)(Math.Sin(2 * Math.PI * hz * i / rate) * 0.25 * short.MaxValue * envelope);
            pcm[2 * i] = (byte)(sample & 0xFF);
            pcm[2 * i + 1] = (byte)((sample >> 8) & 0xFF);
        }
        return Task.FromResult(WavAudio.FromPcm16(pcm, rate));
    }
}
