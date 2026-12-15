using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightCompanion.Sim;

public enum SimConnectionState { Disconnected, Connecting, Connected }

/// <summary>
/// Read-only, out-of-process SimConnect client. Connects, polls at PollHz, and reconnects automatically.
/// Uses an event handle instead of a window, so no UI thread is involved.
/// </summary>
public sealed partial class SimConnectReader : IDisposable
{
    private enum DefId { Main }
    private enum ReqId { Main }

    private readonly CancellationTokenSource _cts = new();
    private Task? _task;

    // On-demand variable reads (see ReadVariableAsync). Requests are queued by any thread and served by the SimConnect thread.
    private sealed record PendingRead(string Name, string Unit, TaskCompletionSource<VariableReading> Completion)
    {
        public DateTime DeadlineUtc { get; init; }
        public int DefinitionId { get; set; }
    }

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2.5);
    private readonly ConcurrentQueue<PendingRead> _readQueue = new();
    private volatile bool _connected;
    private string? _lastException;
    private DateTime _lastExceptionUtc;

    public double PollHz { get; set; } = 1;

    // MSFS reports pitch and bank with the opposite sign to aviation convention.
    public bool InvertPitch { get; set; } = true;
    public bool InvertBank { get; set; } = true;

    public event Action<TelemetrySnapshot>? Snapshot;
    public event Action<SimConnectionState, string?>? StateChanged;
    public event Action<string>? Error;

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
        var inFlight = new Dictionary<uint, PendingRead>();
        try
        {
            sc.OnRecvQuit += (_, _) => quit = true;
            // Per-session state for on-demand reads: one data definition per variable, one request id per read.
            var definitions = new Dictionary<string, int>();
            var nextDefinition = 1;
            uint nextRequest = 1;

            sc.OnRecvException += (_, e) =>
            {
                var text = $"SimConnect exception {(SIMCONNECT_EXCEPTION)e.dwException}";
                _lastException = text;
                _lastExceptionUtc = DateTime.UtcNow;
                Error?.Invoke(text);
            };
            sc.OnRecvSimobjectDataBytype += (_, e) =>
            {
                if (e.dwData is not { Length: > 0 }) return;
                if (e.dwRequestID == (uint)ReqId.Main)
                {
                    if (e.dwData[0] is SimData d) Snapshot?.Invoke(ToSnapshot(d));
                }
                else if (inFlight.Remove(e.dwRequestID, out var read) && e.dwData[0] is SingleValue v)
                {
                    read.Completion.TrySetResult(VariableReading.Success(v.Value));
                }
            };

            void Def(string name, string? unit, SIMCONNECT_DATATYPE type) =>
                sc.AddToDataDefinition(DefId.Main, name, unit, type, 0f, SimConnect.SIMCONNECT_UNUSED);

            Def("TITLE", null, SIMCONNECT_DATATYPE.STRING256);
            Def("ATC TYPE", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC MODEL", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC ID", null, SIMCONNECT_DATATYPE.STRING32);
            Def("ATC AIRLINE", null, SIMCONNECT_DATATYPE.STRING64);
            Def("ATC FLIGHT NUMBER", null, SIMCONNECT_DATATYPE.STRING32);
            Def("CATEGORY", null, SIMCONNECT_DATATYPE.STRING32);
            Def("PLANE LATITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE LONGITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Def("INDICATED ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PRESSURE ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Def("PLANE ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);   // absolute (true) altitude above mean sea level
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
            Def("FUEL TOTAL QUANTITY", "gallons", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GENERAL ENG COMBUSTION:1", "bool", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GENERAL ENG COMBUSTION:2", "bool", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GENERAL ENG COMBUSTION:3", "bool", SIMCONNECT_DATATYPE.FLOAT64);
            Def("GENERAL ENG COMBUSTION:4", "bool", SIMCONNECT_DATATYPE.FLOAT64);
            sc.RegisterDataDefineStruct<SimData>(DefId.Main);
            RegisterFacilityDefinitions(sc);

            _connected = true;
            StateChanged?.Invoke(SimConnectionState.Connected, null);

            var clock = Stopwatch.StartNew();
            var nextPoll = 0.0;
            while (!ct.IsCancellationRequested && !quit)
            {
                if (clock.Elapsed.TotalSeconds >= nextPoll)
                {
                    sc.RequestDataOnSimObjectType(ReqId.Main, DefId.Main, 0, SIMCONNECT_SIMOBJECT_TYPE.USER);
                    nextPoll = clock.Elapsed.TotalSeconds + 1.0 / Math.Max(0.01, PollHz);
                }
                ServeReads();
                ServeFacility(sc);
                wake.WaitOne(50);
                sc.ReceiveMessage();
                ExpireReads();
                ExpireFacility();
            }

            // Registers a definition for a variable the first time it is read, then requests its value.
            void ServeReads()
            {
                while (_readQueue.TryDequeue(out var read))
                {
                    try
                    {
                        var key = read.Name + "|" + read.Unit;
                        if (!definitions.TryGetValue(key, out var def))
                        {
                            def = nextDefinition++;
                            sc.AddToDataDefinition((DefId)def, read.Name, read.Unit, SIMCONNECT_DATATYPE.FLOAT64, 0f, SimConnect.SIMCONNECT_UNUSED);
                            sc.RegisterDataDefineStruct<SingleValue>((DefId)def);
                            definitions[key] = def;
                        }
                        read.DefinitionId = def;
                        var id = nextRequest++;
                        inFlight[id] = read with { DeadlineUtc = DateTime.UtcNow + ReadTimeout };
                        sc.RequestDataOnSimObjectType((ReqId)id, (DefId)def, 0, SIMCONNECT_SIMOBJECT_TYPE.USER);
                    }
                    catch (Exception ex)
                    {
                        read.Completion.TrySetResult(VariableReading.Fail(ex.Message));
                    }
                }
            }

            // A variable the sim does not know never answers: fail it after the timeout and forget its definition so a retry starts clean.
            void ExpireReads()
            {
                if (inFlight.Count == 0) return;
                var now = DateTime.UtcNow;
                foreach (var (id, read) in inFlight.Where(kv => kv.Value.DeadlineUtc <= now).ToList())
                {
                    inFlight.Remove(id);
                    var key = read.Name + "|" + read.Unit;
                    if (definitions.Remove(key))
                    {
                        try { sc.ClearDataDefinition((DefId)read.DefinitionId); } catch { /* best effort */ }
                    }
                    var recent = _lastException is not null && now - _lastExceptionUtc < ReadTimeout + TimeSpan.FromSeconds(1);
                    read.Completion.TrySetResult(VariableReading.Fail(
                        "no data returned (unknown variable or unit)" + (recent ? $"; last SimConnect error: {_lastException}" : "")));
                }
            }
        }
        finally
        {
            _connected = false;
            FailAllReads("not connected to MSFS");
            FailAllFacility("not connected to MSFS");
            foreach (var read in inFlight.Values) read.Completion.TrySetResult(VariableReading.Fail("not connected to MSFS"));
            sc.Dispose();
        }
        return quit ? "MSFS closed the connection." : null;
    }

    private void FailAllReads(string reason)
    {
        while (_readQueue.TryDequeue(out var read)) read.Completion.TrySetResult(VariableReading.Fail(reason));
    }

    /// <summary>
    /// Reads one simulator variable once. kind is "simvar" or "lvar"; unit defaults to "number".
    /// Simvar names are given as in the SDK (for example "BRAKE PARKING POSITION", an optional "A:" prefix is accepted);
    /// local variables are read as "L:Name". Fails (Ok = false) when not connected, when the variable is unknown, or on timeout.
    /// Note: MSFS returns 0 for an L:var that does not exist, so a misspelled lvar reads as 0 rather than failing.
    /// </summary>
    public async Task<VariableReading> ReadVariableAsync(string kind, string name, string? unit)
    {
        if (!_connected) return VariableReading.Fail("not connected to MSFS");

        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return VariableReading.Fail("no variable name");

        string fullName;
        if (string.Equals(kind, "lvar", StringComparison.OrdinalIgnoreCase))
            fullName = trimmed.StartsWith("L:", StringComparison.OrdinalIgnoreCase) ? trimmed : "L:" + trimmed;
        else
            fullName = trimmed.StartsWith("A:", StringComparison.OrdinalIgnoreCase) ? trimmed[2..].TrimStart() : trimmed;

        var completion = new TaskCompletionSource<VariableReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        _readQueue.Enqueue(new PendingRead(fullName, string.IsNullOrWhiteSpace(unit) ? "number" : unit.Trim(), completion));

        try { return await completion.Task.WaitAsync(ReadTimeout + TimeSpan.FromSeconds(2.5)); }
        catch (TimeoutException) { return VariableReading.Fail("timed out"); }
    }

    private TelemetrySnapshot ToSnapshot(SimData d) => new(
        DateTime.UtcNow,
        new AircraftIdentity(Clean(d.Title), Clean(d.AtcType), Clean(d.AtcModel), Clean(d.AtcId),
            Clean(d.AtcAirline), Clean(d.AtcFlightNumber), Clean(d.Category)),
        d.Latitude, d.Longitude, d.IndAlt, d.PressAlt, d.Agl, d.Vs, d.Kias, d.Ktas, d.Gs,
        InvertPitch ? -d.Pitch : d.Pitch,
        InvertBank ? -d.Bank : d.Bank,
        d.MagHdg, d.TrueHdg, d.Track, d.TurnRate, d.OnGround > 0.5, d.AbsAlt,
        d.FuelGal, d.Eng1 > 0.5 || d.Eng2 > 0.5 || d.Eng3 > 0.5 || d.Eng4 > 0.5);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public void Dispose()
    {
        _cts.Cancel();
        _task?.Wait(2000);
        _cts.Dispose();
    }

}
