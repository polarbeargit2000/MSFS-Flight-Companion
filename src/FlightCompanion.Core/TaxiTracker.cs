namespace FlightCompanion.Core;

public enum TravelDirection { Unknown, Forward, Reverse }
public enum IntersectionPhase { None, Approaching, Leaving }

/// <summary>An outgoing path at the intersection ahead. TurnDeg is positive to the right.</summary>
public sealed record TaxiOption(TaxiSegment Segment, double TurnDeg, string TurnWord);

public sealed record TaxiState(
    bool OnNetwork,
    TaxiSegment? Segment,
    TravelDirection Direction,
    int? AheadNode,
    double DistanceToAheadNodeM,
    double LateralOffsetM,
    IntersectionPhase Phase,
    TaxiSegment? PreviousTaxiway,
    IReadOnlyList<TaxiOption> Options);

/// <summary>
/// Places the aircraft on the taxi network: which path, which way, how far to the next node,
/// and which paths leave that node. Uses true heading, since the network is in a true-north frame.
/// </summary>
public sealed class TaxiTracker(TaxiNetwork network)
{
    public double MinMovingSpeedKt { get; set; } = 2;
    public double ApproachDistanceM { get; set; } = 100;
    public double LeaveDistanceM { get; set; } = 25;

    private TaxiSegment? _current;
    private TaxiSegment? _previousTaxiway;
    private TravelDirection _direction = TravelDirection.Unknown;

    public static string TurnWord(double turnDeg)
    {
        var a = Math.Abs(turnDeg);
        var right = turnDeg > 0;
        if (a <= 25) return "straight on";
        if (a <= 70) return right ? "bear right" : "bear left";
        if (a <= 135) return right ? "turn right" : "turn left";
        if (a <= 165) return right ? "make a sharp right" : "make a sharp left";
        return "turn around";
    }

    private static (double T, double Lateral) Project(double e, double n, TaxiNode a, TaxiNode b)
    {
        var dx = b.EastM - a.EastM; var dy = b.NorthM - a.NorthM;
        var len2 = dx * dx + dy * dy;
        var t = len2 < 1e-9 ? 0 : Math.Clamp(((e - a.EastM) * dx + (n - a.NorthM) * dy) / len2, 0, 1);
        var px = a.EastM + t * dx; var py = a.NorthM + t * dy;
        return (t, Math.Sqrt((e - px) * (e - px) + (n - py) * (n - py)));
    }

    public TaxiState Update(double lat, double lon, double trueHeadingDeg, double groundSpeedKt)
    {
        var (e, n) = Geo.ToLocal(lat, lon, network.RefLat, network.RefLon);
        var moving = groundSpeedKt >= MinMovingSpeedKt;

        TaxiSegment? best = null;
        double bestCost = double.MaxValue, bestT = 0, bestLateral = 0;
        foreach (var s in network.Segments)
        {
            var (t, lateral) = Project(e, n, network.Node(s.StartNode), network.Node(s.EndNode));
            if (lateral > Math.Max(s.WidthM * 1.5, 25)) continue;

            var bearing = network.Bearing(s);
            var mismatch = moving
                ? Math.Min(Math.Abs(HeadingMath.SignedError(trueHeadingDeg, bearing)),
                           Math.Abs(HeadingMath.SignedError(trueHeadingDeg, bearing + 180)))
                : 0;
            var cost = lateral + 0.15 * mismatch - (_current is not null && _current.Id == s.Id ? 4 : 0);
            if (cost < bestCost) { best = s; bestCost = cost; bestT = t; bestLateral = lateral; }
        }

        if (best is null)
        {
            _current = null;
            _direction = TravelDirection.Unknown;
            return new TaxiState(false, null, TravelDirection.Unknown, null, 0, 0, IntersectionPhase.None, _previousTaxiway, Array.Empty<TaxiOption>());
        }

        if (_current is not null && _current.Id != best.Id && _current.Name != best.Name) _previousTaxiway = _current;
        var changed = _current is null || _current.Id != best.Id;
        _current = best;

        var segBearing = network.Bearing(best);
        if (moving) _direction = Math.Abs(HeadingMath.SignedError(trueHeadingDeg, segBearing)) < 90 ? TravelDirection.Forward : TravelDirection.Reverse;
        else if (changed) _direction = TravelDirection.Unknown;

        var length = network.Length(best);
        int? ahead = null;
        double distAhead = 0;
        var phase = IntersectionPhase.None;
        var options = new List<TaxiOption>();

        if (_direction != TravelDirection.Unknown)
        {
            var forward = _direction == TravelDirection.Forward;
            ahead = forward ? best.EndNode : best.StartNode;
            var behind = forward ? best.StartNode : best.EndNode;
            distAhead = forward ? length * (1 - bestT) : length * bestT;
            var distBehind = length - distAhead;

            if (network.At(ahead.Value).Count >= 3 && distAhead <= ApproachDistanceM) phase = IntersectionPhase.Approaching;
            else if (network.At(behind).Count >= 3 && distBehind <= LeaveDistanceM) phase = IntersectionPhase.Leaving;

            var travelBearing = forward ? segBearing : HeadingMath.Normalize(segBearing + 180);
            foreach (var other in network.At(ahead.Value))
            {
                if (other.Id == best.Id) continue;
                var turn = HeadingMath.SignedError(network.BearingFrom(other, ahead.Value), travelBearing);
                // SignedError(a, b) is positive when a is clockwise of b, i.e. a turn to the right.
                options.Add(new TaxiOption(other, turn, TurnWord(turn)));
            }
            options.Sort((a, b) => Math.Abs(a.TurnDeg).CompareTo(Math.Abs(b.TurnDeg)));
        }

        return new TaxiState(true, best, _direction, ahead, distAhead, bestLateral, phase, _previousTaxiway, options);
    }
}
