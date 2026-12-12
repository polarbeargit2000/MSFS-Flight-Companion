using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightCompanion.Core.Framework;

// ============================================================================================
// FIXED INPUT. Every way of receiving information (typed text, speech, BeyondATC log, UI, AI)
// is turned into one of these records. Modules never see raw text.
// ============================================================================================

public enum IntentSource { Typed, Speech, BeyondAtcLog, Ui, Ai, System }

[JsonConverter(typeof(JsonStringEnumConverter))] public enum TurnDirection { Any, Left, Right }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum ChecklistAction { Start, Done, Skip, Repeat, Cancel, Status }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum QueryKind { WhereAmI, WhatsNext, TaxiRoute, HeadingStatus }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum AltitudeAction { Climb, Descend, Maintain }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum ApproachType { Visual, Ils, Rnav, Vor, Ndb, Localizer, Other }

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
// pilot commands and queries
[JsonDerivedType(typeof(SetHeadingIntent), "set_heading")]
[JsonDerivedType(typeof(CancelHeadingIntent), "cancel_heading")]
[JsonDerivedType(typeof(ChecklistIntent), "checklist")]
[JsonDerivedType(typeof(QueryIntent), "query")]
// system events
[JsonDerivedType(typeof(AirportDetectedIntent), "airport_detected")]
// ATC instructions
[JsonDerivedType(typeof(TaxiClearanceIntent), "taxi_clearance")]
[JsonDerivedType(typeof(HoldShortIntent), "hold_short")]
[JsonDerivedType(typeof(CrossRunwayIntent), "cross_runway")]
[JsonDerivedType(typeof(LineUpIntent), "line_up")]
[JsonDerivedType(typeof(TakeoffClearanceIntent), "takeoff_clearance")]
[JsonDerivedType(typeof(LandingClearanceIntent), "landing_clearance")]
[JsonDerivedType(typeof(AltitudeInstructionIntent), "altitude_instruction")]
[JsonDerivedType(typeof(HeadingInstructionIntent), "heading_instruction")]
[JsonDerivedType(typeof(SpeedInstructionIntent), "speed_instruction")]
[JsonDerivedType(typeof(FrequencyChangeIntent), "frequency_change")]
[JsonDerivedType(typeof(SquawkIntent), "squawk")]
[JsonDerivedType(typeof(GoAroundIntent), "go_around")]
// ATC instructions whose modules are not written yet; the schema is fixed now so adapters and AI target it
[JsonDerivedType(typeof(HoldingInstructionIntent), "holding_instruction")]
[JsonDerivedType(typeof(ApproachClearanceIntent), "approach_clearance")]
[JsonDerivedType(typeof(DepartureClearanceIntent), "departure_clearance")]
public abstract record Intent;

// ---- pilot commands and queries ----
public sealed record SetHeadingIntent(int Heading) : Intent;
public sealed record CancelHeadingIntent : Intent;
public sealed record ChecklistIntent(ChecklistAction Action, string? Name = null) : Intent;
public sealed record QueryIntent(QueryKind Query) : Intent;

// ---- system events ----
public sealed record AirportDetectedIntent(string Icao) : Intent;

// ---- ATC instructions (source-independent: the same record whether it came from BeyondATC, speech or typing) ----
/// <summary>Via: taxiway names in order, repeats collapsed. HoldingPoint: taxiway name of the holding point. Runway: "18L".</summary>
public sealed record TaxiClearanceIntent(IReadOnlyList<string> Via, string? HoldingPoint = null, string? Runway = null, string? Destination = null) : Intent;
public sealed record HoldShortIntent(string Runway) : Intent;
public sealed record CrossRunwayIntent(string Runway) : Intent;
public sealed record LineUpIntent(string? Runway = null) : Intent;
public sealed record TakeoffClearanceIntent(string? Runway = null) : Intent;
public sealed record LandingClearanceIntent(string? Runway = null) : Intent;
public sealed record AltitudeInstructionIntent(AltitudeAction Action, int? AltitudeFt = null, int? FlightLevel = null) : Intent;
public sealed record HeadingInstructionIntent(int Heading, TurnDirection Direction = TurnDirection.Any) : Intent;
public sealed record SpeedInstructionIntent(int Knots) : Intent;
public sealed record FrequencyChangeIntent(string Facility, string? Frequency = null) : Intent;
public sealed record SquawkIntent(string Code) : Intent;
public sealed record GoAroundIntent : Intent;

public sealed record HoldingInstructionIntent(
    string Fix, int? InboundCourse, TurnDirection Direction, int? LegMinutes = null, int? LegNm = null, string? ExpectFurtherClearance = null) : Intent;
public sealed record ApproachClearanceIntent(ApproachType Type, string? Runway = null, string? Fix = null) : Intent;
public sealed record DepartureClearanceIntent(
    string? Sid = null, string? Runway = null, int? InitialAltitudeFt = null, string? Squawk = null, string? Destination = null) : Intent;

/// <summary>Wraps an intent with where it came from and how sure the adapter is. Confidence is 1.0 for typed text and logs.</summary>
public sealed record IntentEnvelope(string Id, DateTime TimestampUtc, IntentSource Source, double Confidence, string? RawText, Intent Intent)
{
    public static IntentEnvelope Create(Intent intent, IntentSource source, DateTime nowUtc, string? rawText = null, double confidence = 1.0) =>
        new(Guid.NewGuid().ToString("N")[..8], nowUtc, source, confidence, rawText, intent);
}

/// <summary>The one JSON shape for intents. AI output is parsed with this and must then pass IntentValidator.</summary>
public static class IntentJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        AllowOutOfOrderMetadataProperties = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string Serialize(IntentEnvelope e) => JsonSerializer.Serialize(e, Options);
    public static string Serialize(Intent i) => JsonSerializer.Serialize(i, Options);

    public static IntentEnvelope? DeserializeEnvelope(string json)
    {
        try { return JsonSerializer.Deserialize<IntentEnvelope>(json, Options); } catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }

    public static Intent? DeserializeIntent(string json)
    {
        try { return JsonSerializer.Deserialize<Intent>(json, Options); } catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }
}
