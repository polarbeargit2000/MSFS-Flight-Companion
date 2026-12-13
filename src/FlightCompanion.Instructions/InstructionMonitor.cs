namespace FlightCompanion.Instructions;

/// <summary>The result of evaluating the active step once.</summary>
/// <param name="StepIndex">0-based index of the step that was evaluated.</param>
/// <param name="Results">One result per registered instruction, in store order (carry-over already applied).</param>
/// <param name="GatesTotal">How many instructions are linked in this step.</param>
/// <param name="GatesMet">How many of those are matching right now.</param>
/// <param name="AdvancedFromStep">0-based index of the step this evaluation moved on from, when auto-advance just happened.</param>
public sealed record StepEvaluation(
    int StepIndex,
    int StepCount,
    IReadOnlyList<InstructionResult> Results,
    int GatesTotal,
    int GatesMet,
    int? AdvancedFromStep)
{
    /// <summary>At least one instruction is linked and all of them are matching together.</summary>
    public bool Complete => GatesTotal > 0 && GatesMet == GatesTotal;

    public bool IsLastStep => StepIndex == StepCount - 1;

    /// <summary>Waiting for simulator data (no linked instruction can be judged yet).</summary>
    public bool WaitingForData => Results.Any(r => r.IsGating && r.Status == InstructionStatus.NoData);
}

/// <summary>
/// Tracks the active step of a sequence against the latest flight state. The host calls <see cref="Update"/> with fresh
/// simulator values and <see cref="Evaluate"/> on a timer. If the values are older than <see cref="StaleAfter"/>,
/// instructions report NoData instead of being judged against old numbers.
/// A step with linked instructions is complete when they are all matching together; with <see cref="AutoAdvance"/> on, the
/// sequence then moves to the next step (one step per evaluation). A step without linked instructions never advances
/// by itself. Use from one thread.
/// </summary>
public sealed class InstructionMonitor
{
    private readonly InstructionSequence _sequence;
    private readonly Dictionary<string, (InstructionStatus Status, Correction Action)> _last = new();
    private FlightState? _state;
    private DateTime _stateTimeUtc;
    private int? _holdStep;   // a step the user went back to on purpose: do not auto-advance out of it straight away

    public InstructionMonitor(InstructionSequence sequence)
    {
        _sequence = sequence;
        // Whatever the way the step changed (auto-advance, buttons, deletion), start the new step's reporting afresh.
        _sequence.ActiveStepChanged += (_, _) =>
        {
            _last.Clear();
            Last = null;
            _holdStep = null;
        };
    }

    public InstructionSequence Sequence => _sequence;

    /// <summary>How old the flight state may be before it is ignored.</summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Move to the next step by itself when the linked instructions of the active step are all matching.</summary>
    public bool AutoAdvance { get; set; } = true;

    /// <summary>The latest evaluation of the active step, or null before the first one and right after the step changed.</summary>
    public StepEvaluation? Last { get; private set; }

    /// <summary>
    /// Raised when an instruction's status changes (for example NotMatching to Matching), or the correction changes
    /// direction (turn right to turn left), and for every tracked instruction when a new step starts. Not raised on every evaluation.
    /// </summary>
    public event Action<InstructionResult>? ResultChanged;

    /// <summary>Raised when auto-advance moves on, with the old and new 0-based step index.</summary>
    public event Action<int, int>? StepAdvanced;

    public void Update(FlightState state, DateTime nowUtc)
    {
        _state = state;
        _stateTimeUtc = nowUtc;
    }

    public StepEvaluation Evaluate(DateTime nowUtc)
    {
        FlightState? state = _state is { } s && nowUtc - _stateTimeUtc <= StaleAfter ? s : null;

        var evaluation = EvaluateStep(_sequence.ActiveIndex, state, null);
        Notify(evaluation);

        // After going back on purpose the aircraft is usually still at that step's targets. Stay until it has left them
        // (the step is no longer complete) or the user moves on, instead of bouncing forward again.
        if (_holdStep == _sequence.ActiveIndex && !evaluation.Complete) _holdStep = null;

        if (AutoAdvance && evaluation.Complete && _sequence.HasNext && _holdStep != _sequence.ActiveIndex)
        {
            var from = _sequence.ActiveIndex;
            _sequence.SetActive(from + 1);     // clears the change tracking through ActiveStepChanged
            StepAdvanced?.Invoke(from, from + 1);
            evaluation = EvaluateStep(_sequence.ActiveIndex, state, from);
            Notify(evaluation);
        }

        Last = evaluation;
        return evaluation;
    }

    /// <summary>
    /// The active step can be left when it has no linked instructions, or when its linked instructions were all matching at
    /// the last evaluation, and there is a next step. Moving on is never forced: linked instructions must be met first.
    /// </summary>
    public bool CanGoNext => _sequence.HasNext && GateIsOpen();

    public bool CanGoPrevious => _sequence.HasPrevious;

    /// <summary>Moves to the next step if allowed; otherwise returns false and the reason.</summary>
    public bool TryGoNext(out string reason)
    {
        if (!_sequence.HasNext) { reason = "This is the last step"; return false; }
        if (!GateIsOpen()) { reason = "The linked instructions of this step are not all met yet"; return false; }
        reason = "";
        return _sequence.SetActive(_sequence.ActiveIndex + 1);
    }

    /// <summary>
    /// Goes back one step (to track its instructions again). Auto-advance will not leave that step again until the
    /// aircraft has moved off its linked targets, or the user moves on.
    /// </summary>
    public bool TryGoPrevious()
    {
        if (!_sequence.HasPrevious || !_sequence.SetActive(_sequence.ActiveIndex - 1)) return false;
        _holdStep = _sequence.ActiveIndex;   // after SetActive: its change notification clears the hold
        return true;
    }

    private bool GateIsOpen()
    {
        var gates = _sequence.ResolveStep(_sequence.ActiveIndex).Count(r => r.IsGating);
        if (gates == 0) return true;
        return Last is { } last && last.StepIndex == _sequence.ActiveIndex && last.Complete;
    }

    private StepEvaluation EvaluateStep(int stepIndex, FlightState? state, int? advancedFrom)
    {
        var results = new List<InstructionResult>();
        int gatesTotal = 0, gatesMet = 0;

        foreach (var resolved in _sequence.ResolveStep(stepIndex))
        {
            var result = resolved.Instruction.Evaluate(resolved.Target, state) with
            {
                IsCarriedOver = resolved.IsCarriedOver,
                IsGating = resolved.IsGating,
                OriginStep = resolved.OriginStep
            };
            results.Add(result);

            if (resolved.IsGating)
            {
                gatesTotal++;
                if (result.Status == InstructionStatus.Matching) gatesMet++;
            }
        }
        return new StepEvaluation(stepIndex, _sequence.Count, results, gatesTotal, gatesMet, advancedFrom);
    }

    private void Notify(StepEvaluation evaluation)
    {
        foreach (var result in evaluation.Results)
        {
            var previous = _last.TryGetValue(result.Id, out var p) ? p : (Status: InstructionStatus.NotSet, Action: Correction.None);
            if (previous.Status == result.Status && previous.Action == result.Action) continue;
            _last[result.Id] = (result.Status, result.Action);
            ResultChanged?.Invoke(result);
        }
    }
}
