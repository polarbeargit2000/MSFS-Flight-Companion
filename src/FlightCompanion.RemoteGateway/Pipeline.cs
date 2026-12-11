using System.Diagnostics;
using FlightCompanion.Core;

namespace FlightCompanion.RemoteGateway;

/// <summary>
/// Orchestrates speech-to-text, the deterministic heading parser, the LLM and text-to-speech.
/// A callout cancels any conversation request in progress and goes straight to text-to-speech.
/// Heading commands never reach the LLM.
/// </summary>
public sealed class Pipeline(ISttBackend stt, ILlmBackend llm, ITtsBackend tts)
{
    public const double MaxAudioSeconds = 20;

    private readonly SemaphoreSlim _llmGate = new(1, 1);
    private readonly object _lock = new();
    private CancellationTokenSource? _conversation;

    public async Task<InferenceResponse> RunAsync(InferenceRequest r, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        if (r.Kind == InferenceKind.Callout) return await CalloutAsync(r, total, ct);

        if (r.AudioPcm16 is { Length: > 0 } audio)
        {
            if (r.SampleRate <= 0) throw new ArgumentException("SampleRate must be positive when audio is sent.");
            if (audio.Length / (r.SampleRate * 2.0) > MaxAudioSeconds + 0.5)
                throw new ArgumentException($"Audio is longer than {MaxAudioSeconds} s.");
        }

        CancellationTokenSource cts;
        lock (_lock)
        {
            _conversation?.Cancel();
            cts = _conversation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        }

        try
        {
            return await ConversationAsync(r, total, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return new InferenceResponse(r.RequestId, null, "", null, null, new StageMetrics(0, 0, 0, total.ElapsedMilliseconds), true);
        }
        finally
        {
            lock (_lock) { if (ReferenceEquals(_conversation, cts)) _conversation = null; }
            cts.Dispose();
        }
    }

    private async Task<InferenceResponse> CalloutAsync(InferenceRequest r, Stopwatch total, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Text)) throw new ArgumentException("A callout needs text.");
        lock (_lock) _conversation?.Cancel();

        var sw = Stopwatch.StartNew();
        var wav = await tts.SynthesizeWavAsync(r.Text, ct);
        return new InferenceResponse(r.RequestId, null, r.Text, new CompanionAction(ActionKinds.SpeakAdvisory, null), wav,
            new StageMetrics(0, 0, sw.ElapsedMilliseconds, total.ElapsedMilliseconds), false);
    }

    private async Task<InferenceResponse> ConversationAsync(InferenceRequest r, Stopwatch total, CancellationToken ct)
    {
        long sttMs = 0, llmMs = 0;

        string transcript;
        if (!string.IsNullOrWhiteSpace(r.Text)) transcript = r.Text.Trim();
        else if (r.AudioPcm16 is { Length: > 0 } audio)
        {
            var sw = Stopwatch.StartNew();
            transcript = (await stt.TranscribeAsync(audio, r.SampleRate, ct)).Trim();
            sttMs = sw.ElapsedMilliseconds;
        }
        else throw new ArgumentException("A conversation request needs text or audio.");

        string spoken;
        CompanionAction action;
        if (HeadingCommandParser.TryParse(transcript, out var cmd) && cmd is not null)
        {
            if (cmd.Kind == HeadingCommandKind.Set)
            {
                action = new CompanionAction(ActionKinds.SetHeadingTarget, cmd.Heading);
                spoken = $"Roger, heading {Phrasing.Heading(cmd.Heading!.Value)}.";
            }
            else
            {
                action = new CompanionAction(ActionKinds.CancelHeadingTarget, null);
                spoken = "Heading target cancelled.";
            }
        }
        else
        {
            var sw = Stopwatch.StartNew();
            await _llmGate.WaitAsync(ct);
            try
            {
                var raw = await llm.ReplyAsync(new LlmRequest(transcript, r.Think, r.Telemetry, r.HeadingTarget), ct);
                spoken = TextCleaning.StripThinking(raw);
            }
            finally { _llmGate.Release(); }
            llmMs = sw.ElapsedMilliseconds;
            if (string.IsNullOrWhiteSpace(spoken)) spoken = "Sorry, I didn't catch that.";
            action = new CompanionAction(ActionKinds.SpeakAdvisory, null);
        }

        var t = Stopwatch.StartNew();
        var wav = await tts.SynthesizeWavAsync(spoken, ct);
        return new InferenceResponse(r.RequestId, transcript, spoken, action, wav,
            new StageMetrics(sttMs, llmMs, t.ElapsedMilliseconds, total.ElapsedMilliseconds), false);
    }
}
