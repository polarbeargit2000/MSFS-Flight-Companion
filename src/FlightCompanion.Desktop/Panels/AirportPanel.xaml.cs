using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Airports;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the Airports module working: which airport the aircraft is in, matched from latitude and longitude
/// against the offline airport database, plus the nearest airports. The host feeds positions through <see cref="Update"/>;
/// this panel never references the simulator module.
/// </summary>
public partial class AirportPanel : UserControl
{
    private AirportTracker? _tracker;
    private bool _loadStarted;
    private (double Latitude, double Longitude, bool OnGround)? _latest;

    /// <summary>The airport the aircraft is currently in, or null when it is not in any airport.</summary>
    public Airport? CurrentAirport { get; private set; }

    /// <summary>Raised when the aircraft enters an airport, leaves it, or moves into a different one.</summary>
    public event Action<Airport?>? CurrentAirportChanged;

    public AirportPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    // The database (about 72,700 airports) is read once, off the UI thread.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loadStarted) return;
        _loadStarted = true;
        StatusText.Text = "Loading airport database...";
        try
        {
            var database = await Task.Run(AirportDatabase.LoadEmbedded);
            _tracker = new AirportTracker(database);
            StatusText.Text = $"{database.Count:N0} airports in the offline database (OurAirports, public domain).";
            DebugLog.Instance.Write("airport", $"database loaded: {database.Count} airports");
            if (_latest is { } p) Update(p.Latitude, p.Longitude, p.OnGround);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load the airport database: " + ex.Message;
            DebugLog.Instance.Write("error", "airport database: " + ex.Message);
        }
    }

    /// <summary>Gives the panel the latest aircraft position. Call on the UI thread.</summary>
    public void Update(double latitude, double longitude, bool onGround)
    {
        _latest = (latitude, longitude, onGround);
        if (_tracker is null) return;

        // The simulator reports 0, 0 before a flight is loaded.
        if (double.IsNaN(latitude) || double.IsNaN(longitude) || (latitude == 0 && longitude == 0))
        {
            CurrentText.Text = "Waiting for position...";
            DetailText.Text = "";
            NearbyText.Text = "";
            SetCurrent(null);
            return;
        }

        var location = _tracker.Update(latitude, longitude);
        Render(location, onGround);
        SetCurrent(location.Current?.Airport);
    }

    private void SetCurrent(Airport? airport)
    {
        if (airport == CurrentAirport) return;
        var previous = CurrentAirport;
        CurrentAirport = airport;

        if (airport is not null)
            DebugLog.Instance.Write("airport", $"in airport: {airport.Ident} {airport.Name}");
        else if (previous is not null)
            DebugLog.Instance.Write("airport", $"left airport: {previous.Ident} {previous.Name}");

        CurrentAirportChanged?.Invoke(airport);
    }

    private void Render(AirportLocation location, bool onGround)
    {
        var state = onGround ? "on the ground" : "airborne";

        if (location.Current is { } current)
        {
            var a = current.Airport;
            CurrentText.Text = a.Iata is null ? $"{a.Ident}  {a.Name}" : $"{a.Ident} / {a.Iata}  {a.Name}";
            DetailText.Text = string.Join(Environment.NewLine, new[]
            {
                $"Type        {Describe(a.Kind)}",
                $"Place       {Place(a)}",
                $"Elevation   {(a.ElevationFt is { } ft ? ft + " ft" : "-")}",
                $"Reference   {Distance(current.DistanceMeters)} from the airport reference point, bearing {current.BearingDeg:000}",
                $"Position    {state}",
                $"Updated     {DateTime.UtcNow:HH:mm:ss} UTC"
            });
        }
        else
        {
            CurrentText.Text = "Not at an airport";
            DetailText.Text = string.Join(Environment.NewLine, new[]
            {
                $"Position    {state}",
                $"Updated     {DateTime.UtcNow:HH:mm:ss} UTC"
            });
        }

        NearbyText.Text = location.Nearby.Count == 0
            ? "None within 100 km"
            : string.Join(Environment.NewLine, location.Nearby.Select(n =>
                $"{n.Airport.Ident,-8}{Describe(n.Airport.Kind),-13}{Distance(n.DistanceMeters),-10}brg {n.BearingDeg:000}  {n.Airport.Name}"));
    }

    private static string Distance(double meters) =>
        meters < 1000 ? $"{meters:F0} m" : $"{meters / GeoMath.MetersPerNauticalMile:F1} nm";

    private static string Place(Airport a) =>
        string.IsNullOrEmpty(a.Municipality) ? a.Country : $"{a.Municipality}, {a.Country}";

    private static string Describe(AirportKind kind) => kind switch
    {
        AirportKind.Large => "Large",
        AirportKind.Medium => "Medium",
        AirportKind.Small => "Small",
        AirportKind.SeaplaneBase => "Seaplane base",
        _ => "Heliport"
    };
}
