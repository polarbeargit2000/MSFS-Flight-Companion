using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Logging;
using FlightCompanion.Ptt;

namespace FlightCompanion.Desktop.Panels;

/// <summary>Shows the PTT module working: learn a button, list devices, report press and release.</summary>
public partial class PttPanel : UserControl
{
    private PttController? _ptt;

    /// <summary>Raised on the UI thread when the first bound button goes down.</summary>
    public event Action? PttPressed;

    /// <summary>Raised on the UI thread when the last bound button comes up.</summary>
    public event Action? PttReleased;

    public PttPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_ptt is not null) return;

        _ptt = new PttController(new WinmmButtonSource(AppTiming.PttButtonPoll, AppTiming.PttDeviceScan), AppPaths.PttBindingsPath);
        _ptt.StateChanged += () => Dispatcher.InvokeAsync(Refresh);
        _ptt.ButtonSeen += ev => Dispatcher.InvokeAsync(() =>
            LastButtonText.Text = $"Last button: {ev.Device.Name} #{ev.Button} {(ev.Pressed ? "down" : "up")}");
        _ptt.Pressed += () => Dispatcher.InvokeAsync(() =>
        {
            DebugLog.Instance.Write("ptt", "pressed");
            PttPressed?.Invoke();
        });
        _ptt.Released += () => Dispatcher.InvokeAsync(() =>
        {
            DebugLog.Instance.Write("ptt", "released");
            PttReleased?.Invoke();
        });
        _ptt.Start();
        Refresh();
    }

    public void Shutdown()
    {
        _ptt?.Dispose();
        _ptt = null;
    }

    private void OnAssign(object sender, RoutedEventArgs e)
    {
        if (_ptt is null) return;
        if (_ptt.IsLearning) _ptt.CancelLearn(); else _ptt.BeginLearn();
        DebugLog.Instance.Write("ptt", _ptt.IsLearning ? "learn mode on" : "learn mode off");
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _ptt?.ClearBindings();
        DebugLog.Instance.Write("ptt", "bindings cleared");
    }

    private void Refresh()
    {
        if (_ptt is null) return;

        AssignButton.Content = _ptt.IsLearning ? "Cancel (press a button now)" : "Assign button";
        HeldText.Text = _ptt.IsHeld ? "PTT HELD" : "";
        StatusText.Text = _ptt.IsLearning
            ? "Press the button you want to use for push-to-talk..."
            : _ptt.Bindings.Count == 0 ? "No PTT button assigned." : "PTT ready.";

        BindingsText.Text = _ptt.Bindings.Count == 0
            ? "Bindings: none"
            : "Bindings: " + string.Join("; ", _ptt.Bindings.Select(b => $"{b.DeviceName} #{b.Button}"));

        DevicesText.Text = _ptt.Devices.Count == 0
            ? "Controllers: none detected"
            : "Controllers: " + string.Join("; ", _ptt.Devices.Select(d => $"{d.Name} ({d.ButtonCount} buttons)"));
    }
}
