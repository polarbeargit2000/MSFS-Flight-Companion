namespace FlightCompanion.Taxiways;

/// <summary>A point on the airport's flat map: X metres east and Y metres north of the airport reference point.</summary>
public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

/// <summary>
/// A flat east/north plane (metres) around an origin. Over the few kilometres of an airport the error is centimetres,
/// which is far below the width of a taxiway.
/// </summary>
public sealed class LocalPlane
{
    private readonly double _metersPerDegreeLatitude;
    private readonly double _metersPerDegreeLongitude;

    public double OriginLatitude { get; }
    public double OriginLongitude { get; }

    public LocalPlane(double originLatitude, double originLongitude)
    {
        OriginLatitude = originLatitude;
        OriginLongitude = originLongitude;
        var phi = originLatitude * Math.PI / 180.0;
        _metersPerDegreeLatitude = 111_132.92 - 559.82 * Math.Cos(2 * phi) + 1.175 * Math.Cos(4 * phi);
        _metersPerDegreeLongitude = 111_412.84 * Math.Cos(phi) - 93.5 * Math.Cos(3 * phi);
    }

    public Point2 ToLocal(double latitude, double longitude)
    {
        var dLon = longitude - OriginLongitude;
        if (dLon > 180) dLon -= 360; else if (dLon < -180) dLon += 360;
        return new Point2(dLon * _metersPerDegreeLongitude, (latitude - OriginLatitude) * _metersPerDegreeLatitude);
    }
}

public static class PlaneGeometry
{
    /// <summary>Degrees in the range 0 (inclusive) to 360 (exclusive).</summary>
    public static double Normalize360(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    /// <summary>Signed turn from one heading to another, -180 to +180 (positive = clockwise, to the right).</summary>
    public static double AngleDifference(double fromDegrees, double toDegrees)
    {
        var d = Normalize360(toDegrees - fromDegrees);
        return d > 180.0 ? d - 360.0 : d;
    }

    /// <summary>Bearing on the plane from one point to another (0 = north, 90 = east).</summary>
    public static double BearingDegrees(Point2 from, Point2 to) =>
        Normalize360(Math.Atan2(to.X - from.X, to.Y - from.Y) * 180.0 / Math.PI);

    /// <summary>
    /// Distance from a point to the segment a-b. offsetRight is the sideways distance from the line a-b,
    /// positive when the point is to the right of someone travelling from a to b.
    /// </summary>
    public static double DistanceToSegment(Point2 p, Point2 a, Point2 b, out double offsetRight)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 < 1e-9)
        {
            offsetRight = 0;
            return (p - a).Length;
        }

        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0.0, 1.0);
        var cx = a.X + t * dx;
        var cy = a.Y + t * dy;
        offsetRight = -(dx * (p.Y - a.Y) - dy * (p.X - a.X)) / Math.Sqrt(len2);
        return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }
}
