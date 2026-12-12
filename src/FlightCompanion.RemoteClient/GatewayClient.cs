using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FlightCompanion.Core;

namespace FlightCompanion.RemoteClient;

public sealed record GatewayResult(InferenceResponse? Response, string? Error, long RoundTripMs);

/// <summary>Talks to the gateway. Never throws for network problems: failures come back as an Error string.</summary>
public sealed class GatewayClient(HttpClient http)
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:5051";
    public string? Token { get; set; }

    private HttpRequestMessage Build(HttpMethod method, string path, HttpContent? content = null)
    {
        var msg = new HttpRequestMessage(method, BaseUrl.TrimEnd('/') + path) { Content = content };
        if (!string.IsNullOrEmpty(Token)) msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return msg;
    }

    public async Task<GatewayResult> PingAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var msg = Build(HttpMethod.Get, "/v1/health");
            using var resp = await http.SendAsync(msg, cts.Token);
            if (resp.StatusCode == HttpStatusCode.Unauthorized) return new(null, "Gateway rejected the token.", sw.ElapsedMilliseconds);
            if (!resp.IsSuccessStatusCode) return new(null, $"Gateway returned HTTP {(int)resp.StatusCode}.", sw.ElapsedMilliseconds);
            return new(null, null, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(null, $"Timed out after {timeout.TotalSeconds:F0} s.", sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) { return new(null, "Cancelled.", sw.ElapsedMilliseconds); }
        catch (HttpRequestException ex) { return new(null, "Gateway unreachable: " + ex.Message, sw.ElapsedMilliseconds); }
    }

    public async Task<GatewayResult> InferAsync(InferenceRequest request, TimeSpan timeout, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var msg = Build(HttpMethod.Post, "/v1/infer", JsonContent.Create(request));
            using var resp = await http.SendAsync(msg, cts.Token);
            if (resp.StatusCode == HttpStatusCode.Unauthorized) return new(null, "Gateway rejected the token.", sw.ElapsedMilliseconds);
            if (!resp.IsSuccessStatusCode) return new(null, $"Gateway returned HTTP {(int)resp.StatusCode}.", sw.ElapsedMilliseconds);

            var body = await resp.Content.ReadFromJsonAsync<InferenceResponse>(cancellationToken: cts.Token);
            return body is null
                ? new(null, "The gateway sent an empty response.", sw.ElapsedMilliseconds)
                : new(body, null, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(null, $"Timed out after {timeout.TotalSeconds:F0} s.", sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) { return new(null, "Cancelled.", sw.ElapsedMilliseconds); }
        catch (HttpRequestException ex) { return new(null, "Gateway unreachable: " + ex.Message, sw.ElapsedMilliseconds); }
    }
}
