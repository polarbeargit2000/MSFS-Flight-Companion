using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Exchange;
using FlightCompanion.Logging;
using FlightCompanion.Mic;
using FlightCompanion.Model;
using FlightCompanion.ModelClient;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the model-service module working: pick the profile (this PC or the model PC), check the connection,
/// hear a voice test, and see what a push-to-talk recording came back as. Placeholder: the clearance is shown and can be
/// copied, then pasted with the ATC panel's Paste JSON button. Applying it automatically comes later.
/// </summary>
public partial class ModelPanel : UserControl
{
    private readonly ClipPlayer _player = new();
    private ModelClientConfig _config = new();
    private HttpModelClient? _client;
    private bool _loading;
    private bool _configLoaded;
    private string? _lastClearanceJson;

    private readonly PttExchange _exchange = new(System.IO.Path.Combine(AppPaths.LogDir, "radio"));

    /// <summary>Set by the host: applies instructions and looks up values, returning the outcome as JSON.</summary>
    public Func<UnderstandResponse, string>? Act { get; set; }

    /// <summary>Set by the host: what the service is told about the flight with each recording.</summary>
    public Func<ParseContext>? GetContext { get; set; }

    public ModelPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_configLoaded) return;
            _configLoaded = true;
            LoadConfig();
        };
    }

    /// <summary>Called by the host with every finished push-to-talk recording. Sends it only if the box is ticked.</summary>
    public void OnClipRecorded(AudioClip clip)
    {
        if (AutoSendBox.IsChecked != true) return;
        _ = SendClipAsync(clip);
    }

    /// <summary>Speaks exactly this text with the model service's voice. For other modules to call through the host.</summary>
    public async Task SpeakAsync(string text, VoiceRole role)
    {
        if (_client is null) { StatusText.Text = "No model service configured."; return; }
        StatusText.Text = "Requesting voice...";
        var result = await _client.SpeakAsync(text, role);
        if (!result.Ok) { Fail("voice", result.Error); return; }

        Play(result.Value!);
        StatusText.Text = $"Voice received in {result.Elapsed.TotalMilliseconds:F0} ms ({role}).";
        DebugLog.Instance.Write("model", $"speak {role}: {text.Length} chars in {result.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>Has the model phrase machine-made facts as a spoken callout. Returns the words, or null on failure.</summary>
    public async Task<string?> NarrateAsync(string kind, string factsJson, VoiceRole role = VoiceRole.Instructor)
    {
        if (_client is null) { StatusText.Text = "No model service configured."; return null; }
        var result = await _client.NarrateAsync(kind, factsJson, role);
        if (!result.Ok) { Fail("narrate", result.Error); return null; }

        Play(result.Value!.Audio);
        StatusText.Text = $"Callout received in {result.Elapsed.TotalMilliseconds:F0} ms: {result.Value.Text}";
        DebugLog.Instance.Write("model", $"narrate {kind}: \"{result.Value.Text}\" in {result.Elapsed.TotalMilliseconds:F0} ms");
        return result.Value.Text;
    }

    public void Shutdown()
    {
        _player.Dispose();
        _client?.Dispose();
    }

    private void LoadConfig()
    {
        _config = ModelClientConfig.LoadOrCreate(AppPaths.ModelClientConfigPath);
        if (_config.LoadError is not null)
        {
            StatusText.Text = "Config file problem, using defaults: " + _config.LoadError;
            DebugLog.Instance.Write("error", "model-client config: " + _config.LoadError);
        }

        _loading = true;
        ProfileBox.Items.Clear();
        foreach (var name in _config.Profiles.Keys) ProfileBox.Items.Add(name);
        ProfileBox.SelectedItem = _config.Active;
        if (ProfileBox.SelectedIndex < 0 && ProfileBox.Items.Count > 0) ProfileBox.SelectedIndex = 0;
        _loading = false;

        ApplyProfile();
    }

    private void ApplyProfile()
    {
        _client?.Dispose();
        _client = null;
        HealthText.Text = "Not checked.";

        var profile = _config.ActiveProfile;
        EndpointText.Text = profile.BaseUrl;
        try
        {
            _client = new HttpModelClient(profile);
            DebugLog.Instance.Write("model", $"profile '{_config.Active}' -> {profile.BaseUrl}");
        }
        catch (ArgumentException ex)
        {
            StatusText.Text = ex.Message;
            DebugLog.Instance.Write("error", "model-client: " + ex.Message);
        }
    }

    private void OnProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileBox.SelectedItem is not string name) return;
        _config.Active = name;
        try { _config.Save(AppPaths.ModelClientConfigPath); }
        catch (Exception ex) { DebugLog.Instance.Write("error", "could not save model-client config: " + ex.Message); }
        ApplyProfile();
    }

    private void OnReloadConfig(object sender, RoutedEventArgs e) => LoadConfig();

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (_client is null) { HealthText.Text = "No valid endpoint."; return; }
        HealthText.Text = "Checking...";
        var result = await _client.HealthAsync();
        if (!result.Ok)
        {
            HealthText.Text = "Failed: " + result.Error;
            DebugLog.Instance.Write("model", "health check failed: " + result.Error);
            return;
        }

        var h = result.Value!;
        HealthText.Text = $"OK in {result.Elapsed.TotalMilliseconds:F0} ms. STT {Describe(h.Stt)}, LLM {Describe(h.Llm)}, TTS {Describe(h.Tts)}.";
        DebugLog.Instance.Write("model", $"health OK ({result.Elapsed.TotalMilliseconds:F0} ms), host {h.HostVersion}");
    }

    private static string Describe(EngineStatus s) => s.Ready ? s.Name : s.Name + " (not ready)";

    private async void OnSpeakInstructor(object sender, RoutedEventArgs e) => await SpeakAsync(SpeakBox.Text, VoiceRole.Instructor);

    private async void OnSpeakAtc(object sender, RoutedEventArgs e) => await SpeakAsync(SpeakBox.Text, VoiceRole.Atc);

    private async Task SendClipAsync(AudioClip clip)
    {
        if (_client is null) { StatusText.Text = "No model service configured."; return; }
        var context = GetContext?.Invoke() ?? new ParseContext(null, null, false, null);
        StatusText.Text = $"Sending {clip.Seconds:F1} s recording...";

        var (record, audio) = await _exchange.RunAsync(_client, clip.Pcm16, clip.SampleRate, clip.Channels, context,
            heard => Act?.Invoke(heard) ?? "{}");

        TranscriptText.Text = "Heard: " + record.Transcript + (record.ReplyText is null ? "" : "\nReply: " + record.ReplyText);
        _lastClearanceJson = record.Understanding?.ClearanceJson;
        ClearanceBox.Text = _lastClearanceJson ?? "(no instructions)";
        CopyClearanceButton.IsEnabled = _lastClearanceJson is not null;
        StatusText.Text = record.Errors.Count == 0 ? $"Done in {record.TotalMs} ms." : "Problem: " + string.Join("; ", record.Errors);
        DebugLog.Instance.Write("model",
            $"ptt {record.RequestId}: \"{record.Transcript}\" outcome {record.OutcomeJson} reply \"{record.ReplyText}\" ({record.TotalMs} ms)");
        foreach (var error in record.Errors) DebugLog.Instance.Write("error", "ptt: " + error);

        if (audio is null) return;
        if (WavAudio.TryReadPcm16(audio, out var pcm, out var rate, out var channels, out var wavError))
            Play(new ModelAudio(pcm, rate, channels));
        else DebugLog.Instance.Write("error", "reply audio: " + wavError);
    }

    private void OnCopyClearance(object sender, RoutedEventArgs e)
    {
        if (_lastClearanceJson is null) return;
        try { Clipboard.SetText(_lastClearanceJson); StatusText.Text = "Copied. Use Paste JSON in the ATC panel."; }
        catch (Exception ex) { StatusText.Text = "Could not copy: " + ex.Message; }
    }

    private void Play(ModelAudio audio)
    {
        try { _player.Play(new AudioClip(audio.Pcm16, audio.SampleRate, audio.Channels)); }
        catch (Exception ex)
        {
            StatusText.Text = "Playback failed: " + ex.Message;
            DebugLog.Instance.Write("error", "model playback: " + ex.Message);
        }
    }

    private void Fail(string what, string? error)
    {
        StatusText.Text = $"{what} failed: {error}";
        DebugLog.Instance.Write("model", $"{what} failed: {error}");
    }
}
