namespace FlightCompanion.Taxiways;

public enum GroundSurface
{
    /// <summary>No layout is loaded for this airport, so the surface cannot be told.</summary>
    NoLayout,
    /// <summary>On the airport but not on a mapped runway or named taxiway (apron, parking, grass).</summary>
    Unmapped,
    Taxiway,
    Runway
}

/// <summary>Where the aircraft is on the airport surface.</summary>
/// <param name="TaxiwayName">The taxiway the aircraft is on, for example "B" or "A3". Also set when crossing a runway on a taxiway.</param>
/// <param name="RunwayName">The runway end the aircraft is lined up with, for example "27R". Also set when crossing.</param>
/// <param name="CrossingRunway">True when the aircraft is on a taxiway that crosses the runway named in RunwayName.</param>
/// <param name="PathHeadingTrueDeg">Direction of the taxiway (the way the aircraft is facing along it) or of the runway end.</param>
/// <param name="HeadingErrorDeg">Aircraft heading minus path heading, -180 to +180 (positive = pointing right of the path).</param>
/// <param name="OffsetRightMeters">Sideways distance from the centreline, positive when the aircraft is right of it as seen along the path heading.</param>
/// <param name="RunwayRemainingMeters">Runway left ahead of the aircraft, in its direction of travel.</param>
/// <param name="NearbyTaxiways">Other taxiways that join within the intersection radius, nearest first.</param>
/// <param name="NearestIntersectionMeters">Distance to the closest of those junctions.</param>
public sealed record GroundPosition(
    GroundSurface Surface,
    string? TaxiwayName,
    string? RunwayName,
    string? RunwayPairName,
    bool CrossingRunway,
    double HeadingTrueDeg,
    double HeadingMagneticDeg,
    double? PathHeadingTrueDeg,
    double? PathHeadingMagneticDeg,
    double? HeadingErrorDeg,
    double? OffsetRightMeters,
    double? RunwayRemainingMeters,
    IReadOnlyList<string> NearbyTaxiways,
    double? NearestIntersectionMeters,
    double GroundSpeedKnots)
{
    /// <summary>Short text such as "Taxiway B", "Runway 27R" or "Crossing runway 27R on taxiway B".</summary>
    public string Summary => Surface switch
    {
        GroundSurface.Runway => $"Runway {RunwayName}",
        GroundSurface.Taxiway when CrossingRunway => $"Crossing runway {RunwayName} on taxiway {TaxiwayName}",
        GroundSurface.Taxiway => $"Taxiway {TaxiwayName}",
        GroundSurface.Unmapped => "Apron / unmapped surface",
        _ => "No taxiway data"
    };

    /// <summary>True when two positions describe the same place for logging purposes (same surface, taxiway and runway).</summary>
    public bool SamePlaceAs(GroundPosition? other) =>
        other is not null && Surface == other.Surface && TaxiwayName == other.TaxiwayName &&
        RunwayName == other.RunwayName && CrossingRunway == other.CrossingRunway;
}
