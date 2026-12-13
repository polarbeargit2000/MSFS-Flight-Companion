namespace FlightCompanion.Instructions;

// The fixed format of one full ATC instruction (a "clearance").
//
// This is the single input contract for ATC. The manual form, the BeyondATC log reader and speech recognition
// all produce an AtcClearance; nothing else in the app reads raw ATC text. The JSON form is the same shape
// (camelCase names, enums as camelCase text, null/absent = not instructed), so a speech or AI step can be told
// to output exactly this JSON. See AtcClearanceFormat for parsing, validation and the readable description.
//
// Units: feet, knots, feet per minute, degrees magnetic, frequency in kHz (118.705 MHz = 118705).
// Every field is optional except the callsign: a field that is null means ATC did not instruct it.
//
// Example (JSON):
// {
//   "schemaVersion": 1,
//   "callsign": "N250JD",
//   "source": "speech",
//   "rawText": "November two five zero juliet delta, turn right heading two seven zero, climb and maintain five thousand, squawk four five two one",
//   "attitude": { "headingDeg": 270, "turn": "right", "level": { "feet": 5000, "kind": "altitude" }, "levelAction": "climb" },
//   "config": { "squawk": "4521" }
// }

public enum AtcSource { Manual, BeyondAtcLog, Speech }

/// <summary>"Turn left/right heading" names a direction; plain "fly heading" lets the aircraft take the shortest way.</summary>
public enum TurnDirection { Shortest, Left, Right }

/// <summary>Exact is "at"; AtOrBelow is "not above / maximum"; AtOrAbove is "not below / minimum".</summary>
public enum ValueLimit { Exact, AtOrBelow, AtOrAbove }

public enum LevelKind { Altitude, FlightLevel }

public enum LevelAction { Maintain, Climb, Descend }

public enum AltimeterUnit { Hpa, InHg }

/// <summary>The clearance or permission part of an instruction ("cleared for takeoff", "line up and wait").</summary>
public enum AtcPermission
{
    None,
    PushbackApproved,
    ClearedToTaxi,
    HoldPosition,
    LineUpAndWait,
    ClearedForTakeoff,
    ClearedForApproach,
    ClearedToLand,
    ClearedTouchAndGo,
    GoAround
}

/// <summary>An altitude in feet, or a flight level (Feet is then the level times 100: FL350 = 35000).</summary>
public sealed record AtcLevel
{
    public int Feet { get; init; }
    public LevelKind Kind { get; init; } = LevelKind.Altitude;
}

/// <summary>Heading, altitude, airspeed and vertical speed: what the flight attitude instructions track.</summary>
public sealed record AtcAttitude
{
    /// <summary>Magnetic heading, 1 to 360 (0 is accepted and read as 360).</summary>
    public int? HeadingDeg { get; init; }
    public TurnDirection Turn { get; init; } = TurnDirection.Shortest;

    public AtcLevel? Level { get; init; }
    /// <summary>Only meaningful with Level: "climb and maintain", "descend and maintain", or just "maintain".</summary>
    public LevelAction LevelAction { get; init; } = LevelAction.Maintain;
    /// <summary>"Expedite" climb or descent. Only meaningful with Level.</summary>
    public bool Expedite { get; init; }

    public int? AirspeedKnots { get; init; }
    public ValueLimit AirspeedLimit { get; init; } = ValueLimit.Exact;

    public int? VerticalSpeedFpm { get; init; }
    public ValueLimit VerticalSpeedLimit { get; init; } = ValueLimit.Exact;

    public bool HasAny() => HeadingDeg is not null || Level is not null || AirspeedKnots is not null || VerticalSpeedFpm is not null;
}

/// <summary>A fix in a route, optionally with a crossing level ("cross LAM at 5000").</summary>
public sealed record AtcWaypoint
{
    public string Ident { get; init; } = "";
    public AtcLevel? CrossLevel { get; init; }
    public ValueLimit CrossLimit { get; init; } = ValueLimit.Exact;
}

/// <summary>Where to go: a direct-to or an ordered route (not both), plus runway and approach assignments.</summary>
public sealed record AtcNavigation
{
    public string? DirectTo { get; init; }
    public IReadOnlyList<AtcWaypoint> Route { get; init; } = Array.Empty<AtcWaypoint>();
    /// <summary>Assigned runway, for example "27L".</summary>
    public string? Runway { get; init; }
    /// <summary>Assigned approach, for example "ILS 27L".</summary>
    public string? Approach { get; init; }

    public bool HasAny() => DirectTo is not null || Route.Count > 0 || Runway is not null || Approach is not null;
}

/// <summary>Taxi instructions: taxiway names in order, where to, and the holds and crossings.</summary>
public sealed record AtcGround
{
    /// <summary>Taxiway names in order, for example ["A", "B2"].</summary>
    public IReadOnlyList<string> TaxiRoute { get; init; } = Array.Empty<string>();
    /// <summary>Destination: a runway ("27L") or a parking spot or gate in words ("GATE 12").</summary>
    public string? TaxiTo { get; init; }
    /// <summary>Hold short points: runway ("27L") or taxiway ("B") names.</summary>
    public IReadOnlyList<string> HoldShort { get; init; } = Array.Empty<string>();
    /// <summary>Runways to cross, for example ["09"].</summary>
    public IReadOnlyList<string> CrossRunways { get; init; } = Array.Empty<string>();

    public bool HasAny() => TaxiRoute.Count > 0 || TaxiTo is not null || HoldShort.Count > 0 || CrossRunways.Count > 0;
}

public sealed record AtcAltimeter
{
    public double Value { get; init; }
    public AltimeterUnit Unit { get; init; } = AltimeterUnit.Hpa;
}

/// <summary>Settings ATC asks for: transponder code, altimeter setting and a frequency change.</summary>
public sealed record AtcConfig
{
    /// <summary>Four digits, each 0 to 7, for example "4521".</summary>
    public string? Squawk { get; init; }
    public AtcAltimeter? Altimeter { get; init; }
    /// <summary>Frequency to contact, in kHz (118.705 MHz = 118705).</summary>
    public int? FrequencyKhz { get; init; }
    /// <summary>Who to contact on that frequency, for example "Heathrow Director".</summary>
    public string? FrequencyFacility { get; init; }

    public bool HasAny() => Squawk is not null || Altimeter is not null || FrequencyKhz is not null || FrequencyFacility is not null;
}

/// <summary>One full ATC instruction in the fixed format. Build it, then run it through <see cref="AtcClearanceFormat"/>.</summary>
public sealed record AtcClearance
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Callsign { get; init; } = "";
    public AtcSource Source { get; init; } = AtcSource.Manual;
    /// <summary>When the instruction was received. Filled in with the current time when left unset.</summary>
    public DateTime ReceivedUtc { get; init; }
    /// <summary>What was actually said or typed, kept for reference and for checking a speech conversion.</summary>
    public string RawText { get; init; } = "";

    public AtcPermission Permission { get; init; } = AtcPermission.None;
    public AtcAttitude? Attitude { get; init; }
    public AtcNavigation? Navigation { get; init; }
    public AtcGround? Ground { get; init; }
    public AtcConfig? Config { get; init; }

    public bool HasInstructions() =>
        Permission != AtcPermission.None
        || Attitude?.HasAny() == true
        || Navigation?.HasAny() == true
        || Ground?.HasAny() == true
        || Config?.HasAny() == true;
}
