using System.Text.Json;
using FlightCompanion.Model;
using FlightCompanion.ModelClient;

namespace FlightCompanion.Exchange;

/// <summary>One finished push-to-talk exchange, as written to the log.</summary>
public sealed record ExchangeRecord(
    DateTime Utc, string? RequestId, string? Transcript, Understanding? Understanding, string? OutcomeJson,
    string? ReplyText, IReadOnlyList<string> Errors, string? PilotWav, string? ReplyWav, long TotalMs);

/// <summary>
/// Scenario 1, pilot PTT: recording to speech-to-text and language model, the app acts, then a reply if one is needed.
/// Exchanges run one at a time in the order spoken. Call from one thread (the UI thread); <c>act</c> runs on it too.
/// </summary>
public sealed class PttExchange(string logDir)
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>Never throws for service or file failures; they are listed in the record.</summary>
    /// <param name="act">The app's part: apply instructions, look up values. Returns the outcome as JSON.</param>
    public async Task<(ExchangeRecord Record, byte[]? ReplyAudio)> RunAsync(
        IModelClient client, byte[] pcm16, int sampleRate, int channels, ParseContext context,
        Func<UnderstandResponse, string> act, CancellationToken ct = default)
    {
        await _turn.WaitAsync(ct);
        try
        {
            var started = DateTime.UtcNow;
            var errors = new List<string>();
            var stem = Path.Combine(logDir, started.ToString("yyyyMMdd-HHmmss-fff"));
            var pilotWav = Save(stem + "-pilot.wav", WavAudio.FromPcm16(pcm16, sampleRate, channels), errors);

            UnderstandResponse? heard = null;
            string? outcome = null, reply = null, replyWav = null;
            byte[]? audio = null;

            var understood = await client.UnderstandAsync(pcm16, sampleRate, channels, context, ct);
            if (!understood.Ok) errors.Add(understood.Error!);
            else
            {
                heard = understood.Value!;
                errors.AddRange(heard.Errors);
                try { outcome = act(heard); }
                catch (Exception ex)
                {
                    errors.Add("The app could not act: " + ex.Message);
                    outcome = """{"applied":false,"reason":"internal error"}""";
                }

                if (heard.Understanding.ReplyRequired)
                {
                    var answered = await client.ReplyAsync(new(heard.Transcript, heard.Understanding, outcome), ct);
                    if (!answered.Ok) errors.Add(answered.Error!);
                    else
                    {
                        reply = answered.Value!.Text;
                        audio = answered.Value.AudioWav;
                        if (audio is not null) replyWav = Save(stem + "-reply.wav", audio, errors);
                    }
                }
            }

            var record = new ExchangeRecord(started, heard?.RequestId, heard?.Transcript, heard?.Understanding, outcome,
                reply, errors, pilotWav, replyWav, (long)(DateTime.UtcNow - started).TotalMilliseconds);
            try
            {
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "exchanges.jsonl"), JsonSerializer.Serialize(record, ModelApi.Json) + "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add("Log not saved: " + ex.Message); }
            return (record, audio);
        }
        finally { _turn.Release(); }
    }

    private string? Save(string path, byte[] data, List<string> errors)
    {
        try
        {
            Directory.CreateDirectory(logDir);
            File.WriteAllBytes(path, data);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add("Audio not saved: " + ex.Message);
            return null;
        }
    }
}
