using System.Diagnostics;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightCompanion.Sim;

public enum SimConnectionState { Disconnected, Connecting, Connected }

/// <summary>
/// Read-only, out-of-process SimConnect client. Connects, polls at PollHz, and reconnects automatically.
/// Uses an event handle instead of a window, so no UI thread is involved.
/// </summary>
public sealed class SimConnectReader : IDisposable
{
    private enum DefId { Main }
    private enum ReqId { Main }

    private readonly CancellationTokenSource _cts = new();
    private Task? _task;

    public double PollHz { get; set; } = 1;

    // MSFS reports pitch and bank with the opposite sign to aviation convention.
    public bool InvertPitch { get; set; } = true;
    public bool InvertBank { get; set; } = true;

    public event Action<TelemetrySnapshot>? Snapshot;
    public event Action<SimConnectionState, string?>? StateChanged;

    public void Start() => _task ??= Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);

    private void Run()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            StateChanged?.Invoke(SimConnectionState.Connecting, null);
            string? reason = null;
            try { reason = RunSession(ct); }
            catch (Exception ex) { reason = ex.Message; }
            StateChanged?.Invoke(SimConnectionState.Disconnected, reason ?? "Waiting for MSFS...");
            ct.WaitHandle.WaitOne(3000);
        }
    }

    private string? RunSession(CancellationToken ct)
    {
        using var wake = new AutoResetEvent(false);
        var sc = new SimConnect("FlightCompanion", IntPtr.Zero, 0, wake, 0);
        var quit = false;
        try
        {
            sc.OnRecvQuit += (_, _) => quit = true;
            sc.OnRecvException += (_, e) =>
                StateChanged?.Invoke(SimConnectionState.Connected, $"SimConnect exception {(SIMCONNECT_EXCEPTION)e.dwException}");
            sc.OnRecvSimobjectDataBytype += (_, e) =>
            {
                if (e.dwData is { Length: > 0 } && e.dwData[0] is SimData d) Snapshot?.Invoke(ToSnapshot(d));
            };

            void Def(string name, string? unit, SIMCONNECT_DATATYPE type) =>
                sc.AddToDataDefinition(DefId.Main, name, unit, type, 0f, SimConnect.SIMCONNECT_UNUSED);

            Def("TITLE", null, SIMCONNECT_DATATYPE.STRING256);
            Def("ATC TYPE", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC MODEL", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC ID", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC AIRLINE", null, SIMCONNECT_DATATYPE.STRING64);
            Def("ATC FLIGHT NUMBER", null, SIMCONNECT_DATATYPE.STRING32);
            Def("PLANE LATITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE LONGITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("INDICATED ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PRESSURE ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE ALT ABOVE GROUND", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Def("VERTICAL SPEED", "feet per minute", SIMCONNECT_DATATYPE.FLOAT64);
            Def("AIRSPEED INDICATED", "knots", SIMCONNECT_DATATYPE.FLOAT64);
            Def("AIRSPEED TRUE", "knots", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GROUND VELOCITY", "knots", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE PITCH DEGREES", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE BANK DEGREES", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE HEADING DEGREES MAGNETIC", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE HEADING DEGREES TRUE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GPS GROUND MAGNETIC TRACK", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("DELTA HEADING RATE", "degrees per second", SIMCONNECT_DATATYPE.FLOAT64);
            Def("SIM ON GROUND", "bool", SIMCONNECT_DATATYPE.FLOAT64);
            sc.RegisterDataDefineStruct<SimData>(DefId.Main);

            StateChanged?.Invoke(SimConnectionState.Connected, null);

            var clock = Stopwatch.StartNew();
            var nextPoll = 0.0;
            while (!ct.IsCancellationRequested && !quit)
            {
                if (clock.Elapsed.TotalSeconds >= nextPoll)
                {
                    sc.RequestDataOnSimObjectType(ReqId.Main, DefId.Main, 0, SIMCONNECT_SIMOBJECT_TYPE.USER);
                    nextPoll = clock.Elapsed.TotalSeconds + 1.0 / Math.Max(0.1, PollHz);
                }
                wake.WaitOne(50);
                sc.ReceiveMessage();
            }
        }
        finally { sc.Dispose(); }
        return quit ? "MSFS closed the connection." : null;
    }

    private TelemetrySnapshot ToSnapshot(SimData d) => new(
        DateTime.UtcNow,
        new AircraftIdentity(Clean(d.Title), Clean(d.AtcType), Clean(d.AtcModel), Clean(d.AtcId),
            Clean(d.AtcAirline), Clean(d.AtcFlightNumber)),
        d.Latitude, d.Longitude, d.IndAlt, d.PressAlt, d.Agl, d.Vs, d.Kias, d.Ktas, d.Gs,
        InvertPitch ? -d.Pitch : d.Pitch,
        InvertBank ? -d.Bank : d.Bank,
        d.MagHdg, d.TrueHdg, d.Track, d.TurnRate, d.OnGround > 0.5);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public void Dispose()
    {
        _cts.Cancel();
        _task?.Wait(2000);
        _cts.Dispose();
    }

    public event Action<string>? Error;

}
