using System.Text.Json;

namespace FlightCompanion.SimBrief;

/// <summary>Remembers the SimBrief username or pilot ID between runs.</summary>
public sealed record SimBriefSettings(string? Id = null)
{
    /// <summary>A missing or unreadable file gives empty settings.</summary>
    public static SimBriefSettings Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<SimBriefSettings>(File.ReadAllText(path)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }
}
