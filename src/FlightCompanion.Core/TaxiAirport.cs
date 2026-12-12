using System.Text.Json;

namespace FlightCompanion.Core;

// ---- Raw facility data exactly as returned by SimConnect (before any interpretation) ----
public sealed record RawTaxiPoint(int Index, int Type, int Orientation, double BiasX, double BiasZ);
public sealed record RawTaxiParking(int Index, double BiasX, double BiasZ);
public sealed record RawTaxiPath(int Index, int Type, double Width, int RunwayNumber, int RunwayDesignator, int Start, int End, int NameIndex);

public sealed record AirportRaw(
    string Icao,
    double Latitude,
    double Longitude,
    IReadOnlyList<RawTaxiPoint> Points,
    IReadOnlyList<RawTaxiParking> Parkings,
    IReadOnlyList<RawTaxiPath> Paths,
    IReadOnlyList<string> Names);

/// <summary>
/// How BIAS_X and BIAS_Z map to metres east and north. The SDK describes them only as offsets along the
/// "longitudinal" and "latitudinal" axes, so all eight axis and sign combinations are possible until calibrated.
/// </summary>
public sealed record TaxiConvention(bool SwapXZ, int XSign, int ZSign)
{
    public static IReadOnlyList<TaxiConvention> All { get; } =
        (from swap in new[] { false, true }
         from x in new[] { 1, -1 }
         from z in new[] { 1, -1 }
         select new TaxiConvention(swap, x, z)).ToList();

    public (double East, double North) Apply(double biasX, double biasZ)
    {
        var first = SwapXZ ? biasZ : biasX;
        var second = SwapXZ ? biasX : biasZ;
        return (first * XSign, second * ZSign);
    }

    public override string ToString() =>
        $"east = {(XSign > 0 ? "+" : "-")}{(SwapXZ ? "BIAS_Z" : "BIAS_X")}, north = {(ZSign > 0 ? "+" : "-")}{(SwapXZ ? "BIAS_X" : "BIAS_Z")}";
}

public static class TaxiNetworkBuilder
{
    /// <summary>Parking spots get node numbers from here upwards so they never collide with taxi points.</summary>
    public const int ParkingBase = 100_000;

    /// <summary>A parking connection longer than this is assumed to be a wrongly resolved endpoint and is dropped.</summary>
    public const double MaxParkingPathM = 400;

    public static string RunwayName(int number, int designator)
    {
        var digits = number switch
        {
            >= 1 and <= 36 => number.ToString("00"),
            37 => "N", 38 => "NE", 39 => "E", 40 => "SE", 41 => "S", 42 => "SW", 43 => "W", 44 => "NW",
            _ => ""
        };
        if (digits.Length == 0) return "";
        var side = designator switch { 1 => "L", 2 => "R", 3 => "C", 4 => "W", 5 => "A", 6 => "B", _ => "" };
        return digits + side;
    }

    public static TaxiNetwork Build(AirportRaw raw, TaxiConvention convention)
    {
        var nodes = new List<TaxiNode>();
        foreach (var p in raw.Points)
        {
            var (e, n) = convention.Apply(p.BiasX, p.BiasZ);
            nodes.Add(new TaxiNode(p.Index, e, n));
        }
        foreach (var k in raw.Parkings)
        {
            var (e, n) = convention.Apply(k.BiasX, k.BiasZ);
            nodes.Add(new TaxiNode(ParkingBase + k.Index, e, n));
        }
        var position = nodes.ToDictionary(n => n.Index);

        var segments = new List<TaxiSegment>();
        foreach (var path in raw.Paths)
        {
            var type = Enum.IsDefined(typeof(TaxiPathType), path.Type) ? (TaxiPathType)path.Type : TaxiPathType.None;

            // For parking paths the start is a parking spot and the end is a taxi point (to be confirmed on real data).
            var start = type == TaxiPathType.Parking ? ParkingBase + path.Start : path.Start;
            var end = path.End;

            var name = type == TaxiPathType.Runway
                ? RunwayName(path.RunwayNumber, path.RunwayDesignator)
                : path.NameIndex >= 0 && path.NameIndex < raw.Names.Count ? raw.Names[path.NameIndex] : "";

            if (type == TaxiPathType.Parking && position.TryGetValue(start, out var a) && position.TryGetValue(end, out var b))
            {
                var d = Math.Sqrt((a.EastM - b.EastM) * (a.EastM - b.EastM) + (a.NorthM - b.NorthM) * (a.NorthM - b.NorthM));
                if (d > MaxParkingPathM) continue;
            }
            segments.Add(new TaxiSegment(path.Index, start, end, name, type, path.Width));
        }
        return new TaxiNetwork(raw.Icao, raw.Latitude, raw.Longitude, nodes, segments);
    }
}

/// <summary>
/// Works out the BIAS_X/BIAS_Z convention from where the aircraft really goes: the correct convention is the one whose
/// taxi network the aircraft stays on while moving on the ground.
/// </summary>
public sealed class TaxiCalibrator
{
    public const int MinSamples = 20;

    private sealed class Candidate
    {
        public required TaxiConvention Convention { get; init; }
        public required TaxiNetwork Network { get; init; }
        public double Sum { get; set; }
    }

    private readonly List<Candidate> _candidates;
    private readonly double _refLat, _refLon;

    public int Samples { get; private set; }

    public TaxiCalibrator(AirportRaw raw)
    {
        _refLat = raw.Latitude;
        _refLon = raw.Longitude;
        _candidates = TaxiConvention.All
            .Select(c => new Candidate { Convention = c, Network = TaxiNetworkBuilder.Build(raw, c) })
            .ToList();
    }

    public void AddSample(double lat, double lon, double groundSpeedKt)
    {
        if (groundSpeedKt < 3) return;
        var (e, n) = Geo.ToLocal(lat, lon, _refLat, _refLon);
        foreach (var c in _candidates) c.Sum += Math.Min(100, c.Network.DistanceToNearest(e, n));
        Samples++;
    }

    public IReadOnlyList<(TaxiConvention Convention, double AverageM)> Scores =>
        _candidates
            .Select(c => (Convention: c.Convention, AverageM: Samples == 0 ? double.NaN : c.Sum / Samples))
            .OrderBy(x => x.AverageM)
            .ToList();

    /// <summary>The winning convention once there are enough samples, it fits well, and it clearly beats the runner-up.</summary>
    public TaxiConvention? Best
    {
        get
        {
            if (Samples < MinSamples) return null;
            var s = Scores;
            if (s[0].AverageM > 15) return null;
            if (s[1].AverageM < Math.Max(s[0].AverageM * 1.5, s[0].AverageM + 8)) return null;
            return s[0].Convention;
        }
    }
}

public sealed record TaxiSettings(TaxiConvention? Convention = null, string? LastIcao = null)
{
    public static TaxiSettings Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<TaxiSettings>(File.ReadAllText(path)) ?? new TaxiSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return new TaxiSettings();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
    }
}

/// <summary>Airports are saved as plain JSON so the raw SimConnect values can be inspected.</summary>
public static class AirportCache
{
    private static string? PathFor(string dir, string icao) =>
        icao.Length is >= 3 and <= 8 && icao.All(char.IsAsciiLetterOrDigit) ? Path.Combine(dir, icao.ToUpperInvariant() + ".json") : null;

    public static void Save(string dir, AirportRaw raw)
    {
        var path = PathFor(dir, raw.Icao);
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(raw, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
    }

    public static AirportRaw? TryLoad(string dir, string icao)
    {
        var path = PathFor(dir, icao);
        try
        {
            return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<AirportRaw>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }
}
