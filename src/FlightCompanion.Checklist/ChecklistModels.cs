namespace FlightCompanion.Checklist;

/// <summary>
/// Optional per-step check against the simulator. Read from the file today but not evaluated yet:
/// Kind is "simvar" or "lvar", Operator is one of eq, ne, gt, ge, lt, le (default eq).
/// </summary>
public sealed record ChecklistConfirm(string Kind, string Name, string? Unit, string? Operator, double? Value);

public sealed record ChecklistItem(
    string Id,
    string Challenge,
    string Response,
    string? Note,
    ChecklistConfirm? Confirm);

public sealed record ChecklistSection(string Id, string Name, IReadOnlyList<ChecklistItem> Items);

/// <summary>One checklist file (for example one aircraft): a title and ordered sections of items.</summary>
public sealed record ChecklistDefinition(
    string Id,
    string Title,
    IReadOnlyList<string> AircraftMatch,
    IReadOnlyList<ChecklistSection> Sections);

public sealed record ChecklistLoadResult(ChecklistDefinition? Definition, string Source, IReadOnlyList<string> Errors)
{
    public bool Ok => Definition is not null;
}
