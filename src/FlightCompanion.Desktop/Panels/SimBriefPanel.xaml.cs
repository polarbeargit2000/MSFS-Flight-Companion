using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Logging;
using FlightCompanion.SimBrief;

namespace FlightCompanion.Desktop.Panels;

/// <summary>Shows the SimBrief module working: fetch the latest plan and display the fields it reads.</summary>
public partial class SimBriefPanel : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>The most recently fetched plan, or null if nothing has been fetched.</summary>
    public SimBriefPlan? LastPlan { get; private set; }

    public SimBriefPanel() => InitializeComponent();

    private async void OnFetch(object sender, RoutedEventArgs e)
    {
        FetchButton.IsEnabled = false;
        ResultText.Text = "Fetching...";
        try
        {
            var result = await new SimBriefClient(Http).FetchLatestAsync(IdBox.Text);
            if (result.Plan is null)
            {
                LastPlan = null;
                ResultText.Text = result.Error ?? "No plan returned.";
                DebugLog.Instance.Write("simbrief", "fetch failed: " + ResultText.Text);
                return;
            }

            var p = result.Plan;
            LastPlan = p;
            var generated = p.GeneratedUtc.HasValue ? p.GeneratedUtc.Value.ToString("yyyy-MM-dd HH:mm") + " UTC" : "-";
            ResultText.Text = string.Join(Environment.NewLine, new[]
            {
                $"Callsign     {Or(p.Callsign)}",
                $"Registration {Or(p.Registration)}",
                $"Aircraft     {Or(p.AircraftIcao)}",
                $"Route        {Or(p.OriginIcao)} -> {Or(p.DestinationIcao)}",
                $"Generated    {generated}"
            });
            DebugLog.Instance.Write("simbrief",
                $"plan: callsign {Or(p.Callsign)}, reg {Or(p.Registration)}, type {Or(p.AircraftIcao)}, {Or(p.OriginIcao)} -> {Or(p.DestinationIcao)}");
        }
        catch (Exception ex)
        {
            ResultText.Text = "Unexpected error: " + ex.Message;
            DebugLog.Instance.Write("error", "SimBrief fetch: " + ex);
        }
        finally
        {
            FetchButton.IsEnabled = true;
        }
    }

    private static string Or(string? value) => string.IsNullOrEmpty(value) ? "-" : value;
}
