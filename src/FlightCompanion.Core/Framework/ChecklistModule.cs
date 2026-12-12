using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FlightCompanion.Core.Framework;

public sealed record ChecklistItem(string Challenge, string Response);

public sealed record ChecklistDefinition(
    string Id, string Title, FlightPhase? Phase, IReadOnlyList<ChecklistItem> Items);

/// <summary>Checklists are data, one JSON file each: {"id","title","phase","items":[{"challenge","response"}]}.</summary>
public static class ChecklistLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static ChecklistDefinition? Parse(string json)
    {
        try
        {
            var d = JsonSerializer.Deserialize<ChecklistDefinition>(json, Options);
            return d is { Items.Count: > 0 } && !string.IsNullOrWhiteSpace(d.Id) ? d : null;
        }
        catch (JsonException) { return null; }
    }

    public static IReadOnlyList<ChecklistDefinition> LoadDirectory(string dir)
    {
        if (!Directory.Exists(dir)) return Array.Empty<ChecklistDefinition>();
        var list = new List<ChecklistDefinition>();
        foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f))
        {
            try { if (Parse(File.ReadAllText(file)) is { } d) list.Add(d); } catch (IOException) { }
        }
        return list;
    }
}

/// <summary>
/// Challenge-and-response checklists. The module reads one challenge at a time; the pilot answers "checked", "skip" or "repeat".
/// Nothing is checked against the simulator yet; the pilot confirms each item.
/// </summary>
public sealed partial class ChecklistModule(IEnumerable<ChecklistDefinition> definitions) : ICopilotModule
{
    private readonly List<ChecklistDefinition> _defs = definitions.ToList();
    private readonly List<int> _skipped = new();
    private readonly HashSet<FlightPhase> _offered = new();
    private ChecklistDefinition? _active;
    private int _index;
    private FlightPhase _lastPhase = FlightPhase.Unknown;

    public string Id => "checklist";

    /// <summary>When true, a checklist whose phase matches is offered once when that phase begins.</summary>
    public bool SuggestOnPhaseChange { get; set; }

    public IReadOnlyList<ChecklistDefinition> Definitions => _defs;

    public bool Handles(Intent intent) => intent is ChecklistIntent;

    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonAlnum();
    private static string Norm(string s) => NonAlnum().Replace(s.ToLowerInvariant().Replace("checklist", ""), " ").Trim();

    private ChecklistDefinition? Find(string name)
    {
        var n = Norm(name);
        if (n.Length == 0) return null;
        return _defs.FirstOrDefault(d => Norm(d.Id) == n || Norm(d.Title) == n)
            ?? _defs.FirstOrDefault(d => Norm(d.Title).Contains(n) || Norm(d.Id).Contains(n) || n.Contains(Norm(d.Title)));
    }

    private string Available => string.Join(", ", _defs.Select(d => d.Title));

    private Advisory Challenge(bool first)
    {
        var item = _active!.Items[_index];
        var facts = new Dictionary<string, string>
        {
            ["checklist"] = _active.Title, ["index"] = (_index + 1).ToString(), ["total"] = _active.Items.Count.ToString(),
            ["challenge"] = item.Challenge, ["response"] = item.Response
        };
        var text = first ? $"{_active.Title} checklist. {item.Challenge}." : $"{item.Challenge}.";
        return Advisory.Create(Id, AdvisoryCodes.ChecklistChallenge, AdvisoryPriority.Normal, text, facts, new[] { item.Challenge });
    }

    private Advisory Complete()
    {
        var title = _active!.Title;
        var skipped = _skipped.Select(i => _active.Items[i].Challenge).ToList();
        var facts = new Dictionary<string, string> { ["checklist"] = title, ["skipped"] = string.Join(", ", skipped) };
        var text = skipped.Count == 0 ? $"{title} checklist complete." : $"{title} checklist complete. Skipped: {string.Join(", ", skipped)}.";
        var required = new List<string> { title };
        required.AddRange(skipped);
        _active = null;
        _skipped.Clear();
        return Advisory.Create(Id, AdvisoryCodes.ChecklistComplete, AdvisoryPriority.Normal, text, facts, required);
    }

    private IReadOnlyList<Advisory> Advance()
    {
        _index++;
        return _index >= _active!.Items.Count ? new[] { Complete() } : new[] { Challenge(false) };
    }

    public IReadOnlyList<Advisory> OnIntent(IntentEnvelope envelope, CopilotContext context)
    {
        if (envelope.Intent is not ChecklistIntent c) return Array.Empty<Advisory>();

        switch (c.Action)
        {
            case ChecklistAction.Start:
                var def = c.Name is { Length: > 0 } ? Find(c.Name) : _defs.FirstOrDefault(d => d.Phase == context.Phase);
                if (def is null)
                    return new[]
                    {
                        Advisory.Create(Id, AdvisoryCodes.ChecklistUnknown, AdvisoryPriority.Normal,
                            _defs.Count == 0 ? "There are no checklists loaded." : $"I don't have that checklist. Available: {Available}.",
                            new Dictionary<string, string> { ["requested"] = c.Name ?? "", ["available"] = Available })
                    };
                _active = def;
                _index = 0;
                _skipped.Clear();
                return new[] { Challenge(true) };

            case ChecklistAction.Done when _active is not null: return Advance();
            case ChecklistAction.Skip when _active is not null: _skipped.Add(_index); return Advance();
            case ChecklistAction.Repeat when _active is not null: return new[] { Challenge(false) };

            case ChecklistAction.Cancel when _active is not null:
                var name = _active.Title;
                _active = null;
                _skipped.Clear();
                return new[] { Advisory.Create(Id, AdvisoryCodes.ChecklistCancelled, AdvisoryPriority.Normal, $"{name} checklist cancelled.",
                    new Dictionary<string, string> { ["checklist"] = name }, new[] { name }) };

            case ChecklistAction.Status:
                return new[]
                {
                    _active is null
                        ? Advisory.Create(Id, AdvisoryCodes.ChecklistStatus, AdvisoryPriority.Normal,
                            _defs.Count == 0 ? "No checklist is active, and none are loaded." : $"No checklist is active. Available: {Available}.")
                        : Advisory.Create(Id, AdvisoryCodes.ChecklistStatus, AdvisoryPriority.Normal,
                            $"{_active.Title} checklist, item {_index + 1} of {_active.Items.Count}: {_active.Items[_index].Challenge}.",
                            new Dictionary<string, string> { ["checklist"] = _active.Title, ["index"] = (_index + 1).ToString() },
                            new[] { _active.Items[_index].Challenge })
                };

            default:
                return new[] { Advisory.Create(Id, AdvisoryCodes.ChecklistNoneActive, AdvisoryPriority.Info, "No checklist is active.", spoken: false) };
        }
    }

    public IReadOnlyList<Advisory> OnTick(CopilotContext context)
    {
        var changed = context.Phase != _lastPhase;
        _lastPhase = context.Phase;
        if (!SuggestOnPhaseChange || !changed || _active is not null || !_offered.Add(context.Phase)) return Array.Empty<Advisory>();

        var def = _defs.FirstOrDefault(d => d.Phase == context.Phase);
        return def is null
            ? Array.Empty<Advisory>()
            : new[] { Advisory.Create(Id, AdvisoryCodes.ChecklistSuggest, AdvisoryPriority.Info, $"The {def.Title} checklist is available.",
                new Dictionary<string, string> { ["checklist"] = def.Title }, new[] { def.Title }, key: def.Id) };
    }

    public ModuleStatus Status
    {
        get
        {
            var facts = new Dictionary<string, string> { ["available"] = Available };
            if (_active is not null)
            {
                facts["checklist"] = _active.Title;
                facts["item"] = $"{_index + 1}/{_active.Items.Count}";
                facts["challenge"] = _active.Items[_index].Challenge;
            }
            return new ModuleStatus(Id, _active is null ? "idle" : "active", facts);
        }
    }
}
