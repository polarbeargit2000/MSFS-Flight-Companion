using System.Globalization;

namespace FlightCompanion.Instructions;

public enum InstructionCategory { FlightAttitude, Waypoint, Taxi, Atc }

public enum InstructionStatus
{
    /// <summary>No target has been entered, so the instruction is not tracked.</summary>
    NotSet,
    /// <summary>A target is set but there is no fresh simulator data to compare it with.</summary>
    NoData,
    Matching,
    NotMatching
}

/// <summary>What the pilot should do to get back on the instruction. Machine readable, for later voice or AI use.</summary>
public enum Correction { None, TurnLeft, TurnRight, Climb, Descend, IncreaseSpeed, ReduceSpeed, PitchUp, PitchDown }

/// <summary>
/// What the instructions are compared with. Filled in by the host from the simulator; this module never reads the simulator.
/// Add new members at the end with default values when a later category needs more (position, ground speed, on-ground...).
/// </summary>
/// <param name="HeadingDeg">Heading in degrees 0 to 360. ATC headings are magnetic.</param>
/// <param name="AirspeedKnots">Indicated airspeed.</param>
/// <param name="AltitudeFt">Indicated altitude.</param>
public readonly record struct FlightState(double HeadingDeg, double AirspeedKnots, double AltitudeFt, double VerticalSpeedFpm);

/// <summary>The outcome of comparing one instruction with the flight state. Message is ready to show or speak.</summary>
public sealed record InstructionResult(
    string Id,
    InstructionCategory Category,
    string Name,
    InstructionStatus Status,
    double? Target,
    double? Current,
    Correction Action,
    string Message);

/// <summary>
/// One instruction with a single target value held in memory. Subclasses define the value's range, tolerance,
/// formatting and how it is compared with the flight state. New categories add new subclasses.
/// </summary>
public abstract class Instruction
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract InstructionCategory Category { get; }
    public abstract string Unit { get; }
    public abstract double MinValue { get; }
    public abstract double MaxValue { get; }

    /// <summary>How far the aircraft may be from the target and still count as matching.</summary>
    public double Tolerance { get; set; }

    /// <summary>The target, or null when not set.</summary>
    public double? Target { get; private set; }

    public bool IsSet => Target.HasValue;

    /// <summary>Text for a value of this instruction, for example "090°" or "+500 fpm".</summary>
    public abstract string Format(double value);

    /// <summary>Sets the target. Returns false and a message for the user when the value is not acceptable.</summary>
    public bool TrySet(double value, out string error)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < MinValue || value > MaxValue)
        {
            error = $"{Name} must be {Num(MinValue)} to {Num(MaxValue)} {Unit}";
            return false;
        }
        Target = Normalize(value);
        error = "";
        return true;
    }

    public void Clear() => Target = null;

    /// <summary>Compares the target with the flight state. A null state means there is no fresh simulator data.</summary>
    public InstructionResult Evaluate(FlightState? state)
    {
        if (Target is not { } target)
            return Result(InstructionStatus.NotSet, null, null, Correction.None, "No target set");
        if (state is not { } s)
            return Result(InstructionStatus.NoData, target, null, Correction.None, "No simulator data");
        return Check(target, s);
    }

    protected abstract InstructionResult Check(double target, FlightState state);

    protected virtual double Normalize(double value) => value;

    protected InstructionResult Result(InstructionStatus status, double? target, double? current, Correction action, string message) =>
        new(Id, Category, Name, status, target, current, action, message);

    protected static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
