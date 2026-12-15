using System.Text.Json.Serialization;

namespace FlightCompanion.Logbook;

/// <summary>
/// One reading of the aircraft, handed in by the host for every telemetry snapshot. The module defines its own sample
/// type so it needs no reference to the simulator module.
/// </summary>
public sealed record LogSample(
    DateTime TimestampUtc,
    double Latitude,
    double Longitude,
    double AglFt,
    double FuelGallons,
    bool EngineRunning);

/// <summary>One finished flight in the logbook. Times are stored in UTC.</summary>
public sealed class LogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Registration { get; set; } = "";
    public string? Callsign { get; set; }
    public string? AircraftIcao { get; set; }
    public string? SimTitle { get; set; }

    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string? StartLocation { get; set; }
    public string? EndLocation { get; set; }

    public double FuelStartGal { get; set; }
    public double FuelEndGal { get; set; }
    public double RefuelGal { get; set; }

    public decimal FuelCost { get; set; }
    public decimal Expenses { get; set; }
    public decimal Income { get; set; }

    public TimeSpan EngineOnTime { get; set; }
    public TimeSpan AirTime { get; set; }
    public double DistanceNm { get; set; }

    public string? Mission { get; set; }
    public int Passengers { get; set; }
    public double CargoLb { get; set; }

    // Display helpers for the grid (not saved).
    [JsonIgnore] public string StartLocal => StartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    [JsonIgnore] public string EngineOnText => Format(EngineOnTime);
    [JsonIgnore] public string AirTimeText => Format(AirTime);

    private static string Format(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
}

/// <summary>One aircraft in the hangar. Registration comes from SimBrief.</summary>
public sealed class HangarAircraft
{
    public string Registration { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>PLACEHOLDER: free text until the aircraft condition model is defined.</summary>
    public string Condition { get; set; } = "Not defined";
    /// <summary>Fuel on board after the last logged flight, in US gallons.</summary>
    public double FuelGal { get; set; }
    public string ModsVariants { get; set; } = "";
}

/// <summary>PLACEHOLDER: a pilot qualification as free text until the qualification model is defined.</summary>
public sealed class PilotQualification
{
    public string Name { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>Contents of hangar.json.</summary>
public sealed class HangarData
{
    public List<HangarAircraft> Aircraft { get; set; } = new();
    public List<PilotQualification> Qualifications { get; set; } = new();
}
