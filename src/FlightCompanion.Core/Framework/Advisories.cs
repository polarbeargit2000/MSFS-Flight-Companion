using System.Text.RegularExpressions;

namespace FlightCompanion.Core.Framework;

public enum AdvisoryPriority { Info = 0, Normal = 1, Caution = 2, Urgent = 3 }

/// <summary>
/// FIXED OUTPUT. A module never produces sentences for the pilot directly; it produces one of these.
/// Code names the situation, Facts holds the values (always plain strings), TemplateText is the deterministic wording,
/// and RequiredFacts lists what any rewording (for example by an AI) must still say.
/// RequiredFacts entries may offer alternatives separated by '|', e.g. "two three zero|230" or "Bravo|B".
/// </summary>
public sealed record Advisory(
    string Id,
    string Module,
    string Code,
    AdvisoryPriority Priority,
    IReadOnlyDictionary<string, string> Facts,
    string TemplateText,
    IReadOnlyList<string> RequiredFacts,
    string? Key = null,
    TimeSpan? Cooldown = null,
    bool Spoken = true)
{
    public static Advisory Create(
        string module, string code, AdvisoryPriority priority, string text,
        IEnumerable<KeyValuePair<string, string>>? facts = null, IEnumerable<string>? required = null,
        string? key = null, TimeSpan? cooldown = null, bool spoken = true) =>
        new(Guid.NewGuid().ToString("N")[..8], module, code, priority,
            (facts ?? Array.Empty<KeyValuePair<string, string>>()).ToDictionary(k => k.Key, k => k.Value),
            text, (required ?? Array.Empty<string>()).ToList(), key, cooldown, spoken);
}

public static class AdvisoryCodes
{
    public const string EngineUnhandled = "engine.unhandled";
    public const string EngineRejected = "engine.rejected";
    public const string EngineLowConfidence = "engine.low_confidence";
    public const string EngineModuleError = "engine.module_error";

    public const string HeadingTargetSet = "heading.target_set";
    public const string HeadingCancelled = "heading.cancelled";
    public const string HeadingDeviation = "heading.deviation";
    public const string HeadingRecovered = "heading.recovered";
    public const string HeadingStatus = "heading.status";

    public const string TaxiRouteSet = "taxi.route_set";
    public const string TaxiAirport = "taxi.airport";
    public const string TaxiPosition = "taxi.position";
    public const string TaxiRoute = "taxi.route";
    public const string TaxiNext = "taxi.next";
    public const string TaxiTurnAhead = "taxi.turn_ahead";
    public const string TaxiNotReady = "taxi.not_ready";

    public const string ChecklistChallenge = "checklist.challenge";
    public const string ChecklistComplete = "checklist.complete";
    public const string ChecklistCancelled = "checklist.cancelled";
    public const string ChecklistStatus = "checklist.status";
    public const string ChecklistUnknown = "checklist.unknown";
    public const string ChecklistNoneActive = "checklist.none_active";
    public const string ChecklistSuggest = "checklist.suggest";
}

/// <summary>Checks that a reworded advisory still contains every required fact.</summary>
public static class AdvisoryValidator
{
    public static bool Check(Advisory advisory, string text, out IReadOnlyList<string> missing)
    {
        var lost = new List<string>();
        foreach (var requirement in advisory.RequiredFacts)
        {
            var alternatives = requirement.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var found = alternatives.Any(a => Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(a) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase));
            if (!found) lost.Add(requirement);
        }
        missing = lost;
        return lost.Count == 0;
    }
}
