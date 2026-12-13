namespace FlightCompanion.Instructions;

public readonly record struct InstructionSummary(int Active, int Matching, int NotMatching, int NoData);

/// <summary>
/// Compares every instruction in a store with the latest flight state. The host calls <see cref="Update"/> with fresh
/// simulator values and <see cref="Evaluate"/> on a timer. If the values are older than <see cref="StaleAfter"/>,
/// instructions report NoData instead of being judged against old numbers. Use from one thread.
/// </summary>
public sealed class InstructionMonitor
{
    private readonly InstructionStore _store;
    private readonly Dictionary<string, (InstructionStatus Status, Correction Action)> _last = new();
    private FlightState? _state;
    private DateTime _stateTimeUtc;

    public InstructionMonitor(InstructionStore store) => _store = store;

    /// <summary>How old the flight state may be before it is ignored.</summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Raised when an instruction's status changes (for example NotMatching to Matching), or the correction changes
    /// direction (turn right to turn left). Not raised on every evaluation.
    /// </summary>
    public event Action<InstructionResult>? ResultChanged;

    public void Update(FlightState state, DateTime nowUtc)
    {
        _state = state;
        _stateTimeUtc = nowUtc;
    }

    public IReadOnlyList<InstructionResult> Evaluate(DateTime nowUtc)
    {
        FlightState? state = _state is { } s && nowUtc - _stateTimeUtc <= StaleAfter ? s : null;

        var results = new List<InstructionResult>(_store.All.Count);
        foreach (var instruction in _store.All)
        {
            var result = instruction.Evaluate(state);
            results.Add(result);

            var previous = _last.TryGetValue(result.Id, out var p) ? p : (Status: InstructionStatus.NotSet, Action: Correction.None);
            if (previous.Status != result.Status || previous.Action != result.Action)
            {
                _last[result.Id] = (result.Status, result.Action);
                ResultChanged?.Invoke(result);
            }
        }
        return results;
    }

    public static InstructionSummary Summarize(IEnumerable<InstructionResult> results)
    {
        int active = 0, matching = 0, notMatching = 0, noData = 0;
        foreach (var r in results)
        {
            if (r.Status == InstructionStatus.NotSet) continue;
            active++;
            if (r.Status == InstructionStatus.Matching) matching++;
            else if (r.Status == InstructionStatus.NotMatching) notMatching++;
            else noData++;
        }
        return new InstructionSummary(active, matching, notMatching, noData);
    }
}
