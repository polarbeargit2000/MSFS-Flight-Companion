namespace FlightCompanion.Core;

public static class HeadingMath
{
    public static double Normalize(double deg) => ((deg % 360) + 360) % 360;

    /// <summary>Positive = current heading is clockwise (right) of target.</summary>
    public static double SignedError(double currentDeg, double targetDeg) =>
        ((currentDeg - targetDeg + 540) % 360 + 360) % 360 - 180;
}

public static class Phrasing
{
    private static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

    /// <summary>Spoken heading, e.g. 230 -> "two three zero"; 0 and 360 -> "three six zero".</summary>
    public static string Heading(double deg)
    {
        var h = (int)Math.Round(HeadingMath.Normalize(deg));
        if (h == 0) h = 360;
        return string.Join(' ', h.ToString("000").Select(c => Digits[c - '0']));
    }
}

public static class CalloutText
{
    public static string Deviation(int target, double current, double errorDeg, double bankDeg, TurnTrend trend)
    {
        var dir = errorDeg > 0 ? "right" : "left";
        var fix = errorDeg > 0 ? "left" : "right";
        var h = Phrasing.Heading(target);
        var c = Phrasing.Heading(current);
        return trend switch
        {
            TurnTrend.Correcting => $"You're {dir} of heading {h}, currently {c}, and already turning back. Keep the turn coming to {h}.",
            TurnTrend.Holding => $"You're drifting {dir} of heading {h}, currently {c} with wings level. Turn {fix} to {h}.",
            _ => $"You're drifting {dir} of heading {h}, currently {c} with {BankPhrase(bankDeg)}. Level the wings and turn {fix} to {h}."
        };
    }

    public static string BankPhrase(double bankDeg)
    {
        var side = bankDeg > 0 ? "right" : "left";
        var a = Math.Abs(bankDeg);
        return a < 15 ? $"a slight {side} bank" : $"a {side} bank of {Math.Round(a)} degrees";
    }
}
