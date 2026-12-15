namespace FlightCompanion.Logbook;

/// <summary>Values the host gives when a log is started.</summary>
/// <param name="FuelStartGal">Fuel at start: the last logged end fuel of this registration (or the simulator's value for a first flight).</param>
/// <param name="PreStartRefuelGal">Fuel added between the previous logged flight and this start.</param>
public sealed record SessionStart(
    string Registration, string? Callsign, string? AircraftIcao, string? SimTitle, string? StartLocation,
    double FuelStartGal, double PreStartRefuelGal, string? Mission, int Passengers, double CargoLb);

/// <summary>Values the host gives when a log is ended.</summary>
public sealed record SessionEnd(string? EndLocation, double RefuelGal, decimal FuelCost, decimal Expenses, decimal Income);

public sealed class FlightSessionOptions
{
    /// <summary>Above this height above ground the aircraft counts as airborne.</summary>
    public double AirborneAglFt { get; init; } = 50;

    /// <summary>A gap between two samples longer than this (simulator closed, host busy) adds no time or distance.</summary>
    public TimeSpan MaxSampleGap { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>A rise in fuel on the ground bigger than this counts as refuelling (smaller changes are sensor noise).</summary>
    public double RefuelThresholdGal { get; init; } = 0.5;

    /// <summary>A jump implying more than this ground speed is a teleport or slew and adds no distance.</summary>
    public double MaxPlausibleSpeedKt { get; init; } = 1500;

    /// <summary>Consecutive airborne samples needed before a flight counts as having taken place.</summary>
    public int AirborneSamplesRequired { get; init; } = 2;
}

/// <summary>
/// One log in progress: Start, feed it samples, then End (or Cancel). It measures engine-on time, air time, distance and refuelling,
/// and only produces a log entry when the aircraft was actually airborne. Use from one thread. Never logs or touches files.
/// </summary>
public sealed class FlightSession
{
    private readonly FlightSessionOptions _options;
    private LogSample? _previous;
    private bool _previousAirborne;
    private int _airborneStreak;
    private double _inLogRefuelGal;

    public FlightSession(FlightSessionOptions? options = null) => _options = options ?? new FlightSessionOptions();

    public bool IsActive { get; private set; }
    /// <summary>True once the aircraft has been airborne (the flight counts).</summary>
    public bool HasFlown { get; private set; }
    public SessionStart? Info { get; private set; }
    public DateTime StartUtc { get; private set; }
    public TimeSpan EngineOnTime { get; private set; }
    public TimeSpan AirTime { get; private set; }
    public double DistanceNm { get; private set; }
    /// <summary>The newest sample, whether or not a log is active.</summary>
    public LogSample? Latest { get; private set; }
    /// <summary>All fuel added for this flight: before the start (see SessionStart) plus any added while the log is open.</summary>
    public double RefuelGal => (Info?.PreStartRefuelGal ?? 0) + _inLogRefuelGal;

    /// <summary>Raised once, when the aircraft is first confirmed airborne.</summary>
    public event Action? FlightDetected;
    /// <summary>Raised when fuel was added on the ground while the log is open (gallons added).</summary>
    public event Action<double>? RefuelDetected;

    public void Start(SessionStart info, LogSample first)
    {
        Info = info;
        IsActive = true;
        HasFlown = false;
        StartUtc = first.TimestampUtc;
        EngineOnTime = AirTime = TimeSpan.Zero;
        DistanceNm = 0;
        _inLogRefuelGal = 0;
        _airborneStreak = 0;
        _previous = first;
        _previousAirborne = first.AglFt > _options.AirborneAglFt;
        Latest = first;
    }

    public void AddSample(LogSample s)
    {
        // The simulator reports 0, 0 before a flight is loaded.
        if (double.IsNaN(s.Latitude) || double.IsNaN(s.Longitude) || (s.Latitude == 0 && s.Longitude == 0)) return;
        Latest = s;
        if (!IsActive || _previous is null) return;

        var previous = _previous;
        _previous = s;
        var airborne = s.AglFt > _options.AirborneAglFt;

        if (airborne)
        {
            _airborneStreak++;
            if (!HasFlown && _airborneStreak >= _options.AirborneSamplesRequired)
            {
                HasFlown = true;
                FlightDetected?.Invoke();
            }
        }
        else _airborneStreak = 0;

        var dt = s.TimestampUtc - previous.TimestampUtc;
        if (dt > TimeSpan.Zero && dt <= _options.MaxSampleGap)
        {
            if (s.EngineRunning) EngineOnTime += dt;
            if (airborne) AirTime += dt;

            if (airborne || _previousAirborne)
            {
                var nm = DistanceNmBetween(previous, s);
                if (nm / dt.TotalHours <= _options.MaxPlausibleSpeedKt) DistanceNm += nm;
            }
            else
            {
                var added = s.FuelGallons - previous.FuelGallons;
                if (added > _options.RefuelThresholdGal)
                {
                    _inLogRefuelGal += added;
                    RefuelDetected?.Invoke(added);
                }
            }
        }
        _previousAirborne = airborne;
    }

    /// <summary>Closes the log. Returns the entry, or null (log left open) when no flight has taken place.</summary>
    public LogEntry? End(SessionEnd end)
    {
        if (!IsActive || Info is not { } info || Latest is not { } last || !HasFlown) return null;

        var entry = new LogEntry
        {
            Registration = info.Registration,
            Callsign = info.Callsign,
            AircraftIcao = info.AircraftIcao,
            SimTitle = info.SimTitle,
            StartUtc = StartUtc,
            EndUtc = last.TimestampUtc,
            StartLocation = info.StartLocation,
            EndLocation = end.EndLocation,
            FuelStartGal = info.FuelStartGal,
            FuelEndGal = last.FuelGallons,
            RefuelGal = end.RefuelGal,
            FuelCost = end.FuelCost,
            Expenses = end.Expenses,
            Income = end.Income,
            EngineOnTime = EngineOnTime,
            AirTime = AirTime,
            DistanceNm = Math.Round(DistanceNm, 1),
            Mission = info.Mission,
            Passengers = info.Passengers,
            CargoLb = info.CargoLb
        };
        Reset();
        return entry;
    }

    /// <summary>Discards the log in progress.</summary>
    public void Cancel() => Reset();

    private void Reset()
    {
        IsActive = false;
        HasFlown = false;
        Info = null;
        _previous = null;
    }

    private static double DistanceNmBetween(LogSample a, LogSample b)
    {
        const double earthRadiusMeters = 6_371_008.8;
        var p1 = a.Latitude * Math.PI / 180;
        var p2 = b.Latitude * Math.PI / 180;
        var dPhi = p2 - p1;
        var dLambda = (b.Longitude - a.Longitude) * Math.PI / 180;
        var h = Math.Sin(dPhi / 2) * Math.Sin(dPhi / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dLambda / 2) * Math.Sin(dLambda / 2);
        return 2 * earthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h))) / 1852.0;
    }
}
