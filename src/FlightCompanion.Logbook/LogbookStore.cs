using System.Text.Json;

namespace FlightCompanion.Logbook;

/// <summary>
/// Reads and writes hangar.json and logbook.json in one folder. A file that cannot be read is renamed to *.corrupt-yyyyMMdd-HHmmss
/// (never overwritten) and the store starts empty; the reason is in <see cref="LoadErrors"/>. Use from the UI thread.
/// </summary>
public sealed class LogbookStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _hangarPath;
    private readonly string _logbookPath;

    public HangarData Hangar { get; private set; } = new();
    public List<LogEntry> Entries { get; private set; } = new();
    public List<string> LoadErrors { get; } = new();

    public LogbookStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _hangarPath = Path.Combine(directory, "hangar.json");
        _logbookPath = Path.Combine(directory, "logbook.json");
    }

    public void Load()
    {
        LoadErrors.Clear();
        Hangar = Read<HangarData>(_hangarPath) ?? new HangarData();
        Entries = Read<List<LogEntry>>(_logbookPath) ?? new List<LogEntry>();
    }

    public void SaveHangar() => Write(_hangarPath, Hangar);
    public void SaveLogbook() => Write(_logbookPath, Entries);

    public void Append(LogEntry entry)
    {
        Entries.Add(entry);
        SaveLogbook();
    }

    /// <summary>The most recent logged flight of this registration, or null.</summary>
    public LogEntry? LastEntryFor(string registration) =>
        Entries.Where(e => Same(e.Registration, registration)).OrderByDescending(e => e.EndUtc).FirstOrDefault();

    public HangarAircraft? FindAircraft(string registration) =>
        Hangar.Aircraft.FirstOrDefault(a => Same(a.Registration, registration));

    /// <summary>Returns the hangar aircraft for this registration, adding it (and saving) when it is not there yet.</summary>
    public HangarAircraft EnsureAircraft(string registration, string? model, double fuelGal)
    {
        if (FindAircraft(registration) is { } existing) return existing;
        var aircraft = new HangarAircraft { Registration = registration.Trim(), Model = model ?? "", FuelGal = fuelGal };
        Hangar.Aircraft.Add(aircraft);
        SaveHangar();
        return aircraft;
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var moved = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Move(path, moved); LoadErrors.Add($"{Path.GetFileName(path)} could not be read ({ex.Message}); kept as {Path.GetFileName(moved)}."); }
            catch (IOException) { LoadErrors.Add($"{Path.GetFileName(path)} could not be read ({ex.Message})."); }
            return null;
        }
    }

    // Write to a temp file, then replace, so a crash never leaves a half-written file.
    private static void Write<T>(string path, T data)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, Json));
        File.Move(temp, path, overwrite: true);
    }
}
