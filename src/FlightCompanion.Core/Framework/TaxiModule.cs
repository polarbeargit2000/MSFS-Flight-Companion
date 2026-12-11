namespace FlightCompanion.Core.Framework;

/// <summary>
/// Taxi awareness behind the module contract: where am I, where am I going, what is next.
/// The airport network is supplied by the host (loaded through SimConnect); the clearance arrives as a TaxiClearanceIntent.
/// </summary>
public sealed class TaxiModule : ICopilotModule
{
    private readonly TaxiRouteFollower _follower = new();
    private TaxiTracker? _tracker;
    private TaxiState? _state;
    private int? _lastPromptNode;

    public string Id => "taxi";

    /// <summary>When true, the module announces the turn as the aircraft approaches each intersection on the route.</summary>
    public bool Unprompted { get; set; }

    /// <summary>Raised when BeyondATC reports an airport; the host loads its taxi data and calls SetNetwork.</summary>
    public event Action<string>? AirportRequested;

    public TaxiRouteFollower Follower => _follower;
    public TaxiState? State => _state;

    public void SetNetwork(TaxiNetwork? network)
    {
        _tracker = network is null ? null : new TaxiTracker(network);
        _state = null;
        _lastPromptNode = null;
    }

    public bool Handles(Intent intent) =>
        intent is TaxiClearanceIntent or AirportDetectedIntent
        || intent is QueryIntent { Query: QueryKind.WhereAmI or QueryKind.WhatsNext or QueryKind.TaxiRoute };

    private static string[] NameTokens(string name) => new[] { $"{TaxiSpeech.Name(name)}|{name}" };

    private TaxiNarration? Narration() => _state is null ? null : TaxiNarrator.Describe(_state, _follower);

    private Advisory NotReady() => Advisory.Create(Id, AdvisoryCodes.TaxiNotReady, AdvisoryPriority.Normal,
        _tracker is null ? "No airport taxi data is loaded yet." : "I don't have a taxi position yet.");

    public IReadOnlyList<Advisory> OnIntent(IntentEnvelope envelope, CopilotContext context)
    {
        switch (envelope.Intent)
        {
            case TaxiClearanceIntent c:
                _follower.SetRoute(new TaxiInstruction(c.Via, c.Destination, c.Runway, envelope.RawText ?? "", null, c.HoldingPoint));
                _lastPromptNode = null;
                var facts = new Dictionary<string, string> { ["via"] = string.Join(",", c.Via) };
                if (c.HoldingPoint is not null) facts["holding_point"] = c.HoldingPoint;
                if (c.Runway is not null) facts["runway"] = c.Runway;
                return new[]
                {
                    Advisory.Create(Id, AdvisoryCodes.TaxiRouteSet, AdvisoryPriority.Info,
                        $"Taxi route: {TaxiSpeech.JoinNames(c.Via)}.", facts, c.Via.Select(v => $"{TaxiSpeech.Name(v)}|{v}"), spoken: false)
                };

            case AirportDetectedIntent a:
                AirportRequested?.Invoke(a.Icao);
                return new[]
                {
                    Advisory.Create(Id, AdvisoryCodes.TaxiAirport, AdvisoryPriority.Info, $"Airport {a.Icao}.",
                        new Dictionary<string, string> { ["icao"] = a.Icao }, spoken: false)
                };

            case QueryIntent q when Narration() is { } n:
                return new[] { Answer(q.Query, n) };

            case QueryIntent:
                return new[] { NotReady() };

            default:
                return Array.Empty<Advisory>();
        }
    }

    private Advisory Answer(QueryKind query, TaxiNarration n)
    {
        var s = _state!;
        switch (query)
        {
            case QueryKind.WhereAmI:
                return Advisory.Create(Id, AdvisoryCodes.TaxiPosition, AdvisoryPriority.Normal, n.Where,
                    new Dictionary<string, string> { ["taxiway"] = s.Segment?.Name ?? "", ["path_type"] = s.Segment?.Type.ToString() ?? "" },
                    s.Segment is { Name.Length: > 0 } seg && seg.Type != TaxiPathType.Runway ? NameTokens(seg.Name) : Array.Empty<string>());
            case QueryKind.TaxiRoute:
                return Advisory.Create(Id, AdvisoryCodes.TaxiRoute, AdvisoryPriority.Normal, n.Going,
                    new Dictionary<string, string> { ["via"] = string.Join(",", _follower.Route?.Via ?? Array.Empty<string>()) },
                    (_follower.Route?.Via ?? Array.Empty<string>()).Select(v => $"{TaxiSpeech.Name(v)}|{v}"));
            default:
                return NextAdvisory(AdvisoryCodes.TaxiNext, n, AdvisoryPriority.Normal);
        }
    }

    private Advisory NextAdvisory(string code, TaxiNarration n, AdvisoryPriority priority)
    {
        var facts = new Dictionary<string, string>();
        var required = new List<string>();
        if (_follower.NextName is { } next)
        {
            facts["next_taxiway"] = next;
            required.AddRange(NameTokens(next));
            var option = _state?.Options.FirstOrDefault(o => o.Segment.Name.Replace(" ", "").Equals(next.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
            if (option is not null)
            {
                facts["turn"] = option.TurnWord;
                facts["distance_m"] = Math.Round(_state!.DistanceToAheadNodeM).ToString("0");
                if (option.TurnWord.Contains("left")) required.Add("left");
                else if (option.TurnWord.Contains("right")) required.Add("right");
            }
        }
        return Advisory.Create(Id, code, priority, n.Next, facts, required, key: _state?.AheadNode?.ToString());
    }

    public IReadOnlyList<Advisory> OnTick(CopilotContext context)
    {
        if (_tracker is null || context.Telemetry is not { OnGround: true } s) { _state = null; return Array.Empty<Advisory>(); }

        _state = _tracker.Update(s.Latitude, s.Longitude, s.TrueHeadingDeg, s.GroundSpeedKnots);
        _follower.Update(_state);

        if (Unprompted && _follower.Route is not null && _state.OnNetwork && _state.Phase == IntersectionPhase.Approaching
            && _state.AheadNode is int node && node != _lastPromptNode && _follower.NextName is not null && !_follower.IsOffRoute(_state))
        {
            _lastPromptNode = node;
            return new[] { NextAdvisory(AdvisoryCodes.TaxiTurnAhead, TaxiNarrator.Describe(_state, _follower), AdvisoryPriority.Normal) };
        }
        return Array.Empty<Advisory>();
    }

    public ModuleStatus Status
    {
        get
        {
            var facts = new Dictionary<string, string>();
            if (_follower.Route is { } r) facts["route"] = string.Join(",", r.Via);
            if (_state?.Segment is { } seg) { facts["taxiway"] = seg.Name; facts["direction"] = _state.Direction.ToString(); facts["phase"] = _state.Phase.ToString(); }
            if (_follower.NextName is { } n) facts["next_taxiway"] = n;
            var state = _tracker is null ? "no_network" : _state is null ? "waiting" : _state.OnNetwork ? "tracking" : "off_network";
            return new ModuleStatus(Id, state, facts);
        }
    }
}
