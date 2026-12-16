using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightCompanion.Model;

/// <summary>
/// The contract between the companion (client, on the MSFS PC) and the model service (host, on the model PC or on
/// the same PC while testing). Both sides compile this one project, so they cannot drift apart.
/// Rules: change a message shape only by adding optional members; for anything else raise <see cref="ContractVersion"/>.
/// </summary>
public static class ModelApi
{
    public const int ContractVersion = 1;
    public const int DefaultPort = 5810;

    /// <summary>Longest text the voice endpoints accept, in characters.</summary>
    public const int MaxTextChars = 1000;

    public static class Routes
    {
        public const string Health = "/v1/health";
        /// <summary>POST multipart/form-data: part "audio" (WAV) and part "context" (JSON ParseContext). Returns ParseResponse.</summary>
        public const string ParseAtc = "/v1/atc/parse";
        /// <summary>POST JSON SpeakRequest. Returns audio/wav.</summary>
        public const string Speak = "/v1/speak";
        /// <summary>POST JSON NarrateRequest. Returns audio/wav and the spoken text in the X-Spoken-Text header (URL-encoded).</summary>
        public const string Narrate = "/v1/narrate";
    }

    public const string AudioPart = "audio";
    public const string ContextPart = "context";
    public const string RequestIdHeader = "X-Request-Id";
    public const string SpokenTextHeader = "X-Spoken-Text";

    /// <summary>JSON settings for every message: camelCase, enums as camelCase text, nulls left out.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}

/// <summary>Which voice speaks. The host maps each role to a voice in its config.</summary>
public enum VoiceRole { Instructor, Atc }

public sealed record EngineStatus(string Name, bool Ready, string? Detail = null);

public sealed record HealthResponse(int ContractVersion, string HostVersion, EngineStatus Stt, EngineStatus Llm, EngineStatus Tts);

/// <summary>What the companion tells the model service about the flight, to help it understand the radio call.</summary>
/// <param name="ActiveStepSummary">Readable summary of the active instruction step, or null.</param>
public sealed record ParseContext(string? Callsign, string? AirportIcao, bool OnGround, string? ActiveStepSummary);

public sealed record Timings(long SttMs, long LlmMs, long TotalMs);

/// <summary>
/// Result of one radio call. ClearanceJson is the ATC clearance in the app's fixed format (see AtcClearanceFormat in the
/// companion) or null. The companion validates it again before use: model output is never trusted.
/// </summary>
public sealed record ParseResponse(string RequestId, string Transcript, string? ClearanceJson, IReadOnlyList<string> Errors, Timings Timings);

public sealed record SpeakRequest(string Text, VoiceRole Role = VoiceRole.Instructor);

/// <summary>Turns a fixed, machine-made result (a correction, a checklist line...) into natural speech.</summary>
/// <param name="Kind">What the facts describe, for example "heading-correction". Selects the prompt.</param>
/// <param name="FactsJson">The facts as JSON text.</param>
public sealed record NarrateRequest(string Kind, string FactsJson, VoiceRole Role = VoiceRole.Instructor);

/// <summary>Body of every non-success response.</summary>
public sealed record ErrorResponse(string Code, string Message);
