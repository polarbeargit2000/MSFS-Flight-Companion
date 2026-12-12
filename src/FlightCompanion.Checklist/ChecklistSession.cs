namespace FlightCompanion.Checklist;

/// <summary>
/// Run state for one checklist: which section and item is current and which items are checked.
/// Checked state is kept per section while a checklist stays loaded and cleared when it is loaded again.
/// Not thread-safe; call it from one thread (the UI thread).
/// </summary>
public sealed class ChecklistSession
{
    private bool[][] _checked = [];

    public ChecklistDefinition? Definition { get; private set; }
    public int SectionIndex { get; private set; }
    public int ItemIndex { get; private set; }

    /// <summary>When true, Check() also moves to the next item (the last item stays current).</summary>
    public bool AutoAdvanceOnCheck { get; set; } = true;

    public event Action? Changed;

    public ChecklistSection? Section => Definition?.Sections[SectionIndex];
    public int ItemCount => Section?.Items.Count ?? 0;
    public ChecklistItem? CurrentItem => Section is { } s && s.Items.Count > 0 ? s.Items[ItemIndex] : null;
    public int CheckedCount => Definition is null ? 0 : _checked[SectionIndex].Count(c => c);
    public bool IsSectionComplete => ItemCount > 0 && CheckedCount == ItemCount;
    public bool IsCurrentChecked => IsChecked(ItemIndex);

    public bool IsChecked(int itemIndex) =>
        Definition is not null && itemIndex >= 0 && itemIndex < _checked[SectionIndex].Length && _checked[SectionIndex][itemIndex];

    /// <summary>Loads a checklist, clears all checked state and selects its first section and item.</summary>
    public void Load(ChecklistDefinition definition)
    {
        Definition = definition;
        _checked = definition.Sections.Select(s => new bool[s.Items.Count]).ToArray();
        SectionIndex = 0;
        ItemIndex = 0;
        Changed?.Invoke();
    }

    public void Clear()
    {
        Definition = null;
        _checked = [];
        SectionIndex = 0;
        ItemIndex = 0;
        Changed?.Invoke();
    }

    /// <summary>Selects a section and resumes at its first unchecked item (or the first item if all are checked).</summary>
    public void SelectSection(int index)
    {
        if (Definition is null || index < 0 || index >= Definition.Sections.Count) return;
        SectionIndex = index;
        var first = Array.IndexOf(_checked[index], false);
        ItemIndex = first < 0 ? 0 : first;
        Changed?.Invoke();
    }

    /// <summary>Marks the current item checked (and advances if AutoAdvanceOnCheck). False if there is no item.</summary>
    public bool Check()
    {
        if (CurrentItem is null) return false;
        _checked[SectionIndex][ItemIndex] = true;
        if (AutoAdvanceOnCheck && ItemIndex < ItemCount - 1) ItemIndex++;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Moves to the next item without checking the current one. False at the last item.</summary>
    public bool Next() => GoTo(ItemIndex + 1);

    /// <summary>Moves to the previous item. False at the first item.</summary>
    public bool Previous() => GoTo(ItemIndex - 1);

    public bool GoTo(int itemIndex)
    {
        if (itemIndex < 0 || itemIndex >= ItemCount || itemIndex == ItemIndex) return false;
        ItemIndex = itemIndex;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Clears the checked state of the current section and returns to its first item.</summary>
    public void ResetSection()
    {
        if (Definition is null) return;
        Array.Clear(_checked[SectionIndex]);
        ItemIndex = 0;
        Changed?.Invoke();
    }
}
