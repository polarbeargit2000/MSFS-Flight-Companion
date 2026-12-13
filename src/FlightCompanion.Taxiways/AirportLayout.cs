namespace FlightCompanion.Taxiways;

// ---- Plain inputs. The host copies the simulator's airport facility data into these, so this module never references SimConnect. ----

/// <param name="HeadingTrueDeg">True heading of the primary direction.</param>
/// <param name="PrimaryNumber">Runway number 1 to 36 (other values are tolerated). The designator is 0 none, 1 L, 2 R, 3 C, 4 W, 5 A, 6 B.</param>
public sealed record RunwayInput(
    double Latitude, double Longitude, double HeadingTrueDeg, double LengthMeters, double WidthMeters,
    int PrimaryNumber, int PrimaryDesignator, int SecondaryNumber, int SecondaryDesignator);

/// <summary>A taxi node, in metres east and north of the airport reference point.</summary>
public sealed record TaxiPointInput(double EastMeters, double NorthMeters);

/// <param name="RunwayNumber">Not 0 when the path is a runway centreline; those are handled as runways, not taxiways.</param>
/// <param name="NameIndex">Index into the list of taxiway names.</param>
public sealed record TaxiPathInput(double WidthMeters, int RunwayNumber, int StartIndex, int EndIndex, int NameIndex);

// ---- The layout ----

public sealed record Runway(string PrimaryName, string SecondaryName, Point2 Center, double HeadingTrueDeg, double LengthMeters, double WidthMeters)
{
    public string PairName => $"{PrimaryName}/{SecondaryName}";
}

/// <summary>One straight stretch of named taxiway between two taxi nodes.</summary>
public sealed record TaxiSegment(string Name, Point2 Start, Point2 End, double WidthMeters);

/// <summary>
/// The ground layout of one airport: its runways and its named taxiway segments, on a flat map centred on the airport
/// reference point. Built from the simulator's facility data, so it matches the scenery that is actually loaded.
/// </summary>
public sealed class AirportLayout
{
    private const double DefaultTaxiwayWidthMeters = 20;
    private const double MinTaxiwayWidthMeters = 8;

    public string Icao { get; }
    public double Latitude { get; }
    public double Longitude { get; }
    public LocalPlane Plane { get; }
    public IReadOnlyList<Runway> Runways { get; }
    public IReadOnlyList<TaxiSegment> Segments { get; }

    /// <summary>Number of distinct taxiway names in the layout.</summary>
    public int TaxiwayCount { get; }

    private AirportLayout(string icao, double latitude, double longitude, IReadOnlyList<Runway> runways, IReadOnlyList<TaxiSegment> segments, LocalPlane plane)
    {
        Icao = icao;
        Latitude = latitude;
        Longitude = longitude;
        Plane = plane;
        Runways = runways;
        Segments = segments;
        TaxiwayCount = segments.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    public static AirportLayout Create(
        string icao, double latitude, double longitude,
        IEnumerable<RunwayInput> runways,
        IReadOnlyList<TaxiPointInput> points,
        IEnumerable<TaxiPathInput> paths,
        IReadOnlyList<string> names)
    {
        var plane = new LocalPlane(latitude, longitude);

        var runwayList = new List<Runway>();
        foreach (var r in runways)
        {
            if (r.LengthMeters <= 0) continue;
            var heading = PlaneGeometry.Normalize360(r.HeadingTrueDeg);
            runwayList.Add(new Runway(
                RunwayName(r.PrimaryNumber, r.PrimaryDesignator, heading),
                RunwayName(r.SecondaryNumber, r.SecondaryDesignator, heading + 180),
                plane.ToLocal(r.Latitude, r.Longitude), heading, r.LengthMeters, Math.Max(r.WidthMeters, 10)));
        }

        var segments = new List<TaxiSegment>();
        foreach (var path in paths)
        {
            if (path.RunwayNumber != 0) continue;
            if (path.StartIndex < 0 || path.StartIndex >= points.Count || path.EndIndex < 0 || path.EndIndex >= points.Count) continue;
            if (path.NameIndex < 0 || path.NameIndex >= names.Count) continue;

            var name = names[path.NameIndex].Trim();
            if (name.Length == 0) continue;   // parking spots and aprons have no taxiway name

            var a = points[path.StartIndex];
            var b = points[path.EndIndex];
            var width = path.WidthMeters > 0 ? Math.Max(path.WidthMeters, MinTaxiwayWidthMeters) : DefaultTaxiwayWidthMeters;
            segments.Add(new TaxiSegment(name, new Point2(a.EastMeters, a.NorthMeters), new Point2(b.EastMeters, b.NorthMeters), width));
        }

        return new AirportLayout(icao, latitude, longitude, runwayList, segments, plane);
    }

    /// <summary>"27R", "09", "18C". Falls back to the heading when the number is outside 1 to 36 (helipads, water runways).</summary>
    public static string RunwayName(int number, int designator, double headingDeg)
    {
        if (number is < 1 or > 36)
        {
            number = (int)Math.Round(PlaneGeometry.Normalize360(headingDeg) / 10.0);
            if (number == 0) number = 36;
        }
        var suffix = designator switch { 1 => "L", 2 => "R", 3 => "C", 4 => "W", 5 => "A", 6 => "B", _ => "" };
        return number.ToString("00") + suffix;
    }
}
