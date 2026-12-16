using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FlightCompanion.Model;
using FlightCompanion.ModelHost;
using FlightCompanion.ModelHost.Engines;

const string HostVersion = "0.1.0";

var config = HostConfig.Load(args, out var loadError);
if (config is null)
{
    Console.Error.WriteLine(loadError);
    return 1;
}

var problems = config.Validate();
if (problems.Count > 0)
{
    foreach (var problem in problems) Console.Error.WriteLine(problem);
    return 1;
}

EngineSet engines;
try { engines = EngineFactory.Create(config); }
catch (NotSupportedException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls(config.Server.Bind);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 8 * 1024 * 1024);
var app = builder.Build();

static IResult Error(int status, string code, string message) =>
    Results.Json(new ErrorResponse(code, message), ModelApi.Json, statusCode: status);

static string RequestId(HttpRequest request) =>
    request.Headers.TryGetValue(ModelApi.RequestIdHeader, out var id) && id.Count > 0 && id[0]!.Length <= 64
        ? id[0]!
        : Guid.NewGuid().ToString("N")[..8];

// Token check for every request. With no token configured (loopback only, enforced at startup) it is skipped.
app.Use(async (context, next) =>
{
    if (config.Server.Token.Length > 0)
    {
        var header = context.Request.Headers.Authorization.ToString();
        var supplied = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "";
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(config.Server.Token)))
        {
            await Error(401, "unauthorized", "Missing or wrong token.").ExecuteAsync(context);
            return;
        }
    }
    await next();
});

// Turns engine failures into clean replies and logs one line per request.
app.Use(async (context, next) =>
{
    var watch = Stopwatch.StartNew();
    try { await next(); }
    catch (EngineException ex)
    {
        app.Logger.LogWarning("{Path} engine '{Engine}' failed: {Message}", context.Request.Path, ex.Engine, ex.Message);
        if (!context.Response.HasStarted) await Error(503, "engine_failed", $"{ex.Engine}: {ex.Message}").ExecuteAsync(context);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        app.Logger.LogError(ex, "{Path} failed", context.Request.Path);
        if (!context.Response.HasStarted) await Error(500, "internal_error", "Unexpected error in the model service.").ExecuteAsync(context);
    }
    finally
    {
        app.Logger.LogInformation("{Method} {Path} -> {Status} in {Ms} ms", context.Request.Method, context.Request.Path, context.Response.StatusCode, watch.ElapsedMilliseconds);
    }
});

app.MapGet(ModelApi.Routes.Health, () => Results.Json(
    new HealthResponse(ModelApi.ContractVersion, HostVersion, engines.Stt.Status, engines.Parser.Status, engines.Tts.Status),
    ModelApi.Json));

app.MapPost(ModelApi.Routes.ParseAtc, async (HttpRequest request, CancellationToken ct) =>
{
    var requestId = RequestId(request);
    if (!request.HasFormContentType)
        return Error(400, "bad_request", "Expected multipart/form-data with an 'audio' part and a 'context' part.");

    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile(ModelApi.AudioPart);
    if (file is null || file.Length == 0)
        return Error(400, "no_audio", "The 'audio' part is missing or empty.");

    byte[] wav;
    using (var buffer = new MemoryStream())
    {
        await file.CopyToAsync(buffer, ct);
        wav = buffer.ToArray();
    }
    if (!WavAudio.TryReadPcm16(wav, out var pcm, out var rate, out var channels, out var wavError))
        return Error(400, "bad_audio", wavError ?? "Unreadable audio.");

    var seconds = pcm.Length / (double)(rate * channels * 2);
    if (seconds > config.Server.MaxAudioSeconds)
        return Error(413, "audio_too_long", $"Recording is {seconds:F1} s; the limit is {config.Server.MaxAudioSeconds} s.");

    var context = new ParseContext(null, null, false, null);
    var contextText = form[ModelApi.ContextPart].ToString();
    if (!string.IsNullOrWhiteSpace(contextText))
    {
        try { context = JsonSerializer.Deserialize<ParseContext>(contextText, ModelApi.Json) ?? context; }
        catch (JsonException) { return Error(400, "bad_context", "The 'context' part is not valid JSON."); }
    }

    var total = Stopwatch.StartNew();
    var step = Stopwatch.StartNew();
    var transcript = await engines.Stt.TranscribeAsync(wav, ct);
    var sttMs = step.ElapsedMilliseconds;

    step.Restart();
    var result = await engines.Parser.ParseAsync(transcript, context, ct);
    var llmMs = step.ElapsedMilliseconds;

    var errors = result.Errors.ToList();
    var clearance = result.Json;
    if (clearance is not null)
    {
        try { using var _ = JsonDocument.Parse(clearance); }
        catch (JsonException) { errors.Add("The model returned text that is not valid JSON."); clearance = null; }
    }

    app.Logger.LogInformation("parse {Id}: {Seconds:F1} s audio, stt {Stt} ms, llm {Llm} ms", requestId, seconds, sttMs, llmMs);
    return Results.Json(new ParseResponse(requestId, transcript, clearance, errors, new Timings(sttMs, llmMs, total.ElapsedMilliseconds)), ModelApi.Json);
});

app.MapPost(ModelApi.Routes.Speak, async (HttpContext http, CancellationToken ct) =>
{
    SpeakRequest? body;
    try { body = await JsonSerializer.DeserializeAsync<SpeakRequest>(http.Request.Body, ModelApi.Json, ct); }
    catch (JsonException) { return Error(400, "bad_request", "Body is not valid JSON."); }
    if (body is null || string.IsNullOrWhiteSpace(body.Text)) return Error(400, "no_text", "Text is empty.");
    if (body.Text.Length > ModelApi.MaxTextChars) return Error(413, "text_too_long", $"Text is longer than {ModelApi.MaxTextChars} characters.");

    http.Response.Headers[ModelApi.RequestIdHeader] = RequestId(http.Request);
    var wav = await engines.Tts.SynthesizeAsync(body.Text, body.Role, ct);
    return Results.File(wav, "audio/wav");
});

app.MapPost(ModelApi.Routes.Narrate, async (HttpContext http, CancellationToken ct) =>
{
    NarrateRequest? body;
    try { body = await JsonSerializer.DeserializeAsync<NarrateRequest>(http.Request.Body, ModelApi.Json, ct); }
    catch (JsonException) { return Error(400, "bad_request", "Body is not valid JSON."); }
    if (body is null || string.IsNullOrWhiteSpace(body.Kind)) return Error(400, "no_kind", "Kind is empty.");
    if (body.FactsJson.Length > 4000) return Error(413, "facts_too_long", "Facts are longer than 4000 characters.");

    var text = await engines.Narrator.NarrateAsync(body, ct);
    var wav = await engines.Tts.SynthesizeAsync(text, body.Role, ct);
    http.Response.Headers[ModelApi.RequestIdHeader] = RequestId(http.Request);
    http.Response.Headers[ModelApi.SpokenTextHeader] = Uri.EscapeDataString(text);
    return Results.File(wav, "audio/wav");
});

Console.WriteLine($"MSFS model service {HostVersion}, contract {ModelApi.ContractVersion}");
Console.WriteLine($"  listening : {config.Server.Bind} (token {(config.Server.Token.Length > 0 ? "required" : "not set, loopback only")})");
Console.WriteLine($"  stt       : {engines.Stt.Status.Name}");
Console.WriteLine($"  llm       : {engines.Parser.Status.Name} ({config.Llm.Model})");
Console.WriteLine($"  tts       : {engines.Tts.Status.Name}");

app.Run();
return 0;
