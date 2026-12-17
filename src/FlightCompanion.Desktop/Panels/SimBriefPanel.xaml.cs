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

    public SimBriefPanel()
    {
        InitializeComponent();
        IdBox.Text = SimBriefSettings.Load(AppPaths.SimBriefSettingsPath).Id ?? "";
    }

    private async void OnFetch(object sender, RoutedEventArgs e)
    {
        FetchButton.IsEnabled = false;
        ResultText.Text = "Fetching...";
        try
        {
            var id = IdBox.Text.Trim();
            var result = await new SimBriefClient(Http).FetchLatestAsync(id);
            if (result.Plan is null)
            {
                LastPlan = null;
                ResultText.Text = result.Error ?? "No plan returned.";
                DebugLog.Instance.Write("simbrief", "fetch failed: " + ResultText.Text);
                return;
            }

            var p = result.Plan;
            LastPlan = p;
            SaveId(id);
            var generated = p.GeneratedUtc.HasValue ? p.GeneratedUtc.Value.ToString("yyyy-MM-dd HH:mm") + " UTC" : "-";
            ResultText.Text = string.Join(Environment.NewLine, new[]
            {
                $"Callsign     {Or(p.Callsign)}",
                $"Registration {Or(p.Registration)}",
                $"Type         {Or(p.AircraftIcao)} {p.AircraftName}".TrimEnd(),
                $"Flight rules {Or(p.FlightRules)}",
                $"Departure    {Or(p.OriginIcao)}",
                $"Arrival      {Or(p.DestinationIcao)}",
                $"Alternate    {Or(p.AlternateIcao)} (info only)",
                $"Route        {Or(p.Route)}",
                $"Generated    {generated}"
            });
            DebugLog.Instance.Write("simbrief",
                $"plan: callsign {Or(p.Callsign)}, reg {Or(p.Registration)}, type {Or(p.AircraftIcao)}, {Or(p.FlightRules)}, {Or(p.OriginIcao)} -> {Or(p.DestinationIcao)}, alternate {Or(p.AlternateIcao)}, route {Or(p.Route)}");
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

    // A failed save must not lose the fetched plan, so it is only logged.
    private static void SaveId(string id)
    {
        try { new SimBriefSettings(id).Save(AppPaths.SimBriefSettingsPath); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            DebugLog.Instance.Write("error", "Could not save the SimBrief ID: " + ex.Message);
        }
    }

    private static string Or(string? value) => string.IsNullOrEmpty(value) ? "-" : value;
}
