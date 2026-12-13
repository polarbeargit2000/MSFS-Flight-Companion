namespace FlightCompanion.Instructions;

/// <summary>
/// One instruction as it applies in one step, after carry-over. Target is null when no step up to this one sets it.
/// </summary>
/// <param name="IsNew">The target is set in this step itself (not carried over).</param>
/// <param name="IsLinked">The step that sets the target marked it as linked.</param>
/// <param name="OriginStep">1-based number of the step that sets the target.</param>
public sealed record ResolvedInstruction(Instruction Instruction, double? Target, bool IsNew, bool IsLinked, int? OriginStep)
{
    public bool IsCarriedOver => Target.HasValue && !IsNew;

    /// <summary>
    /// Must be met before moving on. Only linked instructions set in this step gate it: a carried-over instruction
    /// was already gated in the step that set it, so it still shows in the status but does not hold this step back.
    /// </summary>
    public bool IsGating => IsNew && IsLinked;
}

/// <summary>
/// The instructions in order, as steps, held in memory. Every step covers every registered instruction (all categories).
/// An instruction a step does not set carries over from the nearest earlier step that sets it. One step is the active
/// step: the one the <see cref="InstructionMonitor"/> tracks against the simulator. There is always at least one step.
/// Use from one thread.
/// </summary>
public sealed class InstructionSequence
{
    private readonly InstructionStore _store;
    private readonly List<InstructionStep> _steps = new() { new InstructionStep() };

    public InstructionSequence(InstructionStore store) => _store = store;

    public InstructionStore Store => _store;

    public int Count => _steps.Count;

    /// <summary>0-based index of the active step.</summary>
    public int ActiveIndex { get; private set; }

    public bool HasNext => ActiveIndex < _steps.Count - 1;

    public bool HasPrevious => ActiveIndex > 0;

    public InstructionStep GetStep(int index) => _steps[index];

    public InstructionStep ActiveStep => _steps[ActiveIndex];

    /// <summary>Raised after any edit or change of structure (not when only the active step changes).</summary>
    public event Action? Changed;

    /// <summary>Raised when the active step changes, with the old and new 0-based index.</summary>
    public event Action<int, int>? ActiveStepChanged;

    // ---- Steps ----

    /// <summary>Adds an empty step at the end and returns its 0-based index.</summary>
    public int AddStep()
    {
        _steps.Add(new InstructionStep());
        Changed?.Invoke();
        return _steps.Count - 1;
    }

    /// <summary>Removes a step. The last remaining step cannot be removed. Later steps now carry over from the steps before.</summary>
    public bool RemoveStep(int index)
    {
        if (_steps.Count <= 1 || index < 0 || index >= _steps.Count) return false;

        var oldActive = ActiveIndex;
        _steps.RemoveAt(index);
        if (index < ActiveIndex) ActiveIndex--;
        ActiveIndex = Math.Min(ActiveIndex, _steps.Count - 1);

        Changed?.Invoke();
        // The step the monitor tracks is now a different one whenever the active step itself was removed.
        if (index == oldActive) ActiveStepChanged?.Invoke(oldActive, ActiveIndex);
        return true;
    }

    /// <summary>Makes a step the active one. Returns false for an index that does not exist.</summary>
    public bool SetActive(int index)
    {
        if (index < 0 || index >= _steps.Count) return false;
        if (index == ActiveIndex) return true;
        var old = ActiveIndex;
        ActiveIndex = index;
        ActiveStepChanged?.Invoke(old, index);
        return true;
    }

    /// <summary>Back to a single empty step, which is active.</summary>
    public void Reset()
    {
        var old = ActiveIndex;
        _steps.Clear();
        _steps.Add(new InstructionStep());
        ActiveIndex = 0;
        Changed?.Invoke();
        ActiveStepChanged?.Invoke(old, 0);
    }

    // ---- Editing ----

    /// <summary>Sets (or replaces) an instruction in a step. Returns false and a message for the user when the value is not acceptable.</summary>
    public bool TrySetEntry(int stepIndex, Instruction instruction, double value, bool linked, out string error)
    {
        if (!instruction.TryNormalize(value, out var normalized, out error)) return false;
        _steps[stepIndex].Set(instruction.Id, new StepEntry(normalized, linked));
        Changed?.Invoke();
        return true;
    }

    /// <summary>Changes only the linked flag of an instruction the step already sets.</summary>
    public void SetLinked(int stepIndex, string instructionId, bool linked)
    {
        var step = _steps[stepIndex];
        if (step.Get(instructionId) is not { } entry || entry.Linked == linked) return;
        step.Set(instructionId, entry with { Linked = linked });
        Changed?.Invoke();
    }

    /// <summary>Removes an instruction from a step, so the step carries it over from an earlier step again.</summary>
    public void ClearEntry(int stepIndex, string instructionId)
    {
        if (_steps[stepIndex].Remove(instructionId)) Changed?.Invoke();
    }

    /// <summary>Removes everything the step sets, so it carries over everything.</summary>
    public void ClearStep(int stepIndex)
    {
        if (_steps[stepIndex].IsEmpty) return;
        _steps[stepIndex].Clear();
        Changed?.Invoke();
    }

    // ---- Carry-over ----

    public ResolvedInstruction Resolve(int stepIndex, Instruction instruction)
    {
        for (var i = stepIndex; i >= 0; i--)
        {
            if (_steps[i].Get(instruction.Id) is { } entry)
                return new ResolvedInstruction(instruction, entry.Target, i == stepIndex, entry.Linked, i + 1);
        }
        return new ResolvedInstruction(instruction, null, false, false, null);
    }

    /// <summary>Every registered instruction as it applies in the step, in store order.</summary>
    public IReadOnlyList<ResolvedInstruction> ResolveStep(int stepIndex) =>
        _store.All.Select(i => Resolve(stepIndex, i)).ToList();
}
