using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Logbook;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the Logbook module working: the Start log / End log buttons, the logbook and the hangar. The host feeds it samples
/// through <see cref="Update"/> and answers <see cref="GetContext"/>; this panel never references the simulator, SimBrief or airport modules.
/// </summary>
public partial class LogbookPanel : UserControl
{
    /// <summary>What the host knows when a button is pressed: the SimBrief plan, the airport the aircraft is in and the position.</summary>
    public sealed record Context(
        string? Registration, string? Callsign, string? AircraftIcao, string? SimTitle,
        string? AirportIdent, double Latitude, double Longitude);

    /// <summary>Set by the host. Returns null when no telemetry has arrived yet.</summary>
    public Func<Context?>? GetContext { get; set; }

    private readonly FlightSessionOptions _options = new() { MaxSampleGap = AppTiming.LogbookMaxSampleGap };
    private readonly FlightSession _session;
    private readonly LogbookStore _store = new(AppPaths.DataDir);
    private readonly ObservableCollection<LogEntry> _rows = new();
    private bool _loaded;
    private bool _hangarDirty;

    public LogbookPanel()
    {
        InitializeComponent();
        _session = new FlightSession(_options);
        _session.FlightDetected += () => DebugLog.Instance.Write("logbook", "flight detected (airborne)");
        _session.RefuelDetected += gal => DebugLog.Instance.Write("logbook", $"refuel detected: +{gal:F1} gal");
        LogGrid.ItemsSource = _rows;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            _store.Load();
            foreach (var entry in _store.Entries.OrderByDescending(x => x.StartUtc)) _rows.Add(entry);
            HangarGrid.ItemsSource = _store.Hangar.Aircraft;
            QualificationGrid.ItemsSource = _store.Hangar.Qualifications;
            foreach (var error in _store.LoadErrors)
            {
                DebugLog.Instance.Write("error", "logbook: " + error);
                MessageBox.Show(Window.GetWindow(this), error, "Logbook", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            StoreText.Text = $"Saved in {AppPaths.DataDir} (hangar.json, logbook.json).";
            DebugLog.Instance.Write("logbook", $"loaded {_store.Entries.Count} flights, {_store.Hangar.Aircraft.Count} aircraft");
        }
        catch (Exception ex)
        {
            StoreText.Text = "Could not load the logbook: " + ex.Message;
            DebugLog.Instance.Write("error", "logbook load: " + ex);
        }
        Render();
    }

    /// <summary>Gives the panel the latest aircraft reading. Call on the UI thread for every snapshot.</summary>
    public void Update(LogSample sample)
    {
        _session.AddSample(sample);
        Render();
    }

    /// <summary>Saves any hangar edits. Call when the app closes.</summary>
    public void Shutdown() => SaveHangar();

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (_session.IsActive) return;
        var context = GetContext?.Invoke();
        if (context is null || _session.Latest is null)
        {
            Warn("No telemetry yet. Start MSFS and wait for the SimConnect panel to show data.");
            return;
        }
        if (string.IsNullOrWhiteSpace(context.Registration))
        {
            Warn("There is no registration yet. The registration and callsign come from SimBrief only: fetch the latest plan in the SimBrief panel first (the plan must have a registration).");
            return;
        }

        var registration = context.Registration.Trim();
        var sample = _session.Latest;
        double? logbookFuel = _store.LastEntryFor(registration)?.FuelEndGal;
        var refuel = logbookFuel is { } lf && sample.FuelGallons - lf > _options.RefuelThresholdGal ? sample.FuelGallons - lf : 0;

        var dialog = new StartLogDialog(registration, context.Callsign, logbookFuel, sample.FuelGallons, refuel,
            context.AirportIdent ?? FormatPosition(context.Latitude, context.Longitude)) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is not { } r) return;

        try { _store.EnsureAircraft(registration, context.AircraftIcao ?? context.SimTitle, sample.FuelGallons); }
        catch (Exception ex) { ReportSaveError("hangar.json", ex); }
        HangarGrid.Items.Refresh();

        _session.Start(new SessionStart(registration, context.Callsign, context.AircraftIcao, context.SimTitle, r.Location,
            r.FuelStartGal, r.RefuelGal, r.Mission, r.Passengers, r.CargoLb), _session.Latest ?? sample);
        DebugLog.Instance.Write("logbook", $"log started: {registration} {context.Callsign} from {r.Location}, fuel {r.FuelStartGal:F1} gal");
        Render();
    }

    private void OnEnd(object sender, RoutedEventArgs e)
    {
        if (!_session.IsActive) return;
        var owner = Window.GetWindow(this);

        if (!_session.HasFlown)
        {
            var answer = MessageBox.Show(owner,
                $"No flight has been detected for this log (the aircraft has not been more than {_options.AirborneAglFt:F0} ft above the ground).\n\nDiscard the log? Choose No to keep it running.",
                "End log", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                _session.Cancel();
                DebugLog.Instance.Write("logbook", "log discarded: no flight took place");
                Render();
            }
            return;
        }

        var context = GetContext?.Invoke();
        var location = context is null ? "" : context.AirportIdent ?? FormatPosition(context.Latitude, context.Longitude);
        var latest = _session.Latest;
        var summary = string.Join(Environment.NewLine, new[]
        {
            $"{_session.Info!.Registration}   {_session.Info.StartLocation} -> ?",
            $"Engine on   {Format(_session.EngineOnTime)}",
            $"Air time    {Format(_session.AirTime)}",
            $"Distance    {_session.DistanceNm:F1} nm",
            $"Fuel        {_session.Info.FuelStartGal:F1} gal at start, {latest?.FuelGallons ?? 0:F1} gal now"
        });

        var dialog = new EndLogDialog(summary, location, _session.RefuelGal) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.Result is not { } r) return;

        var entry = _session.End(new SessionEnd(r.Location, r.RefuelGal, r.FuelCost, r.Expenses, r.Income));
        if (entry is null)
        {
            Warn("The log could not be closed because no flight was detected.");
            return;
        }

        _rows.Insert(0, entry);
        try { _store.Append(entry); }
        catch (Exception ex) { ReportSaveError("logbook.json", ex); }

        try
        {
            var aircraft = _store.EnsureAircraft(entry.Registration, entry.AircraftIcao ?? entry.SimTitle, entry.FuelEndGal);
            aircraft.FuelGal = entry.FuelEndGal;
            _store.SaveHangar();
        }
        catch (Exception ex) { ReportSaveError("hangar.json", ex); }
        HangarGrid.Items.Refresh();

        DebugLog.Instance.Write("logbook",
            $"log saved: {entry.Registration} {entry.StartLocation} -> {entry.EndLocation}, engine {entry.EngineOnText}, air {entry.AirTimeText}, {entry.DistanceNm:F1} nm");
        Render();
    }

    private void Render()
    {
        StartButton.IsEnabled = !_session.IsActive;
        EndButton.IsEnabled = _session.IsActive;

        var s = _session.Latest;
        LiveText.Text = s is null
            ? "Waiting for telemetry..."
            : string.Join(Environment.NewLine, new[]
            {
                $"Simulator   fuel {s.FuelGallons:F1} gal   height above ground {s.AglFt:F0} ft   engine {(s.EngineRunning ? "running" : "off")}",
                _session.IsActive
                    ? $"This log    engine on {Format(_session.EngineOnTime)}   air {Format(_session.AirTime)}   {_session.DistanceNm:F1} nm   refuel {_session.RefuelGal:F1} gal"
                    : ""
            }).TrimEnd();

        if (!_session.IsActive)
        {
            StateText.Text = "No log running.";
            return;
        }
        var info = _session.Info!;
        StateText.Text = $"LOG RUNNING: {info.Registration}" + (string.IsNullOrEmpty(info.Callsign) ? "" : $" ({info.Callsign})") +
                         $", started {_session.StartUtc.ToLocalTime():HH:mm}, " +
                         (_session.HasFlown ? "flight detected" : "waiting for take-off");
    }

    // ---- Hangar edits are saved when a row edit ends, when the grid loses focus, and when the app closes. ----

    private void OnHangarRowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        _hangarDirty = true;
        Dispatcher.BeginInvoke(SaveHangar);   // after the edit has been committed to the row
    }

    private void OnHangarLostFocus(object sender, RoutedEventArgs e) => SaveHangar();

    private void SaveHangar()
    {
        if (!_loaded || !_hangarDirty) return;
        try
        {
            _store.SaveHangar();
            _hangarDirty = false;
        }
        catch (Exception ex) { ReportSaveError("hangar.json", ex); }
    }

    private void ReportSaveError(string file, Exception ex)
    {
        DebugLog.Instance.Write("error", $"logbook: could not save {file}: {ex.Message}");
        MessageBox.Show(Window.GetWindow(this), $"Could not save {file}: {ex.Message}", "Logbook", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Warn(string message) =>
        MessageBox.Show(Window.GetWindow(this), message, "Logbook", MessageBoxButton.OK, MessageBoxImage.Information);

    private static string FormatPosition(double lat, double lon) =>
        string.Create(CultureInfo.InvariantCulture, $"{lat:F4}, {lon:F4}");

    private static string Format(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
}

/// <summary>Reads numbers typed into the dialogs. Accepts the local decimal separator or a dot; blank means 0.</summary>
internal static class NumberInput
{
    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var t = text.Trim();
        return (double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
               && double.IsFinite(value) && value >= 0;
    }

    public static bool TryParse(string? text, out decimal value)
    {
        value = 0;
        if (!TryParse(text, out double d)) return false;
        try { value = (decimal)d; return true; }
        catch (OverflowException) { return false; }
    }

    public static bool TryParseCount(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}
