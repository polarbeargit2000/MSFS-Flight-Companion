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

// Reads and checks the audio and context parts shared by the two audio endpoints.
async Task<(byte[] Wav, ParseContext Context, IResult? Error)> ReadAudioAsync(HttpRequest request, CancellationToken ct)
{
    (byte[], ParseContext, IResult?) Fail(int status, string code, string message) =>
        ([], new(null, null, false, null), Error(status, code, message));

    if (!request.HasFormContentType)
        return Fail(400, "bad_request", "Expected multipart/form-data with an 'audio' part and a 'context' part.");

    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile(ModelApi.AudioPart);
    if (file is null || file.Length == 0) return Fail(400, "no_audio", "The 'audio' part is missing or empty.");

    using var buffer = new MemoryStream();
    await file.CopyToAsync(buffer, ct);
    var wav = buffer.ToArray();
    if (!WavAudio.TryReadPcm16(wav, out var pcm, out var rate, out var channels, out var wavError))
        return Fail(400, "bad_audio", wavError ?? "Unreadable audio.");

    var seconds = pcm.Length / (double)(rate * channels * 2);
    if (seconds > config.Server.MaxAudioSeconds)
        return Fail(413, "audio_too_long", $"Recording is {seconds:F1} s; the limit is {config.Server.MaxAudioSeconds} s.");

    var context = new ParseContext(null, null, false, null);
    var contextText = form[ModelApi.ContextPart].ToString();
    if (!string.IsNullOrWhiteSpace(contextText))
    {
        try { context = JsonSerializer.Deserialize<ParseContext>(contextText, ModelApi.Json) ?? context; }
        catch (JsonException) { return Fail(400, "bad_context", "The 'context' part is not valid JSON."); }
    }
    return (wav, context, null);
}

// The callsign and airport as a hint helps whisper with aviation words.
Task<string> TranscribeAsync(byte[] wav, ParseContext context, CancellationToken ct) =>
    engines.Stt is WhisperCppSpeechToText whisper
        ? whisper.TranscribeAsync(wav, $"Aviation radio. Callsign {context.Callsign}. Airport {context.AirportIcao}. Heading, altitude, flight level, knots.", ct)
        : engines.Stt.TranscribeAsync(wav, ct);

app.MapPost(ModelApi.Routes.ParseAtc, async (HttpRequest request, CancellationToken ct) =>
{
    var requestId = RequestId(request);
    var (wav, context, error) = await ReadAudioAsync(request, ct);
    if (error is not null) return error;

    var total = Stopwatch.StartNew();
    var step = Stopwatch.StartNew();
    var transcript = await TranscribeAsync(wav, context, ct);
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

    app.Logger.LogInformation("parse {Id}: stt {Stt} ms, llm {Llm} ms", requestId, sttMs, llmMs);
    return Results.Json(new ParseResponse(requestId, transcript, clearance, errors, new Timings(sttMs, llmMs, total.ElapsedMilliseconds)), ModelApi.Json);
});

app.MapPost(ModelApi.Routes.Understand, async (HttpRequest request, CancellationToken ct) =>
{
    var requestId = RequestId(request);
    var (wav, context, error) = await ReadAudioAsync(request, ct);
    if (error is not null) return error;

    var total = Stopwatch.StartNew();
    var transcript = await TranscribeAsync(wav, context, ct);
    var sttMs = total.ElapsedMilliseconds;

    // Silence or noise: do not let the language model invent an intent.
    var (understanding, errors) = string.IsNullOrWhiteSpace(transcript)
        ? (new Understanding([UtteranceIntent.Unclear], false, VoiceRole.Instructor, null, [], null), (IReadOnlyList<string>)["Nothing was heard."])
        : await engines.Dialogue.UnderstandAsync(transcript, context, ct);

    var allMs = total.ElapsedMilliseconds;
    return Results.Json(new UnderstandResponse(requestId, transcript, understanding, errors, new Timings(sttMs, allMs - sttMs, allMs)), ModelApi.Json);
});

app.MapPost(ModelApi.Routes.Reply, async (HttpContext http, CancellationToken ct) =>
{
    ReplyRequest? body;
    try { body = await JsonSerializer.DeserializeAsync<ReplyRequest>(http.Request.Body, ModelApi.Json, ct); }
    catch (JsonException) { return Error(400, "bad_request", "Body is not valid JSON."); }
    if (body?.Understanding is null || string.IsNullOrWhiteSpace(body.OutcomeJson)) return Error(400, "bad_request", "Understanding or outcome is missing.");
    if (body.OutcomeJson.Length > 4000) return Error(413, "outcome_too_long", "Outcome is longer than 4000 characters.");

    var text = await engines.Dialogue.ReplyAsync(body, ct);
    if (text.Length > ModelApi.MaxTextChars) text = text[..ModelApi.MaxTextChars];
    // Placeholder: text only until a real voice (Piper) is installed; then the audio is filled in.
    var audio = engines.Tts.Status.Name == "stub" ? null : await engines.Tts.SynthesizeAsync(text, body.Understanding.ReplyAs, ct);
    return Results.Json(new ReplyResponse(RequestId(http.Request), text, audio), ModelApi.Json);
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
