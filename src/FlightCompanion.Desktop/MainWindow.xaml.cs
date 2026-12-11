using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlightCompanion.Core;
using FlightCompanion.Input;
using FlightCompanion.RemoteClient;
using FlightCompanion.Sim;
using NAudio.Wave;

namespace FlightCompanion.Desktop;

public partial class MainWindow : Window
{
    private static readonly string DataDir = AppPaths.DataDir;
    private static readonly string SettingsPath = Path.Combine(DataDir, "audio-settings.json");
    private static readonly string TaxiSettingsPath = Path.Combine(DataDir, "taxi-settings.json");
    private static readonly string AirportDir = Path.Combine(DataDir, "airports");
    private static readonly string TaxiSamplePath = Path.Combine(DataDir, "beyondatc-taxi-lines.txt");
    private static readonly string DefaultLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "Skirmish Mode Games, Inc", "BeyondATC", "Player.log");

    private static readonly TimeSpan CalloutTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ConversationTimeout = TimeSpan.FromSeconds(45);

    private readonly SimConnectReader _reader = new();
    private readonly HttpClient _http = new();
    private readonly GatewayClient _gateway;
    private readonly PttController _ptt;
    private readonly HeadingInstructor _instructor = new();
    private readonly SapiSpeaker _speaker = new();
    private readonly MicRecorder _mic = new();
    private readonly TaxiRouteFollower _follower = new();
    private readonly object _sampleLock = new();
    private readonly Queue<string> _debugLines = new();

    private AudioSettings _settings;
    private TaxiSettings _taxiSettings;
    private AudioClip? _lastClip;
    private TelemetrySnapshot? _lastTelemetry;
    private WaveOutEvent? _playback;
    private CancellationTokenSource? _conversationCts;
    private SimBriefPlan? _plan;
    private TelemetryRecorder? _recorder;
    private AirportRaw? _airport;
    private TaxiNetwork? _network;
    private TaxiTracker? _tracker;
    private TaxiCalibrator? _calibrator;
    private FileTail? _logTail;
    private string? _airportPending;
    private string? _lastNarration;
    private string? _lastNarrationLogged;
    private string? _lastCallsignKey;
    private int _lastCalibrationLogged;
    private bool _loading = true;

    private static void Log(string category, string message) => DebugLog.Instance.Write(category, message);

    private bool LogTelemetry => LogTelemetryCheck.IsChecked == true;

    public MainWindow()
    {
        InitializeComponent();

        DebugLog.Instance.LineWritten += OnDebugLine;
        LogFileText.Text = DebugLog.Instance.FilePath is { } lp ? $"Writing to {lp}" : "The log file could not be created.";
        Log("app", $"window created; polling {_reader.PollHz} Hz");

        _gateway = new GatewayClient(_http);
        GatewayUrlBox.Text = Environment.GetEnvironmentVariable("MSFS_COMPANION_URL") ?? "http://127.0.0.1:5051";
        GatewayTokenBox.Password = Environment.GetEnvironmentVariable("MSFS_COMPANION_TOKEN") ?? "";

        VoiceText.Text = _speaker.Error is null ? $"Local voice: {_speaker.VoiceName}" : $"Speech unavailable: {_speaker.Error}";
        Log("speech", _speaker.Error is null ? $"voice {_speaker.VoiceName}; outputs: {string.Join(" | ", _speaker.Outputs)}" : $"unavailable: {_speaker.Error}");
        RefreshInstructor();

        _settings = AudioSettings.Load(SettingsPath);
        SetUpAudioPickers();
        Log("audio", $"microphones: {string.Join(" | ", MicRecorder.DeviceNames())}");

        _taxiSettings = TaxiSettings.Load(TaxiSettingsPath);
        AirportBox.Text = _taxiSettings.LastIcao ?? "";
        LogPathBox.Text = DefaultLogPath;
        Log("taxi", $"settings: airport {_taxiSettings.LastIcao ?? "none"}, convention {(_taxiSettings.Convention?.ToString() ?? "not detected yet")}");

        _reader.AirportLoaded += raw => Dispatcher.BeginInvoke(() =>
        {
            _airportPending = null;
            Log("taxi", $"MSFS returned {raw.Icao}: {raw.Points.Count} points, {raw.Parkings.Count} parking, {raw.Paths.Count} paths, " +
                        $"{raw.Names.Count} names, ref {raw.Latitude:F5},{raw.Longitude:F5}");
            AirportCache.Save(AirportDir, raw);
            ApplyAirport(raw, "from MSFS");
        });
        _reader.AirportError += msg => Dispatcher.BeginInvoke(() =>
        {
            _airportPending = null;
            Log("taxi", $"airport request failed: {msg}");
            TaxiStatusText.Text = $"Airport request failed: {msg}";
        });

        _mic.Level += p => Dispatcher.BeginInvoke(() => LevelBar.Value = p * 100);
        _mic.Recorded += clip => Dispatcher.BeginInvoke(() => OnClip(clip));
        _mic.Error += msg => Dispatcher.BeginInvoke(() =>
        {
            Log("audio", $"microphone error: {msg}");
            MicStatusText.Text = $"Microphone error: {msg}";
        });

        _ptt = new PttController(new WinmmButtonSource(), Path.Combine(DataDir, "ptt-bindings.json"));
        _ptt.StateChanged += () => Dispatcher.BeginInvoke(RefreshPtt);
        _ptt.Pressed += () =>
        {
            Log("ptt", "PTT pressed: recording starts; speech and any in-flight request are cancelled");
            Dispatcher.BeginInvoke(() =>
            {
                _speaker.Stop();
                _playback?.Stop();
                _conversationCts?.Cancel();
                MicStatusText.Text = "Recording (PTT held)...";
            });
            _mic.Start();
        };
        _ptt.Released += () => { Log("ptt", "PTT released: recording stops"); _mic.Stop(); };
        _ptt.ButtonSeen += e =>
        {
            Log("button", $"{e.Device.Name} (vid {e.Device.VendorId:X4} pid {e.Device.ProductId:X4}) button {e.Button} {(e.Pressed ? "pressed" : "released")}");
            Dispatcher.BeginInvoke(() =>
                LastButtonText.Text = $"Last button event: {e.Device.Name} button {e.Button} {(e.Pressed ? "pressed" : "released")}");
        };
        _ptt.Start();
        RefreshPtt();
        Log("ptt", $"controllers: {string.Join(" | ", _ptt.Devices.Select(d => $"{d.Name} ({d.ButtonCount} buttons)"))}; bindings: {string.Join(", ", _ptt.Bindings.Select(b => $"{b.DeviceName} #{b.Button}"))}");

        _reader.StateChanged += (state, msg) =>
        {
            Log("simconnect", msg is null ? state.ToString() : $"{state}: {msg}");
            Dispatcher.BeginInvoke(() => StatusText.Text = msg is null ? state.ToString() : $"{state}: {msg}");
        };
        _reader.Snapshot += s => Dispatcher.BeginInvoke(() => OnSnapshot(s));
        Closed += (_, _) =>
        {
            Log("app", "window closed");
            DebugLog.Instance.LineWritten -= OnDebugLine;
            _recorder?.Dispose(); _reader.Dispose(); _ptt.Dispose(); _mic.Dispose();
            _playback?.Dispose(); _conversationCts?.Cancel(); _logTail?.Dispose(); _http.Dispose();
        };
        _reader.Start();
    }

    // ---------- Debug log view ----------
    private void OnDebugLine(string line) => Dispatcher.BeginInvoke(() =>
    {
        _debugLines.Enqueue(line);
        while (_debugLines.Count > 250) _debugLines.Dequeue();
        LogView.Text = string.Join(Environment.NewLine, _debugLines);
        LogView.ScrollToEnd();
    });

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Open log folder");
        var dir = DebugLog.Instance.LogDirectory ?? AppPaths.LogDir;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void CopyLogPath_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Copy log path");
        if (DebugLog.Instance.FilePath is { } p) Clipboard.SetText(p);
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox c) Log("ui", $"option: {c.Name} = {c.IsChecked}");
    }

    // ---------- Audio ----------
    private void SetUpAudioPickers()
    {
        MicBox.Items.Add("Default device");
        foreach (var n in MicRecorder.DeviceNames()) MicBox.Items.Add(n);
        MicBox.SelectedItem = _settings.InputDevice is not null && MicBox.Items.Contains(_settings.InputDevice)
            ? _settings.InputDevice : MicBox.Items[0];
        _mic.DeviceNumber = MicBox.SelectedIndex - 1;

        VoiceOutBox.Items.Add("Default output");
        foreach (var n in _speaker.Outputs) VoiceOutBox.Items.Add(n);
        VoiceOutBox.SelectedItem = _settings.VoiceOutput is not null && VoiceOutBox.Items.Contains(_settings.VoiceOutput)
            ? _settings.VoiceOutput : VoiceOutBox.Items[0];
        _speaker.SetOutput(VoiceOutBox.SelectedIndex == 0 ? null : (string)VoiceOutBox.SelectedItem);

        SaveAudioCheck.IsChecked = _settings.SaveAudio;
        _loading = false;
    }

    private void MicBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MicBox.SelectedIndex < 0) return;
        _mic.DeviceNumber = MicBox.SelectedIndex - 1;
        _settings = _settings with { InputDevice = MicBox.SelectedIndex == 0 ? null : (string)MicBox.SelectedItem };
        _settings.Save(SettingsPath);
        Log("ui", $"microphone chosen: {MicBox.SelectedItem}");
    }

    private void VoiceOutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || VoiceOutBox.SelectedIndex < 0) return;
        var name = VoiceOutBox.SelectedIndex == 0 ? null : (string)VoiceOutBox.SelectedItem;
        var ok = _speaker.SetOutput(name);
        _settings = _settings with { VoiceOutput = name };
        _settings.Save(SettingsPath);
        Log("ui", $"voice output chosen: {name ?? "default"} (applied: {ok})");
    }

    private void SaveAudioCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with { SaveAudio = SaveAudioCheck.IsChecked == true };
        _settings.Save(SettingsPath);
        Log("ui", $"save captures as WAV = {_settings.SaveAudio}");
    }

    private void OnClip(AudioClip clip)
    {
        if (clip.Seconds < 0.3)
        {
            Log("audio", $"capture too short ({clip.Seconds:F2} s), ignored");
            MicStatusText.Text = $"Capture too short ({clip.Seconds:F2} s), ignored.";
            return;
        }
        _lastClip = clip;
        Log("audio", $"captured {clip.Seconds:F1} s, {clip.Pcm16.Length} bytes, {clip.SampleRate} Hz");
        MicStatusText.Text = $"Captured {clip.Seconds:F1} s ({clip.Pcm16.Length / 1024} KB), held in memory only.";

        if (_settings.SaveAudio)
        {
            var path = Path.Combine(DataDir, "audio", $"ptt-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, WavFile.FromPcm16(clip.Pcm16, clip.SampleRate, clip.Channels));
            Log("audio", $"saved capture to {path}");
            MicStatusText.Text += $" Saved to {path}";
        }
    }

    private void PlayLastButton_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Play last capture");
        if (_lastClip is null) { MicStatusText.Text = "Nothing captured yet."; return; }
        PlayWav(WavFile.FromPcm16(_lastClip.Pcm16, _lastClip.SampleRate, _lastClip.Channels));
    }

    private void PlayWav(byte[]? wav)
    {
        if (wav is null || wav.Length == 0) return;
        _playback?.Dispose();
        _playback = new WaveOutEvent();
        _playback.Init(new WaveFileReader(new MemoryStream(wav)));
        _playback.Play();
    }

    // ---------- Gateway ----------
    private GatewayClient Gateway()
    {
        _gateway.BaseUrl = GatewayUrlBox.Text.Trim();
        _gateway.Token = GatewayTokenBox.Password;
        return _gateway;
    }

    private async void GatewayPing_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", $"click: Ping {GatewayUrlBox.Text.Trim()}");
        GatewayStatusText.Text = "Pinging...";
        var r = await Gateway().PingAsync(CalloutTimeout);
        Log("gateway", r.Error is null ? $"ping ok, {r.RoundTripMs} ms" : $"ping failed: {r.Error}");
        GatewayStatusText.Text = r.Error ?? $"Gateway OK ({r.RoundTripMs} ms round trip).";
    }

    private async void SendLastCapture_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Send last capture");
        if (_lastClip is null) { GatewayStatusText.Text = "Capture something first: hold PTT and speak."; return; }

        _conversationCts?.Cancel();
        var cts = _conversationCts = new CancellationTokenSource();
        var think = ThinkCheck.IsChecked == true;
        var request = new InferenceRequest(Guid.NewGuid().ToString("N"), InferenceKind.Conversation, think,
            null, _lastClip.Pcm16, _lastClip.SampleRate, _lastTelemetry, _instructor.Target);

        Log("gateway", $"send conversation {request.RequestId[..8]}: audio {_lastClip.Seconds:F1} s, thinking {think}, heading target {_instructor.Target?.ToString() ?? "none"}");
        GatewayStatusText.Text = think ? "Sent (thinking on; waiting up to 45 s)..." : "Sent...";
        var result = await Gateway().InferAsync(request, ConversationTimeout, cts.Token);
        if (ReferenceEquals(_conversationCts, cts)) _conversationCts = null;
        HandleGatewayResult(result);
    }

    private void HandleGatewayResult(GatewayResult r)
    {
        if (r.Response is null)
        {
            Log("gateway", $"no response: {r.Error} ({r.RoundTripMs} ms)");
            GatewayStatusText.Text = r.Error ?? "No response.";
            return;
        }
        var x = r.Response;
        if (x.Cancelled)
        {
            Log("gateway", $"response {x.RequestId[..8]}: pre-empted by a callout");
            GatewayStatusText.Text = "The request was pre-empted by a callout.";
            return;
        }

        var m = x.Metrics;
        Log("gateway", $"response {x.RequestId[..8]}: heard \"{x.Transcript}\"; said \"{x.SpokenText}\"; action {x.Action?.Kind}/{x.Action?.Heading}; " +
                       $"STT {m.SttMs} ms, LLM {m.LlmMs} ms, TTS {m.TtsMs} ms, gateway {m.TotalMs} ms, round trip {r.RoundTripMs} ms");

        if (x.Action is { Kind: ActionKinds.SetHeadingTarget, Heading: int h } && h is >= 1 and <= 360)
        {
            _instructor.SetTarget(h);
            RefreshInstructor();
        }
        else if (x.Action?.Kind == ActionKinds.CancelHeadingTarget)
        {
            _instructor.Cancel();
            RefreshInstructor();
        }

        LastCalloutText.Text = $"[{DateTime.Now:HH:mm:ss}] {x.SpokenText}";
        GatewayStatusText.Text = $"Heard: \"{x.Transcript}\"  |  STT {m.SttMs} ms, LLM {m.LlmMs} ms, TTS {m.TtsMs} ms, " +
                                 $"gateway {m.TotalMs} ms, round trip {r.RoundTripMs} ms";
        PlayWav(x.AudioWav);
    }

    private async void SendTestCallout_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Send test callout");
        await SpeakViaGatewayAsync("Test callout. You're drifting right of heading two three zero.");
    }

    private async Task SpeakViaGatewayAsync(string text)
    {
        var request = new InferenceRequest(Guid.NewGuid().ToString("N"), InferenceKind.Callout, false,
            text, null, 0, null, _instructor.Target);
        Log("gateway", $"send callout {request.RequestId[..8]}: \"{text}\"");
        var r = await Gateway().InferAsync(request, CalloutTimeout);
        if (r.Response?.AudioWav is { Length: > 0 } wav)
        {
            Log("gateway", $"callout spoken through the gateway, round trip {r.RoundTripMs} ms");
            PlayWav(wav);
            GatewayStatusText.Text = $"Callout spoken through the gateway ({r.RoundTripMs} ms).";
        }
        else
        {
            Log("gateway", $"callout failed ({r.Error}); falling back to the Windows voice");
            GatewayStatusText.Text = $"Gateway failed ({r.Error}); spoke with the Windows voice instead.";
            if (SpeakCheck.IsChecked == true) _speaker.Speak(text);
        }
    }

    private void SpeakText(string text)
    {
        Log("speech", $"speak ({(UseGatewayCheck.IsChecked == true ? "gateway" : "Windows voice")}): \"{text}\"");
        if (UseGatewayCheck.IsChecked == true) _ = SpeakViaGatewayAsync(text);
        else _speaker.Speak(text);
    }

    // ---------- Taxi awareness ----------
    private string TaxiReadiness() =>
        _airport is null ? "No airport is loaded yet. Enter the airport code and press Load airport." :
        _calibrator is not null ? "Still working out the airport coordinates. Keep taxiing along a taxiway." :
        _tracker is null ? "Taxi tracking isn't ready yet." :
        _lastTelemetry is { OnGround: false } ? "You're airborne." :
        "Waiting for a position update.";

    private void SpeakTaxi_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Speak taxi update");
        var text = _lastNarration ?? TaxiReadiness();
        if (_lastNarration is null) TaxiStatusText.Text = text;
        SpeakText(text);
    }

    private void LoadAirport_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", $"click: Load airport '{AirportBox.Text.Trim()}'");
        StartAirportLoad(AirportBox.Text.Trim().ToUpperInvariant());
    }

    private async void StartAirportLoad(string icao)
    {
        if (icao.Length < 3 || !icao.All(char.IsAsciiLetterOrDigit))
        {
            TaxiStatusText.Text = "Enter the airport ICAO code, for example EGLL.";
            return;
        }
        AirportBox.Text = icao;
        _taxiSettings = _taxiSettings with { LastIcao = icao };
        _taxiSettings.Save(TaxiSettingsPath);

        if (AirportCache.TryLoad(AirportDir, icao) is { } cached)
        {
            Log("taxi", $"{icao} loaded from the saved copy");
            ApplyAirport(cached, "from the saved copy");
            return;
        }

        _airportPending = icao;
        Log("taxi", $"requesting {icao} from MSFS");
        TaxiStatusText.Text = $"Requesting {icao} from MSFS...";
        _reader.RequestAirport(icao);
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (_airportPending == icao)
        {
            _airportPending = null;
            Log("taxi", $"no answer from MSFS for {icao} after 20 s");
            TaxiStatusText.Text = "No answer from MSFS after 20 s. Check the ICAO code and the status line at the top for a SimConnect exception.";
        }
    }

    private void ApplyAirport(AirportRaw raw, string source)
    {
        _airport = raw;
        _calibrator = null;
        _network = null;
        _tracker = null;
        _lastCalibrationLogged = 0;

        var summary = $"{raw.Icao}: {raw.Points.Count} taxi points, {raw.Paths.Count} paths, {raw.Names.Count} names, " +
                      $"{raw.Parkings.Count} parking spots ({source}).";
        if (_taxiSettings.Convention is { } c)
        {
            BuildNetwork(c);
            TaxiStatusText.Text = $"{summary} Coordinate convention: {c}.";
        }
        else
        {
            _calibrator = new TaxiCalibrator(raw);
            TaxiStatusText.Text = $"{summary} Taxi along a taxiway so the coordinate convention can be detected.";
        }
        Log("taxi", TaxiStatusText.Text);
    }

    private void BuildNetwork(TaxiConvention convention)
    {
        _network = TaxiNetworkBuilder.Build(_airport!, convention);
        _tracker = new TaxiTracker(_network);
        var byType = _network.Segments.GroupBy(s => s.Type).Select(g => $"{g.Key}={g.Count()}");
        Log("taxi", $"network built with {convention}: {_network.Segments.Count} usable paths ({string.Join(", ", byType)}); " +
                    $"taxiway names: {string.Join(" ", _network.Segments.Select(s => s.Name).Where(n => n.Length > 0).Distinct().Take(40))}");
    }

    private void UpdateTaxi(TelemetrySnapshot s)
    {
        if (_airport is null)
        {
            TaxiWhereText.Text = "Load an airport to start taxi tracking.";
            _lastNarration = null;
            return;
        }
        if (!s.OnGround)
        {
            TaxiWhereText.Text = "Airborne.";
            TaxiGoingText.Text = "";
            TaxiNextText.Text = "";
            _lastNarration = null;
            return;
        }

        if (_calibrator is not null)
        {
            _calibrator.AddSample(s.Latitude, s.Longitude, s.GroundSpeedKnots);
            if (LogTelemetry && _calibrator.Samples != _lastCalibrationLogged && _calibrator.Samples > 0)
            {
                _lastCalibrationLogged = _calibrator.Samples;
                var sc = _calibrator.Scores;
                Log("taxi", $"calibration sample {_calibrator.Samples}: best {sc[0].AverageM:F1} m ({sc[0].Convention}), next {sc[1].AverageM:F1} m");
            }
            if (_calibrator.Best is { } best)
            {
                _taxiSettings = _taxiSettings with { Convention = best };
                _taxiSettings.Save(TaxiSettingsPath);
                Log("taxi", $"coordinate convention detected and saved: {best}");
                BuildNetwork(best);
                _calibrator = null;
                TaxiStatusText.Text += $" Convention detected: {best}.";
            }
            else
            {
                var top = _calibrator.Scores[0];
                TaxiWhereText.Text = $"Detecting the coordinate convention: {_calibrator.Samples}/{TaxiCalibrator.MinSamples} moving samples " +
                                     $"(best fit so far {top.AverageM:F0} m off the paths).";
            }
            return;
        }
        if (_tracker is null) return;

        var state = _tracker.Update(s.Latitude, s.Longitude, s.TrueHeadingDeg, s.GroundSpeedKnots);
        _follower.Update(state);
        var n = TaxiNarrator.Describe(state, _follower);
        TaxiWhereText.Text = n.Where;
        TaxiGoingText.Text = n.Going;
        TaxiNextText.Text = n.Next;
        _lastNarration = $"{n.Where} {n.Going} {n.Next}";
        TaxiDebugText.Text = state.OnNetwork
            ? $"Path {state.Segment!.Id} ({state.Segment.Type}), {state.Direction}, node ahead {state.AheadNode}, " +
              $"{state.DistanceToAheadNodeM:F0} m to it, {state.LateralOffsetM:F1} m off centre, {state.Phase}"
            : "Not on a known path.";

        if (LogTelemetry)
        {
            Log("taxi", state.OnNetwork
                ? $"on path {state.Segment!.Id} '{state.Segment.Name}' ({state.Segment.Type}) {state.Direction}, node ahead {state.AheadNode} in {state.DistanceToAheadNodeM:F0} m, " +
                  $"offset {state.LateralOffsetM:F1} m, {state.Phase}, previous '{state.PreviousTaxiway?.Name}', route index {_follower.Index}, " +
                  $"options: {string.Join("; ", state.Options.Select(o => $"{o.Segment.Name} {o.TurnWord}"))}"
                : "not on any known path");
        }
        if (_lastNarration != _lastNarrationLogged)
        {
            _lastNarrationLogged = _lastNarration;
            Log("taxi", $"narration: {n.Where} | {n.Going} | {n.Next}");
        }
    }

    private void SetRoute(TaxiInstruction route)
    {
        _follower.SetRoute(route);
        var text = $"Route set: {string.Join(", ", route.Via)}" +
                   (route.HoldingPoint is { } hp ? $", holding point {hp}" : "") +
                   (route.HoldShort is { } h ? $", runway {h}" : "") +
                   $" (as listed: {string.Join(", ", route.ListedVia ?? route.Via)})";
        Log("taxi", text);
        LogStatusText.Text = text;
    }

    private void SetRoute_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", $"click: Set route '{RouteBox.Text}'");
        var text = RouteBox.Text.Trim();
        if (!text.Contains("taxi", StringComparison.OrdinalIgnoreCase)) text = "taxi via " + text;
        if (SpokenTaxiParser.TryParse(text) is { } route) SetRoute(route);
        else
        {
            Log("taxi", $"could not read a route from '{text}'");
            LogStatusText.Text = "Could not read a route from that text.";
        }
    }

    private void SaveTaxiSample(string line)
    {
        lock (_sampleLock)
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(TaxiSamplePath, $"{DateTime.Now:s}\t{line}{Environment.NewLine}");
        }
    }

    private void HandleBeyondAtcEvent(BeyondAtcEvent ev)
    {
        switch (ev.Kind)
        {
            case BeyondAtcEventKind.AtcInstruction when ev.Route is not null:
                SetRoute(ev.Route);
                break;
            case BeyondAtcEventKind.Airport when ev.Icao is not null:
                if (!string.Equals(_airport?.Icao, ev.Icao, StringComparison.OrdinalIgnoreCase) && _airportPending != ev.Icao)
                {
                    Log("taxi", $"BeyondATC reports airport {ev.Icao}; loading it");
                    StartAirportLoad(ev.Icao);
                }
                break;
        }
    }

    private void OnLogLine(string line)
    {
        var ev = BeyondAtcLogParser.Parse(line);
        if (line.Contains("taxi", StringComparison.OrdinalIgnoreCase)) SaveTaxiSample(line);
        if (ev.Kind != BeyondAtcEventKind.None || line.Contains("taxi", StringComparison.OrdinalIgnoreCase))
            Log("beyondatc", $"{ev.Kind}: {line}");
        Dispatcher.BeginInvoke(() =>
        {
            if (ev.Kind != BeyondAtcEventKind.None) LogStatusText.Text = $"{ev.Kind}: {(line.Length > 140 ? line[..140] + "..." : line)}";
            HandleBeyondAtcEvent(ev);
        });
    }

    private void WatchLogCheck_Changed(object sender, RoutedEventArgs e)
    {
        _logTail?.Dispose();
        _logTail = null;
        if (WatchLogCheck.IsChecked != true)
        {
            Log("ui", "stopped watching the BeyondATC log");
            LogStatusText.Text = "Not watching the log.";
            return;
        }

        var path = LogPathBox.Text.Trim();
        _logTail = new FileTail(path, fromEnd: true);
        _logTail.LineRead += OnLogLine;
        _logTail.Start();
        Log("ui", $"watching the BeyondATC log {path} (exists: {File.Exists(path)})");
        LogStatusText.Text = File.Exists(path) ? $"Watching {path}" : $"Waiting for {path} to appear...";
    }

    private void ScanLog_Click(object sender, RoutedEventArgs e)
    {
        var path = LogPathBox.Text.Trim();
        Log("ui", $"click: Scan current log {path}");
        if (!File.Exists(path)) { LogStatusText.Text = $"No log found at {path}"; return; }

        var lines = FileTail.ReadAllLines(path);
        var events = lines.Select(BeyondAtcLogParser.Parse).ToList();
        foreach (var l in lines.Where(l => l.Contains("taxi", StringComparison.OrdinalIgnoreCase))) SaveTaxiSample(l);

        var instructions = events.Where(ev => ev.Kind == BeyondAtcEventKind.AtcInstruction && ev.Route is not null).ToList();
        var airport = events.LastOrDefault(ev => ev.Kind == BeyondAtcEventKind.Airport);
        Log("beyondatc", $"scan: {lines.Count} lines, {instructions.Count} ATC taxi instructions, last airport {airport?.Icao ?? "none"}");

        LogStatusText.Text = $"{lines.Count} lines scanned: {instructions.Count} ATC taxi instructions found" +
                             (airport is null ? "" : $", airport {airport.Icao}") + $"; taxi lines copied to {TaxiSamplePath}.";
        if (instructions.Count > 0) SetRoute(instructions[^1].Route!);
        if (airport is not null) HandleBeyondAtcEvent(airport);
    }

    // ---------- PTT ----------
    private void RefreshPtt()
    {
        PttStatusText.Text = _ptt.IsLearning
            ? "Press the button you want to use, on any controller..."
            : _ptt.IsHeld ? "PTT: TRANSMITTING (button held)" : "PTT: idle";

        var b = _ptt.Bindings;
        PttBindingsText.Text = b.Count == 0
            ? "No button assigned."
            : "Assigned: " + string.Join(", ", b.Select(x => $"{x.DeviceName} button {x.Button}"));

        var d = _ptt.Devices;
        PttDevicesText.Text = d.Count == 0
            ? "No controllers detected."
            : "Controllers: " + string.Join("; ", d.Select(x => $"{x.Name} ({x.ButtonCount} buttons)"));
    }

    private void AssignPttButton_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Assign PTT button (learn mode)");
        _ptt.BeginLearn();
    }

    private void ClearPttButton_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", "click: Clear PTT bindings");
        _ptt.ClearBindings();
    }

    // ---------- Instructor ----------
    private void CommandBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SubmitCommand();
    }

    private void SendCommand_Click(object sender, RoutedEventArgs e) => SubmitCommand();

    private void SubmitCommand()
    {
        var text = CommandBox.Text;
        Log("ui", $"command typed: '{text}'");
        if (!HeadingCommandParser.TryParse(text, out var cmd) || cmd is null)
        {
            Log("instructor", $"command not understood: '{text}'");
            LastCalloutText.Text = $"Not understood: \"{text}\". Try: set heading 230";
            return;
        }
        var ev = _instructor.Apply(cmd);
        if (ev is null) LastCalloutText.Text = "No heading target is set.";
        else HandleEvent(ev);
        CommandBox.Clear();
        RefreshInstructor();
    }

    private void HandleEvent(InstructorEvent ev)
    {
        Log("instructor", $"{ev.Kind}: \"{ev.Text}\"" + (ev.ErrorDeg is double d ? $" (error {d:+0.0;-0.0} deg, trend {ev.Trend})" : ""));
        LastCalloutText.Text = $"[{DateTime.Now:HH:mm:ss}] {ev.Text}";
        if (SpeakCheck.IsChecked != true) return;
        SpeakText(ev.Text);
    }

    private void RefreshInstructor()
    {
        InstructorStatusText.Text = _instructor.Target is int t
            ? $"Target {t:000} | {_instructor.Status} | error " +
              (_instructor.LastError is double e ? $"{e:+0.0;-0.0} deg" : "-") +
              $" | trend {(_instructor.LastTrend?.ToString() ?? "-")}"
            : "No heading target set.";
    }

    // ---------- Telemetry ----------
    private void OnSnapshot(TelemetrySnapshot raw)
    {
        var id = raw.Identity;
        var cs = CallsignResolver.Resolve(OverrideBox.Text, _plan, id.AtcModel, id.AtcId, DateTime.UtcNow);
        var s = raw with { Identity = id with { ResolvedCallsign = cs.Callsign, CallsignSource = cs.Source } };
        _lastTelemetry = s;

        var key = $"{cs.Callsign}|{cs.Source}|{cs.Note}";
        if (key != _lastCallsignKey)
        {
            _lastCallsignKey = key;
            Log("callsign", $"{cs.Callsign ?? "(none)"} from {cs.Source}" + (cs.Note is null ? "" : $"; note: {cs.Note}") +
                            $" [override '{OverrideBox.Text}', SimBrief '{_plan?.Callsign}', MSFS ATC ID '{id.AtcId}', model '{id.AtcModel}']");
        }

        CallsignText.Text = $"Callsign: {cs.Callsign ?? "(none)"}   source: {cs.Source}"
                            + (cs.Note is null ? "" : $"   note: {cs.Note}");
        _recorder?.Write(s);
        FieldsBox.Text = Format(s);

        if (LogTelemetry)
        {
            Log("telemetry",
                $"lat {s.Latitude:F5} lon {s.Longitude:F5} alt {s.IndicatedAltitudeFt:F0} ft agl {s.AglFt:F0} ias {s.KiasKnots:F0} gs {s.GroundSpeedKnots:F1} " +
                $"hdg {s.MagneticHeadingDeg:F1}M/{s.TrueHeadingDeg:F1}T trk {s.GroundTrackMagneticDeg:F1} pitch {s.PitchDeg:F1} bank {s.BankDeg:F1} " +
                $"vs {s.VerticalSpeedFpm:F0} ground {s.OnGround} | {id.SimTitle} | {cs.Callsign}");
        }

        var ev = _instructor.Update(s);
        if (ev is not null) HandleEvent(ev);
        RefreshInstructor();
        if (LogTelemetry && _instructor.Target is int t)
            Log("instructor", $"target {t:000} {_instructor.Status} error {_instructor.LastError:+0.0;-0.0} trend {_instructor.LastTrend}");
        UpdateTaxi(s);
    }

    private static string Format(TelemetrySnapshot s)
    {
        var sb = new StringBuilder();
        void Row(string name, object? value, string source) =>
            sb.AppendLine($"{name,-26}{value ?? "unavailable",-34}{source}");

        var i = s.Identity;
        Row("Sim title", i.SimTitle, "TITLE");
        Row("ATC type", i.AtcType, "ATC TYPE");
        Row("ATC model", i.AtcModel, "ATC MODEL");
        Row("ATC ID", i.AtcId, "ATC ID");
        Row("ATC airline", i.AtcAirline, "ATC AIRLINE");
        Row("ATC flight number", i.AtcFlightNumber, "ATC FLIGHT NUMBER");
        Row("Latitude (deg)", s.Latitude.ToString("F5"), "PLANE LATITUDE");
        Row("Longitude (deg)", s.Longitude.ToString("F5"), "PLANE LONGITUDE");
        Row("Indicated alt (ft)", s.IndicatedAltitudeFt.ToString("F0"), "INDICATED ALTITUDE");
        Row("Pressure alt (ft)", s.PressureAltitudeFt.ToString("F0"), "PRESSURE ALTITUDE");
        Row("AGL (ft)", s.AglFt.ToString("F0"), "PLANE ALT ABOVE GROUND");
        Row("Vertical speed (fpm)", s.VerticalSpeedFpm.ToString("F0"), "VERTICAL SPEED");
        Row("KIAS", s.KiasKnots.ToString("F1"), "AIRSPEED INDICATED");
        Row("KTAS", s.KtasKnots.ToString("F1"), "AIRSPEED TRUE");
        Row("Ground speed (kt)", s.GroundSpeedKnots.ToString("F1"), "GROUND VELOCITY");
        Row("Pitch (+ = nose up)", s.PitchDeg.ToString("F1"), "PLANE PITCH DEGREES (sign flipped)");
        Row("Bank (+ = right)", s.BankDeg.ToString("F1"), "PLANE BANK DEGREES (sign flipped)");
        Row("Magnetic heading", s.MagneticHeadingDeg.ToString("F1"), "PLANE HEADING DEGREES MAGNETIC");
        Row("True heading", s.TrueHeadingDeg.ToString("F1"), "PLANE HEADING DEGREES TRUE");
        Row("Ground track (mag)", s.GroundTrackMagneticDeg.ToString("F1"), "GPS GROUND MAGNETIC TRACK");
        Row("Turn rate (deg/s)", s.TurnRateDegPerSec.ToString("F2"), "DELTA HEADING RATE");
        Row("On ground", s.OnGround, "SIM ON GROUND");
        return sb.ToString();
    }

    // ---------- SimBrief and telemetry recording ----------
    private async void FetchButton_Click(object sender, RoutedEventArgs e)
    {
        Log("ui", $"click: Fetch latest plan (SimBrief '{SimBriefBox.Text.Trim()}')");
        FetchButton.IsEnabled = false;
        try
        {
            var r = await new SimBriefClient(_http).FetchLatestAsync(SimBriefBox.Text);
            _plan = r.Plan;
            if (r.RawJson is not null)
            {
                Directory.CreateDirectory(DataDir);
                await File.WriteAllTextAsync(Path.Combine(DataDir, "simbrief-last.json"), r.RawJson);
            }
            if (_plan?.OriginIcao is { } origin && string.IsNullOrWhiteSpace(AirportBox.Text)) AirportBox.Text = origin;
            Log("simbrief", r.Error ??
                $"plan: callsign {_plan?.Callsign}, reg {_plan?.Registration}, type {_plan?.AircraftIcao}, origin {_plan?.OriginIcao}, " +
                $"destination {_plan?.DestinationIcao}, generated {_plan?.GeneratedUtc:u}");
            SimBriefText.Text = r.Error ??
                $"Plan: callsign {_plan?.Callsign ?? "-"}, reg {_plan?.Registration ?? "-"}, " +
                $"type {_plan?.AircraftIcao ?? "-"}, generated {_plan?.GeneratedUtc:u}";
        }
        finally { FetchButton.IsEnabled = true; }
    }

    private void RecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder is null)
        {
            var path = Path.Combine(DataDir, "recordings", $"{DateTime.Now:yyyyMMdd-HHmmss}.jsonl");
            _recorder = new TelemetryRecorder(path);
            Log("ui", $"click: Start recording telemetry to {path}");
            RecordButton.Content = "Stop recording";
            RecordText.Text = path;
        }
        else
        {
            Log("ui", "click: Stop recording telemetry");
            _recorder.Dispose();
            _recorder = null;
            RecordButton.Content = "Start recording";
        }
    }
}
