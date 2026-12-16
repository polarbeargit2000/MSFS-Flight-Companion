using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Logging;
using FlightCompanion.Mic;

namespace FlightCompanion.Desktop.Panels;

/// <summary>Shows the microphone module working: choose a device, record, watch the level, replay the clip.</summary>
public partial class MicPanel : UserControl
{
    private const double MinClipSeconds = 0.3;

    private readonly MicRecorder _mic = new();
    private readonly ClipPlayer _player = new();
    private AudioClip? _last;

    /// <summary>Raised for every finished recording that is long enough to keep.</summary>
    public event Action<AudioClip>? ClipRecorded;

    public MicPanel()
    {
        InitializeComponent();

        _mic.Recorded += clip => Dispatcher.InvokeAsync(() => OnRecorded(clip));
        _mic.Level += peak => Dispatcher.InvokeAsync(() => LevelBar.Value = peak);
        _mic.Error += message => Dispatcher.InvokeAsync(() =>
        {
            StatusText.Text = "Microphone error: " + message;
            DebugLog.Instance.Write("error", "microphone: " + message);
            RecordButton.Content = "Start recording";
        });
        _player.Finished += () => Dispatcher.InvokeAsync(() => PlayButton.Content = "Play last capture");

        Loaded += (_, _) => { if (DeviceBox.Items.Count == 0) PopulateDevices(); };
    }

    /// <summary>Starts capturing from the selected device. Call on the UI thread.</summary>
    public void StartRecording()
    {
        if (_mic.IsRecording) return;
        _player.Stop();
        _mic.DeviceNumber = Math.Max(0, DeviceBox.SelectedIndex) - 1;   // item 0 is the Windows default (-1)
        _mic.Start();
        StatusText.Text = "Recording...";
        RecordButton.Content = "Stop recording";
        DebugLog.Instance.Write("audio", $"recording started (device {_mic.DeviceNumber})");
    }

    /// <summary>Stops capturing; the finished clip arrives through the recorder's Recorded event.</summary>
    public void StopRecording() => _mic.Stop();

    public void Shutdown()
    {
        _mic.Dispose();
        _player.Dispose();
    }

    private void PopulateDevices()
    {
        var previous = DeviceBox.SelectedItem as string;
        DeviceBox.Items.Clear();
        DeviceBox.Items.Add("Windows default");
        try
        {
            foreach (var name in MicRecorder.DeviceNames()) DeviceBox.Items.Add(name);
        }
        catch (Exception ex)
        {
            DebugLog.Instance.Write("error", "could not list microphones: " + ex.Message);
        }
        var index = previous is null ? 0 : DeviceBox.Items.IndexOf(previous);
        DeviceBox.SelectedIndex = index < 0 ? 0 : index;
        DebugLog.Instance.Write("audio", $"{DeviceBox.Items.Count - 1} input device(s) found");
    }

    private void OnRefreshDevices(object sender, RoutedEventArgs e) => PopulateDevices();

    private void OnRecordToggle(object sender, RoutedEventArgs e)
    {
        if (_mic.IsRecording) StopRecording(); else StartRecording();
    }

    private void OnRecorded(AudioClip clip)
    {
        RecordButton.Content = "Start recording";
        if (clip.Seconds < MinClipSeconds)
        {
            StatusText.Text = $"Ignored a very short capture ({clip.Seconds:F2} s).";
            DebugLog.Instance.Write("audio", $"ignored short clip ({clip.Seconds:F2} s)");
            return;
        }

        _last = clip;
        PlayButton.IsEnabled = true;
        StatusText.Text = "Capture complete.";
        LastClipText.Text = $"Last capture: {clip.Seconds:F1} s, {clip.SampleRate} Hz, {clip.Channels} channel, {clip.Pcm16.Length / 1024} KB";
        DebugLog.Instance.Write("audio", $"captured {clip.Seconds:F2} s ({clip.Pcm16.Length} bytes)");
        ClipRecorded?.Invoke(clip);
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_last is null) return;
        try
        {
            _player.Play(_last);
            PlayButton.Content = "Playing...";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Playback failed: " + ex.Message;
            DebugLog.Instance.Write("error", "playback: " + ex.Message);
        }
    }
}
