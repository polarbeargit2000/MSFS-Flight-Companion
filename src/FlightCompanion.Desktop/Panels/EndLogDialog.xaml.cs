using System.Globalization;
using System.Windows;

namespace FlightCompanion.Desktop.Panels;

public sealed record EndLogResult(string? Location, double RefuelGal, decimal FuelCost, decimal Expenses, decimal Income);

/// <summary>Shows what the log measured and asks for the end location and the money for the flight.</summary>
public partial class EndLogDialog : Window
{
    public EndLogResult? Result { get; private set; }

    public EndLogDialog(string summary, string location, double refuelGal)
    {
        InitializeComponent();
        SummaryText.Text = summary;
        LocationBox.Text = location;
        RefuelBox.Text = refuelGal.ToString("0.#", CultureInfo.CurrentCulture);
        LocationBox.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!NumberInput.TryParse(RefuelBox.Text, out double refuel) ||
            !NumberInput.TryParse(FuelCostBox.Text, out decimal fuelCost) ||
            !NumberInput.TryParse(ExpensesBox.Text, out decimal expenses) ||
            !NumberInput.TryParse(IncomeBox.Text, out decimal income))
        {
            MessageBox.Show(this, "Refuel, fuel cost, expenses and income must be numbers of zero or more.",
                "End log", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var location = string.IsNullOrWhiteSpace(LocationBox.Text) ? null : LocationBox.Text.Trim();
        Result = new EndLogResult(location, refuel, fuelCost, expenses, income);
        DialogResult = true;
    }
}
