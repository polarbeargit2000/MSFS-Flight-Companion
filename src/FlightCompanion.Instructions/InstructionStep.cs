namespace FlightCompanion.Instructions;

/// <summary>One instruction value set in one step.</summary>
/// <param name="Linked">Must be met (together with the other linked instructions of the step) before the sequence moves on.</param>
public sealed record StepEntry(double Target, bool Linked);

/// <summary>
/// One step of a sequence. It holds only the instructions the user set in this step, by instruction id. Every other
/// instruction is carried over from an earlier step when the step is resolved. Edit through the <see cref="InstructionSequence"/>.
/// </summary>
public sealed class InstructionStep
{
    private readonly Dictionary<string, StepEntry> _entries = new();

    public IReadOnlyDictionary<string, StepEntry> Entries => _entries;

    public bool IsEmpty => _entries.Count == 0;

    public StepEntry? Get(string id) => _entries.TryGetValue(id, out var entry) ? entry : null;

    internal void Set(string id, StepEntry entry) => _entries[id] = entry;

    internal bool Remove(string id) => _entries.Remove(id);

    internal void Clear() => _entries.Clear();
}
