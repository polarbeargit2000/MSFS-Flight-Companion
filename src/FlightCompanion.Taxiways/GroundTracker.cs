namespace FlightCompanion.Taxiways;

/// <summary>Tolerances for matching a position to the airport map. The defaults suit a 1 to 5 second position interval.</summary>
public sealed record GroundTrackerOptions
{
    /// <summary>Below this ground speed the heading is ignored when choosing between taxiways (it is not reliable when stopped).</summary>
    public double MovingKnots { get; init; } = 1.0;

    /// <summary>How far outside a taxiway's edge the aircraft may be and still count as on it.</summary>
    public double TaxiwayMarginMeters { get; init; } = 12;

    /// <summary>Taxiways are never treated as narrower than twice this, whatever width the data gives.</summary>
    public double MinTaxiwayHalfWidthMeters { get; init; } = 7;

    /// <summary>The current taxiway is kept until another one is this much closer (in score metres), so the name does not flicker.</summary>
    public double TaxiwayStickyMeters { get; init; } = 8;

    /// <summary>Heading difference to a taxiway direction that costs nothing; beyond it each degree adds 0.4 m to that taxiway's score.</summary>
    public double FreeAlignmentDeg { get; init; } = 30;

    public double RunwayMarginMeters { get; init; } = 8;
    public double RunwayEndMarginMeters { get; init; } = 25;

    /// <summary>Extra margin to stay on the runway once the aircraft is already on it.</summary>
    public double RunwayStickyMarginMeters { get; init; } = 12;

    /// <summary>Within this many degrees of the runway axis (either way) the aircraft counts as lined up with the runway.</summary>
    public double RunwayAxisToleranceDeg { get; init; } = 45;

    /// <summary>Taxiway junctions closer than this are reported as nearby.</summary>
    public double IntersectionRadiusMeters { get; init; } = 35;
}

/// <summary>
/// Turns positions into "which runway or taxiway am I on". Matching uses the position, and the heading to choose between
/// taxiways that meet at a junction. Keeps a little memory of the last answer so the name does not flicker. Use from one thread.
/// </summary>
public sealed class GroundTracker
{
    private readonly AirportLayout _layout;
    private readonly GroundTrackerOptions _o;
    private string? _lastTaxiway;
    private string? _lastRunwayPair;

    public GroundTracker(AirportLayout layout, GroundTrackerOptions? options = null)
    {
        _layout = layout;
        _o = options ?? new GroundTrackerOptions();
    }

    public AirportLayout Layout => _layout;

    public GroundPosition Update(double latitude, double longitude, double headingTrueDeg, double headingMagneticDeg, double groundSpeedKnots)
    {
        var p = _layout.Plane.ToLocal(latitude, longitude);
        var moving = groundSpeedKnots >= _o.MovingKnots;
        var magneticOffset = PlaneGeometry.AngleDifference(headingTrueDeg, headingMagneticDeg);   // magnetic minus true

        var taxi = MatchTaxiway(p, headingTrueDeg, moving);
        var rwy = MatchRunway(p, headingTrueDeg);

        // On the runway rectangle: lined up with it means "on the runway"; across it on a taxiway means crossing it.
        if (rwy is { } r && (taxi is null || r.AlignedWithAxis))
        {
            _lastRunwayPair = r.Runway.PairName;
            _lastTaxiway = null;
            return new GroundPosition(GroundSurface.Runway, null, r.EndName, r.Runway.PairName, false,
                headingTrueDeg, headingMagneticDeg, r.EndHeadingTrue, PlaneGeometry.Normalize360(r.EndHeadingTrue + magneticOffset),
                PlaneGeometry.AngleDifference(r.EndHeadingTrue, headingTrueDeg), r.OffsetRight, r.Remaining,
                Array.Empty<string>(), null, groundSpeedKnots);
        }

        if (taxi is { } t)
        {
            _lastTaxiway = t.Name;
            _lastRunwayPair = rwy?.Runway.PairName;
            var near = NearbyTaxiways(p, t.Name, out var nearest);
            return new GroundPosition(GroundSurface.Taxiway, t.Name, rwy?.EndName, rwy?.Runway.PairName, rwy is not null,
                headingTrueDeg, headingMagneticDeg, t.PathHeading, PlaneGeometry.Normalize360(t.PathHeading + magneticOffset),
                PlaneGeometry.AngleDifference(t.PathHeading, headingTrueDeg), t.OffsetRight, null,
                near, nearest, groundSpeedKnots);
        }

        _lastTaxiway = null;
        _lastRunwayPair = null;
        return new GroundPosition(GroundSurface.Unmapped, null, null, null, false,
            headingTrueDeg, headingMagneticDeg, null, null, null, null, null, Array.Empty<string>(), null, groundSpeedKnots);
    }

    // ---- Runways ----

    private readonly record struct RunwayMatch(Runway Runway, string EndName, double EndHeadingTrue, bool AlignedWithAxis, double OffsetRight, double Remaining);

    private RunwayMatch? MatchRunway(Point2 p, double headingTrue)
    {
        RunwayMatch? best = null;
        var bestAcross = double.MaxValue;

        foreach (var r in _layout.Runways)
        {
            var sticky = r.PairName == _lastRunwayPair ? _o.RunwayStickyMarginMeters : 0;
            var h = r.HeadingTrueDeg * Math.PI / 180.0;
            var dirX = Math.Sin(h);
            var dirY = Math.Cos(h);
            var vx = p.X - r.Center.X;
            var vy = p.Y - r.Center.Y;
            var along = vx * dirX + vy * dirY;
            var acrossRight = vx * dirY - vy * dirX;   // right of the primary direction

            if (Math.Abs(acrossRight) > r.WidthMeters / 2 + _o.RunwayMarginMeters + sticky) continue;
            if (Math.Abs(along) > r.LengthMeters / 2 + _o.RunwayEndMarginMeters + sticky) continue;
            if (Math.Abs(acrossRight) >= bestAcross) continue;

            var diff = PlaneGeometry.AngleDifference(r.HeadingTrueDeg, headingTrue);
            var primary = Math.Abs(diff) <= 90;
            var axisOffset = Math.Min(Math.Abs(diff), 180 - Math.Abs(diff));
            var remaining = Math.Max(0, r.LengthMeters / 2 - (primary ? along : -along));

            best = new RunwayMatch(r, primary ? r.PrimaryName : r.SecondaryName,
                primary ? r.HeadingTrueDeg : PlaneGeometry.Normalize360(r.HeadingTrueDeg + 180),
                axisOffset <= _o.RunwayAxisToleranceDeg, primary ? acrossRight : -acrossRight, remaining);
            bestAcross = Math.Abs(acrossRight);
        }
        return best;
    }

    // ---- Taxiways ----

    private readonly record struct TaxiMatch(string Name, double PathHeading, double OffsetRight, double Score);

    private TaxiMatch? MatchTaxiway(Point2 p, double headingTrue, bool moving)
    {
        TaxiMatch? best = null;
        TaxiMatch? bestOfLast = null;

        foreach (var s in _layout.Segments)
        {
            var distance = PlaneGeometry.DistanceToSegment(p, s.Start, s.End, out var offsetRight);
            var halfWidth = Math.Max(s.WidthMeters / 2, _o.MinTaxiwayHalfWidthMeters);
            if (distance > halfWidth + _o.TaxiwayMarginMeters) continue;

            var forward = PlaneGeometry.BearingDegrees(s.Start, s.End);
            var diff = PlaneGeometry.AngleDifference(forward, headingTrue);
            var reversed = Math.Abs(diff) > 90;
            var pathHeading = reversed ? PlaneGeometry.Normalize360(forward + 180) : forward;
            var misalignment = reversed ? 180 - Math.Abs(diff) : Math.Abs(diff);

            var score = distance + (moving ? Math.Max(0, misalignment - _o.FreeAlignmentDeg) * 0.4 : 0);
            var candidate = new TaxiMatch(s.Name, pathHeading, reversed ? -offsetRight : offsetRight, score);

            if (best is null || score < best.Value.Score) best = candidate;
            if (_lastTaxiway is not null && string.Equals(s.Name, _lastTaxiway, StringComparison.OrdinalIgnoreCase) &&
                (bestOfLast is null || score < bestOfLast.Value.Score))
                bestOfLast = candidate;
        }

        if (best is { } b && bestOfLast is { } last && last.Score <= b.Score + _o.TaxiwayStickyMeters) return last;
        return best;
    }

    /// <summary>Other taxiways that have a segment end within the intersection radius, nearest first.</summary>
    private IReadOnlyList<string> NearbyTaxiways(Point2 p, string current, out double? nearest)
    {
        var found = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in _layout.Segments)
        {
            if (string.Equals(s.Name, current, StringComparison.OrdinalIgnoreCase)) continue;
            var d = Math.Min((p - s.Start).Length, (p - s.End).Length);
            if (d > _o.IntersectionRadiusMeters) continue;
            if (!found.TryGetValue(s.Name, out var existing) || d < existing) found[s.Name] = d;
        }

        nearest = found.Count == 0 ? null : found.Values.Min();
        return found.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToList();
    }
}
