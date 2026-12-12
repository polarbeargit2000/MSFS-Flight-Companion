namespace FlightCompanion.Core.Framework;

/// <summary>
/// Heading target and deviation monitoring (the existing HeadingInstructor) behind the module contract.
/// Both a pilot's "set heading" and ATC's heading instruction set the target.
/// </summary>
public sealed class HeadingModule(HeadingInstructor? instructor = null) : ICopilotModule
{
    private readonly HeadingInstructor _inst = instructor ?? new HeadingInstructor();

    public string Id => "heading";
    public HeadingInstructor Instructor => _inst;

    public bool Handles(Intent intent) =>
        intent is SetHeadingIntent or CancelHeadingIntent or HeadingInstructionIntent or QueryIntent { Query: QueryKind.HeadingStatus };

    private static string[] HeadingTokens(int heading) => new[] { $"{Phrasing.Heading(heading)}|{heading:000}" };

    private Advisory FromEvent(InstructorEvent ev, int target)
    {
        var code = ev.Kind switch
        {
            InstructorEventKind.TargetSet => AdvisoryCodes.HeadingTargetSet,
            InstructorEventKind.TargetCancelled => AdvisoryCodes.HeadingCancelled,
            InstructorEventKind.Deviation => AdvisoryCodes.HeadingDeviation,
            _ => AdvisoryCodes.HeadingRecovered
        };
        var priority = ev.Kind == InstructorEventKind.Deviation ? AdvisoryPriority.Caution : AdvisoryPriority.Normal;
        var facts = new Dictionary<string, string> { ["target"] = target.ToString("000") };
        var required = new List<string>();
        if (ev.Kind != InstructorEventKind.TargetCancelled) required.AddRange(HeadingTokens(target));
        if (ev.ErrorDeg is double err)
        {
            facts["error_deg"] = err.ToString("+0.0;-0.0");
            facts["drift"] = err > 0 ? "right" : "left";
            if (ev.Kind == InstructorEventKind.Deviation) required.Add(err > 0 ? "right" : "left");
        }
        if (ev.Trend is { } trend) facts["trend"] = trend.ToString();
        return Advisory.Create(Id, code, priority, ev.Text, facts, required, key: target.ToString());
    }

    public IReadOnlyList<Advisory> OnIntent(IntentEnvelope envelope, CopilotContext context)
    {
        switch (envelope.Intent)
        {
            case SetHeadingIntent s: return new[] { FromEvent(_inst.SetTarget(s.Heading), s.Heading) };
            case HeadingInstructionIntent h: return new[] { FromEvent(_inst.SetTarget(h.Heading), h.Heading) };
            case CancelHeadingIntent:
                var cancelled = _inst.Cancel();
                return cancelled is null
                    ? new[] { Advisory.Create(Id, AdvisoryCodes.HeadingCancelled, AdvisoryPriority.Info, "No heading target is set.") }
                    : new[] { FromEvent(cancelled, 0) };
            case QueryIntent:
                return new[] { StatusAdvisory(context) };
            default: return Array.Empty<Advisory>();
        }
    }

    private Advisory StatusAdvisory(CopilotContext context)
    {
        if (_inst.Target is not int t) return Advisory.Create(Id, AdvisoryCodes.HeadingStatus, AdvisoryPriority.Normal, "No heading target is set.");
        var facts = new Dictionary<string, string> { ["target"] = t.ToString("000") };
        var text = $"Target heading {Phrasing.Heading(t)}.";
        if (context.Telemetry is { } s)
        {
            var err = HeadingMath.SignedError(s.MagneticHeadingDeg, t);
            facts["current"] = Math.Round(HeadingMath.Normalize(s.MagneticHeadingDeg)).ToString("000");
            facts["error_deg"] = err.ToString("+0.0;-0.0");
            text += $" Currently {Phrasing.Heading(s.MagneticHeadingDeg)}, {Math.Abs(Math.Round(err))} degrees {(err > 0 ? "right" : "left")} of it.";
        }
        return Advisory.Create(Id, AdvisoryCodes.HeadingStatus, AdvisoryPriority.Normal, text, facts, HeadingTokens(t));
    }

    public IReadOnlyList<Advisory> OnTick(CopilotContext context)
    {
        if (context.Telemetry is not { } s || _inst.Target is not int target) return Array.Empty<Advisory>();
        var ev = _inst.Update(s);
        return ev is null ? Array.Empty<Advisory>() : new[] { FromEvent(ev, target) };
    }

    public ModuleStatus Status
    {
        get
        {
            var facts = new Dictionary<string, string>();
            if (_inst.Target is int t) facts["target"] = t.ToString("000");
            if (_inst.LastError is double e) facts["error_deg"] = e.ToString("+0.0;-0.0");
            if (_inst.LastTrend is { } tr) facts["trend"] = tr.ToString();
            return new ModuleStatus(Id, _inst.Status.ToString(), facts);
        }
    }
}
