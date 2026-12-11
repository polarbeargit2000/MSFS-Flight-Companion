using System.Collections.Concurrent;
using System.Diagnostics;
using FlightCompanion.Core;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightCompanion.Sim;

public enum SimConnectionState { Disconnected, Connecting, Connected }

/// <summary>
/// Read-only, out-of-process SimConnect client. Connects, polls at PollHz, and reconnects automatically.
/// Uses an event handle instead of a window, so no UI thread is involved.
/// Airport taxi data is requested through the Facilities API on the same connection.
/// </summary>
public sealed class SimConnectReader : IDisposable
{
    private enum DefId { Main, Airport }
    private enum ReqId { Main, Airport }

    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<string> _airportQueue = new();
    private Task? _task;
    private AirportCollector? _collector;

    public double PollHz { get; set; } = 1;

    // MSFS reports pitch and bank with the opposite sign to aviation convention.
    public bool InvertPitch { get; set; } = true;
    public bool InvertBank { get; set; } = true;

    public event Action<TelemetrySnapshot>? Snapshot;
    public event Action<SimConnectionState, string?>? StateChanged;
    public event Action<AirportRaw>? AirportLoaded;
    public event Action<string>? AirportError;

    public void Start() => _task ??= Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);

    /// <summary>Queues a taxi-data request; it is sent on the connection thread. Results arrive on AirportLoaded.</summary>
    public void RequestAirport(string icao) => _airportQueue.Enqueue(icao.Trim().ToUpperInvariant());

    private void Run()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            StateChanged?.Invoke(SimConnectionState.Connecting, null);
            string? reason = null;
            try { reason = RunSession(ct); }
            catch (Exception ex) { reason = ex.Message; }
            _collector = null;
            StateChanged?.Invoke(SimConnectionState.Disconnected, reason ?? "Waiting for MSFS...");
            ct.WaitHandle.WaitOne(3000);
        }
    }

    private static void DefineAirport(SimConnect sc)
    {
        void Add(string field) => sc.AddToFacilityDefinition(DefId.Airport, field);

        Add("OPEN AIRPORT");
        Add("LATITUDE"); Add("LONGITUDE"); Add("ICAO");

        Add("OPEN TAXI_POINT");
        Add("TYPE"); Add("ORIENTATION"); Add("BIAS_X"); Add("BIAS_Z");
        Add("CLOSE TAXI_POINT");

        Add("OPEN TAXI_PARKING");
        Add("BIAS_X"); Add("BIAS_Z");
        Add("CLOSE TAXI_PARKING");

        Add("OPEN TAXI_PATH");
        Add("TYPE"); Add("WIDTH"); Add("RUNWAY_NUMBER"); Add("RUNWAY_DESIGNATOR"); Add("START"); Add("END"); Add("NAME_INDEX");
        Add("CLOSE TAXI_PATH");

        Add("OPEN TAXI_NAME");
        Add("NAME");
        Add("CLOSE TAXI_NAME");

        Add("CLOSE AIRPORT");

        sc.RegisterFacilityDataDefineStruct<FacAirport>(SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT);
        sc.RegisterFacilityDataDefineStruct<FacTaxiPoint>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_POINT);
        sc.RegisterFacilityDataDefineStruct<FacTaxiParking>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PARKING);
        sc.RegisterFacilityDataDefineStruct<FacTaxiPath>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PATH);
        sc.RegisterFacilityDataDefineStruct<FacTaxiName>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_NAME);
    }

    private void OnFacility(SIMCONNECT_RECV_FACILITY_DATA d)
    {
        var c = _collector;
        if (c is null || d.Data is not { Length: > 0 }) return;
        var obj = d.Data[0];
        var index = (int)d.ItemIndex;

        switch ((SIMCONNECT_FACILITY_DATA_TYPE)d.Type)
        {
            case SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT when obj is FacAirport a: c.Airport = a; break;
            case SIMCONNECT_FACILITY_DATA_TYPE.TAXI_POINT when obj is FacTaxiPoint p: c.Points[index] = p; break;
            case SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PARKING when obj is FacTaxiParking k: c.Parkings[index] = k; break;
            case SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PATH when obj is FacTaxiPath t: c.Paths[index] = t; break;
            case SIMCONNECT_FACILITY_DATA_TYPE.TAXI_NAME when obj is FacTaxiName n: c.Names[index] = n.Name ?? ""; break;
        }
    }

    private void OnFacilityEnd()
    {
        var c = _collector;
        _collector = null;
        if (c?.Airport is null) AirportError?.Invoke("MSFS returned no airport data (check the ICAO code).");
        else AirportLoaded?.Invoke(c.Build());
    }

    private void TryStartAirportRequest(SimConnect sc)
    {
        if (_collector is not null || !_airportQueue.TryDequeue(out var icao)) return;
        _collector = new AirportCollector(icao);
        try
        {
            try { sc.RequestFacilityData(DefId.Airport, ReqId.Airport, icao, null!); }
            catch (ArgumentNullException) { sc.RequestFacilityData(DefId.Airport, ReqId.Airport, icao, ""); }
        }
        catch (Exception ex)
        {
            _collector = null;
            AirportError?.Invoke(ex.Message);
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
            sc.OnRecvFacilityData += (_, d) => OnFacility(d);
            sc.OnRecvFacilityDataEnd += (_, _) => OnFacilityEnd();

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

            DefineAirport(sc);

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
                TryStartAirportRequest(sc);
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
            Clean(d.AtcAirline), Clean(d.AtcFlightNumber), null, CallsignSource.None),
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
}
