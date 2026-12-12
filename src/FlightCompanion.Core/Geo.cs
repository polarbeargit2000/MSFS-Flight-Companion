namespace FlightCompanion.Core;

/// <summary>Small-area local frame (east and north in metres) around a reference point; fine for one airport.</summary>
public static class Geo
{
    public const double MetersPerDegLat = 111_132.0;
    private static double MetersPerDegLon(double refLatDeg) => 111_320.0 * Math.Cos(refLatDeg * Math.PI / 180);

    public static (double East, double North) ToLocal(double lat, double lon, double refLat, double refLon) =>
        ((lon - refLon) * MetersPerDegLon(refLat), (lat - refLat) * MetersPerDegLat);

    public static (double Lat, double Lon) FromLocal(double east, double north, double refLat, double refLon) =>
        (refLat + north / MetersPerDegLat, refLon + east / MetersPerDegLon(refLat));

    /// <summary>Bearing in degrees: 0 = north, 90 = east.</summary>
    public static double BearingDeg(double dEast, double dNorth) =>
        HeadingMath.Normalize(Math.Atan2(dEast, dNorth) * 180 / Math.PI);
}
