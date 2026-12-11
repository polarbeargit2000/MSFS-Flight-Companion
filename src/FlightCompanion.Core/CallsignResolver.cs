using System.Text.RegularExpressions;

namespace FlightCompanion.Core;

public sealed record CallsignResult(string? Callsign, CallsignSource Source, string? Note);

/// <summary>Precedence: manual override, then SimBrief, then MSFS ATC ID.</summary>
public static partial class CallsignResolver
{
    public static readonly TimeSpan MaxPlanAge = TimeSpan.FromHours(6);

    [GeneratedRegex("^[A-Z0-9-]{2,12}$")]
    private static partial Regex ValidCallsign();

    public static string? Sanitize(string? raw)
    {
        var s = raw?.Trim().Replace(" ", "").ToUpperInvariant();
        return s is not null && ValidCallsign().IsMatch(s) ? s : null;
    }

    public static CallsignResult Resolve(
        string? manualOverride, SimBriefPlan? plan, string? simModel, string? msfsAtcId, DateTime nowUtc)
    {
        var o = Sanitize(manualOverride);
        if (o is not null) return new(o, CallsignSource.ManualOverride, null);

        string? note = null;
        if (plan is not null)
        {
            var cs = Sanitize(plan.Callsign) ?? Sanitize(plan.Registration);
            if (cs is null) note = "SimBrief plan has no usable callsign.";
            else if (IsPlanTrusted(plan, simModel, nowUtc, out var why)) return new(cs, CallsignSource.SimBrief, null);
            else note = why;
        }

        var a = Sanitize(msfsAtcId);
        return a is not null
            ? new(a, CallsignSource.MsfsAtcId, note)
            : new(null, CallsignSource.None, note);
    }

    // If both aircraft types are known they must match; otherwise the plan must be recent.
    private static bool IsPlanTrusted(SimBriefPlan plan, string? simModel, DateTime nowUtc, out string? why)
    {
        why = null;
        if (!string.IsNullOrWhiteSpace(plan.AircraftIcao) && !string.IsNullOrWhiteSpace(simModel))
        {
            if (string.Equals(plan.AircraftIcao.Trim(), simModel.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            why = $"SimBrief plan is for {plan.AircraftIcao}, but the MSFS aircraft reports {simModel}.";
            return false;
        }
        if (plan.GeneratedUtc is { } g)
        {
            var age = nowUtc - g;
            if (age <= MaxPlanAge && age >= TimeSpan.FromMinutes(-5)) return true;
            why = "SimBrief plan is not recent and the aircraft type could not be compared.";
            return false;
        }
        why = "SimBrief plan has no timestamp and the aircraft type could not be compared.";
        return false;
    }
}
