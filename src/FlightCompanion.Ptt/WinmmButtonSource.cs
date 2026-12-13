using System.Runtime.InteropServices;

namespace FlightCompanion.Ptt;

/// <summary>
/// Polls every attached game controller through the Windows multimedia joystick API.
/// Works in the background (MSFS keeps focus) and never grabs the device. Limits: 32 buttons per
/// device and up to 16 devices. Replace with a DirectInput/SDL source if a device needs more.
/// </summary>
public sealed class WinmmButtonSource : IButtonSource
{
    private readonly CancellationTokenSource _cts = new();
    private readonly uint[] _prev = new uint[16];
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _scanInterval;
    private volatile IReadOnlyList<ControllerInfo> _devices = Array.Empty<ControllerInfo>();
    private Task? _task;

    /// <param name="pollInterval">How often the buttons are read. Keep it short (default 5 ms): a press shorter than this is missed.</param>
    /// <param name="scanInterval">How often the list of attached controllers is refreshed (default 2 s).</param>
    public WinmmButtonSource(TimeSpan? pollInterval = null, TimeSpan? scanInterval = null)
    {
        _pollInterval = pollInterval is { } p && p > TimeSpan.Zero ? p : TimeSpan.FromMilliseconds(5);
        _scanInterval = scanInterval is { } s && s > TimeSpan.Zero ? s : TimeSpan.FromSeconds(2);
    }

    public IReadOnlyList<ControllerInfo> Devices => _devices;
    public event Action<ButtonEvent>? ButtonChanged;
    public event Action? DevicesChanged;

    public void Start() => _task ??= Task.Factory.StartNew(Loop, TaskCreationOptions.LongRunning);

    private void Loop()
    {
        var nextScan = DateTime.MinValue;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                if (DateTime.UtcNow >= nextScan) { Scan(); nextScan = DateTime.UtcNow + _scanInterval; }
                foreach (var d in _devices) Poll(d);
            }
            catch (Exception) { /* keep polling; a bad device must not kill input */ }
            Thread.Sleep(_pollInterval);
        }
    }

    private void Scan()
    {
        var found = new List<ControllerInfo>();
        var count = Math.Min(Winmm.joyGetNumDevs(), 16u);
        for (uint id = 0; id < count; id++)
        {
            var probe = new Winmm.JOYINFOEX { dwSize = (uint)Marshal.SizeOf<Winmm.JOYINFOEX>(), dwFlags = Winmm.JOY_RETURNBUTTONS };
            if (Winmm.joyGetPosEx(id, ref probe) != 0) continue;   // not attached

            var caps = new Winmm.JOYCAPS();
            if (Winmm.joyGetDevCapsW((UIntPtr)id, ref caps, (uint)Marshal.SizeOf<Winmm.JOYCAPS>()) != 0) continue;
            found.Add(new ControllerInfo((int)id, caps.szPname, caps.wMid, caps.wPid, (int)Math.Min(caps.wNumButtons, 32u)));
        }

        var old = _devices;
        var changed = old.Count != found.Count || !old.Zip(found).All(p => p.First == p.Second);
        if (!changed) return;

        foreach (var f in found.Where(f => old.All(o => o.Index != f.Index))) _prev[f.Index] = 0;
        _devices = found;
        DevicesChanged?.Invoke();
    }

    private void Poll(ControllerInfo d)
    {
        var info = new Winmm.JOYINFOEX { dwSize = (uint)Marshal.SizeOf<Winmm.JOYINFOEX>(), dwFlags = Winmm.JOY_RETURNBUTTONS };
        if (Winmm.joyGetPosEx((uint)d.Index, ref info) != 0) return;

        var changed = info.dwButtons ^ _prev[d.Index];
        if (changed == 0) return;
        for (var bit = 0; bit < 32; bit++)
        {
            if ((changed & (1u << bit)) == 0) continue;
            ButtonChanged?.Invoke(new ButtonEvent(d, bit + 1, (info.dwButtons & (1u << bit)) != 0));
        }
        _prev[d.Index] = info.dwButtons;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _task?.Wait(1000);
        _cts.Dispose();
    }
}
