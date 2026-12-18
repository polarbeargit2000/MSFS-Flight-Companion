using System.Net.Http.Headers;
using System.Text.Json;
using FlightCompanion.Model;

namespace FlightCompanion.ModelHost.Engines;

/// <summary>Sends the recording to a running whisper.cpp server (whisper-server, POST /inference).</summary>
public sealed class WhisperCppSpeechToText(SttConfig config, HttpClient http) : ISpeechToText
{
    public EngineStatus Status => new("whispercpp", true, config.Endpoint + " (not probed)");

    public async Task<string> TranscribeAsync(byte[] wav, CancellationToken ct) => await TranscribeAsync(wav, null, ct);

    public async Task<string> TranscribeAsync(byte[] wav, string? prompt, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(wav);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "ptt.wav");
        form.Add(new StringContent("json"), "response_format");
        form.Add(new StringContent(config.Language), "language");
        form.Add(new StringContent("0"), "temperature");
        if (!string.IsNullOrWhiteSpace(prompt)) form.Add(new StringContent(prompt), "prompt");

        try
        {
            using var response = await http.PostAsync(config.Endpoint.TrimEnd('/') + "/inference", form, ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return doc.RootElement.GetProperty("text").GetString()?.Trim() ?? "";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                   || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new EngineException("whispercpp", ex.Message);
        }
    }
}
