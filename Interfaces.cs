using FlightCompanion.Model;

namespace FlightCompanion.ModelHost.Engines;

/// <summary>A failure inside an engine (not in the request). Becomes a 503 reply.</summary>
public sealed class EngineException(string engine, string message) : Exception(message)
{
    public string Engine { get; } = engine;
}

public interface ISpeechToText
{
    EngineStatus Status { get; }
    /// <summary>Transcribes one WAV recording (16-bit PCM, as sent by the companion).</summary>
    Task<string> TranscribeAsync(byte[] wav, CancellationToken ct);
}

public sealed record ClearanceResult(string? Json, IReadOnlyList<string> Errors);

public interface IClearanceParser
{
    EngineStatus Status { get; }
    /// <summary>Turns a transcript into an ATC clearance in the companion's fixed JSON format. Strict validation happens in the companion.</summary>
    Task<ClearanceResult> ParseAsync(string transcript, ParseContext context, CancellationToken ct);
}

/// <summary>The two language model jobs of a push-to-talk exchange.</summary>
public interface IDialogueModel
{
    Task<(Understanding Understanding, IReadOnlyList<string> Errors)> UnderstandAsync(string transcript, ParseContext context, CancellationToken ct);
    Task<string> ReplyAsync(ReplyRequest request, CancellationToken ct);
}

public interface INarrator
{
    /// <summary>Turns machine-made facts into one or two natural spoken sentences.</summary>
    Task<string> NarrateAsync(NarrateRequest request, CancellationToken ct);
}

public interface ITextToSpeech
{
    EngineStatus Status { get; }
    /// <summary>Returns a complete 16-bit PCM WAV file.</summary>
    Task<byte[]> SynthesizeAsync(string text, VoiceRole role, CancellationToken ct);
}

public sealed record EngineSet(ISpeechToText Stt, IClearanceParser Parser, INarrator Narrator, IDialogueModel Dialogue, ITextToSpeech Tts);
