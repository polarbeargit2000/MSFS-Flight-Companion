namespace FlightCompanion.Checklist;

public enum AutoCheckState
{
    /// <summary>The switch is off. Nothing is checked automatically.</summary>
    Off,
    /// <summary>No checklist is loaded.</summary>
    Idle,
    /// <summary>Working through the section; the current line is being verified.</summary>
    Checking,
    /// <summary>Stopped on the current line. It completes when the variable reaches the required state or the user confirms it.</summary>
    Holding,
    /// <summary>Every line of the section is checked. Auto-check has finished.</summary>
    SectionComplete
}

/// <summary>
/// Automatic checking for one <see cref="ChecklistSession"/>. The host calls <see cref="StepAsync"/> on a timer.
/// Each step looks at the current line only:
///  - confirm satisfied  -> the line is checked and the session moves to the next line;
///  - no confirm block, variable unreadable, or not in the required state -> hold on that line.
/// A held line keeps being re-read, so it completes either when the variable reaches the required state
/// or when the user presses Checked. Either way the following lines are then checked automatically.
/// When the last line of the section is checked the runner reports SectionComplete and stops.
/// The runner never touches the simulator itself: the host supplies <see cref="Reader"/>.
/// Call it from one thread (the UI thread).
/// </summary>
public sealed class AutoCheckRunner
{
    private readonly ChecklistSession _session;
    private bool _enabled = true;
    private AutoCheckState _state = AutoCheckState.Idle;
    private string _message = "";

    public AutoCheckRunner(ChecklistSession session)
    {
        _session = session;
        Publish(Compute(), "");
    }

    /// <summary>Reads the current value of a confirm block's variable. Null means no simulator link.</summary>
    public Func<ChecklistConfirm, Task<ConfirmReading>>? Reader { get; set; }

    /// <summary>The auto-check switch. On by default.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Publish(Compute(), value ? "Auto-check on" : "Auto-check off");
        }
    }

    public AutoCheckState State => _state;
    public string Message => _message;

    /// <summary>Raised when the state or the message changes (not on every tick).</summary>
    public event Action<AutoCheckState, string>? StatusChanged;

    /// <summary>Raised after the runner checked a line because the simulator confirmed it.</summary>
    public event Action<ChecklistItem, string>? ItemAutoChecked;

    /// <summary>Raised once when auto-check finishes a section.</summary>
    public event Action<ChecklistSection>? SectionFinished;

    public async Task StepAsync()
    {
        if (!_enabled) { Publish(AutoCheckState.Off, "Auto-check off"); return; }
        if (_session.Definition is null) { Publish(AutoCheckState.Idle, ""); return; }

        if (_session.IsSectionComplete)
        {
            var wasFinished = _state == AutoCheckState.SectionComplete;
            Publish(AutoCheckState.SectionComplete, $"Section complete: {_session.Section!.Name}");
            if (!wasFinished) SectionFinished?.Invoke(_session.Section!);
            return;
        }

        var item = _session.CurrentItem;
        if (item is null) { Publish(AutoCheckState.Idle, ""); return; }

        // The user moved onto a line that is already checked: go to the next line that still needs checking.
        if (_session.IsCurrentChecked)
        {
            MoveToNextUnchecked();
            Publish(AutoCheckState.Checking, "Checking...");
            return;
        }

        if (item.Confirm is not { } confirm)
        {
            Publish(AutoCheckState.Holding, $"Line {_session.ItemIndex + 1}: no simulator check defined, confirm manually");
            return;
        }

        if (Reader is null)
        {
            Publish(AutoCheckState.Holding, $"Line {_session.ItemIndex + 1}: no simulator link, confirm manually");
            return;
        }

        var sectionIndex = _session.SectionIndex;
        var itemIndex = _session.ItemIndex;
        var definition = _session.Definition;

        ConfirmReading reading;
        try { reading = await Reader(confirm); }
        catch (Exception ex) { reading = ConfirmReading.Fail(ex.Message); }

        // The user may have checked, moved, reset or reloaded while the read was in flight: drop the result.
        if (!ReferenceEquals(_session.Definition, definition) || _session.SectionIndex != sectionIndex ||
            _session.ItemIndex != itemIndex || _session.IsCurrentChecked || !_enabled)
            return;

        var result = ConfirmEvaluator.Evaluate(confirm, reading);
        if (result.Outcome != ConfirmOutcome.Satisfied)
        {
            var why = result.Outcome == ConfirmOutcome.Unreadable ? "cannot verify" : "not in state";
            Publish(AutoCheckState.Holding,
                $"Line {itemIndex + 1}: {why} - {result.Detail}. Waiting for the correct state or manual confirmation");
            return;
        }

        if (!_session.Check()) return;
        // Check() already advances when AutoAdvanceOnCheck is set; otherwise move on here.
        if (_session.ItemIndex == itemIndex && !_session.IsSectionComplete) _session.Next();
        ItemAutoChecked?.Invoke(item, result.Detail);

        if (_session.IsSectionComplete)
        {
            Publish(AutoCheckState.SectionComplete, $"Section complete: {_session.Section!.Name}");
            SectionFinished?.Invoke(_session.Section!);
        }
        else
        {
            Publish(AutoCheckState.Checking, "Checking...");
        }
    }

    private void MoveToNextUnchecked()
    {
        var count = _session.ItemCount;
        for (var i = _session.ItemIndex + 1; i < count; i++)
            if (!_session.IsChecked(i)) { _session.GoTo(i); return; }
        for (var i = 0; i < _session.ItemIndex; i++)
            if (!_session.IsChecked(i)) { _session.GoTo(i); return; }
    }

    private AutoCheckState Compute() =>
        !_enabled ? AutoCheckState.Off :
        _session.Definition is null ? AutoCheckState.Idle :
        _session.IsSectionComplete ? AutoCheckState.SectionComplete : AutoCheckState.Checking;

    private void Publish(AutoCheckState state, string message)
    {
        if (state == _state && message == _message) return;
        _state = state;
        _message = message;
        StatusChanged?.Invoke(state, message);
    }
}
