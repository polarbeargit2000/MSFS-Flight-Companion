using System.Text.RegularExpressions;

namespace FlightCompanion.Core;

public static partial class TextCleaning
{
    [GeneratedRegex("<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ClosedThink();

    [GeneratedRegex("<think>.*$", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex UnclosedThink();

    /// <summary>Removes model reasoning so it is never spoken: closed blocks, an unclosed block, or a stray closing tag.</summary>
    public static string StripThinking(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = ClosedThink().Replace(text, "");
        s = UnclosedThink().Replace(s, "");
        var stray = s.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (stray >= 0) s = s[(stray + "</think>".Length)..];
        return s.Trim();
    }
}
