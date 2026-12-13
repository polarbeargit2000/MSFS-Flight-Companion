namespace FlightCompanion.Airports;

public enum AirportKind { Large, Medium, Small, SeaplaneBase, Heliport }

/// <summary>One airport from the offline database. Latitude and longitude are the airport reference point.</summary>
/// <param name="ExtentMeters">Largest distance from the reference point to the end of any open runway (0 when unknown, for example heliports).</param>
public sealed record Airport(
    string Ident,
    string Name,
    AirportKind Kind,
    double Latitude,
    double Longitude,
    int? ElevationFt,
    string Country,
    string? Municipality,
    string? Iata,
    int ExtentMeters)
{
    /// <summary>
    /// Radius of the circle around the reference point that counts as "in the airport":
    /// the runway extent plus a margin for taxiways and aprons, with a minimum size per kind of airport.
    /// </summary>
    public double FootprintMeters
    {
        get
        {
            // No real airport has runways further than this from its reference point; a larger value is bad data.
            var extent = Math.Clamp(ExtentMeters, 0, MaxExtentMeters);
            return Kind switch
            {
                AirportKind.Heliport => Math.Max(300, extent + 200),
                AirportKind.SeaplaneBase => Math.Max(1000, extent + 500),
                _ => Math.Max(1200, extent + 800)
            };
        }
    }

    public const int MaxExtentMeters = 8000;
}

/// <summary>An airport as seen from a position.</summary>
/// <param name="DistanceMeters">Distance from the position to the airport reference point.</param>
/// <param name="BearingDeg">True bearing from the position to the airport reference point.</param>
/// <param name="Inside">True when the position is within the airport's footprint.</param>
public sealed record AirportFix(Airport Airport, double DistanceMeters, double BearingDeg, bool Inside)
{
    public double DistanceNauticalMiles => DistanceMeters / GeoMath.MetersPerNauticalMile;
}

/// <summary>Where a position is: the airport it is in (if any) and the closest airports.</summary>
public sealed record AirportLocation(AirportFix? Current, IReadOnlyList<AirportFix> Nearby);
