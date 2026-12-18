using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FlightCompanion.Instructions;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// The ATC side of the instructions, in three parts. 1: the full instruction from ATC, with one input per variable, in
/// the same groups as the instructions panel (flight attitude, waypoint, taxi, ATC). 2: the same instruction split into
/// steps (the ATC sequence, kept apart from your own sequence). 3: the comparison of those steps with your sequence,
/// where ATC takes priority, and the resulting final instruction. Your sequence is only replaced when the user presses
/// Apply and confirms. The instruction can also be set from JSON in the fixed format, which is what speech recognition
/// will produce. Call <see cref="Attach"/> with the instruction store and sequence of the instructions panel.
/// </summary>
public partial class AtcPanel : UserControl
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private AtcPlan? _atc;

    // ---- Inputs, one per variable of the fixed format ----
    private readonly TextBox _callsign = Text(100, "The aircraft callsign as ATC used it. Required.");
    private readonly TextBox _rawText = Text(420, "What ATC said or what was typed. Kept for reference.");
    private readonly ComboBox _permission = MakeCombo(
        ("None", AtcPermission.None), ("Pushback approved", AtcPermission.PushbackApproved), ("Cleared to taxi", AtcPermission.ClearedToTaxi),
        ("Hold position", AtcPermission.HoldPosition), ("Line up and wait", AtcPermission.LineUpAndWait), ("Cleared for takeoff", AtcPermission.ClearedForTakeoff),
        ("Cleared for approach", AtcPermission.ClearedForApproach), ("Cleared to land", AtcPermission.ClearedToLand),
        ("Cleared touch and go", AtcPermission.ClearedTouchAndGo), ("Go around", AtcPermission.GoAround));

    private readonly TextBox _heading = Text(62, "Magnetic heading, 1 to 360.");
    private readonly ComboBox _turn = MakeCombo(("Shortest way", TurnDirection.Shortest), ("Turn left", TurnDirection.Left), ("Turn right", TurnDirection.Right));
    private readonly TextBox _altitude = Text(62, "Altitude in feet, or the flight level number (350 for FL350) when Flight level is chosen.");
    private readonly TextBlock _altitudeUnit = new() { Text = "ft", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
    private readonly ComboBox _levelKind = MakeCombo(("Altitude", LevelKind.Altitude), ("Flight level", LevelKind.FlightLevel));
    private readonly ComboBox _levelAction = MakeCombo(("Maintain", LevelAction.Maintain), ("Climb and maintain", LevelAction.Climb), ("Descend and maintain", LevelAction.Descend));
    private readonly CheckBox _expedite = new() { Content = "Expedite", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _airspeed = Text(62, "Indicated airspeed in knots.");
    private readonly ComboBox _airspeedLimit = MakeCombo(("Exact", ValueLimit.Exact), ("At or below", ValueLimit.AtOrBelow), ("At or above", ValueLimit.AtOrAbove));
    private readonly TextBox _verticalSpeed = Text(62, "Vertical speed in feet per minute. Positive climbs, negative descends.");
    private readonly ComboBox _verticalSpeedLimit = MakeCombo(("Exact", ValueLimit.Exact), ("At or below", ValueLimit.AtOrBelow), ("At or above", ValueLimit.AtOrAbove));

    private readonly TextBox _directTo = Text(100, "Direct to one waypoint, for example LAM. Give this or a route, not both.");
    private readonly TextBox _route = Text(300, "Waypoints in order, separated by commas, for example LAM@FL110+, BNN. After @ an optional crossing level: FL110 or 5000, then + for at or above or - for at or below.");
    private readonly TextBox _runway = Text(62, "Assigned runway, for example 27L.");
    private readonly TextBox _approach = Text(140, "Assigned approach, for example ILS 27L.");

    private readonly TextBox _taxiRoute = Text(200, "Taxiway names in order, separated by commas, for example A, B2.");
    private readonly TextBox _taxiTo = Text(140, "A runway (27L) or a parking spot or gate in words.");
    private readonly TextBox _holdShort = Text(140, "Hold short points, separated by commas: runways (27L) or taxiways (B).");
    private readonly TextBox _crossRunways = Text(140, "Runways to cross, separated by commas, for example 09.");

    private readonly TextBox _squawk = Text(62, "Four digits, each 0 to 7.");
    private readonly TextBox _altimeter = Text(62, "Altimeter setting: for example 1013 with hPa, or 29.92 with inHg.");
    private readonly ComboBox _altimeterUnit = MakeCombo(("hPa", AltimeterUnit.Hpa), ("inHg", AltimeterUnit.InHg));
    private readonly TextBox _frequency = Text(70, "The frequency to contact, in MHz, for example 120.4.");
    private readonly TextBox _facility = Text(180, "Who to contact, for example Heathrow Director.");

    /// <summary>The ATC instruction, its split and its comparison with your sequence. Null until <see cref="Attach"/> is called.</summary>
    public AtcPlan? Atc => _atc;

    public AtcPanel()
    {
        InitializeComponent();
        BuildInputs();
        _levelKind.SelectionChanged += (_, _) => _altitudeUnit.Text = Selected<LevelKind>(_levelKind) == LevelKind.FlightLevel ? "FL" : "ft";
        RenderOutputs();
    }

    /// <summary>Connects the panel to your sequence (the one the instructions panel tracks). Call once, after the window is created.</summary>
    public void Attach(InstructionStore store, InstructionSequence sequence)
    {
        _atc = new AtcPlan(store, sequence);
        _atc.Changed += RenderOutputs;
        RenderOutputs();
    }

    // ---------------------------------------------------------------- building the inputs

    private void BuildInputs()
    {
        AddSection("Instruction");
        AddRow("Callsign", _callsign, null);
        AddRow("As heard", _rawText, null);
        AddRow("Permission", _permission, null);

        AddSection("Flight attitude");
        AddRow("Heading", _heading, "deg", _turn);
        AddRow("Altitude", _altitude, _altitudeUnit, _levelKind, _levelAction, _expedite);
        AddRow("Airspeed", _airspeed, "kt", _airspeedLimit);
        AddRow("Vertical speed", _verticalSpeed, "fpm", _verticalSpeedLimit);

        AddSection("Waypoint");
        AddRow("Direct to", _directTo, null);
        AddRow("Route", _route, null);
        AddRow("Runway", _runway, null);
        AddRow("Approach", _approach, null);

        AddSection("Taxi");
        AddRow("Taxi route", _taxiRoute, null);
        AddRow("Taxi to", _taxiTo, null);
        AddRow("Hold short", _holdShort, null);
        AddRow("Cross runways", _crossRunways, null);

        AddSection("ATC");
        AddRow("Squawk", _squawk, null);
        AddRow("Altimeter", _altimeter, null, _altimeterUnit);
        AddRow("Frequency", _frequency, "MHz");
        AddRow("Contact", _facility, null);
    }

    private void AddSection(string title)
    {
        var row = InputGrid.RowDefinitions.Count;
        InputGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };
        Grid.SetRow(header, row);
        Grid.SetColumn(header, 0);
        Grid.SetColumnSpan(header, 4);
        InputGrid.Children.Add(header);
    }

    // unit: null for none, a string for plain unit text, or a TextBlock the caller keeps hold of (the altitude unit changes).
    private void AddRow(string name, UIElement input, object? unit, params UIElement[] options)
    {
        var row = InputGrid.RowDefinitions.Count;
        InputGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        var extra = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var option in options) extra.Children.Add(option);

        Place(label, row, 0);
        Place(input, row, 1);
        if (unit is TextBlock unitBlock)
            Place(unitBlock, row, 2);
        else if (unit is string unitText)
            Place(new TextBlock { Text = unitText, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) }, row, 2);
        Place(extra, row, 3);

        if (input is TextBox box)
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetInstruction(); };
    }

    private void Place(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        InputGrid.Children.Add(element);
    }

    private static TextBox Text(double width, string tip) => new()
    {
        Width = width, ToolTip = tip,
        VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4)
    };

    private static ComboBox MakeCombo<T>(params (string Text, T Value)[] items) where T : notnull => new()
    {
        ItemsSource = items.Select(i => new KeyValuePair<string, T>(i.Text, i.Value)).ToList(),
        DisplayMemberPath = "Key", SelectedValuePath = "Value", SelectedIndex = 0,
        MinWidth = 110, Margin = new Thickness(0, 4, 8, 4), VerticalContentAlignment = VerticalAlignment.Center
    };

    private static T Selected<T>(ComboBox combo) => combo.SelectedValue is T value ? value : default!;

    // ---------------------------------------------------------------- reading the inputs

    private void OnSet(object sender, RoutedEventArgs e) => SetInstruction();

    private void SetInstruction()
    {
        if (_atc is null) return;
        ApplyResultText.Text = "";

        var errors = new List<string>();
        var clearance = Build(errors);
        if (errors.Count > 0)
        {
            ShowErrors(errors);
            return;
        }
        if (!_atc.TrySet(clearance, out var problems))
        {
            ShowErrors(problems);
            return;
        }

        ErrorText.Text = "";
        FillInputs(_atc.Clearance);   // shows the tidied-up values
        DebugLog.Instance.Write("instruction", "ATC instruction set: " + AtcClearanceFormat.Describe(_atc.Clearance!));
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        FillInputs(null);
        ErrorText.Text = "";
        ApplyResultText.Text = "";
        _atc?.Clear();
        DebugLog.Instance.Write("instruction", "ATC instruction cleared");
    }

    private void OnCopyJson(object sender, RoutedEventArgs e)
    {
        if (_atc?.Clearance is not { } clearance) return;
        try
        {
            Clipboard.SetText(AtcClearanceFormat.ToJson(clearance));
            ErrorText.Text = "";
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Could not copy to the clipboard: " + ex.Message;
        }
    }

    private void OnPasteJson(object sender, RoutedEventArgs e)
    {
        if (_atc is null) return;
        ApplyResultText.Text = "";

        string json;
        try { json = Clipboard.GetText(); }
        catch (Exception ex)
        {
            ErrorText.Text = "Could not read the clipboard: " + ex.Message;
            return;
        }
        if (string.IsNullOrWhiteSpace(json))
        {
            ErrorText.Text = "The clipboard has no text.";
            return;
        }
        if (!_atc.TrySetJson(json, out var clearance, out var errors))
        {
            ShowErrors(errors);
            return;
        }

        ErrorText.Text = "";
        FillInputs(clearance);
        DebugLog.Instance.Write("instruction", "ATC instruction set from JSON: " + AtcClearanceFormat.Describe(clearance!));
    }

    private void ShowErrors(IEnumerable<string> errors) => ErrorText.Text = string.Join(Environment.NewLine, errors);

    // Turns the inputs into a clearance. Problems with the typed text (not numbers, bad route) go in errors;
    // the rules of the format itself are checked afterwards by the plan.
    private AtcClearance Build(List<string> errors)
    {
        var heading = ParseInt(_heading, "Heading", errors);
        var altitudeNumber = ParseInt(_altitude, "Altitude", errors);
        var kind = Selected<LevelKind>(_levelKind);
        AtcLevel? level = altitudeNumber is { } n
            ? new AtcLevel { Feet = kind == LevelKind.FlightLevel ? n * 100 : n, Kind = kind }
            : null;
        var airspeed = ParseInt(_airspeed, "Airspeed", errors);
        var verticalSpeed = ParseInt(_verticalSpeed, "Vertical speed", errors);
        var altimeter = ParseDouble(_altimeter, "Altimeter", errors);
        var frequencyMhz = ParseDouble(_frequency, "Frequency", errors);
        var route = ParseRoute(_route.Text, errors);

        return new AtcClearance
        {
            Callsign = _callsign.Text,
            Source = AtcSource.Manual,
            RawText = _rawText.Text,
            Permission = Selected<AtcPermission>(_permission),
            Attitude = new AtcAttitude
            {
                HeadingDeg = heading,
                Turn = Selected<TurnDirection>(_turn),
                Level = level,
                LevelAction = Selected<LevelAction>(_levelAction),
                Expedite = _expedite.IsChecked == true,
                AirspeedKnots = airspeed,
                AirspeedLimit = Selected<ValueLimit>(_airspeedLimit),
                VerticalSpeedFpm = verticalSpeed,
                VerticalSpeedLimit = Selected<ValueLimit>(_verticalSpeedLimit)
            },
            Navigation = new AtcNavigation
            {
                DirectTo = Blank(_directTo.Text),
                Route = route,
                Runway = Blank(_runway.Text),
                Approach = Blank(_approach.Text)
            },
            Ground = new AtcGround
            {
                TaxiRoute = SplitList(_taxiRoute.Text),
                TaxiTo = Blank(_taxiTo.Text),
                HoldShort = SplitList(_holdShort.Text),
                CrossRunways = SplitList(_crossRunways.Text)
            },
            Config = new AtcConfig
            {
                Squawk = Blank(_squawk.Text),
                Altimeter = altimeter is { } value ? new AtcAltimeter { Value = value, Unit = Selected<AltimeterUnit>(_altimeterUnit) } : null,
                FrequencyKhz = frequencyMhz is { } mhz ? (int)Math.Round(mhz * 1000) : null,
                FrequencyFacility = Blank(_facility.Text)
            }
        };
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static List<string> SplitList(string text) =>
        text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static int? ParseInt(TextBox box, string name, List<string> errors)
    {
        var text = box.Text.Trim();
        if (text.Length == 0) return null;
        if (int.TryParse(text, NumberStyles.Integer, Inv, out var value)) return value;
        errors.Add($"{name} must be a whole number");
        return null;
    }

    private static double? ParseDouble(TextBox box, string name, List<string> errors)
    {
        var text = box.Text.Trim();
        if (text.Length == 0) return null;
        if (double.TryParse(text, NumberStyles.Float, Inv, out var value)) return value;
        errors.Add($"{name} must be a number");
        return null;
    }

    // "LAM@FL110+, BNN": each waypoint, optionally with a crossing level after @ (FL110 or feet, + at or above, - at or below).
    private static List<AtcWaypoint> ParseRoute(string text, List<string> errors)
    {
        var route = new List<AtcWaypoint>();
        foreach (var token in SplitList(text.Replace(" @", "@").Replace("@ ", "@")))
        {
            var parts = token.Split('@', 2);
            if (parts.Length == 1)
            {
                route.Add(new AtcWaypoint { Ident = parts[0] });
                continue;
            }

            var levelText = parts[1];
            var limit = ValueLimit.Exact;
            if (levelText.EndsWith('+')) { limit = ValueLimit.AtOrAbove; levelText = levelText[..^1]; }
            else if (levelText.EndsWith('-')) { limit = ValueLimit.AtOrBelow; levelText = levelText[..^1]; }

            AtcLevel? level = null;
            if (levelText.StartsWith("FL", StringComparison.OrdinalIgnoreCase) && int.TryParse(levelText[2..], NumberStyles.Integer, Inv, out var flightLevel))
                level = new AtcLevel { Feet = flightLevel * 100, Kind = LevelKind.FlightLevel };
            else if (int.TryParse(levelText, NumberStyles.Integer, Inv, out var feet))
                level = new AtcLevel { Feet = feet, Kind = LevelKind.Altitude };

            if (level is null)
            {
                errors.Add($"Route: \"{token}\" should look like LAM@FL110+ or LAM@5000");
                continue;
            }
            route.Add(new AtcWaypoint { Ident = parts[0], CrossLevel = level, CrossLimit = limit });
        }
        return route;
    }

    private static string FormatRoute(IReadOnlyList<AtcWaypoint> route) =>
        string.Join(", ", route.Select(w =>
        {
            if (w.CrossLevel is not { } level) return w.Ident;
            var levelText = level.Kind == LevelKind.FlightLevel ? "FL" + (level.Feet / 100).ToString(Inv) : level.Feet.ToString(Inv);
            var suffix = w.CrossLimit switch { ValueLimit.AtOrAbove => "+", ValueLimit.AtOrBelow => "-", _ => "" };
            return $"{w.Ident}@{levelText}{suffix}";
        }));

    // Puts a clearance into the inputs (null empties them), for tidied-up values and for JSON that was pasted in.
    private void FillInputs(AtcClearance? c)
    {
        _callsign.Text = c?.Callsign ?? "";
        _rawText.Text = c?.RawText ?? "";
        _permission.SelectedValue = c?.Permission ?? AtcPermission.None;

        var a = c?.Attitude;
        _heading.Text = a?.HeadingDeg?.ToString(Inv) ?? "";
        _turn.SelectedValue = a?.Turn ?? TurnDirection.Shortest;
        _levelKind.SelectedValue = a?.Level?.Kind ?? LevelKind.Altitude;
        _altitude.Text = a?.Level is { } level ? (level.Kind == LevelKind.FlightLevel ? level.Feet / 100 : level.Feet).ToString(Inv) : "";
        _levelAction.SelectedValue = a?.LevelAction ?? LevelAction.Maintain;
        _expedite.IsChecked = a?.Expedite ?? false;
        _airspeed.Text = a?.AirspeedKnots?.ToString(Inv) ?? "";
        _airspeedLimit.SelectedValue = a?.AirspeedLimit ?? ValueLimit.Exact;
        _verticalSpeed.Text = a?.VerticalSpeedFpm?.ToString(Inv) ?? "";
        _verticalSpeedLimit.SelectedValue = a?.VerticalSpeedLimit ?? ValueLimit.Exact;

        var n = c?.Navigation;
        _directTo.Text = n?.DirectTo ?? "";
        _route.Text = n is null ? "" : FormatRoute(n.Route);
        _runway.Text = n?.Runway ?? "";
        _approach.Text = n?.Approach ?? "";

        var g = c?.Ground;
        _taxiRoute.Text = g is null ? "" : string.Join(", ", g.TaxiRoute);
        _taxiTo.Text = g?.TaxiTo ?? "";
        _holdShort.Text = g is null ? "" : string.Join(", ", g.HoldShort);
        _crossRunways.Text = g is null ? "" : string.Join(", ", g.CrossRunways);

        var cfg = c?.Config;
        _squawk.Text = cfg?.Squawk ?? "";
        _altimeter.Text = cfg?.Altimeter is { } altimeter ? altimeter.Value.ToString("0.##", Inv) : "";
        _altimeterUnit.SelectedValue = cfg?.Altimeter?.Unit ?? AltimeterUnit.Hpa;
        _frequency.Text = cfg?.FrequencyKhz is { } khz ? (khz / 1000.0).ToString("0.000", Inv) : "";
        _facility.Text = cfg?.FrequencyFacility ?? "";
    }

    // ---------------------------------------------------------------- showing the three parts

    private void RenderOutputs()
    {
        var clearance = _atc?.Clearance;
        CopyJsonButton.IsEnabled = clearance is not null;

        FullText.Text = clearance is null ? "No ATC instruction set." : AtcClearanceFormat.Describe(clearance);
        FullText.Foreground = clearance is null ? Brushes.Gray : SystemColors.ControlTextBrush;

        RenderSteps(_atc?.Steps ?? Array.Empty<AtcStep>());
        RenderFinal(_atc?.Merge);
    }

    private void RenderSteps(IReadOnlyList<AtcStep> steps)
    {
        StepsPanel.Children.Clear();
        if (steps.Count == 0)
        {
            StepsPanel.Children.Add(Note("The steps appear here once an instruction is set.", Brushes.Gray));
            return;
        }

        foreach (var step in steps)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var number = new TextBlock { Text = step.Number.ToString(Inv), Foreground = Brushes.Gray };
            var kind = new TextBlock { Text = KindLabel(step.Kind), Foreground = Brushes.Gray };
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new Run(step.Text));
            if (step.IsTracked)
            {
                text.Inlines.Add(new LineBreak());
                text.Inlines.Add(new Run("Tracked: " + string.Join(", ", step.Targets.Select(t =>
                    $"{t.Instruction.Name} {t.Instruction.Format(t.Value)}" + (t.Linked ? " (linked)" : "")))) { Foreground = Brushes.SeaGreen });
            }
            else
            {
                text.Inlines.Add(new LineBreak());
                text.Inlines.Add(new Run("Shown only, not tracked yet") { Foreground = Brushes.Gray });
            }
            foreach (var note in step.NotTracked)
            {
                text.Inlines.Add(new LineBreak());
                text.Inlines.Add(new Run("Not tracked: " + note) { Foreground = Brushes.Gray });
            }

            Grid.SetColumn(number, 0);
            Grid.SetColumn(kind, 1);
            Grid.SetColumn(text, 2);
            row.Children.Add(number);
            row.Children.Add(kind);
            row.Children.Add(text);
            StepsPanel.Children.Add(row);
        }
    }

    private void RenderFinal(AtcMergeResult? merge)
    {
        ConflictsPanel.Children.Clear();
        FinalPanel.Children.Clear();

        if (merge is null)
        {
            ConflictsPanel.Children.Add(Note("The comparison appears here once an instruction is set.", Brushes.Gray));
            ApplyButton.IsEnabled = false;
            ApplyText.Text = "";
            return;
        }

        if (!merge.HasTrackedAtcSteps)
        {
            ConflictsPanel.Children.Add(Note(
                "None of the ATC steps sets a heading, altitude, airspeed or vertical speed, so there is nothing to compare with your sequence.", Brushes.Gray));
            ApplyButton.IsEnabled = false;
            ApplyText.Text = "";
            return;
        }

        if (merge.Conflicts.Count == 0)
        {
            ConflictsPanel.Children.Add(Note("No conflicts: ATC does not replace anything your sequence sets.", Brushes.SeaGreen));
        }
        else
        {
            foreach (var c in merge.Conflicts)
                ConflictsPanel.Children.Add(Note(
                    $"Conflict in step {c.StepNumber}, {c.Instruction.Name}: your sequence has {c.Instruction.Format(c.PlanTarget)} (set in step {c.PlanOriginStep}), " +
                    $"ATC says {c.Instruction.Format(c.AtcTarget)}. ATC takes priority.", Brushes.Firebrick));
        }

        foreach (var step in merge.Steps)
        {
            var title = $"Step {step.StepNumber}" + (step.IsActive ? " (your active step)" : step.IsNewStep ? " (new step added by ATC)" : "");
            FinalPanel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });

            if (step.Entries.Count == 0)
            {
                FinalPanel.Children.Add(Note("no instructions set in this step (it carries over)", Brushes.Gray, left: 16));
                continue;
            }

            foreach (var entry in step.Entries)
            {
                var line = new TextBlock { Margin = new Thickness(16, 1, 0, 1), TextWrapping = TextWrapping.Wrap };
                line.Inlines.Add(new Run($"{entry.Instruction.Name}: {entry.Instruction.Format(entry.Target)}" + (entry.Linked ? " (linked)" : "") + "  "));
                switch (entry.Source)
                {
                    case FinalEntrySource.AtcOverridesPlan:
                        line.Inlines.Add(new Run($"ATC, replaces {entry.Instruction.Format(entry.PlanTarget ?? 0)}") { Foreground = Brushes.Firebrick });
                        break;
                    case FinalEntrySource.Atc:
                        line.Inlines.Add(new Run(entry.ChangesPlan ? "ATC" : "ATC, same as your sequence") { Foreground = Brushes.SeaGreen });
                        break;
                    default:
                        line.Inlines.Add(new Run("your sequence") { Foreground = Brushes.Gray });
                        break;
                }
                FinalPanel.Children.Add(line);
            }
        }

        ApplyButton.IsEnabled = merge.ChangesPlan;
        ApplyText.Text = merge.ChangesPlan
            ? $"Applying replaces your sequence from step {merge.Steps[0].StepNumber} to step {merge.Steps[^1].StepNumber}. Steps already done are kept."
            : "Your sequence already matches the final instruction.";
    }

    private static TextBlock Note(string text, Brush foreground, double left = 0) =>
        new() { Text = text, Foreground = foreground, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(left, 1, 0, 1) };

    private static string KindLabel(AtcStepKind kind) => kind switch
    {
        AtcStepKind.Permission => "Permission",
        AtcStepKind.Ground => "Taxi",
        AtcStepKind.Setup => "Setup",
        AtcStepKind.Manoeuvre => "Manoeuvre",
        AtcStepKind.Waypoint => "Waypoint",
        AtcStepKind.Approach => "Approach",
        _ => "Handoff"
    };

    // ---------------------------------------------------------------- applying

    // The only place your sequence is changed, and only after the user confirms.
    /// <summary>
    /// Instructions heard on the radio: validate, compare with the sequence and apply without asking.
    /// Returns what actually happened, for the reply.
    /// </summary>
    public (bool Applied, string Detail) ApplySpoken(string json)
    {
        if (_atc is null) return (false, "instructions are not ready");
        if (!_atc.TrySetJson(json, out var clearance, out var errors))
        {
            ShowErrors(errors);
            return (false, "rejected: " + string.Join("; ", errors));
        }

        ErrorText.Text = "";
        FillInputs(clearance);
        var described = AtcClearanceFormat.Describe(clearance!);
        DebugLog.Instance.Write("instruction", "Spoken instruction: " + described);
        if (_atc.Merge is not { HasTrackedAtcSteps: true }) return (false, "noted, nothing to track: " + described);
        if (!_atc.Merge.ChangesPlan) return (false, "already set: " + described);
        return _atc.TryApply(out var error) ? (true, described) : (false, error);
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (_atc?.Merge is not { } merge || !merge.ChangesPlan) return;

        var first = merge.Steps[0].StepNumber;
        var last = merge.Steps[^1].StepNumber;
        var message = $"Replace your sequence from step {first} to step {last} with the final instruction?\n\n" +
            (merge.Conflicts.Count > 0 ? $"ATC replaces {merge.Conflicts.Count} value(s) your sequence set. " : "") +
            "Steps already done are not changed.";
        if (!Confirm(message)) return;

        if (_atc.TryApply(out var error))
        {
            ApplyResultText.Text = "Applied: your sequence now follows the final instruction.";
            ApplyResultText.Foreground = Brushes.SeaGreen;
            DebugLog.Instance.Write("instruction", $"ATC final instruction applied to steps {first} to {last}");
        }
        else
        {
            ApplyResultText.Text = error;
            ApplyResultText.Foreground = Brushes.Firebrick;
        }
    }

    private bool Confirm(string message)
    {
        const string caption = "Apply ATC final instruction";
        var result = Window.GetWindow(this) is { } owner
            ? MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return result == MessageBoxResult.Yes;
    }
}
