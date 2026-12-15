namespace FlightCompanion.Desktop;

/// <summary>
/// Every timing in the app, in one place. The host reads these when it creates each panel and module,
/// so the modules themselves hold no hard-coded rates. Change a value here and rebuild.
/// </summary>
public static class AppTiming
{
    /// <summary>The shared rate for retrieving data. The three data settings below default to it.</summary>
    public static readonly TimeSpan DataInterval = TimeSpan.FromSeconds(5);

    // ---- Data retrieval (default: every DataInterval) ----

    /// <summary>
    /// How often SimConnect is asked for a telemetry snapshot. The airport lookup has no timer of its own:
    /// it runs once per snapshot, so it follows this value. The telemetry window updates at this rate too.
    /// The first snapshot arrives as soon as MSFS connects. The slowest rate the reader allows is once per 100 s.
    /// </summary>
    public static readonly TimeSpan SimConnectPoll = DataInterval;

    /// <summary>How often the instructions are compared with the latest snapshot. Setting or clearing a target checks at once.</summary>
    public static readonly TimeSpan InstructionCheck = DataInterval;

    /// <summary>
    /// How often checklist auto-check looks at the current line (it reads the variable on demand and checks one line per tick),
    /// so a section of N lines takes about N times this.
    /// </summary>
    public static readonly TimeSpan ChecklistAutoCheck = DataInterval;

    /// <summary>
    /// How often SimConnect is asked for a snapshot while the aircraft is on the ground, so the taxiway and runway
    /// follow the aircraft closely (at 15 kt it moves about 8 m per second). In the air the rate is SimConnectPoll again.
    /// Set it to DataInterval to keep the same rate on the ground.
    /// </summary>
    public static readonly TimeSpan GroundPoll = TimeSpan.FromSeconds(1);

    /// <summary>How long to wait before asking the simulator again for an airport layout that could not be loaded.</summary>
    public static readonly TimeSpan FacilityRetryAfter = TimeSpan.FromSeconds(30);

    // ---- Derived ----

    /// <summary>
    /// How old a snapshot may be before the instructions report NO DATA instead of judging against it.
    /// Two polls (at least 3 s), so a single late snapshot does not flip the status.
    /// </summary>
    public static readonly TimeSpan InstructionDataStaleAfter =
        TimeSpan.FromSeconds(Math.Max(3, 2 * SimConnectPoll.TotalSeconds));

    /// <summary>SimConnectPoll as the reader's polls-per-second setting.</summary>
    public static double SimConnectPollHz => 1.0 / Math.Max(0.01, SimConnectPoll.TotalSeconds);

    /// <summary>GroundPoll as the reader's polls-per-second setting.</summary>
    public static double GroundPollHz => 1.0 / Math.Max(0.01, GroundPoll.TotalSeconds);

    /// <summary>
    /// The longest gap between two telemetry snapshots that the logbook still counts as continuous. A longer gap (simulator closed,
    /// connection lost) adds no engine time, air time or distance. At least three polls so a slow poll setting does not break it.
    /// </summary>
    public static readonly TimeSpan LogbookMaxSampleGap =
        TimeSpan.FromSeconds(Math.Max(30, 3 * SimConnectPoll.TotalSeconds));

    // ---- Input handling (not data retrieval: keep these short) ----

    /// <summary>
    /// How often the game controllers are read for the push-to-talk button. Keep this at a few milliseconds:
    /// a press shorter than the interval would be missed completely.
    /// </summary>
    public static readonly TimeSpan PttButtonPoll = TimeSpan.FromMilliseconds(5);

    /// <summary>How often the list of attached game controllers is refreshed.</summary>
    public static readonly TimeSpan PttDeviceScan = TimeSpan.FromSeconds(2);
}
