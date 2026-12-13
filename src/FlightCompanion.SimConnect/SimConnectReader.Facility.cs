using System.Collections.Concurrent;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightCompanion.Sim;

/// <summary>
/// Airport ground layout (runways, taxi nodes, taxi paths, taxiway names) from the SimConnect Facilities API.
/// One airport is loaded at a time: five requests, one per kind of record, finished when all five report their end.
/// Everything that depends on the exact SimConnect managed API names is in this file.
/// </summary>
public sealed partial class SimConnectReader
{
    private enum FacDef { Airport = 1000, Runway, TaxiPoint, TaxiPath, TaxiName }
    private enum FacReq { Airport = 1000, Runway, TaxiPoint, TaxiPath, TaxiName }

    private static readonly TimeSpan FacilityTimeout = TimeSpan.FromSeconds(30);

    private sealed class FacilityJob(string icao, TaskCompletionSource<FacilityResult> completion)
    {
        public string Icao { get; } = icao;
        public TaskCompletionSource<FacilityResult> Completion { get; } = completion;
        public DateTime DeadlineUtc { get; set; }
        public bool HasAirport;
        public double Latitude;
        public double Longitude;
        public List<FacilityRunway> Runways { get; } = new();
        public List<FacilityTaxiPoint?> Points { get; } = new();
        public List<FacilityTaxiPath?> Paths { get; } = new();
        public List<string?> Names { get; } = new();
        public HashSet<FacReq> Finished { get; } = new();
    }

    private readonly ConcurrentQueue<FacilityJob> _facilityQueue = new();
    private FacilityJob? _facilityActive;   // touched by the SimConnect thread only
    private bool _facilityTypeWarned;

    /// <summary>
    /// Reads the ground layout of one airport (by ICAO ident, for example "EGLL") from the simulator's scenery.
    /// Fails (Ok = false) when not connected, when the airport is not in the simulator, or on timeout.
    /// </summary>
    public async Task<FacilityResult> ReadAirportFacilityAsync(string icao)
    {
        if (!_connected) return FacilityResult.Fail("not connected to MSFS");

        var ident = (icao ?? "").Trim().ToUpperInvariant();
        if (ident.Length == 0) return FacilityResult.Fail("no airport ident");

        var completion = new TaskCompletionSource<FacilityResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _facilityQueue.Enqueue(new FacilityJob(ident, completion));

        try { return await completion.Task.WaitAsync(FacilityTimeout + TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { return FacilityResult.Fail("timed out"); }
    }

    // Called once per SimConnect session, after the connection is open.
    private void RegisterFacilityDefinitions(SimConnect sc)
    {
        void Define(FacDef def, params string[] fields)
        {
            foreach (var field in fields) sc.AddToFacilityDefinition(def, field);
        }

        // The wrapper decodes each record by its type, so every definition starts with the same airport fields (LATITUDE, LONGITUDE):
        // the airport record that comes before the list items then always matches FacAirportData.
        const string A = "OPEN AIRPORT";
        Define(FacDef.Airport, A, "LATITUDE", "LONGITUDE", "CLOSE AIRPORT");
        Define(FacDef.Runway, A, "LATITUDE", "LONGITUDE", "OPEN RUNWAY", "LATITUDE", "LONGITUDE", "HEADING", "LENGTH", "WIDTH",
            "PRIMARY_NUMBER", "PRIMARY_DESIGNATOR", "SECONDARY_NUMBER", "SECONDARY_DESIGNATOR", "CLOSE RUNWAY", "CLOSE AIRPORT");
        Define(FacDef.TaxiPoint, A, "LATITUDE", "LONGITUDE", "OPEN TAXI_POINT", "BIAS_X", "BIAS_Z", "CLOSE TAXI_POINT", "CLOSE AIRPORT");
        Define(FacDef.TaxiPath, A, "LATITUDE", "LONGITUDE", "OPEN TAXI_PATH", "WIDTH", "RUNWAY_NUMBER", "START", "END", "NAME_INDEX", "CLOSE TAXI_PATH", "CLOSE AIRPORT");
        Define(FacDef.TaxiName, A, "LATITUDE", "LONGITUDE", "OPEN TAXI_NAME", "NAME", "CLOSE TAXI_NAME", "CLOSE AIRPORT");

        sc.RegisterFacilityDataDefineStruct<FacAirportData>(SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT);
        sc.RegisterFacilityDataDefineStruct<FacRunwayData>(SIMCONNECT_FACILITY_DATA_TYPE.RUNWAY);
        sc.RegisterFacilityDataDefineStruct<FacTaxiPointData>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_POINT);
        sc.RegisterFacilityDataDefineStruct<FacTaxiPathData>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PATH);
        sc.RegisterFacilityDataDefineStruct<FacTaxiNameData>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_NAME);

        sc.OnRecvFacilityData += (_, e) => OnFacilityData(e);
        sc.OnRecvFacilityDataEnd += (_, e) => OnFacilityEnd((int)e.RequestId);
    }

    // Starts the next queued airport once the previous one has finished.
    private void ServeFacility(SimConnect sc)
    {
        if (_facilityActive is not null || !_facilityQueue.TryDequeue(out var job)) return;

        _facilityActive = job;
        job.DeadlineUtc = DateTime.UtcNow + FacilityTimeout;
        try
        {
            sc.RequestFacilityData(FacDef.Airport, FacReq.Airport, job.Icao, "");
            sc.RequestFacilityData(FacDef.Runway, FacReq.Runway, job.Icao, "");
            sc.RequestFacilityData(FacDef.TaxiPoint, FacReq.TaxiPoint, job.Icao, "");
            sc.RequestFacilityData(FacDef.TaxiPath, FacReq.TaxiPath, job.Icao, "");
            sc.RequestFacilityData(FacDef.TaxiName, FacReq.TaxiName, job.Icao, "");
        }
        catch (Exception ex)
        {
            _facilityActive = null;
            job.Completion.TrySetResult(FacilityResult.Fail(ex.Message));
        }
    }

    // An airport the simulator does not know never finishes: fail it after the timeout.
    private void ExpireFacility()
    {
        if (_facilityActive is not { } job || DateTime.UtcNow < job.DeadlineUtc) return;

        _facilityActive = null;
        var recent = _lastException is not null && DateTime.UtcNow - _lastExceptionUtc < FacilityTimeout + TimeSpan.FromSeconds(1);
        job.Completion.TrySetResult(FacilityResult.Fail(
            $"no facility data returned for {job.Icao} (airport not in the simulator?)" + (recent ? $"; last SimConnect error: {_lastException}" : "")));
    }

    private void FailAllFacility(string reason)
    {
        if (_facilityActive is { } job)
        {
            _facilityActive = null;
            job.Completion.TrySetResult(FacilityResult.Fail(reason));
        }
        while (_facilityQueue.TryDequeue(out var queued)) queued.Completion.TrySetResult(FacilityResult.Fail(reason));
    }

    // The three property reads at the top (ItemIndex, ListSize, Data) are the only ones tied to the managed names.
    private void OnFacilityData(SIMCONNECT_RECV_FACILITY_DATA e)
    {
        if (_facilityActive is not { } job) return;

        var index = (int)e.ItemIndex;
        var size = (int)e.ListSize;
        var item = e.Data is { Length: > 0 } ? e.Data[0] : null;
        if (item is null) return;

        switch (item)
        {
            case FacAirportData a:
                job.HasAirport = true;
                job.Latitude = a.Latitude;
                job.Longitude = a.Longitude;
                break;
            case FacRunwayData r:
                job.Runways.Add(new FacilityRunway(r.Latitude, r.Longitude, r.Heading, r.Length, r.Width,
                    r.PrimaryNumber, r.PrimaryDesignator, r.SecondaryNumber, r.SecondaryDesignator));
                break;
            case FacTaxiPointData p:
                Place(job.Points, index, size, new FacilityTaxiPoint(p.BiasX, p.BiasZ));
                break;
            case FacTaxiPathData t:
                Place(job.Paths, index, size, new FacilityTaxiPath(t.Width, t.RunwayNumber, t.Start, t.End, t.NameIndex));
                break;
            case FacTaxiNameData n:
                Place(job.Names, index, size, n.Name?.Trim() ?? "");
                break;
        }
    }

    private void OnFacilityEnd(int requestId)
    {
        if (_facilityActive is not { } job) return;

        job.Finished.Add((FacReq)requestId);
        if (job.Finished.Count < 5) return;

        _facilityActive = null;
        job.Completion.TrySetResult(Build(job));
    }

    // Items arrive with their position in the list; taxi path indexes refer to those positions.
    private static void Place<T>(List<T?> list, int index, int size, T value) where T : class
    {
        while (list.Count < Math.Max(size, index + 1)) list.Add(null);
        list[index] = value;
    }

    private static FacilityResult Build(FacilityJob job)
    {
        if (!job.HasAirport) return FacilityResult.Fail($"airport {job.Icao} was not found in the simulator");

        var points = job.Points.Select(p => p ?? new FacilityTaxiPoint(double.NaN, double.NaN)).ToList();
        var paths = job.Paths.Where(p => p is not null).Select(p => p!).ToList();
        var names = job.Names.Select(n => n ?? "").ToList();

        // Sanity checks: wrong field types in the definitions would otherwise produce nonsense silently.
        var badPoints = points.Count(p => double.IsNaN(p.BiasXMeters) || Math.Abs(p.BiasXMeters) > 40_000 || Math.Abs(p.BiasZMeters) > 40_000);
        var badPaths = paths.Count(p => p.StartIndex < 0 || p.StartIndex >= points.Count || p.EndIndex < 0 || p.EndIndex >= points.Count);
        var badRunways = job.Runways.Count(r => r.LengthMeters is < 10 or > 9000 || r.WidthMeters is < 1 or > 500);
        if (badPoints > points.Count / 10 || badPaths > paths.Count / 10 || badRunways > 0)
        {
            return FacilityResult.Fail(
                $"facility data for {job.Icao} did not decode as expected ({badPoints}/{points.Count} bad taxi points, " +
                $"{badPaths}/{paths.Count} bad taxi paths, {badRunways}/{job.Runways.Count} bad runways): check the field types in AirportFacility.cs");
        }

        return FacilityResult.Success(new AirportFacility(job.Icao, job.Latitude, job.Longitude, job.Runways, points, paths, names));
    }
}
