using System.Text;
using System.Text.Json;

namespace FlightCompanion.Checklist;

/// <summary>
/// Reads checklist files in the standard JSON format (schemaVersion 1) and validates them.
/// A file with any error is rejected as a whole and every problem found is reported.
/// </summary>
public static class ChecklistLoader
{
    public const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Loads every *.json file in the folder. A missing folder gives an empty list.</summary>
public static IReadOnlyList<ChecklistLoadResult> LoadFolder(string directory)
    {
        if (!Directory.Exists(directory)) return Array.Empty<ChecklistLoadResult>();

        var results = new List<ChecklistLoadResult>();
        var seenIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in Directory.EnumerateFiles(directory, "*.json")
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var result = LoadFile(path);

            if (result.Definition is { } def)
            {
                if (seenIds.TryGetValue(def.Id, out var firstPath))
                {
                    // Same id as an earlier file: reject this one with a clear error.
                    result = new ChecklistLoadResult(null, path, new[]
                    {
                        $"duplicate checklist id \"{def.Id}\" (already used by {Path.GetFileName(firstPath)})."
                    });
                }
                else
                {
                    seenIds[def.Id] = path;
                }
            }

            results.Add(result);
        }

        return results;
    }

    public static ChecklistLoadResult LoadFile(string path)
    {
        try
        {
            return ParseJson(File.ReadAllText(path), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(path, "Could not read the file: " + ex.Message);
        }
    }

    public static ChecklistLoadResult ParseJson(string json, string source)
    {
        RawFile? raw;
        try { raw = JsonSerializer.Deserialize<RawFile>(json, Options); }
        catch (JsonException ex) { return Fail(source, "Invalid JSON: " + ex.Message); }
        if (raw is null) return Fail(source, "The file is empty.");

        var errors = new List<string>();

        if (raw.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"schemaVersion must be {SupportedSchemaVersion} (found {raw.SchemaVersion?.ToString() ?? "none"}).");

        var title = Clean(raw.Title);
        if (title is null) errors.Add("title is required.");

        var id = Clean(raw.Id) ?? Slug(title ?? Path.GetFileNameWithoutExtension(source));
        var aircraft = (raw.AircraftMatch ?? new List<string>())
            .Select(Clean).Where(s => s is not null).Select(s => s!).ToList();

        var sections = new List<ChecklistSection>();
        if (raw.Sections is null || raw.Sections.Count == 0)
        {
            errors.Add("at least one section is required.");
        }
        else
        {
            var sectionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var si = 0; si < raw.Sections.Count; si++)
            {
                var rs = raw.Sections[si];
                var sectionName = Clean(rs?.Name);
                var where = sectionName is null ? $"section {si + 1}" : $"section \"{sectionName}\"";
                if (sectionName is null) errors.Add($"{where}: name is required.");

                var sectionId = Clean(rs?.Id) ?? $"s{si + 1}";
                if (!sectionIds.Add(sectionId)) errors.Add($"{where}: duplicate section id \"{sectionId}\".");

                if (rs?.Items is null || rs.Items.Count == 0)
                {
                    errors.Add($"{where}: at least one item is required.");
                    continue;
                }

                var itemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var items = new List<ChecklistItem>();
                for (var ii = 0; ii < rs.Items.Count; ii++)
                {
                    var ri = rs.Items[ii];
                    var itemWhere = $"{where}, item {ii + 1}";
                    var challenge = Clean(ri?.Challenge);
                    if (challenge is null) errors.Add($"{itemWhere}: challenge is required.");

                    var itemId = Clean(ri?.Id) ?? $"{sectionId}-i{ii + 1}";
                    if (!itemIds.Add(itemId)) errors.Add($"{itemWhere}: duplicate item id \"{itemId}\".");

                    var confirm = BuildConfirm(ri?.Confirm, itemWhere, errors);
                    items.Add(new ChecklistItem(itemId, challenge ?? "", Clean(ri?.Response) ?? "", Clean(ri?.Note), confirm));
                }
                sections.Add(new ChecklistSection(sectionId, sectionName ?? "", items));
            }
        }

        if (errors.Count > 0) return new ChecklistLoadResult(null, source, errors);
        return new ChecklistLoadResult(new ChecklistDefinition(id, title!, aircraft, sections), source, Array.Empty<string>());
    }

    private static ChecklistConfirm? BuildConfirm(RawConfirm? rc, string where, List<string> errors)
    {
        if (rc is null) return null;
        var kind = Clean(rc.Kind)?.ToLowerInvariant();
        var name = Clean(rc.Name);
        if (kind is not ("simvar" or "lvar")) errors.Add($"{where}: confirm.kind must be \"simvar\" or \"lvar\".");
        if (name is null) errors.Add($"{where}: confirm.name is required.");
        var op = Clean(rc.Operator)?.ToLowerInvariant();
        if (op is not null && op is not ("eq" or "ne" or "gt" or "ge" or "lt" or "le"))
            errors.Add($"{where}: confirm.operator must be eq, ne, gt, ge, lt or le.");
        return new ChecklistConfirm(kind ?? "", name ?? "", Clean(rc.Unit), op, rc.Value);
    }

    private static ChecklistLoadResult Fail(string source, string error) =>
        new(null, source, new[] { error });

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : '-');
        var slug = string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "checklist" : slug;
    }

    // Raw shapes mirror the JSON exactly; unknown fields are ignored so the format can grow.
    private sealed class RawFile
    {
        public int? SchemaVersion { get; set; }
        public string? Id { get; set; }
        public string? Title { get; set; }
        public List<string>? AircraftMatch { get; set; }
        public List<RawSection?>? Sections { get; set; }
    }

    private sealed class RawSection
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public List<RawItem?>? Items { get; set; }
    }

    private sealed class RawItem
    {
        public string? Id { get; set; }
        public string? Challenge { get; set; }
        public string? Response { get; set; }
        public string? Note { get; set; }
        public RawConfirm? Confirm { get; set; }
    }

    private sealed class RawConfirm
    {
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public string? Unit { get; set; }
        public string? Operator { get; set; }
        public double? Value { get; set; }
    }
}
