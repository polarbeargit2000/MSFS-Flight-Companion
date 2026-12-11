using System.Text;
using System.Text.RegularExpressions;

namespace FlightCompanion.Core.Framework;

/// <summary>
/// Turns spoken or typed numbers into plain digits: "runway one eight left" -> "runway 18 left",
/// "squawk four five two one" -> "squawk 4521", "one two one decimal seven five" -> "121.75".
/// "thousand" and "hundred" stay as words for ParseAltitudeFt.
/// </summary>
public static partial class SpokenNumbers
{
    private static readonly Dictionary<string, char> Digit = new()
    {
        ["zero"] = '0', ["one"] = '1', ["two"] = '2', ["three"] = '3', ["tree"] = '3', ["four"] = '4', ["five"] = '5',
        ["fife"] = '5', ["six"] = '6', ["seven"] = '7', ["eight"] = '8', ["nine"] = '9', ["niner"] = '9'
    };

    [GeneratedRegex(@"(?<=\d),(?=\d{3}\b)")] private static partial Regex ThousandsComma();
    [GeneratedRegex(@"^\d+(\.\d+)?$")] private static partial Regex NumberToken();

    public static string Normalize(string text)
    {
        var tokens = ThousandsComma().Replace(text.ToLowerInvariant(), "")
            .Split(new[] { ' ', '\t', ',', ';', ':', '?', '!' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.TrimEnd('.'))
            .Where(t => t.Length > 0)
            .ToList();

        var output = new List<string>();
        var number = new StringBuilder();
        void Flush() { if (number.Length > 0) { output.Add(number.ToString()); number.Clear(); } }

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (Digit.TryGetValue(t, out var d)) number.Append(d);
            else if (NumberToken().IsMatch(t)) number.Append(t);
            else if ((t is "decimal" or "point") && number.Length > 0 && i + 1 < tokens.Count
                     && (Digit.ContainsKey(tokens[i + 1]) || NumberToken().IsMatch(tokens[i + 1]))) number.Append('.');
            else { Flush(); output.Add(t); }
        }
        Flush();
        return string.Join(' ', output);
    }

    [GeneratedRegex(@"^\s*(?<a>\d+)\s*thousand(?:\s*(?<b>\d+)\s*hundred)?\s*$")] private static partial Regex Thousands();
    [GeneratedRegex(@"^\s*(?<a>\d+)\s*hundred\s*$")] private static partial Regex Hundreds();
    [GeneratedRegex(@"^\s*(?<n>\d{3,5})\s*$")] private static partial Regex Plain();

    /// <summary>"3 thousand" -> 3000, "5 thousand 5 hundred" -> 5500, "12 hundred" -> 1200, "2500" -> 2500.</summary>
    public static int? ParseAltitudeFt(string normalizedPhrase)
    {
        var m = Thousands().Match(normalizedPhrase);
        if (m.Success) return int.Parse(m.Groups["a"].Value) * 1000 + (m.Groups["b"].Success ? int.Parse(m.Groups["b"].Value) * 100 : 0);
        m = Hundreds().Match(normalizedPhrase);
        if (m.Success) return int.Parse(m.Groups["a"].Value) * 100;
        m = Plain().Match(normalizedPhrase);
        return m.Success ? int.Parse(m.Groups["n"].Value) : null;
    }
}
