using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightCompanion.ModelClient;

/// <summary>
/// Where the model service is. Switching between testing on this PC and the real model PC is one word ("active").
/// Everything else about the two set-ups is identical.
/// </summary>
public sealed class ModelClientConfig
{
    public string Active { get; set; } = "local";

    public Dictionary<string, ModelProfile> Profiles { get; set; } = new()
    {
        ["local"] = new ModelProfile { BaseUrl = "http://127.0.0.1:5810", Token = "" },
        ["modelPc"] = new ModelProfile { BaseUrl = "http://100.64.0.1:5810", Token = "set-the-same-token-as-the-model-pc" }
    };

    /// <summary>Set when the file existed but could not be read; defaults are used and the file is left untouched.</summary>
    [JsonIgnore] public string? LoadError { get; private set; }

    [JsonIgnore]
    public ModelProfile ActiveProfile =>
        Profiles.TryGetValue(Active, out var profile) ? profile
        : Profiles.Values.FirstOrDefault() ?? new ModelProfile();

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static ModelClientConfig LoadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            var created = new ModelClientConfig();
            created.Save(path);
            return created;
        }

        try
        {
            return JsonSerializer.Deserialize<ModelClientConfig>(File.ReadAllText(path), Options) ?? new ModelClientConfig();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new ModelClientConfig { LoadError = $"{path}: {ex.Message}" };
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}

public sealed class ModelProfile
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:5810";
    /// <summary>Shared secret, sent as a Bearer token. Empty for the local profile.</summary>
    public string Token { get; set; } = "";
    public int ConnectTimeoutSeconds { get; set; } = 3;
    public int RequestTimeoutSeconds { get; set; } = 20;
}
