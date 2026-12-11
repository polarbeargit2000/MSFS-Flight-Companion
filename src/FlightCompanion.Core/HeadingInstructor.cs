namespace FlightCompanion.Core;

public enum InstructorStatus { Cancelled, Tracking, Deviating, Recovering }
public enum InstructorEventKind { TargetSet, TargetCancelled, Deviation, Recovered }
public enum TurnTrend { Correcting, Holding, Worsening }

public sealed record InstructorConfig(
    double ToleranceDeg = 8,
    double PersistenceSec = 4,
    double CooldownSec = 15,
    double RecoveryBandDeg = 5,
    double RecoveryPersistenceSec = 3);

public sealed record InstructorEvent(
    InstructorEventKind Kind, string Text, double? ErrorDeg = null, TurnTrend? Trend = null);

/// <summary>
/// Deterministic heading monitor. Time comes from snapshot timestamps, so replays behave like live flights.
/// Tracking -> (error beyond tolerance for persistence, cooldown elapsed) -> Deviating callout
/// Deviating -> (inside recovery band) -> Recovering -> (held for recovery persistence) -> Recovered, Tracking.
/// Between the recovery band and the tolerance nothing is announced (hysteresis).
/// </summary>
public sealed class HeadingInstructor(InstructorConfig? config = null)
{
    private readonly InstructorConfig _cfg = config ?? new InstructorConfig();
    private DateTime? _outSince;
    private DateTime? _inSince;
    private DateTime? _lastCallout;

    public int? Target { get; private set; }
    public InstructorStatus Status { get; private set; } = InstructorStatus.Cancelled;
    public double? LastError { get; private set; }
    public TurnTrend? LastTrend { get; private set; }

    public InstructorEvent SetTarget(int heading)
    {
        if (heading is < 1 or > 360) throw new ArgumentOutOfRangeException(nameof(heading), "Heading must be 1-360.");
        Target = heading;
        Status = InstructorStatus.Tracking;
        Reset();
        return new(InstructorEventKind.TargetSet, $"Roger, heading {Phrasing.Heading(heading)}.");
    }

    public InstructorEvent? Cancel()
    {
        if (Target is null) return null;
        Target = null;
        Status = InstructorStatus.Cancelled;
        Reset();
        return new(InstructorEventKind.TargetCancelled, "Heading target cancelled.");
    }

    public InstructorEvent? Apply(HeadingCommand command) =>
        command.Kind == HeadingCommandKind.Set ? SetTarget(command.Heading!.Value) : Cancel();

    private void Reset()
    {
        _outSince = _inSince = _lastCallout = null;
        LastError = null;
        LastTrend = null;
    }

    /// <summary>Toward = banking toward the target. Needs the pitch/bank sign check from Phase 1.</summary>
    public static TurnTrend TrendOf(double errorDeg, double bankDeg)
    {
        var toward = errorDeg > 0 ? -bankDeg : bankDeg;
        return toward > 3 ? TurnTrend.Correcting : toward < -3 ? TurnTrend.Worsening : TurnTrend.Holding;
    }

    private bool CooldownOk(DateTime now) =>
        _lastCallout is null || (now - _lastCallout.Value).TotalSeconds >= _cfg.CooldownSec;

    public InstructorEvent? Update(TelemetrySnapshot s)
    {
        if (Target is not int target) return null;

        var now = s.TimestampUtc;
        var err = HeadingMath.SignedError(s.MagneticHeadingDeg, target);
        var abs = Math.Abs(err);
        var trend = TrendOf(err, s.BankDeg);
        LastError = err;
        LastTrend = trend;

        switch (Status)
        {
            case InstructorStatus.Tracking:
                if (abs <= _cfg.ToleranceDeg) { _outSince = null; break; }
                _outSince ??= now;
                if ((now - _outSince.Value).TotalSeconds >= _cfg.PersistenceSec && CooldownOk(now))
                    return Callout(now, target, s, err, trend);
                break;

            case InstructorStatus.Deviating:
                if (abs <= _cfg.RecoveryBandDeg) { Status = InstructorStatus.Recovering; _inSince = now; }
                else if (abs > _cfg.ToleranceDeg && CooldownOk(now)) return Callout(now, target, s, err, trend);
                break;

            case InstructorStatus.Recovering:
                if (abs > _cfg.RecoveryBandDeg) { Status = InstructorStatus.Deviating; _inSince = null; }
                else if ((now - _inSince!.Value).TotalSeconds >= _cfg.RecoveryPersistenceSec)
                {
                    Status = InstructorStatus.Tracking;
                    _outSince = _inSince = null;
                    return new(InstructorEventKind.Recovered, $"Back on heading {Phrasing.Heading(target)}. Nice work.", err);
                }
                break;
        }
        return null;
    }

    private InstructorEvent Callout(DateTime now, int target, TelemetrySnapshot s, double err, TurnTrend trend)
    {
        _lastCallout = now;
        _inSince = null;
        Status = InstructorStatus.Deviating;
        return new(InstructorEventKind.Deviation,
            CalloutText.Deviation(target, s.MagneticHeadingDeg, err, s.BankDeg, trend), err, trend);
    }
}
