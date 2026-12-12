using System.Text.RegularExpressions;

namespace FlightCompanion.Core;

public enum BeyondAtcEventKind
{
    None,
    /// <summary>An ATC taxi instruction with a readable route.</summary>
    AtcInstruction,
    /// <summary>The pilot's read-back of an instruction; ignored for routing because it repeats the same route.</summary>
    PilotReadback,
    /// <summary>BeyondATC loaded an airport; Icao says which.</summary>
    Airport,
    /// <summary>The taxi-to-runway instruction script ran (a new clearance is being issued).</summary>
    TaxiScript
}

public sealed record BeyondAtcEvent(BeyondAtcEventKind Kind, string Text, TaxiInstruction? Route = null, string? Icao = null);

/// <summary>
/// Reads lines of BeyondATC's Player.log. Format seen in a real log (6 December 2026):
///   [Instruction] GPLBR, taxi holding point B, runway 19, via M, B, B, B, C, B, B.      (ATC)
///   [Instruction] Taxi holding point B, runway 19, via M, B, B, B, C, B, B, GPLBR.      (pilot read-back)
///   [LocalVoiceInput] ... | "spoken text"                                               (ignored: [Instruction] has the clean text)
///   [ControllerScript] AICommunicationSystem.TaxiToRunwayInstructionScript GPLBR
///   [SimConnectBridge] EGTK player facility data ready in 0.06s | rwy=2 ... taxi=375/894
/// The layout changes between BeyondATC releases, so unknown lines are simply ignored.
/// </summary>
public static partial class BeyondAtcLogParser
{
    [GeneratedRegex(@"^\[(?<tag>[A-Za-z]+)\]\s*(?<rest>.*)$")]
    private static partial Regex Tagged();

    [GeneratedRegex(@"^(?<icao>[A-Z0-9]{3,5})\s+player facility data ready", RegexOptions.IgnoreCase)]
    private static partial Regex AirportReady();

    public static BeyondAtcEvent Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return new(BeyondAtcEventKind.None, "");
        var m = Tagged().Match(line.Trim());
        if (!m.Success) return new(BeyondAtcEventKind.None, line);

        var tag = m.Groups["tag"].Value;
        var rest = m.Groups["rest"].Value.Trim();

        switch (tag)
        {
            case "Instruction":
                if (rest.StartsWith("taxi", StringComparison.OrdinalIgnoreCase))
                    return new(BeyondAtcEventKind.PilotReadback, rest);
                return SpokenTaxiParser.TryParse(rest) is { } route
                    ? new(BeyondAtcEventKind.AtcInstruction, rest, route)
                    : new(BeyondAtcEventKind.None, rest);

            case "SimConnectBridge":
                var a = AirportReady().Match(rest);
                return a.Success
                    ? new(BeyondAtcEventKind.Airport, rest, Icao: a.Groups["icao"].Value.ToUpperInvariant())
                    : new(BeyondAtcEventKind.None, rest);

            case "ControllerScript":
                return rest.Contains("TaxiToRunwayInstructionScript", StringComparison.OrdinalIgnoreCase)
                    ? new(BeyondAtcEventKind.TaxiScript, rest)
                    : new(BeyondAtcEventKind.None, rest);

            default:
                return new(BeyondAtcEventKind.None, rest);
        }
    }
}
