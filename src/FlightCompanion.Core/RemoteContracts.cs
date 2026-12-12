namespace FlightCompanion.Core;

public enum InferenceKind { Conversation, Callout }

public static class ActionKinds
{
    public const string SetHeadingTarget = "SetHeadingTarget";
    public const string CancelHeadingTarget = "CancelHeadingTarget";
    public const string SpeakAdvisory = "SpeakAdvisory";
}

/// <summary>
/// Callout: Text is spoken as-is (text-to-speech only, no LLM). Conversation: Text or AudioPcm16 is the pilot's utterance.
/// Think selects Qwen3 thinking mode for conversation requests.
/// </summary>
public sealed record InferenceRequest(
    string RequestId,
    InferenceKind Kind,
    bool Think,
    string? Text,
    byte[]? AudioPcm16,
    int SampleRate,
    TelemetrySnapshot? Telemetry,
    int? HeadingTarget);

public sealed record CompanionAction(string Kind, int? Heading);

public sealed record StageMetrics(long SttMs, long LlmMs, long TtsMs, long TotalMs);

public sealed record InferenceResponse(
    string RequestId,
    string? Transcript,
    string SpokenText,
    CompanionAction? Action,
    byte[]? AudioWav,
    StageMetrics Metrics,
    bool Cancelled);
