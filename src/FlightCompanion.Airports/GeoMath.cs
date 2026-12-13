namespace FlightCompanion.Airports;

/// <summary>Great-circle helpers on a spherical Earth. Accurate to well under 0.5 percent, which is plenty for airport matching.</summary>
public static class GeoMath
{
    public const double EarthRadiusMeters = 6_371_008.8;
    public const double MetersPerNauticalMile = 1852.0;

    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        var p1 = ToRad(lat1);
        var p2 = ToRad(lat2);
        var dPhi = p2 - p1;
        var dLambda = ToRad(lon2 - lon1);
        var a = Math.Sin(dPhi / 2) * Math.Sin(dPhi / 2) +
                Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dLambda / 2) * Math.Sin(dLambda / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
    }

    /// <summary>Initial true bearing from point 1 to point 2, in degrees 0 to 360.</summary>
    public static double BearingDegrees(double lat1, double lon1, double lat2, double lon2)
    {
        var p1 = ToRad(lat1);
        var p2 = ToRad(lat2);
        var dLambda = ToRad(lon2 - lon1);
        var y = Math.Sin(dLambda) * Math.Cos(p2);
        var x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dLambda);
        var deg = Math.Atan2(y, x) * 180.0 / Math.PI;
        return (deg + 360.0) % 360.0;
    }

    private static double ToRad(double deg) => deg * Math.PI / 180.0;
}
