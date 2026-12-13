using System.Globalization;
using System.IO.Compression;

namespace FlightCompanion.Airports;

/// <summary>
/// Offline airport database searched by latitude and longitude. No network, no files: the data is embedded.
/// Source: OurAirports (public domain), airports.csv and runways.csv as of 13 Dec 2026, closed airports removed,
/// reduced to the columns below. About 72,700 airports, heliports and seaplane bases worldwide.
/// Data format (airports.tsv.gz, gzip of tab-separated text, one airport per line):
/// ident, kind (L M S W H), name, latitude, longitude, elevation ft, ISO country, municipality, IATA code, runway extent m.
/// Airports that only exist in an add-on scenery pack are not in this data.
/// </summary>
public sealed class AirportDatabase
{
    private const double MetersPerDegreeLatitudeMin = 110_000;

    private readonly Airport[] _airports;      // sorted by latitude
    private readonly double[] _latitudes;
    private readonly double _largestFootprint;

    private AirportDatabase(Airport[] sortedByLatitude)
    {
        _airports = sortedByLatitude;
        _latitudes = new double[sortedByLatitude.Length];
        for (var i = 0; i < sortedByLatitude.Length; i++)
        {
            _latitudes[i] = sortedByLatitude[i].Latitude;
            _largestFootprint = Math.Max(_largestFootprint, sortedByLatitude[i].FootprintMeters);
        }
    }

    public int Count => _airports.Length;

    /// <summary>Loads the data compiled into this assembly.</summary>
    public static AirportDatabase LoadEmbedded()
    {
        using var stream = typeof(AirportDatabase).Assembly.GetManifestResourceStream("airports.tsv.gz")
            ?? throw new InvalidOperationException("The embedded airport data (airports.tsv.gz) is missing from the build.");
        return Load(stream);
    }

    /// <summary>Loads gzip-compressed airport data in the format described on the class.</summary>
    public static AirportDatabase Load(Stream gzipTsv)
    {
        using var gzip = new GZipStream(gzipTsv, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);

        var list = new List<Airport>(75_000);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var airport = ParseLine(line);
            if (airport is not null) list.Add(airport);
        }
        return FromAirports(list);
    }

    public static AirportDatabase FromAirports(IEnumerable<Airport> airports)
    {
        var array = airports.ToArray();
        Array.Sort(array, (a, b) => a.Latitude.CompareTo(b.Latitude));
        return new AirportDatabase(array);
    }

    /// <summary>
    /// The airport whose footprint contains the position. When several overlap (a heliport inside a large airport),
    /// the one the position is deepest inside wins, then the larger airport.
    /// </summary>
    public AirportFix? FindContaining(double latitude, double longitude)
    {
        if (!IsValid(latitude, longitude)) return null;

        AirportFix? best = null;
        var bestRatio = double.MaxValue;
        foreach (var fix in Scan(latitude, longitude, _largestFootprint))
        {
            var footprint = fix.Airport.FootprintMeters;
            if (fix.DistanceMeters > footprint) continue;

            var ratio = fix.DistanceMeters / footprint;
            if (best is null || ratio < bestRatio - 1e-9 ||
                (Math.Abs(ratio - bestRatio) <= 1e-9 && fix.Airport.Kind < best.Airport.Kind))
            {
                best = fix with { Inside = true };
                bestRatio = ratio;
            }
        }
        return best;
    }

    /// <summary>The closest airports within maxMeters, nearest first.</summary>
    public IReadOnlyList<AirportFix> FindNearest(double latitude, double longitude, int count, double maxMeters)
    {
        if (count <= 0 || !IsValid(latitude, longitude)) return Array.Empty<AirportFix>();

        return Scan(latitude, longitude, maxMeters)
            .Where(f => f.DistanceMeters <= maxMeters)
            .OrderBy(f => f.DistanceMeters)
            .Take(count)
            .Select(f => f with { Inside = f.DistanceMeters <= f.Airport.FootprintMeters })
            .ToList();
    }

    // Every airport inside the latitude band is measured; the band is tiny compared with the whole database.
    private IEnumerable<AirportFix> Scan(double latitude, double longitude, double radiusMeters)
    {
        var band = radiusMeters / MetersPerDegreeLatitudeMin;
        var low = LowerBound(latitude - band);
        for (var i = low; i < _airports.Length && _latitudes[i] <= latitude + band; i++)
        {
            var a = _airports[i];
            var distance = GeoMath.DistanceMeters(latitude, longitude, a.Latitude, a.Longitude);
            if (distance > radiusMeters) continue;
            yield return new AirportFix(a, distance, GeoMath.BearingDegrees(latitude, longitude, a.Latitude, a.Longitude), false);
        }
    }

    private int LowerBound(double value)
    {
        int lo = 0, hi = _latitudes.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (_latitudes[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static bool IsValid(double lat, double lon) =>
        !double.IsNaN(lat) && !double.IsNaN(lon) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180;

    private static Airport? ParseLine(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 10) return null;

        var kind = f[1] switch
        {
            "L" => AirportKind.Large,
            "M" => AirportKind.Medium,
            "S" => AirportKind.Small,
            "W" => AirportKind.SeaplaneBase,
            "H" => AirportKind.Heliport,
            _ => (AirportKind?)null
        };
        if (kind is null) return null;

        if (!double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
            return null;

        int? elevation = int.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var e) ? e : null;
        _ = int.TryParse(f[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out var extent);

        return new Airport(f[0], f[2], kind.Value, lat, lon, elevation, f[6],
            f[7].Length == 0 ? null : f[7], f[8].Length == 0 ? null : f[8], extent);
    }
}
