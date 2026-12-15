using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FlightCompanion.Instructions;

/// <summary>
/// The rules of the fixed ATC format: JSON in and out, tidying up values, checking them, and a readable description.
/// Anything that produces a clearance (form, BeyondATC log, speech) should pass it through <see cref="TryNormalize"/>
/// or <see cref="TryParse"/>; only a clearance that passes is accepted by the rest of the app.
/// </summary>
public static class AtcClearanceFormat
{
    private static readonly Regex RunwayPattern = new("^(0[1-9]|[12][0-9]|3[0-6])[LRC]?$", RegexOptions.Compiled);
    private static readonly Regex TaxiwayPattern = new("^[A-Z]{1,2}[0-9]{0,2}$", RegexOptions.Compiled);
    private static readonly Regex WaypointPattern = new("^[A-Z0-9]{2,5}$", RegexOptions.Compiled);
    private static readonly Regex SquawkPattern = new("^[0-7]{4}$", RegexOptions.Compiled);

    // Ranges match the flight attitude instruction definitions (altitude, airspeed, vertical speed).
    private const int MinAltitudeFt = -2000, MaxAltitudeFt = 100000;
    private const int MinAirspeedKt = 1, MaxAirspeedKt = 1500;
    private const int MinVerticalSpeedFpm = -10000, MaxVerticalSpeedFpm = 10000;
    private const int MinComKhz = 118000, MaxComKhz = 136975;

    /// <summary>JSON settings of the format: strict (unknown names are errors), camelCase, enums as text, nulls left out.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static string ToJson(AtcClearance clearance) => JsonSerializer.Serialize(clearance, JsonOptions);

    /// <summary>Reads JSON in the fixed format, tidies it up and checks it. On failure the clearance is null and errors say why.</summary>
    public static bool TryParse(string json, out AtcClearance? clearance, out IReadOnlyList<string> errors)
    {
        clearance = null;
        AtcClearance? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AtcClearance>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            errors = new[] { "Not valid ATC clearance JSON: " + ex.Message };
            return false;
        }
        if (parsed is null)
        {
            errors = new[] { "The clearance is empty" };
            return false;
        }
        return TryNormalize(parsed, out clearance, out errors);
    }

    /// <summary>Tidies up a clearance (trim, upper case, empty to null, heading 0 to 360) and checks it.</summary>
    public static bool TryNormalize(AtcClearance input, out AtcClearance? clearance, out IReadOnlyList<string> errors)
    {
        var normalized = Normalize(input);
        errors = Validate(normalized);
        clearance = errors.Count == 0 ? normalized : null;
        return errors.Count == 0;
    }

    public static AtcClearance Normalize(AtcClearance c)
    {
        return c with
        {
            Callsign = (c.Callsign ?? "").Trim(),
            RawText = (c.RawText ?? "").Trim(),
            ReceivedUtc = c.ReceivedUtc == default ? DateTime.UtcNow : c.ReceivedUtc,
            Attitude = c.Attitude is null ? null : c.Attitude with
            {
                HeadingDeg = c.Attitude.HeadingDeg == 0 ? 360 : c.Attitude.HeadingDeg
            },
            Navigation = c.Navigation is null ? null : c.Navigation with
            {
                DirectTo = Upper(c.Navigation.DirectTo),
                Route = (c.Navigation.Route ?? Array.Empty<AtcWaypoint>())
                    .Select(w => w with { Ident = Upper(w.Ident) ?? "" }).ToList(),
                Runway = Upper(c.Navigation.Runway),
                Approach = Upper(c.Navigation.Approach)
            },
            Ground = c.Ground is null ? null : c.Ground with
            {
                TaxiRoute = UpperList(c.Ground.TaxiRoute),
                TaxiTo = Upper(c.Ground.TaxiTo),
                HoldShort = UpperList(c.Ground.HoldShort),
                CrossRunways = UpperList(c.Ground.CrossRunways)
            },
            Config = c.Config is null ? null : c.Config with
            {
                Squawk = Upper(c.Config.Squawk),
                FrequencyFacility = Clean(c.Config.FrequencyFacility)
            }
        };
    }

    /// <summary>Checks a normalized clearance. Returns one message per problem; an empty list means it is acceptable.</summary>
    public static IReadOnlyList<string> Validate(AtcClearance c)
    {
        var errors = new List<string>();

        if (c.SchemaVersion != AtcClearance.CurrentSchemaVersion)
            errors.Add($"schemaVersion must be {AtcClearance.CurrentSchemaVersion}");
        if (string.IsNullOrWhiteSpace(c.Callsign))
            errors.Add("callsign is required");
        if (!c.HasInstructions())
            errors.Add("The clearance contains no instructions");

        if (c.Attitude is { } a) ValidateAttitude(a, errors);
        if (c.Navigation is { } n) ValidateNavigation(n, errors);
        if (c.Ground is { } g) ValidateGround(g, errors);
        if (c.Config is { } cfg) ValidateConfig(cfg, errors);
        return errors;
    }

    private static void ValidateAttitude(AtcAttitude a, List<string> errors)
    {
        if (a.HeadingDeg is { } h && (h < 1 || h > 360))
            errors.Add("attitude.headingDeg must be 1 to 360");
        if (a.Turn != TurnDirection.Shortest && a.HeadingDeg is null)
            errors.Add("attitude.turn needs a headingDeg");

        if (a.Level is { } level) ValidateLevel(level, "attitude.level", errors);
        if (a.Level is null && a.LevelAction != LevelAction.Maintain)
            errors.Add("attitude.levelAction needs a level");
        if (a.Level is null && a.Expedite)
            errors.Add("attitude.expedite needs a level");

        if (a.AirspeedKnots is { } s && (s < MinAirspeedKt || s > MaxAirspeedKt))
            errors.Add($"attitude.airspeedKnots must be {MinAirspeedKt} to {MaxAirspeedKt}");
        if (a.AirspeedKnots is null && a.AirspeedLimit != ValueLimit.Exact)
            errors.Add("attitude.airspeedLimit needs an airspeedKnots");

        if (a.VerticalSpeedFpm is { } v && (v < MinVerticalSpeedFpm || v > MaxVerticalSpeedFpm))
            errors.Add($"attitude.verticalSpeedFpm must be {MinVerticalSpeedFpm} to {MaxVerticalSpeedFpm}");
        if (a.VerticalSpeedFpm is null && a.VerticalSpeedLimit != ValueLimit.Exact)
            errors.Add("attitude.verticalSpeedLimit needs a verticalSpeedFpm");
    }

    private static void ValidateLevel(AtcLevel level, string path, List<string> errors)
    {
        if (level.Kind == LevelKind.FlightLevel)
        {
            if (level.Feet < 1000 || level.Feet > MaxAltitudeFt || level.Feet % 100 != 0)
                errors.Add($"{path}.feet must be a flight level times 100 (35000 for FL350), 1000 to {MaxAltitudeFt}");
        }
        else if (level.Feet < MinAltitudeFt || level.Feet > MaxAltitudeFt)
        {
            errors.Add($"{path}.feet must be {MinAltitudeFt} to {MaxAltitudeFt}");
        }
    }

    private static void ValidateNavigation(AtcNavigation n, List<string> errors)
    {
        if (n.DirectTo is not null && n.Route.Count > 0)
            errors.Add("navigation: give either directTo or route, not both");
        if (n.DirectTo is not null && !WaypointPattern.IsMatch(n.DirectTo))
            errors.Add("navigation.directTo must be 2 to 5 letters or digits");

        for (var i = 0; i < n.Route.Count; i++)
        {
            var w = n.Route[i];
            if (!WaypointPattern.IsMatch(w.Ident))
                errors.Add($"navigation.route[{i}].ident must be 2 to 5 letters or digits");
            if (w.CrossLevel is { } cl) ValidateLevel(cl, $"navigation.route[{i}].crossLevel", errors);
            if (w.CrossLevel is null && w.CrossLimit != ValueLimit.Exact)
                errors.Add($"navigation.route[{i}].crossLimit needs a crossLevel");
        }

        if (n.Runway is not null && !RunwayPattern.IsMatch(n.Runway))
            errors.Add("navigation.runway must look like 09, 27L or 36C");
        if (n.Approach is not null && n.Approach.Length > 24)
            errors.Add("navigation.approach is too long (24 characters at most)");
    }

    private static void ValidateGround(AtcGround g, List<string> errors)
    {
        for (var i = 0; i < g.TaxiRoute.Count; i++)
            if (!TaxiwayPattern.IsMatch(g.TaxiRoute[i]))
                errors.Add($"ground.taxiRoute[{i}] must be a taxiway name like A, B2 or AA");
        for (var i = 0; i < g.HoldShort.Count; i++)
            if (!RunwayPattern.IsMatch(g.HoldShort[i]) && !TaxiwayPattern.IsMatch(g.HoldShort[i]))
                errors.Add($"ground.holdShort[{i}] must be a runway (27L) or taxiway (B) name");
        for (var i = 0; i < g.CrossRunways.Count; i++)
            if (!RunwayPattern.IsMatch(g.CrossRunways[i]))
                errors.Add($"ground.crossRunways[{i}] must look like 09, 27L or 36C");
        if (g.TaxiTo is not null && g.TaxiTo.Length > 32)
            errors.Add("ground.taxiTo is too long (32 characters at most)");
    }

    private static void ValidateConfig(AtcConfig c, List<string> errors)
    {
        if (c.Squawk is not null && !SquawkPattern.IsMatch(c.Squawk))
            errors.Add("config.squawk must be four digits, each 0 to 7");

        if (c.Altimeter is { } alt)
        {
            var ok = alt.Unit == AltimeterUnit.Hpa
                ? alt.Value is >= 900 and <= 1100
                : alt.Value is >= 26.0 and <= 32.0;
            if (!ok)
                errors.Add(alt.Unit == AltimeterUnit.Hpa
                    ? "config.altimeter must be 900 to 1100 hPa"
                    : "config.altimeter must be 26.00 to 32.00 inHg");
        }

        if (c.FrequencyKhz is { } f && (f < MinComKhz || f > MaxComKhz || f % 5 != 0))
            errors.Add("config.frequencyKhz must be a COM frequency in kHz, 118000 to 136975 in steps of 5 (118.705 MHz = 118705)");
        if (c.FrequencyFacility is not null && c.FrequencyFacility.Length > 48)
            errors.Add("config.frequencyFacility is too long (48 characters at most)");
    }

    // ---- Readable description ----

    /// <summary>The whole clearance as one readable sentence, for showing in the UI or checking a speech conversion.</summary>
    public static string Describe(AtcClearance c)
    {
        var parts = new List<string>();

        if (c.Permission != AtcPermission.None) parts.Add(PermissionText(c.Permission));

        if (c.Ground is { } g)
        {
            if (g.TaxiRoute.Count > 0 || g.TaxiTo is not null)
            {
                var taxi = "taxi";
                if (g.TaxiTo is not null) taxi += " to " + g.TaxiTo;
                if (g.TaxiRoute.Count > 0) taxi += " via " + string.Join(", ", g.TaxiRoute);
                parts.Add(taxi);
            }
            if (g.HoldShort.Count > 0) parts.Add("hold short of " + string.Join(", ", g.HoldShort));
            if (g.CrossRunways.Count > 0) parts.Add("cross runway " + string.Join(", ", g.CrossRunways));
        }

        if (c.Attitude is { } a)
        {
            if (a.HeadingDeg is { } h)
            {
                var lead = a.Turn switch { TurnDirection.Left => "turn left heading ", TurnDirection.Right => "turn right heading ", _ => "fly heading " };
                parts.Add(lead + h.ToString("000", CultureInfo.InvariantCulture));
            }
            if (a.Level is { } level)
            {
                var verb = a.LevelAction switch { LevelAction.Climb => "climb and maintain ", LevelAction.Descend => "descend and maintain ", _ => "maintain " };
                parts.Add((a.Expedite ? "expedite, " : "") + verb + LevelText(level));
            }
            if (a.AirspeedKnots is { } s)
                parts.Add(LimitText(a.AirspeedLimit, "speed ", "maximum speed ", "minimum speed ") + s.ToString(CultureInfo.InvariantCulture) + " kt");
            if (a.VerticalSpeedFpm is { } v)
                parts.Add(LimitText(a.VerticalSpeedLimit, "vertical speed ", "vertical speed at most ", "vertical speed at least ")
                    + (v > 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture) + " fpm");
        }

        if (c.Navigation is { } n)
        {
            if (n.DirectTo is not null) parts.Add("proceed direct " + n.DirectTo);
            if (n.Route.Count > 0) parts.Add("route " + string.Join(", ", n.Route.Select(WaypointText)));
            if (n.Runway is not null) parts.Add("runway " + n.Runway);
            if (n.Approach is not null) parts.Add("approach " + n.Approach);
        }

        if (c.Config is { } cfg)
        {
            if (cfg.Squawk is not null) parts.Add("squawk " + cfg.Squawk);
            if (cfg.Altimeter is { } alt)
                parts.Add(alt.Unit == AltimeterUnit.Hpa
                    ? "QNH " + alt.Value.ToString("0", CultureInfo.InvariantCulture) + " hPa"
                    : "altimeter " + alt.Value.ToString("0.00", CultureInfo.InvariantCulture) + " inHg");
            if (cfg.FrequencyKhz is not null || cfg.FrequencyFacility is not null)
            {
                var contact = "contact " + (cfg.FrequencyFacility ?? "next controller");
                if (cfg.FrequencyKhz is { } k) contact += " on " + (k / 1000.0).ToString("0.000", CultureInfo.InvariantCulture);
                parts.Add(contact);
            }
        }

        if (parts.Count == 0) return "(no instructions)";
        var text = string.Join(", ", parts);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string PermissionText(AtcPermission p) => p switch
    {
        AtcPermission.PushbackApproved => "pushback approved",
        AtcPermission.ClearedToTaxi => "cleared to taxi",
        AtcPermission.HoldPosition => "hold position",
        AtcPermission.LineUpAndWait => "line up and wait",
        AtcPermission.ClearedForTakeoff => "cleared for takeoff",
        AtcPermission.ClearedForApproach => "cleared for approach",
        AtcPermission.ClearedToLand => "cleared to land",
        AtcPermission.ClearedTouchAndGo => "cleared touch and go",
        AtcPermission.GoAround => "go around",
        _ => ""
    };

    private static string LevelText(AtcLevel level) =>
        level.Kind == LevelKind.FlightLevel
            ? "FL" + (level.Feet / 100).ToString("000", CultureInfo.InvariantCulture)
            : level.Feet.ToString(CultureInfo.InvariantCulture) + " ft";

    private static string LimitText(ValueLimit limit, string exact, string below, string above) =>
        limit switch { ValueLimit.AtOrBelow => below, ValueLimit.AtOrAbove => above, _ => exact };

    internal static string WaypointText(AtcWaypoint w)
    {
        if (w.CrossLevel is not { } level) return w.Ident;
        var how = w.CrossLimit switch { ValueLimit.AtOrBelow => "at or below ", ValueLimit.AtOrAbove => "at or above ", _ => "at " };
        return $"{w.Ident} ({how}{LevelText(level)})";
    }

    // ---- Tidying helpers ----

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Upper(string? value) => Clean(value)?.ToUpperInvariant();

    private static List<string> UpperList(IReadOnlyList<string>? values) =>
        (values ?? Array.Empty<string>()).Select(Upper).Where(v => v is not null).Select(v => v!).ToList();
}
