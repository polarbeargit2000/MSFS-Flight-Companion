using System.Globalization;
using System.Windows;

namespace FlightCompanion.Desktop.Panels;

public sealed record StartLogResult(
    string? Location, double FuelStartGal, double RefuelGal, string? Mission, int Passengers, double CargoLb);

/// <summary>Asks for the manual details of a flight when a log is started.</summary>
public partial class StartLogDialog : Window
{
    private readonly double _simulatorFuel;

    public StartLogResult? Result { get; private set; }

    /// <param name="logbookFuel">End fuel of this registration's last logged flight, or null for a first flight.</param>
    public StartLogDialog(string registration, string? callsign, double? logbookFuel, double simulatorFuel,
        double detectedRefuel, string location)
    {
        InitializeComponent();
        _simulatorFuel = simulatorFuel;

        AircraftText.Text = string.IsNullOrEmpty(callsign) ? registration : $"{registration}  ({callsign})";
        LocationBox.Text = location;
        FuelStartBox.Text = Show(logbookFuel ?? simulatorFuel);
        RefuelBox.Text = Show(detectedRefuel);
        FuelNote.Text = logbookFuel is { } lf
            ? $"Logbook says {lf:F1} gal after the last flight; the simulator shows {simulatorFuel:F1} gal now." +
              (detectedRefuel > 0 ? " The difference is filled in as refuelled." : "")
            : $"No earlier logged flight for this aircraft, so the simulator's {simulatorFuel:F1} gal is used.";
        LocationBox.Focus();
    }

    private void OnUseSimulatorFuel(object sender, RoutedEventArgs e)
    {
        FuelStartBox.Text = Show(_simulatorFuel);
        RefuelBox.Text = Show(0);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!NumberInput.TryParse(FuelStartBox.Text, out double fuel) ||
            !NumberInput.TryParse(RefuelBox.Text, out double refuel) ||
            !NumberInput.TryParse(CargoBox.Text, out double cargo) ||
            !NumberInput.TryParseCount(PassengersBox.Text, out var passengers))
        {
            MessageBox.Show(this, "Fuel, refuel, passengers and cargo must be numbers of zero or more (passengers a whole number).",
                "Start log", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Result = new StartLogResult(Clean(LocationBox.Text), fuel, refuel, Clean(MissionBox.Text), passengers, cargo);
        DialogResult = true;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Show(double v) => v.ToString("0.#", CultureInfo.CurrentCulture);
}
