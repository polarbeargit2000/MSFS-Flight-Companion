using FlightCompanion.Model;

namespace FlightCompanion.ModelClient;

/// <summary>Everything the companion asks of the model service. The only implementation today talks HTTP.</summary>
public interface IModelClient
{
    Task<ModelResult<HealthResponse>> HealthAsync(CancellationToken ct = default);

    /// <summary>Sends one push-to-talk recording; returns the transcript and the ATC clearance JSON (not yet validated).</summary>
    Task<ModelResult<ParseResponse>> ParseAtcAsync(ReadOnlyMemory<byte> pcm16, int sampleRate, int channels, ParseContext context, CancellationToken ct = default);

    /// <summary>Sends one push-to-talk recording; returns the transcript and what it means.</summary>
    Task<ModelResult<UnderstandResponse>> UnderstandAsync(ReadOnlyMemory<byte> pcm16, int sampleRate, int channels, ParseContext context, CancellationToken ct = default);

    /// <summary>Asks for the reply once the app has acted.</summary>
    Task<ModelResult<ReplyResponse>> ReplyAsync(ReplyRequest reply, CancellationToken ct = default);

    /// <summary>Speaks exactly this text.</summary>
    Task<ModelResult<ModelAudio>> SpeakAsync(string text, VoiceRole role, CancellationToken ct = default);

    /// <summary>Has the model phrase machine-made facts as natural speech, and voices them.</summary>
    Task<ModelResult<NarrationResult>> NarrateAsync(string kind, string factsJson, VoiceRole role, CancellationToken ct = default);
}
