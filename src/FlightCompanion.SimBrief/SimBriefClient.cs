using System.Text.Json;
using System.Text.RegularExpressions;

namespace FlightCompanion.SimBrief;

public sealed record SimBriefPlan(
    string? Callsign, string? Registration, string? AircraftIcao, DateTime? GeneratedUtc,
    string? OriginIcao = null, string? DestinationIcao = null);

public sealed record SimBriefFetchResult(SimBriefPlan? Plan, string? RawJson, string? Error);

/// <summary>
/// The only outbound internet call in the client: one GET to simbrief.com for the latest plan.
/// Only a few structured fields are read; free text is ignored. Field names are confirmed in Phase 1.
/// </summary>
public sealed partial class SimBriefClient(HttpClient http)
{
    private const string Endpoint = "https://www.simbrief.com/api/xml.fetcher.php";

    [GeneratedRegex(@"^[A-Za-z0-9_.\- ]{1,64}$")]
    private static partial Regex ValidId();

    public async Task<SimBriefFetchResult> FetchLatestAsync(string? usernameOrPilotId, CancellationToken ct = default)
    {
        var id = usernameOrPilotId?.Trim() ?? "";
        if (!ValidId().IsMatch(id)) return new(null, null, "Enter a valid SimBrief username or pilot ID.");

        var key = id.All(char.IsAsciiDigit) ? "userid" : "username";
        var url = $"{Endpoint}?{key}={Uri.EscapeDataString(id)}&json=1";
        try
        {
            using var resp = await http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return new(null, null, $"SimBrief returned HTTP {(int)resp.StatusCode}.");
            var json = await resp.Content.ReadAsStringAsync(ct);
            var plan = Parse(json);
            return plan is null ? new(null, json, "Could not read the SimBrief response.") : new(plan, json, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new(null, null, "SimBrief request failed: " + ex.Message);
        }
    }

    public static SimBriefPlan? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var airline = Str(r, "general", "icao_airline");
            var number = Str(r, "general", "flight_number");
            var callsign = Str(r, "atc", "callsign") ?? (airline is not null && number is not null ? airline + number : null);
            DateTime? generated = long.TryParse(Str(r, "params", "time_generated"), out var t)
                ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;
            return new(callsign, Str(r, "aircraft", "reg"), Str(r, "aircraft", "icaocode"), generated,
                Str(r, "origin", "icao_code"), Str(r, "destination", "icao_code"));
        }
        catch (JsonException) { return null; }
    }

    private static string? Str(JsonElement e, string a, string b)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(a, out var x)
            || x.ValueKind != JsonValueKind.Object || !x.TryGetProperty(b, out var y)) return null;
        var s = y.ValueKind switch
        {
            JsonValueKind.String => y.GetString(),
            JsonValueKind.Number => y.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
