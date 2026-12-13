using System.Runtime.InteropServices;

namespace FlightCompanion.Sim;

// ---- Public result: the airport's ground layout as the simulator's scenery defines it (works for add-on airports too) ----

/// <param name="HeadingTrueDeg">True heading of the primary direction.</param>
public sealed record FacilityRunway(
    double Latitude, double Longitude, double HeadingTrueDeg, double LengthMeters, double WidthMeters,
    int PrimaryNumber, int PrimaryDesignator, int SecondaryNumber, int SecondaryDesignator);

/// <summary>A taxi node: metres east (BiasX) and north (BiasZ) of the airport reference point.</summary>
public sealed record FacilityTaxiPoint(double BiasXMeters, double BiasZMeters);

/// <param name="RunwayNumber">Not 0 for a runway centreline path.</param>
public sealed record FacilityTaxiPath(double WidthMeters, int RunwayNumber, int StartIndex, int EndIndex, int NameIndex);

public sealed record AirportFacility(
    string Icao, double Latitude, double Longitude,
    IReadOnlyList<FacilityRunway> Runways,
    IReadOnlyList<FacilityTaxiPoint> Points,
    IReadOnlyList<FacilityTaxiPath> Paths,
    IReadOnlyList<string> Names);

public readonly record struct FacilityResult(bool Ok, AirportFacility? Facility, string? Error)
{
    public static FacilityResult Success(AirportFacility facility) => new(true, facility, null);
    public static FacilityResult Fail(string error) => new(false, null, error);
}

// ---- Raw records as the simulator sends them. Field order and types must match the AddToFacilityDefinition order in SimConnectReader.Facility.cs. ----

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacAirportData
{
    public double Latitude;
    public double Longitude;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacRunwayData
{
    public double Latitude;
    public double Longitude;
    public float Heading;
    public float Length;
    public float Width;
    public int PrimaryNumber;
    public int PrimaryDesignator;
    public int SecondaryNumber;
    public int SecondaryDesignator;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacTaxiPointData
{
    public float BiasX;
    public float BiasZ;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacTaxiPathData
{
    public float Width;
    public int RunwayNumber;
    public int Start;
    public int End;
    public int NameIndex;
}

[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Ansi)]
internal struct FacTaxiNameData
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
}
