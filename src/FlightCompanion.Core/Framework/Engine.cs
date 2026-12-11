namespace FlightCompanion.Core.Framework;

public enum FlightPhase { Unknown, Parked, Taxi, Takeoff, Climb, Cruise, Descent, Approach, Landing }

/// <summary>Everything a module may know about the world at one moment. Time always comes from here, so replays behave like live flights.</summary>
public sealed record CopilotContext(DateTime NowUtc, TelemetrySnapshot? Telemetry, FlightPhase Phase, string? AirportIcao = null);

/// <summary>A module's current state in a fixed shape, for the UI and as context for an AI.</summary>
public sealed record ModuleStatus(string Module, string State, IReadOnlyDictionary<string, string> Facts);

/// <summary>
/// The contract every deterministic module follows: intents in, advisories out, status on request.
/// No module reads text, speaks, or touches the network.
/// </summary>
public interface ICopilotModule
{
    string Id { get; }
    bool Handles(Intent intent);
    IReadOnlyList<Advisory> OnIntent(IntentEnvelope envelope, CopilotContext context);
    IReadOnlyList<Advisory> OnTick(CopilotContext context);
    ModuleStatus Status { get; }
}

/// <summary>Cooldowns and ordering applied to everything the modules produce.</summary>
public sealed class AdvisoryPolicy
{
    private readonly Dictionary<string, DateTime> _last = new();

    public IReadOnlyList<Advisory> Filter(IEnumerable<Advisory> advisories, DateTime nowUtc)
    {
        var result = new List<Advisory>();
        foreach (var a in advisories.OrderByDescending(a => a.Priority))
        {
            var key = $"{a.Module}|{a.Code}|{a.Key}";
            var coolingDown = a.Cooldown is { } cd && cd > TimeSpan.Zero && a.Priority < AdvisoryPriority.Urgent
                              && _last.TryGetValue(key, out var last) && nowUtc - last < cd;
            if (coolingDown) continue;
            _last[key] = nowUtc;
            result.Add(a);
        }
        return result;
    }
}

/// <summary>Routes validated intents to the modules that handle them and applies the advisory policy.</summary>
public sealed class CopilotEngine
{
    private readonly List<ICopilotModule> _modules;
    private readonly AdvisoryPolicy _policy;

    public double MinSpeechConfidence { get; set; } = 0.6;

    public CopilotEngine(IEnumerable<ICopilotModule> modules, AdvisoryPolicy? policy = null)
    {
        _modules = modules.ToList();
        _policy = policy ?? new AdvisoryPolicy();
    }

    public IReadOnlyList<ICopilotModule> Modules => _modules;

    public IReadOnlyList<Advisory> Submit(IntentEnvelope envelope, CopilotContext context)
    {
        if (envelope.Source is IntentSource.Speech or IntentSource.Ai && envelope.Confidence < MinSpeechConfidence)
            return _policy.Filter(new[]
            {
                Advisory.Create("engine", AdvisoryCodes.EngineLowConfidence, AdvisoryPriority.Normal, "Say again?",
                    new Dictionary<string, string> { ["confidence"] = envelope.Confidence.ToString("F2") })
            }, context.NowUtc);

        var problems = IntentValidator.Validate(envelope.Intent);
        if (problems.Count > 0)
            return _policy.Filter(new[]
            {
                Advisory.Create("engine", AdvisoryCodes.EngineRejected, AdvisoryPriority.Info, "That instruction didn't make sense.",
                    new Dictionary<string, string> { ["reason"] = string.Join("; ", problems) }, spoken: false)
            }, context.NowUtc);

        var handlers = _modules.Where(m => m.Handles(envelope.Intent)).ToList();
        if (handlers.Count == 0)
            return _policy.Filter(new[]
            {
                Advisory.Create("engine", AdvisoryCodes.EngineUnhandled, AdvisoryPriority.Info, "No module handles that yet.",
                    new Dictionary<string, string> { ["intent"] = envelope.Intent.GetType().Name }, spoken: false)
            }, context.NowUtc);

        var all = new List<Advisory>();
        foreach (var m in handlers) all.AddRange(Guard(m, () => m.OnIntent(envelope, context)));
        return _policy.Filter(all, context.NowUtc);
    }

    public IReadOnlyList<Advisory> Tick(CopilotContext context)
    {
        var all = new List<Advisory>();
        foreach (var m in _modules) all.AddRange(Guard(m, () => m.OnTick(context)));
        return _policy.Filter(all, context.NowUtc);
    }

    public IReadOnlyList<ModuleStatus> Status() => _modules.Select(m => m.Status).ToList();

    private static IEnumerable<Advisory> Guard(ICopilotModule m, Func<IReadOnlyList<Advisory>> call)
    {
        try { return call(); }
        catch (Exception ex)
        {
            return new[]
            {
                Advisory.Create(m.Id, AdvisoryCodes.EngineModuleError, AdvisoryPriority.Info, "A module failed.",
                    new Dictionary<string, string> { ["error"] = ex.Message }, spoken: false)
            };
        }
    }
}

/// <summary>Deterministic flight phase from telemetry.</summary>
public sealed class PhaseDetector
{
    public FlightPhase Current { get; private set; } = FlightPhase.Unknown;

    public FlightPhase Update(TelemetrySnapshot s)
    {
        FlightPhase next;
        if (s.OnGround)
        {
            if (s.GroundSpeedKnots < 1) next = FlightPhase.Parked;
            else if (s.GroundSpeedKnots < 35) next = FlightPhase.Taxi;
            else next = Current is FlightPhase.Approach or FlightPhase.Landing or FlightPhase.Descent ? FlightPhase.Landing : FlightPhase.Takeoff;
        }
        else if (s.AglFt < 50 && Current is FlightPhase.Approach or FlightPhase.Landing) next = FlightPhase.Landing;
        else if (s.VerticalSpeedFpm > 300) next = FlightPhase.Climb;
        else if (s.VerticalSpeedFpm < -300) next = s.AglFt < 2000 ? FlightPhase.Approach : FlightPhase.Descent;
        else if (Current == FlightPhase.Approach && s.AglFt < 2000) next = FlightPhase.Approach;
        else if (Current == FlightPhase.Takeoff && s.AglFt < 200) next = FlightPhase.Takeoff;
        else next = FlightPhase.Cruise;

        Current = next;
        return next;
    }
}
