using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FlightCompanion.Model;

namespace FlightCompanion.ModelClient;

/// <summary>Talks to the model service over HTTP. Same code whether the service is on this PC or on the model PC.</summary>
public sealed class HttpModelClient : IModelClient, IDisposable
{
    private readonly HttpClient _http;

    public ModelProfile Profile { get; }

    /// <exception cref="ArgumentException">The profile's BaseUrl is not a valid http(s) address.</exception>
    public HttpModelClient(ModelProfile profile)
    {
        Profile = profile;
        if (!Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != "http" && baseUri.Scheme != "https"))
            throw new ArgumentException($"'{profile.BaseUrl}' is not a valid http(s) address.", nameof(profile));

        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, profile.ConnectTimeoutSeconds)) };
        _http = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(Math.Max(1, profile.RequestTimeoutSeconds))
        };
        if (!string.IsNullOrEmpty(profile.Token))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profile.Token);
    }

    public Task<ModelResult<HealthResponse>> HealthAsync(CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            using var response = await _http.GetAsync(ModelApi.Routes.Health, ct);
            await EnsureSuccessAsync(response, ct);
            var health = await response.Content.ReadFromJsonAsync<HealthResponse>(ModelApi.Json, ct)
                         ?? throw new InvalidDataException("Empty health reply.");
            if (health.ContractVersion != ModelApi.ContractVersion)
                throw new InvalidDataException($"Contract mismatch: companion speaks v{ModelApi.ContractVersion}, service speaks v{health.ContractVersion}. Update the model-pc folder or the companion.");
            return health;
        });

    public Task<ModelResult<ParseResponse>> ParseAtcAsync(ReadOnlyMemory<byte> pcm16, int sampleRate, int channels, ParseContext context, CancellationToken ct = default) =>
        SendAudioAsync<ParseResponse>(ModelApi.Routes.ParseAtc, pcm16, sampleRate, channels, context, ct);

    public Task<ModelResult<UnderstandResponse>> UnderstandAsync(ReadOnlyMemory<byte> pcm16, int sampleRate, int channels, ParseContext context, CancellationToken ct = default) =>
        SendAudioAsync<UnderstandResponse>(ModelApi.Routes.Understand, pcm16, sampleRate, channels, context, ct);

    public Task<ModelResult<ReplyResponse>> ReplyAsync(ReplyRequest reply, CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            using var request = NewRequest(HttpMethod.Post, ModelApi.Routes.Reply);
            request.Content = JsonContent.Create(reply, options: ModelApi.Json);
            using var response = await _http.SendAsync(request, ct);
            await EnsureSuccessAsync(response, ct);
            return await response.Content.ReadFromJsonAsync<ReplyResponse>(ModelApi.Json, ct)
                   ?? throw new InvalidDataException("Empty reply.");
        });

    private Task<ModelResult<T>> SendAudioAsync<T>(string route, ReadOnlyMemory<byte> pcm16, int sampleRate, int channels, ParseContext context, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var wav = WavAudio.FromPcm16(pcm16.Span, sampleRate, channels);
            using var form = new MultipartFormDataContent();
            var audio = new ByteArrayContent(wav);
            audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(audio, ModelApi.AudioPart, "ptt.wav");
            form.Add(new StringContent(JsonSerializer.Serialize(context, ModelApi.Json)), ModelApi.ContextPart);

            using var request = NewRequest(HttpMethod.Post, route);
            request.Content = form;
            using var response = await _http.SendAsync(request, ct);
            await EnsureSuccessAsync(response, ct);
            return await response.Content.ReadFromJsonAsync<T>(ModelApi.Json, ct)
                   ?? throw new InvalidDataException("Empty reply.");
        });

    public Task<ModelResult<ModelAudio>> SpeakAsync(string text, VoiceRole role, CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            using var request = NewRequest(HttpMethod.Post, ModelApi.Routes.Speak);
            request.Content = JsonContent.Create(new SpeakRequest(text, role), options: ModelApi.Json);
            using var response = await _http.SendAsync(request, ct);
            await EnsureSuccessAsync(response, ct);
            return ReadAudio(await response.Content.ReadAsByteArrayAsync(ct));
        });

    public Task<ModelResult<NarrationResult>> NarrateAsync(string kind, string factsJson, VoiceRole role, CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            using var request = NewRequest(HttpMethod.Post, ModelApi.Routes.Narrate);
            request.Content = JsonContent.Create(new NarrateRequest(kind, factsJson, role), options: ModelApi.Json);
            using var response = await _http.SendAsync(request, ct);
            await EnsureSuccessAsync(response, ct);
            var text = response.Headers.TryGetValues(ModelApi.SpokenTextHeader, out var values)
                ? Uri.UnescapeDataString(values.First())
                : "";
            return new NarrationResult(text, ReadAudio(await response.Content.ReadAsByteArrayAsync(ct)));
        });

    public void Dispose() => _http.Dispose();

    private static HttpRequestMessage NewRequest(HttpMethod method, string route)
    {
        var request = new HttpRequestMessage(method, route);
        request.Headers.Add(ModelApi.RequestIdHeader, Guid.NewGuid().ToString("N")[..8]);
        return request;
    }

    private static ModelAudio ReadAudio(byte[] wav)
    {
        if (!WavAudio.TryReadPcm16(wav, out var pcm, out var rate, out var channels, out var error))
            throw new InvalidDataException("The service sent audio that cannot be read: " + error);
        return new ModelAudio(pcm, rate, channels);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        ErrorResponse? error = null;
        try { error = await response.Content.ReadFromJsonAsync<ErrorResponse>(ModelApi.Json, ct); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { }
        throw new ModelServiceException(error?.Message ?? $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
    }

    private async Task<ModelResult<T>> RunAsync<T>(Func<Task<T>> call)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            return ModelResult<T>.Success(await call(), watch.Elapsed);
        }
        catch (ModelServiceException ex)
        {
            return ModelResult<T>.Fail("Model service: " + ex.Message, watch.Elapsed);
        }
        catch (InvalidDataException ex)
        {
            return ModelResult<T>.Fail(ex.Message, watch.Elapsed);
        }
        catch (JsonException ex)
        {
            return ModelResult<T>.Fail("Unexpected reply from the model service: " + ex.Message, watch.Elapsed);
        }
        catch (HttpRequestException ex)
        {
            return ModelResult<T>.Fail($"Cannot reach the model service at {Profile.BaseUrl}: {ex.Message}", watch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            return ModelResult<T>.Fail($"No answer from {Profile.BaseUrl} within {Profile.RequestTimeoutSeconds} s (or cancelled).", watch.Elapsed);
        }
    }

    private sealed class ModelServiceException(string message) : Exception(message);
}
