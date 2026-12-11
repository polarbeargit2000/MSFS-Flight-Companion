using System.Text;
using System.Text.RegularExpressions;

namespace FlightCompanion.Core;

/// <summary>A taxi clearance: taxiway names in order, an optional destination and an optional hold-short runway.</summary>
public sealed record TaxiInstruction(
    IReadOnlyList<string> Via,
    string? Destination,
    string? HoldShort,
    string RawText,
    IReadOnlyList<string>? ListedVia = null,
    string? HoldingPoint = null);

public static class TaxiSpeech
{
    private static readonly string[] Letters =
    {
        "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima", "Mike",
        "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"
    };
    private static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

    /// <summary>"C12" becomes "Charlie one two"; "A" becomes "Alpha".</summary>
    public static string Name(string taxiway)
    {
        var parts = new List<string>();
        foreach (var c in taxiway.ToUpperInvariant())
        {
            if (c is >= 'A' and <= 'Z') parts.Add(Letters[c - 'A']);
            else if (c is >= '0' and <= '9') parts.Add(Digits[c - '0']);
        }
        return parts.Count == 0 ? taxiway : string.Join(' ', parts);
    }

    /// <summary>"18L" becomes "one eight left".</summary>
    public static string Runway(string runway)
    {
        var parts = new List<string>();
        foreach (var c in runway.ToUpperInvariant())
        {
            if (c is >= '0' and <= '9') parts.Add(Digits[c - '0']);
            else if (c == 'L') parts.Add("left");
            else if (c == 'R') parts.Add("right");
            else if (c == 'C') parts.Add("centre");
        }
        return string.Join(' ', parts);
    }

    public static string JoinNames(IReadOnlyList<string> names)
    {
        var spoken = names.Select(Name).ToList();
        return spoken.Count switch
        {
            0 => "",
            1 => spoken[0],
            _ => string.Join(", ", spoken.Take(spoken.Count - 1)) + " and " + spoken[^1]
        };
    }
}

/// <summary>
/// Turns spoken ATC taxi text into taxiway names: "taxi via Mike, Charlie, Charlie One Two, hold short runway One Eight Left"
/// becomes [M, C, C12] with hold short 18L. Works on typed digits and on spoken digit words.
/// </summary>
public static partial class SpokenTaxiParser
{
    private static readonly Dictionary<string, char> Nato = new()
    {
        ["alpha"] = 'A', ["alfa"] = 'A', ["bravo"] = 'B', ["charlie"] = 'C', ["delta"] = 'D', ["echo"] = 'E', ["foxtrot"] = 'F',
        ["golf"] = 'G', ["hotel"] = 'H', ["india"] = 'I', ["juliet"] = 'J', ["juliett"] = 'J', ["kilo"] = 'K', ["lima"] = 'L',
        ["mike"] = 'M', ["november"] = 'N', ["oscar"] = 'O', ["papa"] = 'P', ["quebec"] = 'Q', ["romeo"] = 'R', ["sierra"] = 'S',
        ["tango"] = 'T', ["uniform"] = 'U', ["victor"] = 'V', ["whiskey"] = 'W', ["whisky"] = 'W', ["xray"] = 'X', ["yankee"] = 'Y',
        ["zulu"] = 'Z'
    };

    private static readonly Dictionary<string, char> DigitWords = new()
    {
        ["zero"] = '0', ["one"] = '1', ["two"] = '2', ["three"] = '3', ["tree"] = '3', ["four"] = '4', ["five"] = '5', ["fife"] = '5',
        ["six"] = '6', ["seven"] = '7', ["eight"] = '8', ["nine"] = '9', ["niner"] = '9'
    };

    private static readonly HashSet<string> Stop = new() { "hold", "holding", "cross", "contact", "report", "expect", "monitor", "runway", "give" };

    [GeneratedRegex(@"\btaxi\b(?<to>.*?)\bvia\b(?<via>.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TaxiVia();

    [GeneratedRegex(@"\bhold(?:ing)?\s+short(?:\s+of)?\s+(?:runway\s+)?(?<rwy>[a-z0-9 ]+)", RegexOptions.IgnoreCase)]
    private static partial Regex HoldShortRx();

    private static string Clean(string s)
    {
        var t = Regex.Replace(s.ToLowerInvariant().Replace("x-ray", "xray"), @"[^a-z0-9,; ]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    [GeneratedRegex(@"\bholding\s+point\s+(?<pt>[^,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex HoldingPointRx();

    [GeneratedRegex(@"\brunway\s+(?<rwy>[a-z0-9 ]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RunwayRx();

    public static TaxiInstruction? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = TaxiVia().Match(text);
        if (!m.Success) return null;

        var listed = ParseNames(Clean(m.Groups["via"].Value));
        if (listed.Count == 0) return null;

        // BeyondATC lists a taxiway once per leg ("B, B, B"); the route to follow is the run of distinct names.
        var via = new List<string>();
        foreach (var name in listed)
            if (via.Count == 0 || via[^1] != name) via.Add(name);

        var toRaw = m.Groups["to"].Value;
        var toText = Regex.Replace(toRaw, @"^\s*(to|the)\s+", "", RegexOptions.IgnoreCase).Trim().TrimEnd(',', ' ');

        string? holdingPoint = null;
        var hp = HoldingPointRx().Match(toRaw);
        if (hp.Success) holdingPoint = ParseNames(Clean(hp.Groups["pt"].Value)).FirstOrDefault();

        string? hold = null;
        var h = HoldShortRx().Match(text);
        if (h.Success) hold = ParseRunway(Clean(h.Groups["rwy"].Value));
        else if (hp.Success)
        {
            var r = RunwayRx().Match(toRaw);
            if (r.Success) hold = ParseRunway(Clean(r.Groups["rwy"].Value));
        }

        return new TaxiInstruction(via, toText.Length == 0 ? null : toText, hold, text.Trim(), listed, holdingPoint);
    }

    private static List<string> ParseNames(string route)
    {
        var names = new List<string>();
        StringBuilder? cur = null;
        void Flush() { if (cur is not null) { names.Add(cur.ToString()); cur = null; } }

        foreach (var token in route.Replace(",", " , ").Replace(";", " , ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == ",") { Flush(); continue; }
            if (Stop.Contains(token)) break;
            if (Nato.TryGetValue(token, out var letter)) { Flush(); cur = new StringBuilder().Append(letter); }
            else if (cur is not null && DigitWords.TryGetValue(token, out var d)) cur.Append(d);
            else if (cur is not null && token.All(char.IsAsciiDigit)) cur.Append(token);
            else if (Regex.IsMatch(token, @"^[a-z]\d*$")) { Flush(); cur = new StringBuilder(token.ToUpperInvariant()); }
            else if (token is "and" or "then") Flush();
            // other words (taxiway, via, the) are ignored
        }
        Flush();
        return names;
    }

    [GeneratedRegex(@"^\s*(?<n>\d{1,2})\s?(?<s>left|right|centre|center|[lrc])?(?![a-z])")]
    private static partial Regex TypedRunway();

    private static string? ParseRunway(string text)
    {
        var typed = TypedRunway().Match(text);
        if (typed.Success)
        {
            var suffix = typed.Groups["s"].Value switch
            {
                "left" or "l" => "L",
                "right" or "r" => "R",
                "centre" or "center" or "c" => "C",
                _ => ""
            };
            return typed.Groups["n"].Value.PadLeft(2, '0') + suffix;
        }

        var digits = new StringBuilder();
        var side = "";
        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (DigitWords.TryGetValue(token, out var d)) { if (digits.Length < 2) digits.Append(d); }
            else if (token is "left" or "l") { side = "L"; break; }
            else if (token is "right" or "r") { side = "R"; break; }
            else if (token is "center" or "centre" or "c") { side = "C"; break; }
            else break;
        }
        return digits.Length == 0 ? null : digits.ToString().PadLeft(2, '0') + side;
    }
}

/// <summary>Follows the assigned route as the aircraft moves from taxiway to taxiway.</summary>
public sealed class TaxiRouteFollower
{
    public TaxiInstruction? Route { get; private set; }

    /// <summary>Index of the route entry the aircraft is on; -1 until it reaches the first one.</summary>
    public int Index { get; private set; } = -1;

    private static string Norm(string s) => s.Replace(" ", "").ToUpperInvariant();

    public void SetRoute(TaxiInstruction? route) { Route = route; Index = -1; }

    public void Update(TaxiState state)
    {
        if (Route is null || state.Segment is null) return;
        var name = Norm(state.Segment.Name);
        for (var i = Math.Max(Index, 0); i < Route.Via.Count; i++)
            if (Norm(Route.Via[i]) == name) { Index = i; return; }
    }

    public bool IsOffRoute(TaxiState state) =>
        Route is { Via.Count: > 0 } && state.Segment is not null && !Route.Via.Any(v => Norm(v) == Norm(state.Segment.Name));

    public string? NextName => Route is not null && Index + 1 < Route.Via.Count ? Route.Via[Index + 1] : null;
}

public sealed record TaxiNarration(string Where, string Going, string Next);

/// <summary>Builds the three statements: where am I, where am I going, what is next.</summary>
public static class TaxiNarrator
{
    private static string Norm(string s) => s.Replace(" ", "").ToUpperInvariant();

    private static string HoldingSuffix(TaxiInstruction route) =>
        route.HoldingPoint is { } hp
            ? $", to holding point {TaxiSpeech.Name(hp)}" + (route.HoldShort is { } r ? $" for runway {TaxiSpeech.Runway(r)}" : "")
            : "";

    public static string Distance(double metres)
    {
        var rounded = metres < 100 ? Math.Max(10, Math.Round(metres / 10) * 10) : Math.Round(metres / 50) * 50;
        return $"about {rounded:0} metres";
    }

    private static string Describe(TaxiSegment s) => s.Type switch
    {
        TaxiPathType.Runway => "You're on the runway.",
        TaxiPathType.Parking => "You're on the parking area.",
        _ when string.IsNullOrWhiteSpace(s.Name) => "You're on an unnamed taxiway.",
        _ => $"You're on taxiway {TaxiSpeech.Name(s.Name)}."
    };

    public static TaxiNarration Describe(TaxiState state, TaxiRouteFollower follower)
    {
        var where = state.OnNetwork && state.Segment is not null ? Describe(state.Segment) : "You're not on a known taxiway.";

        var route = follower.Route;
        var going = route is { Via.Count: > 0 }
            ? $"ATC instructed you to taxi via {TaxiSpeech.JoinNames(route.Via)}{HoldingSuffix(route)}."
            : "No taxi route has been given.";

        string next;
        if (!state.OnNetwork || state.Segment is null)
            next = route is { Via.Count: > 0 } ? $"Get onto taxiway {TaxiSpeech.Name(route.Via[0])}." : "Find a taxiway to follow.";
        else if (route is null || route.Via.Count == 0)
            next = "There is no route to follow yet.";
        else if (follower.IsOffRoute(state))
            next = $"Taxiway {TaxiSpeech.Name(state.Segment.Name)} is not on your cleared route.";
        else if (follower.NextName is not { } nextName)
            next = route.HoldingPoint is { } hp
                ? $"Continue to holding point {TaxiSpeech.Name(hp)}" + (route.HoldShort is { } r ? $" for runway {TaxiSpeech.Runway(r)}." : ".")
                : route.HoldShort is { } hs
                    ? $"Continue to the hold short point for runway {TaxiSpeech.Runway(hs)}."
                    : "This is the last taxiway on your route.";
        else
        {
            var option = state.Options.FirstOrDefault(o => Norm(o.Segment.Name) == Norm(nextName));
            var target = TaxiSpeech.Name(nextName);
            if (option is null)
                next = $"Continue on {TaxiSpeech.Name(state.Segment.Name)}; next on your route is {target}.";
            else if (option.TurnWord == "straight on")
                next = $"Continue straight onto {target} in {Distance(state.DistanceToAheadNodeM)}.";
            else
                next = $"Continue straight, then {option.TurnWord} onto {target} in {Distance(state.DistanceToAheadNodeM)}.";
        }
        return new TaxiNarration(where, going, next);
    }
}
