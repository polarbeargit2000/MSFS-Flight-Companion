using System.Text.RegularExpressions;

namespace FlightCompanion.Core.Framework;

public sealed record ParseResult(IReadOnlyList<IntentEnvelope> Intents, string? Unparsed = null)
{
    public static ParseResult Empty { get; } = new(Array.Empty<IntentEnvelope>());
}

/// <summary>Anything that turns raw text into intents. The speech recogniser's transcript goes through this too.</summary>
public interface IIntentAdapter
{
    string Name { get; }
    ParseResult Parse(string text, IntentSource source, DateTime nowUtc, double confidence = 1.0);
}

/// <summary>
/// One grammar for typed text, speech transcripts and BeyondATC text. ATC phraseology is recognised for every source;
/// pilot commands and queries are not recognised in BeyondATC text.
/// Holding, approach and departure phrasing is not parsed yet (their intent records exist; samples are needed).
/// </summary>
public sealed partial class PhraseologyAdapter : IIntentAdapter
{
    private const string Rwy = @"(?<rn>\d{1,2})\s?(?<rs>left|right|centre|center|[lrc])?(?![a-z])";

    [GeneratedRegex($@"\bcleared\s+for\s+take\s?off(?:\s+runway\s+{Rwy})?")] private static partial Regex TakeoffRx();
    [GeneratedRegex($@"\bline\s+up\s+and\s+wait(?:\s+runway\s+{Rwy})?")] private static partial Regex LineUpRx();
    [GeneratedRegex($@"\bcleared\s+to\s+land(?:\s+runway\s+{Rwy})?")] private static partial Regex LandRx();
    [GeneratedRegex($@"\bhold\s+short\s+(?:of\s+)?runway\s+{Rwy}")] private static partial Regex HoldShortRx();
    [GeneratedRegex($@"\bcross\s+runway\s+{Rwy}")] private static partial Regex CrossRx();
    [GeneratedRegex(@"\bgo\s+around\b")] private static partial Regex GoAroundRx();
    [GeneratedRegex(@"\b(?<act>climb|descend|maintain)\b(?:\s+and\s+maintain)?\s+(?:flight\s+level\s+(?<fl>\d{2,3})|(?<alt>\d+(?:\s*thousand(?:\s+\d+\s+hundred)?|\s*hundred)?))(?!\s*(?:knots|kt|\d))(?:\s*(?:feet|ft))?")]
    private static partial Regex AltitudeRx();
    [GeneratedRegex(@"\b(?:(?<dir>turn\s+left|turn\s+right|left|right)\s+)?(?:fly\s+)?heading\s+(?<h>\d{1,3})\b")] private static partial Regex HeadingRx();
    [GeneratedRegex(@"\b(?:reduce|increase|maintain)\s+(?:speed\s+)?(?<kt>\d{2,3})\s*(?:knots|kt)\b")] private static partial Regex SpeedRx();
    [GeneratedRegex(@"\bsquawk\s+(?<code>\d{4})\b")] private static partial Regex SquawkRx();
    [GeneratedRegex(@"\bcontact\s+(?<fac>[a-z ]+?)\s+(?:on\s+)?(?<freq>\d{3}\.\d{1,3})\b")] private static partial Regex ContactFreqRx();
    [GeneratedRegex(@"\bcontact\s+(?<fac>[a-z ]*?(?:tower|ground|approach|departure|director|radar|centre|center|control|delivery|information))\b")] private static partial Regex ContactRx();

    // pilot side
    [GeneratedRegex(@"\b(?:run|start|begin|read|do)\s+(?:the\s+)?(?<n>[a-z ]+?)\s+checklist\b")] private static partial Regex ChecklistStartRx();
    [GeneratedRegex(@"\bchecklist\s+(?<n>[a-z ]+)$")] private static partial Regex ChecklistNamedRx();
    [GeneratedRegex(@"^(?:checked|check|done|complete|completed|set|next|roger)(?:\s+item)?$")] private static partial Regex ChecklistDoneRx();
    [GeneratedRegex(@"\b(?:cancel|stop|abort)\s+(?:the\s+)?checklist\b")] private static partial Regex ChecklistCancelRx();
    [GeneratedRegex(@"\bchecklist\s+status\b|\bwhere\s+are\s+we\s+in\s+the\s+checklist\b")] private static partial Regex ChecklistStatusRx();
    [GeneratedRegex(@"^(?:skip|skip\s+item|skip\s+it)$")] private static partial Regex ChecklistSkipRx();
    [GeneratedRegex(@"^(?:repeat|say\s+again|repeat\s+item)$")] private static partial Regex ChecklistRepeatRx();
    [GeneratedRegex(@"\bwhere\s+am\s+i\b|\bwhat\s+taxiway\s+am\s+i\s+on\b")] private static partial Regex WhereRx();
    [GeneratedRegex(@"\bwhat(?:'s|\s+is)?\s+next\b|\bwhat\s+next\b")] private static partial Regex NextRx();
    [GeneratedRegex(@"\b(?:taxi\s+route|what(?:'s|\s+is)\s+my\s+route)\b")] private static partial Regex RouteRx();

    public string Name => "phraseology";

    private static string? Runway(Match m)
    {
        if (!m.Groups["rn"].Success) return null;
        var side = m.Groups["rs"].Value switch { "left" or "l" => "L", "right" or "r" => "R", "centre" or "center" or "c" => "C", _ => "" };
        return int.Parse(m.Groups["rn"].Value).ToString("00") + side;
    }

    public ParseResult Parse(string text, IntentSource source, DateTime nowUtc, double confidence = 1.0)
    {
        if (string.IsNullOrWhiteSpace(text)) return ParseResult.Empty;
        var found = new List<Intent>();
        var t = SpokenNumbers.Normalize(text);
        var fromLog = source == IntentSource.BeyondAtcLog;
        var pilotHeading = false;

        // ---- taxi clearance (uses the raw text: names such as "Charlie One Two" are handled by the taxi parser) ----
        var taxi = SpokenTaxiParser.TryParse(text);
        if (taxi is not null) found.Add(new TaxiClearanceIntent(taxi.Via, taxi.HoldingPoint, taxi.HoldShort, taxi.Destination));

        // ---- pilot commands and queries ----
        if (!fromLog)
        {
            if (HeadingCommandParser.TryParse(text, out var hc) && hc is not null)
            {
                pilotHeading = true;
                found.Add(hc.Kind == HeadingCommandKind.Set ? new SetHeadingIntent(hc.Heading!.Value) : new CancelHeadingIntent());
            }
            ParseChecklist(t, found);
            if (WhereRx().IsMatch(t)) found.Add(new QueryIntent(QueryKind.WhereAmI));
            else if (NextRx().IsMatch(t)) found.Add(new QueryIntent(QueryKind.WhatsNext));
            else if (RouteRx().IsMatch(t)) found.Add(new QueryIntent(QueryKind.TaxiRoute));
        }

        // ---- ATC instructions ----
        if (taxi is null && HoldShortRx().Match(t) is { Success: true } hs && Runway(hs) is { } hsr) found.Add(new HoldShortIntent(hsr));
        if (CrossRx().Match(t) is { Success: true } cr && Runway(cr) is { } crr) found.Add(new CrossRunwayIntent(crr));
        if (LineUpRx().Match(t) is { Success: true } lu) found.Add(new LineUpIntent(Runway(lu)));
        if (TakeoffRx().Match(t) is { Success: true } to) found.Add(new TakeoffClearanceIntent(Runway(to)));
        if (LandRx().Match(t) is { Success: true } ld) found.Add(new LandingClearanceIntent(Runway(ld)));
        if (GoAroundRx().IsMatch(t)) found.Add(new GoAroundIntent());

        var alt = AltitudeRx().Match(t);
        if (alt.Success)
        {
            var action = alt.Groups["act"].Value switch { "climb" => AltitudeAction.Climb, "descend" => AltitudeAction.Descend, _ => AltitudeAction.Maintain };
            if (alt.Groups["fl"].Success) found.Add(new AltitudeInstructionIntent(action, FlightLevel: int.Parse(alt.Groups["fl"].Value)));
            else if (SpokenNumbers.ParseAltitudeFt(alt.Groups["alt"].Value) is { } ft && ft >= 100)
                found.Add(new AltitudeInstructionIntent(action, AltitudeFt: ft));
        }

        if (!pilotHeading && HeadingRx().Match(t) is { Success: true } hd)
        {
            var dir = hd.Groups["dir"].Value switch { "turn left" or "left" => TurnDirection.Left, "turn right" or "right" => TurnDirection.Right, _ => TurnDirection.Any };
            found.Add(new HeadingInstructionIntent(int.Parse(hd.Groups["h"].Value), dir));
        }
        if (SpeedRx().Match(t) is { Success: true } sp) found.Add(new SpeedInstructionIntent(int.Parse(sp.Groups["kt"].Value)));
        if (SquawkRx().Match(t) is { Success: true } sq) found.Add(new SquawkIntent(sq.Groups["code"].Value));

        if (ContactFreqRx().Match(t) is { Success: true } cf) found.Add(new FrequencyChangeIntent(cf.Groups["fac"].Value.Trim(), cf.Groups["freq"].Value));
        else if (ContactRx().Match(t) is { Success: true } c) found.Add(new FrequencyChangeIntent(c.Groups["fac"].Value.Trim()));

        if (found.Count == 0) return new ParseResult(Array.Empty<IntentEnvelope>(), text);
        return new ParseResult(found.Select(i => IntentEnvelope.Create(i, source, nowUtc, text, confidence)).ToList());
    }

    private static void ParseChecklist(string t, List<Intent> found)
    {
        if (ChecklistCancelRx().IsMatch(t)) { found.Add(new ChecklistIntent(ChecklistAction.Cancel)); return; }
        if (ChecklistStatusRx().IsMatch(t)) { found.Add(new ChecklistIntent(ChecklistAction.Status)); return; }
        if (ChecklistDoneRx().IsMatch(t)) { found.Add(new ChecklistIntent(ChecklistAction.Done)); return; }
        if (ChecklistSkipRx().IsMatch(t)) { found.Add(new ChecklistIntent(ChecklistAction.Skip)); return; }
        if (ChecklistRepeatRx().IsMatch(t)) { found.Add(new ChecklistIntent(ChecklistAction.Repeat)); return; }

        var start = ChecklistStartRx().Match(t);
        if (start.Success) { found.Add(new ChecklistIntent(ChecklistAction.Start, start.Groups["n"].Value.Trim())); return; }
        var named = ChecklistNamedRx().Match(t);
        if (named.Success) found.Add(new ChecklistIntent(ChecklistAction.Start, named.Groups["n"].Value.Trim()));
    }
}

/// <summary>Turns one BeyondATC log line into intents. ATC taxi text goes through the same grammar as everything else.</summary>
public sealed class BeyondAtcLogAdapter(PhraseologyAdapter phraseology)
{
    public ParseResult ParseLine(string line, DateTime nowUtc)
    {
        var ev = BeyondAtcLogParser.Parse(line);
        switch (ev.Kind)
        {
            case BeyondAtcEventKind.AtcInstruction:
                return phraseology.Parse(ev.Text, IntentSource.BeyondAtcLog, nowUtc);
            case BeyondAtcEventKind.Airport when ev.Icao is not null:
                return new ParseResult(new[] { IntentEnvelope.Create(new AirportDetectedIntent(ev.Icao), IntentSource.BeyondAtcLog, nowUtc, line) });
            default:
                return ParseResult.Empty;
        }
    }
}
