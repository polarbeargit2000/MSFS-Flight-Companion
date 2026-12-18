using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FlightCompanion.Model;

namespace FlightCompanion.ModelHost.Engines;

/// <summary>Qwen through a running Ollama (POST /api/chat). Model output is tidied here and validated again by the app.</summary>
public sealed class OllamaModel(HostConfig config, HttpClient http) : IDialogueModel, IClearanceParser, INarrator
{
    public EngineStatus Status => new("ollama", true, config.Llm.Model + " (not probed)");

    public async Task<(Understanding, IReadOnlyList<string>)> UnderstandAsync(string transcript, ParseContext context, CancellationToken ct)
    {
        var system = Prompt("understand.system.md")
            .Replace("{{callsign}}", context.Callsign ?? "unknown")
            .Replace("{{airport}}", context.AirportIcao ?? "unknown")
            .Replace("{{onGround}}", context.OnGround ? "yes" : "no")
            .Replace("{{activeStep}}", context.ActiveStepSummary ?? "none");
        var text = await ChatAsync(system, transcript, json: true, think: false, ct);
        return Read(text, transcript, context);
    }

    /// <summary>Turns the model's JSON into the standard form. Anything unreadable becomes "unclear", never an action.</summary>
    public static (Understanding, IReadOnlyList<string>) Read(string modelText, string transcript, ParseContext context)
    {
        JsonObject? root = null;
        try { root = JsonNode.Parse(modelText) as JsonObject; }
        catch (JsonException) { }
        if (root is null)
            return (new([UtteranceIntent.Unclear], true, VoiceRole.Instructor, null, [], null), ["The model did not return a JSON object."]);

        var intents = Strings(root["intents"])
            .Select(s => Enum.TryParse<UtteranceIntent>(s, true, out var i) ? i : UtteranceIntent.Unclear)
            .Distinct().ToList();
        if (intents.Count == 0) intents.Add(UtteranceIntent.Unclear);

        string? clearance = null;
        if (intents.Contains(UtteranceIntent.Instruction) && root["clearance"] is JsonObject c && c.Count > 0)
        {
            // These are known facts, so they are not left to the model.
            c["schemaVersion"] = 1;
            c["source"] = "speech";
            c["rawText"] = transcript;
            if (!string.IsNullOrWhiteSpace(context.Callsign)) c["callsign"] = context.Callsign;
            clearance = c.ToJsonString();
        }

        var queries = Strings(root["queries"]).Where(q => QueryKeys.All.Contains(q)).Distinct().ToList();
        var reply = !(root["replyRequired"] is JsonValue v && v.TryGetValue<bool>(out var b)) || b;
        var role = Text(root["replyAs"])?.Equals("atc", StringComparison.OrdinalIgnoreCase) == true ? VoiceRole.Atc : VoiceRole.Instructor;
        return (new(intents, reply, role, clearance, queries, Text(root["memoryText"])), []);
    }

    public Task<string> ReplyAsync(ReplyRequest request, CancellationToken ct) =>
        ChatAsync(Prompt("reply.system.md"), JsonSerializer.Serialize(request, ModelApi.Json), json: false, config.Llm.ThinkConversation, ct);

    public async Task<ClearanceResult> ParseAsync(string transcript, ParseContext context, CancellationToken ct)
    {
        var (understanding, errors) = await UnderstandAsync(transcript, context, ct);
        return new(understanding.ClearanceJson, errors);
    }

    public Task<string> NarrateAsync(NarrateRequest request, CancellationToken ct) =>
        ChatAsync(Prompt("narrate.system.md"), $"Kind: {request.Kind}\nFACTS: {request.FactsJson}", json: false, config.Llm.ThinkCallouts, ct);

    private async Task<string> ChatAsync(string system, string user, bool json, bool think, CancellationToken ct)
    {
        var body = new Dictionary<string, object>
        {
            ["model"] = config.Llm.Model,
            ["stream"] = false,
            ["think"] = think,
            ["messages"] = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
            ["options"] = new { temperature = json ? 0.0 : 0.3 }
        };
        if (json) body["format"] = "json";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(config.Llm.TimeoutSeconds));
        try
        {
            using var response = await http.PostAsJsonAsync(config.Llm.Endpoint.TrimEnd('/') + "/api/chat", body, timeout.Token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            return doc.RootElement.GetProperty("message").GetProperty("content").GetString()?.Trim() ?? "";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                   || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new EngineException("ollama", ex.Message);
        }
    }

    private string Prompt(string file)
    {
        try { return File.ReadAllText(config.PromptPath(file)); }
        catch (IOException ex) { throw new EngineException("ollama", "Cannot read prompt: " + ex.Message); }
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static IEnumerable<string> Strings(JsonNode? n) => n is JsonArray a ? a.Select(Text).OfType<string>() : [];
}
