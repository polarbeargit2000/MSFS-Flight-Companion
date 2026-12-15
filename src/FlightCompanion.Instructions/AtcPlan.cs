namespace FlightCompanion.Instructions;

/// <summary>
/// The ATC side of the instructions, kept apart from your own sequence: the full instruction, its step by step split
/// and the final instruction (the comparison with your sequence). Your sequence is only changed by <see cref="TryApply"/>,
/// which the user must ask for. The comparison is redone whenever your sequence or its active step changes.
/// Use from one thread.
/// </summary>
public sealed class AtcPlan
{
    private readonly InstructionStore _store;
    private readonly InstructionSequence _plan;
    private bool _applying;

    public AtcPlan(InstructionStore store, InstructionSequence plan)
    {
        _store = store;
        _plan = plan;
        _plan.Changed += OnPlanChanged;
        _plan.ActiveStepChanged += (_, _) => OnPlanChanged();
    }

    /// <summary>Part 1: the full instruction, in the fixed format. Null until one is set.</summary>
    public AtcClearance? Clearance { get; private set; }

    /// <summary>Part 2: the full instruction split into steps.</summary>
    public IReadOnlyList<AtcStep> Steps { get; private set; } = Array.Empty<AtcStep>();

    /// <summary>Part 3: the comparison with your sequence and the final instruction. Null until an instruction is set.</summary>
    public AtcMergeResult? Merge { get; private set; }

    /// <summary>Raised after the instruction is set, cleared or applied, and when the comparison is redone.</summary>
    public event Action? Changed;

    /// <summary>Checks the clearance, splits it and compares it with your sequence. On failure nothing changes.</summary>
    public bool TrySet(AtcClearance input, out IReadOnlyList<string> errors)
    {
        if (!AtcClearanceFormat.TryNormalize(input, out var clearance, out errors)) return false;
        Accept(clearance!);
        return true;
    }

    /// <summary>The same, from JSON in the fixed format (what speech recognition will produce).</summary>
    public bool TrySetJson(string json, out AtcClearance? clearance, out IReadOnlyList<string> errors)
    {
        if (!AtcClearanceFormat.TryParse(json, out clearance, out errors)) return false;
        Accept(clearance!);
        return true;
    }

    public void Clear()
    {
        Clearance = null;
        Steps = Array.Empty<AtcStep>();
        Merge = null;
        Changed?.Invoke();
    }

    /// <summary>Replaces your sequence, from its active step onward, with the final instruction. Call only after the user confirmed.</summary>
    public bool TryApply(out string error)
    {
        if (Merge is null)
        {
            error = "There is no ATC instruction to apply.";
            return false;
        }

        _applying = true;
        bool ok;
        try { ok = AtcMerger.TryApply(Merge, _plan, out error); }
        finally { _applying = false; }

        Remerge();
        Changed?.Invoke();
        return ok;
    }

    private void Accept(AtcClearance clearance)
    {
        Clearance = clearance;
        Steps = AtcSplitter.Split(clearance, _store);
        Remerge();
        Changed?.Invoke();
    }

    private void Remerge() => Merge = Clearance is null ? null : AtcMerger.Merge(_plan, Steps);

    private void OnPlanChanged()
    {
        if (_applying || Clearance is null) return;
        Remerge();
        Changed?.Invoke();
    }
}
