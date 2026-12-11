using System.Text;
using System.Text.RegularExpressions;

namespace FlightCompanion.Core;

public enum HeadingCommandKind { Set, Cancel }
public sealed record HeadingCommand(HeadingCommandKind Kind, int? Heading);

/// <summary>Deterministic parser for heading commands; the LLM is never needed for these.</summary>
public static partial class HeadingCommandParser
{
    private static readonly Dictionary<string, char> DigitWords = new()
    {
        ["zero"] = '0', ["oh"] = '0', ["o"] = '0', ["one"] = '1', ["two"] = '2', ["three"] = '3', ["tree"] = '3',
        ["four"] = '4', ["five"] = '5', ["fife"] = '5', ["six"] = '6', ["seven"] = '7', ["eight"] = '8',
        ["nine"] = '9', ["niner"] = '9'
    };

    // Number words that would make a partial digit parse wrong (e.g. "two thirty" must not become 2).
    private static readonly HashSet<string> BigNumberWords = new()
    {
        "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
        "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety", "hundred"
    };

    private static readonly HashSet<string> Filler = new() { "to", "of", "at", "the", "bug", "is", "be", "a" };

    [GeneratedRegex(@"\b(cancel|clear|remove|stop|forget)\b.*\bheading\b")]
    private static partial Regex CancelRx();

    public static bool TryParse(string? text, out HeadingCommand? command)
    {
        command = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var t = Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9 ]", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim();

        if (CancelRx().IsMatch(t)) { command = new(HeadingCommandKind.Cancel, null); return true; }

        var tokens = t.Split(' ');
        var i = Array.IndexOf(tokens, "heading");
        if (i < 0) return false;

        var digits = new StringBuilder();
        for (var j = i + 1; j < tokens.Length; j++)
        {
            var tok = tokens[j];
            if (tok.All(char.IsAsciiDigit)) digits.Append(tok);
            else if (DigitWords.TryGetValue(tok, out var c)) digits.Append(c);
            else if (BigNumberWords.Contains(tok)) return false;
            else if (digits.Length == 0 && Filler.Contains(tok)) continue;
            else break;
        }

        if (digits.Length is 0 or > 3) return false;
        var v = int.Parse(digits.ToString());
        if (v == 0) v = 360;
        if (v is < 1 or > 360) return false;

        command = new(HeadingCommandKind.Set, v);
        return true;
    }
}
