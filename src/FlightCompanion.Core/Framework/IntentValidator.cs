using System.Text.RegularExpressions;

namespace FlightCompanion.Core.Framework;

/// <summary>
/// Deterministic gate for every intent, whatever produced it. An intent from speech recognition or from an AI that
/// does not pass is rejected before any module sees it.
/// </summary>
public static partial class IntentValidator
{
    [GeneratedRegex(@"^(0[1-9]|[12][0-9]|3[0-6])[LRC]?$")] private static partial Regex RunwayRx();
    [GeneratedRegex(@"^[A-Z][A-Z0-9]{0,3}$")] private static partial Regex TaxiwayRx();
    [GeneratedRegex(@"^[0-7]{4}$")] private static partial Regex SquawkRx();
    [GeneratedRegex(@"^\d{3}\.\d{1,3}$")] private static partial Regex FrequencyRx();
    [GeneratedRegex(@"^[A-Z0-9]{2,6}$")] private static partial Regex FixRx();

    public static IReadOnlyList<string> Validate(Intent intent)
    {
        var problems = new List<string>();
        void Heading(int h, string name) { if (h is < 1 or > 360) problems.Add($"{name} must be 1-360"); }
        void Runway(string? r, string name, bool required = false)
        {
            if (r is null) { if (required) problems.Add($"{name} is required"); }
            else if (!RunwayRx().IsMatch(r)) problems.Add($"{name} '{r}' is not a runway designator like 18L");
        }
        void Taxiway(string? t, string name)
        {
            if (t is not null && !TaxiwayRx().IsMatch(t)) problems.Add($"{name} '{t}' is not a taxiway name like A or C12");
        }

        switch (intent)
        {
            case SetHeadingIntent s: Heading(s.Heading, "heading"); break;
            case HeadingInstructionIntent h: Heading(h.Heading, "heading"); break;
            case TaxiClearanceIntent t:
                if (t.Via.Count == 0) problems.Add("taxi route has no taxiways");
                if (t.Via.Count > 30) problems.Add("taxi route is implausibly long");
                foreach (var v in t.Via) Taxiway(v, "taxiway");
                Taxiway(t.HoldingPoint, "holding point");
                Runway(t.Runway, "runway");
                break;
            case HoldShortIntent h: Runway(h.Runway, "runway", true); break;
            case CrossRunwayIntent c: Runway(c.Runway, "runway", true); break;
            case LineUpIntent l: Runway(l.Runway, "runway"); break;
            case TakeoffClearanceIntent t: Runway(t.Runway, "runway"); break;
            case LandingClearanceIntent l: Runway(l.Runway, "runway"); break;
            case ApproachClearanceIntent a: Runway(a.Runway, "runway"); break;
            case DepartureClearanceIntent d:
                Runway(d.Runway, "runway");
                if (d.InitialAltitudeFt is < 0 or > 60000) problems.Add("initial altitude out of range");
                if (d.Squawk is not null && !SquawkRx().IsMatch(d.Squawk)) problems.Add("squawk must be four digits 0-7");
                break;
            case AltitudeInstructionIntent a:
                if (a.AltitudeFt is null && a.FlightLevel is null) problems.Add("altitude or flight level is required");
                if (a.AltitudeFt is < -1500 or > 60000) problems.Add("altitude out of range");
                if (a.FlightLevel is < 10 or > 600) problems.Add("flight level out of range");
                break;
            case SpeedInstructionIntent s:
                if (s.Knots is < 30 or > 600) problems.Add("speed out of range");
                break;
            case SquawkIntent s:
                if (!SquawkRx().IsMatch(s.Code)) problems.Add("squawk must be four digits 0-7");
                break;
            case FrequencyChangeIntent f:
                if (string.IsNullOrWhiteSpace(f.Facility)) problems.Add("facility is required");
                if (f.Frequency is not null && !FrequencyRx().IsMatch(f.Frequency)) problems.Add("frequency must look like 118.5");
                else if (f.Frequency is not null && double.TryParse(f.Frequency, System.Globalization.CultureInfo.InvariantCulture, out var mhz) && mhz is < 118 or > 137)
                    problems.Add("frequency outside the 118-137 MHz air band");
                break;
            case HoldingInstructionIntent h:
                if (!FixRx().IsMatch(h.Fix)) problems.Add("fix must be 2-6 letters or digits");
                if (h.InboundCourse is < 1 or > 360) problems.Add("inbound course must be 1-360");
                if (h.LegMinutes is < 1 or > 10) problems.Add("leg time must be 1-10 minutes");
                break;
            case AirportDetectedIntent a:
                if (a.Icao.Length is < 3 or > 5 || !a.Icao.All(char.IsAsciiLetterOrDigit)) problems.Add("ICAO code looks wrong");
                break;
            case ChecklistIntent c:
                if (c.Action == ChecklistAction.Start && c.Name is { Length: > 60 }) problems.Add("checklist name too long");
                break;
        }
        return problems;
    }
}
