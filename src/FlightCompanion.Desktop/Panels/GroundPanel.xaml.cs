using System.Windows.Controls;
using FlightCompanion.Logging;
using FlightCompanion.Taxiways;

namespace FlightCompanion.Desktop.Panels;

/// <summary>Result of loading an airport's ground layout: the layout, or the reason it could not be loaded.</summary>
public sealed record LayoutLoad(AirportLayout? Layout, string? Error);

/// <summary>
/// Shows the Taxiways module working: which taxiway or runway the aircraft is on, and its heading, while on the ground.
/// The host supplies the airport the aircraft is in and the position through <see cref="Update"/>, and a way to load an
/// airport's layout through <see cref="LoadLayout"/>; this panel never references the simulator module.
/// </summary>
public partial class GroundPanel : UserControl
{
    private readonly Dictionary<string, GroundTracker> _trackers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime At, string Error)> _failures = new(StringComparer.OrdinalIgnoreCase);
    private string? _loading;
    private (string? Airport, double Lat, double Lon, double TrueHdg, double MagHdg, double Gs, bool OnGround)? _latest;

    /// <summary>Loads the ground layout of an airport by ident. Set by the host.</summary>
    public Func<string, Task<LayoutLoad>>? LoadLayout { get; set; }

    /// <summary>The latest answer, or null when the aircraft is airborne, not at an airport, or no data has arrived.</summary>
    public GroundPosition? Current { get; private set; }

    /// <summary>Raised when the aircraft moves onto a different taxiway or runway, or leaves the ground or the airport.</summary>
    public event Action<GroundPosition?>? GroundPositionChanged;

    public GroundPanel() => InitializeComponent();

    /// <summary>Gives the panel the latest aircraft state. Call on the UI thread.</summary>
    public void Update(string? airportIdent, double latitude, double longitude, double trueHeadingDeg, double magneticHeadingDeg, double groundSpeedKnots, bool onGround)
    {
        _latest = (airportIdent, latitude, longitude, trueHeadingDeg, magneticHeadingDeg, groundSpeedKnots, onGround);

        if (!onGround) { Idle("Airborne"); return; }
        if (airportIdent is null) { Idle("Not at an airport"); return; }

        if (_trackers.TryGetValue(airportIdent, out var tracker))
        {
            var position = tracker.Update(latitude, longitude, trueHeadingDeg, magneticHeadingDeg, groundSpeedKnots);
            Render(position, tracker.Layout);
            SetCurrent(position);
            return;
        }

        SetCurrent(null);
        DetailText.Text = "";
        if (_failures.TryGetValue(airportIdent, out var failure) && DateTime.UtcNow - failure.At < AppTiming.FacilityRetryAfter)
        {
            SummaryText.Text = "No taxiway data";
            StatusText.Text = $"{airportIdent}: {failure.Error}";
            return;
        }

        SummaryText.Text = $"Loading taxiway data for {airportIdent}...";
        StatusText.Text = "Reading the airport layout from the simulator scenery.";
        _ = LoadAsync(airportIdent);
    }

    private async Task LoadAsync(string ident)
    {
        if (_loading is not null) return;
        if (LoadLayout is null)
        {
            _failures[ident] = (DateTime.UtcNow, "no layout source is connected");
            return;
        }

        _loading = ident;
        try
        {
            var result = await LoadLayout(ident);
            if (result.Layout is { } layout)
            {
                _trackers[ident] = new GroundTracker(layout);
                _failures.Remove(ident);
                DebugLog.Instance.Write("ground",
                    $"layout {ident}: {layout.Runways.Count} runways, {layout.TaxiwayCount} taxiways, {layout.Segments.Count} taxiway segments");
            }
            else
            {
                var error = result.Error ?? "unknown error";
                _failures[ident] = (DateTime.UtcNow, error);
                DebugLog.Instance.Write("error", $"ground layout {ident}: {error}");
            }
        }
        catch (Exception ex)
        {
            _failures[ident] = (DateTime.UtcNow, ex.Message);
            DebugLog.Instance.Write("error", $"ground layout {ident}: {ex.Message}");
        }
        finally
        {
            _loading = null;
        }

        // Show the answer straight away instead of waiting for the next position.
        if (_latest is { } p) Update(p.Airport, p.Lat, p.Lon, p.TrueHdg, p.MagHdg, p.Gs, p.OnGround);
    }

    private void Idle(string text)
    {
        SetCurrent(null);
        SummaryText.Text = text;
        DetailText.Text = "";
        StatusText.Text = "";
    }

    private void SetCurrent(GroundPosition? position)
    {
        var previous = Current;
        Current = position;
        if (position is null && previous is null) return;
        if (position is not null && position.SamePlaceAs(previous)) return;

        DebugLog.Instance.Write("ground", position is null
            ? "left the ground surface"
            : $"{position.Summary}, heading {Hdg(position.HeadingMagneticDeg)} mag");
        GroundPositionChanged?.Invoke(position);
    }

    private void Render(GroundPosition g, AirportLayout layout)
    {
        SummaryText.Text = g.Summary;

        var lines = new List<string>
        {
            $"Heading     {Hdg(g.HeadingMagneticDeg)} mag  ({Hdg(g.HeadingTrueDeg)} true)",
            $"Speed       {g.GroundSpeedKnots:F0} kt"
        };

        switch (g.Surface)
        {
            case GroundSurface.Runway:
                lines.Add($"Runway      {g.RunwayName}  (runway {g.RunwayPairName}), heading {Hdg(g.PathHeadingMagneticDeg!.Value)} mag");
                lines.Add($"Remaining   {g.RunwayRemainingMeters:F0} m ahead");
                lines.Add($"Centreline  {Offset(g.OffsetRightMeters)}");
                break;

            case GroundSurface.Taxiway:
                lines.Add($"Taxiway     {g.TaxiwayName}, direction {Hdg(g.PathHeadingMagneticDeg!.Value)} mag  (error {g.HeadingErrorDeg:+0;-0;0} deg)");
                lines.Add($"Centreline  {Offset(g.OffsetRightMeters)}");
                if (g.CrossingRunway) lines.Add($"Runway      crossing {g.RunwayName}  (runway {g.RunwayPairName})");
                if (g.NearbyTaxiways.Count > 0)
                    lines.Add($"Junction    {string.Join(", ", g.NearbyTaxiways)} in {g.NearestIntersectionMeters:F0} m");
                break;
        }

        DetailText.Text = string.Join(Environment.NewLine, lines);
        StatusText.Text = layout.Segments.Count == 0
            ? $"{layout.Icao}: the simulator has runways but no named taxiways for this airport."
            : $"{layout.Icao}: {layout.Runways.Count} runways, {layout.TaxiwayCount} taxiways loaded from the simulator scenery.";
    }

    private static string Offset(double? rightMeters) => rightMeters switch
    {
        null => "-",
        { } m when Math.Abs(m) < 0.5 => "on the centreline",
        { } m when m > 0 => $"{m:F0} m right",
        { } m => $"{-m:F0} m left"
    };

    private static string Hdg(double degrees)
    {
        var d = (int)Math.Round(PlaneGeometry.Normalize360(degrees));
        return (d == 0 ? 360 : d).ToString("000");
    }
}
