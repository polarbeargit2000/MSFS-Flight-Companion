namespace FlightCompanion.Airports;

/// <summary>
/// Turns a stream of positions into "which airport am I in". Adds a little hysteresis so the answer does not flicker
/// when the aircraft rolls along the edge of an airport's footprint. Use from one thread.
/// </summary>
public sealed class AirportTracker
{
    private const double LeaveFactor = 1.2;   // stay "in" the current airport until 20 percent outside its footprint

    private readonly AirportDatabase _database;
    private readonly int _nearbyCount;
    private readonly double _nearbyRadiusMeters;
    private Airport? _current;

    public AirportTracker(AirportDatabase database, int nearbyCount = 3, double nearbyRadiusMeters = 100_000)
    {
        _database = database;
        _nearbyCount = nearbyCount;
        _nearbyRadiusMeters = nearbyRadiusMeters;
    }

    public AirportLocation Update(double latitude, double longitude)
    {
        var contained = _database.FindContaining(latitude, longitude);
        AirportFix? current = contained;

        if (_current is not null && (contained is null || contained.Airport == _current))
        {
            var distance = GeoMath.DistanceMeters(latitude, longitude, _current.Latitude, _current.Longitude);
            if (distance <= _current.FootprintMeters * LeaveFactor)
            {
                current = new AirportFix(_current, distance,
                    GeoMath.BearingDegrees(latitude, longitude, _current.Latitude, _current.Longitude), true);
            }
        }

        _current = current?.Airport;
        var nearby = _database.FindNearest(latitude, longitude, _nearbyCount, _nearbyRadiusMeters);
        return new AirportLocation(current, nearby);
    }
}
