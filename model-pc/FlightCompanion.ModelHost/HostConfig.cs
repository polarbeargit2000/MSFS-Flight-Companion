using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightCompanion.ModelHost;

public sealed class HostConfig
{
    public ServerConfig Server { get; set; } = new();
    public SttConfig Stt { get; set; } = new();
    public LlmConfig Llm { get; set; } = new();
    public TtsConfig Tts { get; set; } = new();
    public string PromptsFolder { get; set; } = "prompts";

    /// <summary>The folder that contains the config folder. Relative paths in the config start here.</summary>
    [JsonIgnore] public string RootDirectory { get; private set; } = "";

    public string PromptPath(string file) => Path.Combine(RootDirectory, PromptsFolder, file);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Finds and reads the config: --config path, MODELHOST_CONFIG, or config/modelhost.json near the current or program folder.</summary>
    public static HostConfig? Load(string[] args, out string? error)
    {
        error = null;
        string? path = null;
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == "--config") path = args[i + 1];
        path ??= Environment.GetEnvironmentVariable("MODELHOST_CONFIG");
        path ??= FindUpwards(Directory.GetCurrentDirectory()) ?? FindUpwards(AppContext.BaseDirectory);

        if (path is null || !File.Exists(path))
        {
            error = "Could not find config/modelhost.json. Run from the model-pc folder, or pass --config <file>.";
            return null;
        }

        try
        {
            var config = JsonSerializer.Deserialize<HostConfig>(File.ReadAllText(path), Options) ?? new HostConfig();
            config.RootDirectory = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ".."));
            return config;
        }
        catch (JsonException ex)
        {
            error = $"{path}: {ex.Message}";
            return null;
        }
    }

    private static string? FindUpwards(string start)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "config", "modelhost.json");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Returns the problems that stop the service from starting safely.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        var urls = Server.Bind.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (urls.Length == 0) problems.Add("server.bind is empty.");
        foreach (var url in urls)
        {
            if (!Uri.TryCreate(url.Replace("0.0.0.0", "localhost").Replace("+", "localhost").Replace("*", "localhost"), UriKind.Absolute, out _))
            {
                problems.Add($"server.bind '{url}' is not a valid URL.");
                continue;
            }
            if (!IsLoopback(url) && string.IsNullOrEmpty(Server.Token))
                problems.Add($"Refusing to listen on '{url}' without server.token. Set a token, or bind to 127.0.0.1.");
        }
        if (Server.MaxAudioSeconds is < 1 or > 120) problems.Add("server.maxAudioSeconds must be between 1 and 120.");
        return problems;
    }

    private static bool IsLoopback(string url)
    {
        var host = new Uri(url.Replace("0.0.0.0", "any.invalid").Replace("+", "any.invalid").Replace("*", "any.invalid")).Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    }
}

public sealed class ServerConfig
{
    public string Bind { get; set; } = "http://127.0.0.1:5810";
    public string Token { get; set; } = "";
    public int MaxAudioSeconds { get; set; } = 30;
}

public sealed class SttConfig
{
    public string Engine { get; set; } = "stub";
    public string Endpoint { get; set; } = "http://127.0.0.1:8081";
    public string Language { get; set; } = "en";
    public string StubTranscript { get; set; } = "november two five zero juliet delta, turn right heading two seven zero, climb and maintain five thousand";
}

public sealed class LlmConfig
{
    public string Engine { get; set; } = "stub";
    public string Endpoint { get; set; } = "http://127.0.0.1:11434";
    public string Model { get; set; } = "qwen3:4b";
    public bool ThinkCallouts { get; set; }
    public bool ThinkConversation { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 20;
}

public sealed class TtsConfig
{
    public string Engine { get; set; } = "stub";
    public string Endpoint { get; set; } = "http://127.0.0.1:5000";
    public int SampleRate { get; set; } = 22050;
    public Dictionary<string, string> Voices { get; set; } = new()
    {
        ["instructor"] = "american-female",
        ["atc"] = "atc-voice-to-be-chosen"
    };
}
