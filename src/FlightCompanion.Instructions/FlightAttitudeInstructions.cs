using System.Globalization;

namespace FlightCompanion.Instructions;

/// <summary>Heading in degrees. Turns the shortest way round to reach it.</summary>
public sealed class HeadingInstruction : Instruction
{
    public HeadingInstruction() => Tolerance = 5;

    public override string Id => "attitude.heading";
    public override string Name => "Heading";
    public override InstructionCategory Category => InstructionCategory.FlightAttitude;
    public override string Unit => "deg";
    public override double MinValue => 0;
    public override double MaxValue => 360;

    // 360 and 0 are the same heading; keep it in 0 to 360 exclusive.
    protected override double Normalize(double value) => value % 360;

    public override string Format(double value)
    {
        var rounded = (int)Math.Round(value) % 360;
        if (rounded <= 0) rounded += 360;   // north reads 360, not 000
        return rounded.ToString("000", CultureInfo.InvariantCulture) + "°";
    }

    protected override InstructionResult Check(double target, FlightState state)
    {
        var error = Wrap180(target - state.HeadingDeg);
        if (Math.Abs(error) <= Tolerance)
            return Result(InstructionStatus.Matching, target, state.HeadingDeg, Correction.None, "On heading");

        var right = error > 0;
        return Result(InstructionStatus.NotMatching, target, state.HeadingDeg,
            right ? Correction.TurnRight : Correction.TurnLeft,
            $"Turn {(right ? "right" : "left")} {Math.Abs(error).ToString("0", CultureInfo.InvariantCulture)}° to heading {Format(target)}");
    }

    // Signed shortest difference, -180 to +180.
    private static double Wrap180(double degrees) => ((degrees + 180) % 360 + 360) % 360 - 180;
}

/// <summary>Indicated airspeed in knots.</summary>
public sealed class AirspeedInstruction : Instruction
{
    public AirspeedInstruction() => Tolerance = 5;

    public override string Id => "attitude.airspeed";
    public override string Name => "Airspeed";
    public override InstructionCategory Category => InstructionCategory.FlightAttitude;
    public override string Unit => "kt";
    public override double MinValue => 1;
    public override double MaxValue => 1500;

    public override string Format(double value) => value.ToString("0", CultureInfo.InvariantCulture) + " kt";

    protected override InstructionResult Check(double target, FlightState state)
    {
        var error = target - state.AirspeedKnots;
        if (Math.Abs(error) <= Tolerance)
            return Result(InstructionStatus.Matching, target, state.AirspeedKnots, Correction.None, "On speed");

        var faster = error > 0;
        return Result(InstructionStatus.NotMatching, target, state.AirspeedKnots,
            faster ? Correction.IncreaseSpeed : Correction.ReduceSpeed,
            $"{(faster ? "Increase" : "Reduce")} speed by {Math.Abs(error).ToString("0", CultureInfo.InvariantCulture)} kt to {Format(target)}");
    }
}

/// <summary>Indicated altitude in feet.</summary>
public sealed class AltitudeInstruction : Instruction
{
    public AltitudeInstruction() => Tolerance = 100;

    public override string Id => "attitude.altitude";
    public override string Name => "Altitude";
    public override InstructionCategory Category => InstructionCategory.FlightAttitude;
    public override string Unit => "ft";
    public override double MinValue => -2000;
    public override double MaxValue => 100000;

    public override string Format(double value) => value.ToString("0", CultureInfo.InvariantCulture) + " ft";

    protected override InstructionResult Check(double target, FlightState state)
    {
        var error = target - state.AltitudeFt;
        if (Math.Abs(error) <= Tolerance)
            return Result(InstructionStatus.Matching, target, state.AltitudeFt, Correction.None, "At altitude");

        var climb = error > 0;
        return Result(InstructionStatus.NotMatching, target, state.AltitudeFt,
            climb ? Correction.Climb : Correction.Descend,
            $"{(climb ? "Climb" : "Descend")} {Math.Abs(error).ToString("0", CultureInfo.InvariantCulture)} ft to {Format(target)}");
    }
}

/// <summary>Vertical speed in feet per minute. Positive climbs, negative descends, 0 is level flight.</summary>
public sealed class VerticalSpeedInstruction : Instruction
{
    public VerticalSpeedInstruction() => Tolerance = 100;

    public override string Id => "attitude.verticalspeed";
    public override string Name => "Vertical speed";
    public override InstructionCategory Category => InstructionCategory.FlightAttitude;
    public override string Unit => "fpm";
    public override double MinValue => -10000;
    public override double MaxValue => 10000;

    public override string Format(double value)
    {
        var rounded = Math.Round(value);
        if (rounded == 0) return "0 fpm";
        return (rounded > 0 ? "+" : "-") + Math.Abs(rounded).ToString("0", CultureInfo.InvariantCulture) + " fpm";
    }

    protected override InstructionResult Check(double target, FlightState state)
    {
        var error = target - state.VerticalSpeedFpm;
        if (Math.Abs(error) <= Tolerance)
            return Result(InstructionStatus.Matching, target, state.VerticalSpeedFpm, Correction.None, "On vertical speed");

        var up = error > 0;
        var goal = Math.Round(target) == 0 ? "level flight (0 fpm)" : Format(target);
        return Result(InstructionStatus.NotMatching, target, state.VerticalSpeedFpm,
            up ? Correction.PitchUp : Correction.PitchDown,
            $"Pitch {(up ? "up" : "down")}: {(up ? "increase" : "decrease")} vertical speed by {Math.Abs(error).ToString("0", CultureInfo.InvariantCulture)} fpm to {goal}");
    }
}
