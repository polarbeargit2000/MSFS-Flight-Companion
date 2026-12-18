using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using FlightCompanion.Checklist;
using FlightCompanion.Desktop.Panels;
using FlightCompanion.Logbook;
using FlightCompanion.Logging;
using FlightCompanion.Model;
using FlightCompanion.Sim;

namespace FlightCompanion.Desktop;

/// <summary>
/// Host window. It only shows the debug log and connects the independent modules to each other.
/// Each module lives in its own project and is shown in its own panel (see the Panels folder).
/// </summary>
public partial class MainWindow : Window
{
    private const int MaxLogLines = 250;
    private readonly ObservableCollection<string> _lines = new();
    private TelemetrySnapshot? _latestSnapshot;

    public MainWindow()
    {
        InitializeComponent();

        // The ATC panel compares its instruction with the sequence the instructions panel tracks.
        AtcView.Attach(InstructionsView.Store, InstructionsView.Sequence);

        LogList.ItemsSource = _lines;
        LogFileText.Text = DebugLog.Instance.FilePath ?? "(log file unavailable)";
        DebugLog.Instance.LineWritten += OnLogLine;

        // The only place where modules meet: hold the PTT button to record from the microphone.
        PushToTalkSection.PttPressed += () =>
        {
            DebugLog.Instance.Write("app", "PTT down -> microphone start");
            MicrophoneSection.StartRecording();
        };
        PushToTalkSection.PttReleased += () =>
        {
            DebugLog.Instance.Write("app", "PTT up -> microphone stop");
            MicrophoneSection.StopRecording();
        };

        // Finished recordings can go to the model service (speech to text and ATC parsing). Off until its box is ticked.
        MicrophoneSection.ClipRecorded += clip => ModelView.OnClipRecorded(clip);
        ModelView.GetContext = () => new ParseContext(
            SimBriefView.LastPlan?.Callsign, AirportView.CurrentAirport?.Ident, _latestSnapshot?.OnGround ?? false, null);

        // What a transmission means is applied and looked up here; the reply may only state what this returns.
        ModelView.Act = heard =>
        {
            var u = heard.Understanding;
            var outcome = new Dictionary<string, object?>();
            if (u.ClearanceJson is { } json)
            {
                var (applied, detail) = AtcView.ApplySpoken(json);
                outcome["instruction"] = new { applied, detail };
            }
            var s = _latestSnapshot;
            var plan = SimBriefView.LastPlan;
            foreach (var query in u.Queries)
            {
                outcome[query] = query switch
                {
                    "altitude" when s is not null => $"{s.IndicatedAltitudeFt:F0} ft",
                    "heading" when s is not null => $"{s.MagneticHeadingDeg:F0} degrees magnetic",
                    "airspeed" when s is not null => $"{s.KiasKnots:F0} knots indicated",
                    "verticalSpeed" when s is not null => $"{s.VerticalSpeedFpm:F0} feet per minute",
                    "fuel" when s is not null => $"{s.FuelTotalGallons:F0} US gallons",
                    "airport" => AirportView.CurrentAirport?.Ident ?? "not at an airport",
                    "callsign" => plan?.Callsign ?? "not known",
                    "flightPlan" when plan is not null => new { plan.OriginIcao, plan.DestinationIcao, plan.AlternateIcao, plan.FlightRules, plan.Route },
                    _ => "not available"
                };
            }
            if (u.Intents.Contains(UtteranceIntent.MemoryRecall) || u.Intents.Contains(UtteranceIntent.MemoryStore))
                outcome["memory"] = "not built yet: nothing was stored or recalled";
            return JsonSerializer.Serialize(outcome, ModelApi.Json);
        };

        // The simulator position feeds the offline airport lookup.
        SimulatorSection.SnapshotReceived += snapshot =>
            AirportView.Update(snapshot.Latitude, snapshot.Longitude, snapshot.OnGround);

        // On the ground, the position and heading feed the taxiway and runway lookup. The airport comes from the airport
        // lookup above (subscribed first, so it is already up to date for this snapshot). On the ground the simulator is polled faster.
        GroundView.LoadLayout = async icao =>
        {
            var result = await SimulatorSection.ReadAirportFacilityAsync(icao);
            return result.Ok && result.Facility is { } facility
                ? new LayoutLoad(FacilityMapper.ToLayout(facility), null)
                : new LayoutLoad(null, result.Error);
        };
        SimulatorSection.SnapshotReceived += snapshot =>
        {
            GroundView.Update(AirportView.CurrentAirport?.Ident, snapshot.Latitude, snapshot.Longitude,
                snapshot.TrueHeadingDeg, snapshot.MagneticHeadingDeg, snapshot.GroundSpeedKnots, snapshot.OnGround);
            SimulatorSection.SetPollHz(snapshot.OnGround ? AppTiming.GroundPollHz : AppTiming.SimConnectPollHz);
        };

        // The simulator values the flight attitude instructions are tracked against.
        SimulatorSection.SnapshotReceived += snapshot =>
            InstructionsView.Update(snapshot.MagneticHeadingDeg, snapshot.KiasKnots,
                snapshot.IndicatedAltitudeFt, snapshot.VerticalSpeedFpm);

        // The logbook measures each flight from the snapshots. At Start log and End log it asks for the registration and callsign
        // (from the latest SimBrief plan only), the airport the aircraft is in, and the position.
        SimulatorSection.SnapshotReceived += snapshot =>
        {
            _latestSnapshot = snapshot;
            LogbookView.Update(new LogSample(snapshot.TimestampUtc, snapshot.Latitude, snapshot.Longitude,
                snapshot.AglFt, snapshot.FuelTotalGallons, snapshot.AnyEngineRunning));
        };
        LogbookView.GetContext = () =>
        {
            if (_latestSnapshot is not { } s) return null;
            var plan = SimBriefView.LastPlan;
            return new LogbookPanel.Context(plan?.Registration, plan?.Callsign, plan?.AircraftIcao, s.Identity.SimTitle,
                AirportView.CurrentAirport?.Ident, s.Latitude, s.Longitude);
        };

        // Checklist auto-check reads each step's simvar/lvar from the SimConnect module.
        ChecklistView.ReadVariable = async confirm =>
        {
            var reading = await SimulatorSection.ReadVariableAsync(confirm.Kind, confirm.Name, confirm.Unit);
            return new ConfirmReading(reading.Ok, reading.Value, reading.Error);
        };

        Closed += (_, _) =>
        {
            DebugLog.Instance.LineWritten -= OnLogLine;
            LogbookView.Shutdown();
            SimulatorSection.Shutdown();
            PushToTalkSection.Shutdown();
            MicrophoneSection.Shutdown();
            ModelView.Shutdown();
        };
    }

    private void OnLogLine(string line) => Dispatcher.InvokeAsync(() =>
    {
        _lines.Add(line);
        while (_lines.Count > MaxLogLines) _lines.RemoveAt(0);
        LogList.ScrollIntoView(_lines[^1]);
    });

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        var dir = DebugLog.Instance.LogDirectory ?? AppPaths.LogDir;
        try { Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }); }
        catch (Exception ex) { DebugLog.Instance.Write("error", "Could not open log folder: " + ex.Message); }
    }
}
