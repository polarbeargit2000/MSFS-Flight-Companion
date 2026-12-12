using FlightCompanion.Core;

namespace FlightCompanion.Desktop;

/// <summary>
/// Local non-neural speech through Windows SAPI (late-bound COM, no NuGet package).
/// Must be created and used on the UI thread. Prefers a "Zira" voice, then any US English voice.
/// The audio output device can be chosen so the instructor stays off the BeyondATC/OBS devices.
/// </summary>
public sealed class SapiSpeaker : ISpeaker
{
    private const int SpeakAsync = 1;
    private const int SpeakAsyncPurge = 3;
    private readonly dynamic _voice;
    private readonly object? _defaultOutput;
    private readonly List<string> _outputs = new();

    public string? VoiceName { get; }
    public string? Error { get; }
    public IReadOnlyList<string> Outputs => _outputs;

    public SapiSpeaker()
    {
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new InvalidOperationException("SAPI is not available.");
            _voice = Activator.CreateInstance(type)!;

            try
            {
                dynamic tokens = _voice.GetVoices();
                object? zira = null, american = null;
                for (var k = 0; k < (int)tokens.Count; k++)
                {
                    dynamic token = tokens.Item(k);
                    string desc = token.GetDescription();
                    if (zira is null && desc.Contains("Zira", StringComparison.OrdinalIgnoreCase)) zira = token;
                    if (american is null && desc.Contains("United States", StringComparison.OrdinalIgnoreCase)) american = token;
                }
                var chosen = zira ?? american;
                if (chosen is not null) _voice.Voice = chosen;
            }
            catch (Exception) { /* keep the default voice */ }

            try
            {
                _defaultOutput = _voice.AudioOutput;
                dynamic outs = _voice.GetAudioOutputs();
                for (var k = 0; k < (int)outs.Count; k++) _outputs.Add((string)outs.Item(k).GetDescription());
            }
            catch (Exception) { /* output choice stays unavailable */ }

            VoiceName = (string)_voice.Voice.GetDescription();
            _voice.Volume = 100;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _voice = null!;
        }
    }

    /// <summary>Null or empty selects the default output.</summary>
    public bool SetOutput(string? description)
    {
        if (_voice is null) return false;
        try
        {
            Stop();
            if (string.IsNullOrEmpty(description))
            {
                if (_defaultOutput is not null) _voice.AudioOutput = _defaultOutput;
                return true;
            }
            dynamic outs = _voice.GetAudioOutputs();
            for (var k = 0; k < (int)outs.Count; k++)
            {
                dynamic o = outs.Item(k);
                if ((string)o.GetDescription() == description) { _voice.AudioOutput = o; return true; }
            }
        }
        catch (Exception) { }
        return false;
    }

    public void Speak(string text)
    {
        if (_voice is null || string.IsNullOrWhiteSpace(text)) return;
        try { _voice.Speak(text, SpeakAsync); } catch (Exception) { }
    }

    public void Stop()
    {
        if (_voice is null) return;
        try { _voice.Speak("", SpeakAsyncPurge); } catch (Exception) { }
    }
}
