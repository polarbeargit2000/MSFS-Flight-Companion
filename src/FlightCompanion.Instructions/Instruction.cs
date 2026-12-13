using System.Globalization;

namespace FlightCompanion.Instructions;

public enum InstructionCategory { FlightAttitude, Waypoint, Taxi, Atc }

public enum InstructionStatus
{
    /// <summary>No target applies to this step (none set here, none carried over), so nothing is tracked.</summary>
    NotSet,
    /// <summary>A target applies but there is no fresh simulator data to compare it with.</summary>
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
/// <param name="IsCarriedOver">The target comes from an earlier step because this step sets none.</param>
/// <param name="IsGating">The target is set in this step and linked: it must be met before the sequence moves on.</param>
/// <param name="OriginStep">1-based number of the step the target is set in.</param>
public sealed record InstructionResult(
    string Id,
    InstructionCategory Category,
    string Name,
    InstructionStatus Status,
    double? Target,
    double? Current,
    Correction Action,
    string Message,
    bool IsCarriedOver = false,
    bool IsGating = false,
    int? OriginStep = null);

/// <summary>
/// The definition of one kind of instruction: its range, tolerance, formatting and how a target is compared with the
/// flight state. It holds no target itself: targets live in the steps of an <see cref="InstructionSequence"/>.
/// New categories add new subclasses and register them in the <see cref="InstructionStore"/>.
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

    /// <summary>Text for a value of this instruction, for example "090°" or "+500 fpm".</summary>
    public abstract string Format(double value);

    /// <summary>Checks a value typed by the user. Returns false and a message for the user when it is not acceptable.</summary>
    public bool TryNormalize(double value, out double normalized, out string error)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < MinValue || value > MaxValue)
        {
            normalized = 0;
            error = $"{Name} must be {Num(MinValue)} to {Num(MaxValue)} {Unit}";
            return false;
        }
        normalized = Normalize(value);
        error = "";
        return true;
    }

    /// <summary>Compares a target with the flight state. A null target means none applies; a null state means no fresh simulator data.</summary>
    public InstructionResult Evaluate(double? target, FlightState? state)
    {
        if (target is not { } t)
            return Result(InstructionStatus.NotSet, null, null, Correction.None, "No target set");
        if (state is not { } s)
            return Result(InstructionStatus.NoData, t, null, Correction.None, "No simulator data");
        return Check(t, s);
    }

    protected abstract InstructionResult Check(double target, FlightState state);

    protected virtual double Normalize(double value) => value;

    protected InstructionResult Result(InstructionStatus status, double? target, double? current, Correction action, string message) =>
        new(Id, Category, Name, status, target, current, action, message);

    protected static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
