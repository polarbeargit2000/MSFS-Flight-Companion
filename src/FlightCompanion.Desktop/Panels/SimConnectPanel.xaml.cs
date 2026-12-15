using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Logging;
using FlightCompanion.Sim;

namespace FlightCompanion.Desktop.Panels;

/// <summary>Shows the SimConnect module working: connection state plus the latest telemetry snapshot.</summary>
public partial class SimConnectPanel : UserControl
{
    private SimConnectReader? _reader;
    private string? _lastTitle;

    /// <summary>Raised on the UI thread for every telemetry snapshot, so the host can pass it to other modules.</summary>
    public event Action<TelemetrySnapshot>? SnapshotReceived;

    public SimConnectPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_reader is not null) return;
        _reader = new SimConnectReader { PollHz = AppTiming.SimConnectPollHz };
        _reader.StateChanged += (state, message) => Dispatcher.InvokeAsync(() => OnState(state, message));
        _reader.Snapshot += snapshot => Dispatcher.InvokeAsync(() => OnSnapshot(snapshot));
        _reader.Error += message => Dispatcher.InvokeAsync(() => OnError(message));   // <-- add this line
        _reader.Start();
    }

    /// <summary>Reads one simulator variable on demand (used by the host to feed checklist auto-check).</summary>
    public Task<VariableReading> ReadVariableAsync(string kind, string name, string? unit) =>
        _reader is null
            ? Task.FromResult(VariableReading.Fail("SimConnect is not running"))
            : _reader.ReadVariableAsync(kind, name, unit);

    /// <summary>Reads the ground layout (runways and taxiways) of one airport from the simulator's scenery.</summary>
    public Task<FacilityResult> ReadAirportFacilityAsync(string icao) =>
        _reader is null
            ? Task.FromResult(FacilityResult.Fail("SimConnect is not running"))
            : _reader.ReadAirportFacilityAsync(icao);

    /// <summary>Changes how often telemetry snapshots are requested. Takes effect after the current interval.</summary>
    public void SetPollHz(double hz)
    {
        if (_reader is not null) _reader.PollHz = hz;
    }

    public void Shutdown()
    {
        _reader?.Dispose();
        _reader = null;
    }

    private void OnState(SimConnectionState state, string? message)
    {
        var text = string.IsNullOrEmpty(message) ? state.ToString() : $"{state}: {message}";
        StatusText.Text = text;   // the on-screen status stays live; only the log is thinned out
        LogState(state, text);
        if (state != SimConnectionState.Connected) FieldsBox.Text = "Waiting for MSFS...";
    }

    // While MSFS is not running the reader retries every few seconds, and every retry reports Connecting and then the same
    // Disconnected reason. Only a change is written: Connecting is skipped (the Disconnected or Connected line that follows
    // says how it went), and a Disconnected line identical to the last one logged is counted, not written.
    private string? _lastLoggedState;
    private int _repeatsNotLogged;

    private void LogState(SimConnectionState state, string text)
    {
        if (state == SimConnectionState.Connecting) return;

        if (text == _lastLoggedState)
        {
            _repeatsNotLogged++;
            return;
        }

        if (_repeatsNotLogged > 0)
        {
            DebugLog.Instance.Write("simconnect", $"(previous state repeated {_repeatsNotLogged} more times)");
            _repeatsNotLogged = 0;
        }
        _lastLoggedState = text;
        DebugLog.Instance.Write("simconnect", text);
    }

    private void OnError(string message)
    {
        StatusText.Text = message;
        DebugLog.Instance.Write("simconnect", message);
    }

    private void OnSnapshot(TelemetrySnapshot s)
    {
        SnapshotReceived?.Invoke(s);

        FieldsBox.Text = string.Join(Environment.NewLine, new[]
        {
            $"Plane title       {Or(s.Identity.SimTitle)}",
            $"Category          {Or(s.Identity.Category)}",
            $"ATC type          {Or(s.Identity.AtcType)}",
            $"ATC model         {Or(s.Identity.AtcModel)}",
            $"ATC id            {Or(s.Identity.AtcId)}",
            $"Latitude          {s.Latitude:F5} deg",
            $"Longitude         {s.Longitude:F5} deg",
            $"Absolute altitude {s.AbsoluteAltitudeFt:F0} ft (MSL)",
            $"Ground speed      {s.GroundSpeedKnots:F0} kt",
            $"True heading      {s.TrueHeadingDeg:F0} deg"
        });

        if (s.Identity.SimTitle != _lastTitle)
        {
            _lastTitle = s.Identity.SimTitle;
            DebugLog.Instance.Write("simconnect", $"aircraft: {Or(_lastTitle)}");
        }

        if (LogTelemetryCheck.IsChecked == true)
        {
            DebugLog.Instance.Write("simconnect",
                $"lat {s.Latitude:F5} lon {s.Longitude:F5} alt {s.IndicatedAltitudeFt:F0} agl {s.AglFt:F0} ias {s.KiasKnots:F0} gs {s.GroundSpeedKnots:F0} " +
                $"vs {s.VerticalSpeedFpm:F0} pitch {s.PitchDeg:F1} bank {s.BankDeg:F1} hdg {s.MagneticHeadingDeg:F0} gnd {s.OnGround}");
        }
    }

    private static string Or(string? value) => string.IsNullOrEmpty(value) ? "-" : value;
}
