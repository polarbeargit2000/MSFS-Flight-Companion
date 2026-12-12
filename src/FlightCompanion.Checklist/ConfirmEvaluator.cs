namespace FlightCompanion.Checklist;

/// <summary>A variable value as read by the host. Ok is false when the value could not be read.</summary>
public readonly record struct ConfirmReading(bool Ok, double Value, string? Error)
{
    public static ConfirmReading Success(double value) => new(true, value, null);
    public static ConfirmReading Fail(string error) => new(false, 0, error);
}

public enum ConfirmOutcome
{
    /// <summary>The variable was read and satisfies the step's condition.</summary>
    Satisfied,
    /// <summary>The variable was read but is not in the required state yet.</summary>
    NotSatisfied,
    /// <summary>The variable could not be read, or the step's confirm block cannot be evaluated.</summary>
    Unreadable
}

public readonly record struct ConfirmResult(ConfirmOutcome Outcome, string Detail);

/// <summary>Compares a value read from the simulator with a step's confirm block. Pure logic, no simulator access.</summary>
public static class ConfirmEvaluator
{
    private const double AbsoluteTolerance = 0.001;
    private const double RelativeTolerance = 1e-6;

    public static ConfirmResult Evaluate(ChecklistConfirm confirm, ConfirmReading reading)
    {
        var label = Describe(confirm);

        if (confirm.Value is not { } target)
            return new(ConfirmOutcome.Unreadable, $"{label}: the step has no value to compare against");

        var op = confirm.Operator ?? "eq";
        if (op is not ("eq" or "ne" or "gt" or "ge" or "lt" or "le"))
            return new(ConfirmOutcome.Unreadable, $"{label}: unknown operator \"{op}\"");

        if (!reading.Ok)
            return new(ConfirmOutcome.Unreadable, $"{label}: cannot read ({reading.Error ?? "no data"})");

        var actual = reading.Value;
        var satisfied = op switch
        {
            "eq" => Equal(actual, target),
            "ne" => !Equal(actual, target),
            "gt" => actual > target,
            "ge" => actual >= target || Equal(actual, target),
            "lt" => actual < target,
            _ => actual <= target || Equal(actual, target)
        };

        var detail = $"{label} is {Format(actual)}, needs {Symbol(op)} {Format(target)}";
        return new(satisfied ? ConfirmOutcome.Satisfied : ConfirmOutcome.NotSatisfied, detail);
    }

    private static bool Equal(double a, double b) =>
        Math.Abs(a - b) <= Math.Max(AbsoluteTolerance, RelativeTolerance * Math.Abs(b));

    private static string Describe(ChecklistConfirm c) =>
        string.IsNullOrEmpty(c.Unit) ? $"{c.Kind} {c.Name}" : $"{c.Kind} {c.Name} ({c.Unit})";

    private static string Format(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Symbol(string op) => op switch
    {
        "eq" => "=", "ne" => "!=", "gt" => ">", "ge" => ">=", "lt" => "<", _ => "<="
    };
}
