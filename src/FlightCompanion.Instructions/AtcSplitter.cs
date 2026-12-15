namespace FlightCompanion.Instructions;

public enum AtcStepKind { Permission, Ground, Setup, Manoeuvre, Waypoint, Approach, Handoff }

/// <summary>A target the instruction sequence can track, taken from an ATC step.</summary>
/// <param name="Linked">Must be met before the sequence moves on. ATC targets are linked.</param>
public sealed record AtcStepTarget(Instruction Instruction, double Value, bool Linked);

/// <summary>
/// One chunk of the full ATC instruction. Text is the readable instruction. Targets are the parts the instruction
/// sequence can track against the simulator (heading, altitude, airspeed, vertical speed); everything else in the chunk
/// is just shown. NotTracked lists the parts of a tracked chunk that are shown but not tracked.
/// </summary>
public sealed record AtcStep(int Number, AtcStepKind Kind, string Text, IReadOnlyList<AtcStepTarget> Targets, IReadOnlyList<string> NotTracked)
{
    public bool IsTracked => Targets.Count > 0;
}

/// <summary>
/// Part 2 of the ATC instruction: splits one full <see cref="AtcClearance"/> into ordered, step by step chunks.
/// Order: permission, ground (taxi, crossings, hold short), setup (squawk, altimeter), manoeuvre (heading, altitude, speed,
/// vertical speed together, as they apply together), one step per waypoint, runway and approach, handoff (contact next controller).
/// </summary>
public static class AtcSplitter
{
    private static readonly IReadOnlyList<AtcStepTarget> NoTargets = Array.Empty<AtcStepTarget>();
    private static readonly IReadOnlyList<string> NoNotes = Array.Empty<string>();

    public static IReadOnlyList<AtcStep> Split(AtcClearance c, InstructionStore store)
    {
        var steps = new List<AtcStep>();

        void Add(AtcStepKind kind, string text, IReadOnlyList<AtcStepTarget>? targets = null, IReadOnlyList<string>? notes = null) =>
            steps.Add(new AtcStep(steps.Count + 1, kind, text, targets ?? NoTargets, notes ?? NoNotes));

        if (c.Permission != AtcPermission.None)
            Add(AtcStepKind.Permission, Say(new AtcClearance { Permission = c.Permission }));

        if (c.Ground is { } g)
        {
            if (g.TaxiRoute.Count > 0 || g.TaxiTo is not null)
                Add(AtcStepKind.Ground, Say(new AtcClearance { Ground = new AtcGround { TaxiRoute = g.TaxiRoute, TaxiTo = g.TaxiTo } }));
            if (g.CrossRunways.Count > 0)
                Add(AtcStepKind.Ground, Say(new AtcClearance { Ground = new AtcGround { CrossRunways = g.CrossRunways } }));
            if (g.HoldShort.Count > 0)
                Add(AtcStepKind.Ground, Say(new AtcClearance { Ground = new AtcGround { HoldShort = g.HoldShort } }));
        }

        if (c.Config is { } cfg)
        {
            if (cfg.Squawk is not null)
                Add(AtcStepKind.Setup, Say(new AtcClearance { Config = new AtcConfig { Squawk = cfg.Squawk } }));
            if (cfg.Altimeter is not null)
                Add(AtcStepKind.Setup, Say(new AtcClearance { Config = new AtcConfig { Altimeter = cfg.Altimeter } }));
        }

        if (c.Attitude is { } a && a.HasAny())
            AddManoeuvre(a, store, Add);

        if (c.Navigation is { } n)
        {
            if (n.DirectTo is not null)
                Add(AtcStepKind.Waypoint, Say(new AtcClearance { Navigation = new AtcNavigation { DirectTo = n.DirectTo } }));
            foreach (var waypoint in n.Route)
                Add(AtcStepKind.Waypoint, "Proceed to " + AtcClearanceFormat.WaypointText(waypoint));
            if (n.Runway is not null || n.Approach is not null)
                Add(AtcStepKind.Approach, Say(new AtcClearance { Navigation = new AtcNavigation { Runway = n.Runway, Approach = n.Approach } }));
        }

        if (c.Config is { } handoff && (handoff.FrequencyKhz is not null || handoff.FrequencyFacility is not null))
            Add(AtcStepKind.Handoff, Say(new AtcClearance
            {
                Config = new AtcConfig { FrequencyKhz = handoff.FrequencyKhz, FrequencyFacility = handoff.FrequencyFacility }
            }));

        return steps;
    }

    private static void AddManoeuvre(AtcAttitude a, InstructionStore store, Action<AtcStepKind, string, IReadOnlyList<AtcStepTarget>?, IReadOnlyList<string>?> add)
    {
        var targets = new List<AtcStepTarget>();
        var notes = new List<string>();

        if (a.HeadingDeg is { } heading)
        {
            targets.Add(new AtcStepTarget(store.Heading, heading, true));
            if (a.Turn != TurnDirection.Shortest)
                notes.Add($"turn {(a.Turn == TurnDirection.Left ? "left" : "right")}: the direction is not tracked, heading corrections take the shortest way");
        }

        if (a.Level is { } level)
        {
            targets.Add(new AtcStepTarget(store.Altitude, level.Feet, true));
            if (a.Expedite) notes.Add("expedite is not tracked");
        }

        if (a.AirspeedKnots is { } speed)
        {
            if (a.AirspeedLimit == ValueLimit.Exact)
                targets.Add(new AtcStepTarget(store.Airspeed, speed, true));
            else
                notes.Add(Say(new AtcClearance { Attitude = new AtcAttitude { AirspeedKnots = speed, AirspeedLimit = a.AirspeedLimit } }).ToLowerInvariant()
                    + ": a limit is not tracked, only exact targets are");
        }

        if (a.VerticalSpeedFpm is { } vs)
        {
            if (a.VerticalSpeedLimit == ValueLimit.Exact)
                targets.Add(new AtcStepTarget(store.VerticalSpeed, vs, true));
            else
                notes.Add(Say(new AtcClearance { Attitude = new AtcAttitude { VerticalSpeedFpm = vs, VerticalSpeedLimit = a.VerticalSpeedLimit } }).ToLowerInvariant()
                    + ": a limit is not tracked, only exact targets are");
        }

        add(AtcStepKind.Manoeuvre, Say(new AtcClearance { Attitude = a }), targets, notes);
    }

    private static string Say(AtcClearance part) => AtcClearanceFormat.Describe(part);
}
