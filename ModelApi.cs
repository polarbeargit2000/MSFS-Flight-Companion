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
        /// <summary>POST multipart, same parts as ParseAtc. Speech to text, then the language model sorts it. Returns UnderstandResponse.</summary>
        public const string Understand = "/v1/ptt/understand";
        /// <summary>POST JSON ReplyRequest, after the app has acted. Returns ReplyResponse.</summary>
        public const string Reply = "/v1/ptt/reply";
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

public enum UtteranceIntent { Instruction, Query, MemoryRecall, MemoryStore, Chatter, Unclear }

/// <summary>The standard form of one pilot transmission.</summary>
/// <param name="ClearanceJson">Instructions in the app's clearance format, or null. The app validates it.</param>
/// <param name="Queries">Data the pilot asked for, from <see cref="QueryKeys"/>. The app supplies the values.</param>
/// <param name="MemoryText">What to remember or recall, or null.</param>
public sealed record Understanding(
    IReadOnlyList<UtteranceIntent> Intents, bool ReplyRequired, VoiceRole ReplyAs,
    string? ClearanceJson, IReadOnlyList<string> Queries, string? MemoryText);

public static class QueryKeys
{
    public static readonly IReadOnlyList<string> All =
        ["altitude", "heading", "airspeed", "verticalSpeed", "fuel", "airport", "callsign", "flightPlan"];
}

public sealed record UnderstandResponse(string RequestId, string Transcript, Understanding Understanding, IReadOnlyList<string> Errors, Timings Timings);

/// <param name="OutcomeJson">What the app actually did and the values it looked up. The reply may state only these.</param>
public sealed record ReplyRequest(string Transcript, Understanding Understanding, string OutcomeJson);

/// <param name="AudioWav">WAV file (base64 in JSON), or null while no voice engine is installed.</param>
public sealed record ReplyResponse(string RequestId, string Text, byte[]? AudioWav);

/// <summary>Body of every non-success response.</summary>
public sealed record ErrorResponse(string Code, string Message);
