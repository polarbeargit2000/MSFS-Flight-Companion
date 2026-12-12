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

    public SimConnectPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_reader is not null) return;
        _reader = new SimConnectReader();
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

    public void Shutdown()
    {
        _reader?.Dispose();
        _reader = null;
    }

    private void OnState(SimConnectionState state, string? message)
    {
        var text = string.IsNullOrEmpty(message) ? state.ToString() : $"{state}: {message}";
        StatusText.Text = text;
        DebugLog.Instance.Write("simconnect", text);
        if (state != SimConnectionState.Connected) FieldsBox.Text = "Waiting for MSFS...";
    }

    private void OnError(string message)
    {
        StatusText.Text = message;
        DebugLog.Instance.Write("simconnect", message);
    }

    private void OnSnapshot(TelemetrySnapshot s)
    {
        FieldsBox.Text = string.Join(Environment.NewLine, new[]
        {
            $"Aircraft    {Or(s.Identity.SimTitle)}",
            $"ATC         {Or(s.Identity.AtcType)} {Or(s.Identity.AtcModel)}   id {Or(s.Identity.AtcId)}   airline {Or(s.Identity.AtcAirline)}   flight {Or(s.Identity.AtcFlightNumber)}",
            $"Position    {s.Latitude:F5}, {s.Longitude:F5}",
            $"Altitude    indicated {s.IndicatedAltitudeFt:F0} ft   pressure {s.PressureAltitudeFt:F0} ft   AGL {s.AglFt:F0} ft",
            $"Speed       IAS {s.KiasKnots:F0} kt   TAS {s.KtasKnots:F0} kt   GS {s.GroundSpeedKnots:F0} kt",
            $"Vertical    {s.VerticalSpeedFpm:F0} fpm",
            $"Attitude    pitch {s.PitchDeg:F1}   bank {s.BankDeg:F1}",
            $"Heading     magnetic {s.MagneticHeadingDeg:F0}   true {s.TrueHeadingDeg:F0}   track (mag) {s.GroundTrackMagneticDeg:F0}   turn {s.TurnRateDegPerSec:F1} deg/s",
            $"On ground   {s.OnGround}",
            $"Updated     {s.TimestampUtc:HH:mm:ss} UTC"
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
