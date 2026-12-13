using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FlightCompanion.Instructions;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the Instructions module working. Instructions are organised in steps. The user picks a step, types a target for
/// any of the instructions (flight attitude, waypoint, taxi and ATC are all on this one page) and ticks Linked for the
/// ones that must be met before the sequence moves on. An instruction left blank in a step carries over from the nearest
/// earlier step. One step is the active step: it is compared with the simulator values and shows whether each instruction
/// is matching and what to do about it (turn left, climb, reduce speed...). When the active step's linked instructions
/// are all matching, the sequence moves to the next step by itself (switchable). Everything is held in memory only.
/// The host feeds simulator values through <see cref="Update"/>; this panel never references the simulator module.
/// Rows are built from the instruction store, so instructions added to the store later appear without new XAML.
/// </summary>
public partial class InstructionsPanel : UserControl
{
    private static readonly TimeSpan EvaluateInterval = AppTiming.InstructionCheck;

    private readonly InstructionStore _store = new();
    private readonly InstructionSequence _sequence;
    private readonly InstructionMonitor _monitor;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, InstructionRow> _rows = new();
    private int _selected;         // the step shown in the editor, 0-based (not necessarily the active step)
    private bool _refreshing;      // true while the code itself changes controls, so their event handlers stand aside

    /// <summary>The instruction definitions, for other modules.</summary>
    public InstructionStore Store => _store;

    /// <summary>The steps and their targets, for other modules that need to read or fill them.</summary>
    public InstructionSequence Sequence => _sequence;

    public InstructionsPanel()
    {
        // Created before InitializeComponent: the auto-advance box is checked by default and raises Checked while the XAML loads.
        _sequence = new InstructionSequence(_store);
        _monitor = new InstructionMonitor(_sequence) { StaleAfter = AppTiming.InstructionDataStaleAfter };
        _monitor.ResultChanged += result =>
            DebugLog.Instance.Write("instruction", $"step {_sequence.ActiveIndex + 1} {result.Name}: {result.Status} - {result.Message}");
        _monitor.StepAdvanced += OnStepAdvanced;
        _sequence.Changed += OnSequenceChanged;

        _timer = new DispatcherTimer { Interval = EvaluateInterval };
        _timer.Tick += (_, _) => Evaluate();

        InitializeComponent();
        BuildRows();
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        Evaluate();

        Loaded += (_, _) =>
        {
            _timer.Start();
            Evaluate();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>Gives the panel the latest simulator values. Call on the UI thread.</summary>
    public void Update(double headingDeg, double airspeedKnots, double altitudeFt, double verticalSpeedFpm) =>
        _monitor.Update(new FlightState(headingDeg, airspeedKnots, altitudeFt, verticalSpeedFpm), DateTime.UtcNow);

    // ---------------------------------------------------------------- rows

    private sealed class InstructionRow
    {
        public required Instruction Instruction { get; init; }
        public required TextBox Input { get; init; }
        public required CheckBox Linked { get; init; }
        public required TextBlock Effective { get; init; }
        public required TextBlock Now { get; init; }
        public required TextBlock Status { get; init; }
        public string? Error { get; set; }
        public ResolvedInstruction? Resolved { get; set; }
        public InstructionResult? LastResult { get; set; }   // only while the edited step is the active step
    }

    private void BuildRows()
    {
        foreach (var category in Enum.GetValues<InstructionCategory>())
        {
            AddFullWidth(new TextBlock
            {
                Text = SectionTitle(category),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 2)
            });

            var instructions = _store.InCategory(category).ToList();
            if (instructions.Count == 0)
            {
                AddFullWidth(new TextBlock { Text = "Not built yet.", Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 2) });
                continue;
            }
            foreach (var instruction in instructions) BuildRow(instruction);
        }
    }

    private void AddFullWidth(UIElement element)
    {
        var rowIndex = InstructionGrid.RowDefinitions.Count;
        InstructionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(element, rowIndex);
        Grid.SetColumn(element, 0);
        Grid.SetColumnSpan(element, 8);
        InstructionGrid.Children.Add(element);
    }

    private void BuildRow(Instruction instruction)
    {
        var rowIndex = InstructionGrid.RowDefinitions.Count;
        InstructionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tip = $"{instruction.Name} target, {instruction.MinValue:0.##} to {instruction.MaxValue:0.##} {instruction.Unit}. " +
                  $"Counts as matching within {instruction.Tolerance:0.##} {instruction.Unit} of the target.";

        var name = new TextBlock
        {
            Text = instruction.Name, ToolTip = tip,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4)
        };
        var input = new TextBox
        {
            Width = 62, ToolTip = tip,
            VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4)
        };
        var unit = new TextBlock
        {
            Text = instruction.Unit, Foreground = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
        };
        var linked = new CheckBox
        {
            Content = "Linked",
            ToolTip = "Must be met, together with the other linked instructions of this step, before the sequence moves on.",
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0)
        };
        var setButton = new Button { Content = "Set", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 4, 4) };
        var clearButton = new Button { Content = "Clear", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 8, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(setButton);
        buttons.Children.Add(clearButton);
        var effective = new TextBlock { Text = "-", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var now = new TextBlock { Text = "-", FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
        var status = new TextBlock { Text = "not set", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

        var cells = new UIElement[] { name, input, unit, linked, buttons, effective, now, status };
        for (var column = 0; column < cells.Length; column++)
        {
            Grid.SetRow(cells[column], rowIndex);
            Grid.SetColumn(cells[column], column);
            InstructionGrid.Children.Add(cells[column]);
        }

        var row = new InstructionRow
        {
            Instruction = instruction, Input = input, Linked = linked,
            Effective = effective, Now = now, Status = status
        };
        _rows[instruction.Id] = row;

        setButton.Click += (_, _) => SetTarget(row);
        clearButton.Click += (_, _) => ClearTarget(row);
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetTarget(row); };
        input.TextChanged += (_, _) => row.Error = null;   // a typed-over message should not linger
        linked.Click += (_, _) => _sequence.SetLinked(_selected, instruction.Id, linked.IsChecked == true);
    }

    private static string SectionTitle(InstructionCategory category) => category switch
    {
        InstructionCategory.FlightAttitude => "Flight attitude",
        InstructionCategory.Waypoint => "Waypoint",
        InstructionCategory.Taxi => "Taxi",
        _ => "ATC"
    };

    // ---------------------------------------------------------------- editing

    private void SetTarget(InstructionRow row)
    {
        var instruction = row.Instruction;
        if (!double.TryParse(row.Input.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            row.Error = $"Enter a number for {instruction.Name.ToLowerInvariant()} ({instruction.Unit})";
            RenderRow(row);
            return;
        }

        row.Error = null;
        var linked = row.Linked.IsChecked == true;
        if (!_sequence.TrySetEntry(_selected, instruction, value, linked, out var error))
        {
            row.Error = error;
            RenderRow(row);
            return;
        }

        var target = _sequence.GetStep(_selected).Get(instruction.Id)!.Target;
        DebugLog.Instance.Write("instruction",
            $"step {_selected + 1}: set {instruction.Name} = {instruction.Format(target)}{(linked ? " (linked)" : "")}");
    }

    private void ClearTarget(InstructionRow row)
    {
        row.Error = null;
        _refreshing = true;
        row.Input.Text = "";
        row.Linked.IsChecked = false;
        _refreshing = false;
        _sequence.ClearEntry(_selected, row.Instruction.Id);
        DebugLog.Instance.Write("instruction", $"step {_selected + 1}: cleared {row.Instruction.Name}");
    }

    private void OnClearStep(object sender, RoutedEventArgs e)
    {
        _sequence.ClearStep(_selected);
        FillInputs();
        DebugLog.Instance.Write("instruction", $"step {_selected + 1}: cleared all instructions");
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        _sequence.Reset();
        _selected = 0;
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        Evaluate();
        DebugLog.Instance.Write("instruction", "reset: one empty step");
    }

    private void OnAddStep(object sender, RoutedEventArgs e)
    {
        _selected = _sequence.AddStep();
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        RenderLast();
        DebugLog.Instance.Write("instruction", $"added step {_selected + 1}");
    }

    private void OnDeleteStep(object sender, RoutedEventArgs e)
    {
        var index = _selected;
        if (!_sequence.RemoveStep(index)) return;
        _selected = Math.Min(index, _sequence.Count - 1);
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        Evaluate();
        DebugLog.Instance.Write("instruction", $"deleted step {index + 1}");
    }

    private void OnStepSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || StepList.SelectedIndex < 0) return;
        _selected = StepList.SelectedIndex;
        FillInputs();
        RefreshEffective();
        RenderLast();
    }

    // ---------------------------------------------------------------- moving the active step

    private void OnPrevious(object sender, RoutedEventArgs e)
    {
        var old = _sequence.ActiveIndex;
        if (_monitor.TryGoPrevious()) AfterMove(old, "previous step");
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        var old = _sequence.ActiveIndex;
        if (_monitor.TryGoNext(out var reason)) AfterMove(old, "next step");
        else StepStatusText.Text = reason;
    }

    private void OnShowCurrent(object sender, RoutedEventArgs e)
    {
        _selected = _sequence.ActiveIndex;
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        RenderLast();
    }

    private void OnAutoAdvanceChanged(object sender, RoutedEventArgs e)
    {
        // Raised once while the XAML loads (the box is checked by default), so use sender, not the named field.
        _monitor.AutoAdvance = (sender as CheckBox)?.IsChecked == true;
    }

    private void AfterMove(int oldActive, string how)
    {
        if (_selected == oldActive) _selected = _sequence.ActiveIndex;   // the editor follows when it was showing the active step
        DebugLog.Instance.Write("instruction", $"{how}: active step is now {_sequence.ActiveIndex + 1}");
        RefreshStepList();
        FillInputs();
        RefreshEffective();
        Evaluate();
    }

    // The monitor moved on by itself. Runs inside Evaluate, which renders afterwards.
    private void OnStepAdvanced(int from, int to)
    {
        DebugLog.Instance.Write("instruction", $"step {from + 1} complete: moving to step {to + 1}");
        if (_selected == from)
        {
            _selected = to;
            FillInputs();
        }
        RefreshStepList();
        RefreshEffective();
    }

    private void OnSequenceChanged()
    {
        _selected = Math.Clamp(_selected, 0, _sequence.Count - 1);
        RefreshStepList();
        RefreshEffective();
        Evaluate();
    }

    // ---------------------------------------------------------------- refreshing the display

    private void RefreshStepList()
    {
        _refreshing = true;
        StepList.Items.Clear();
        for (var i = 0; i < _sequence.Count; i++)
        {
            var marker = i == _sequence.ActiveIndex ? "▶ " : i < _sequence.ActiveIndex ? "✓ " : "";
            StepList.Items.Add($"{marker}Step {i + 1}");
        }
        StepList.SelectedIndex = _selected;
        _refreshing = false;

        DeleteStepButton.IsEnabled = _sequence.Count > 1;
    }

    // Puts the edited step's own values into the boxes. Not done on every change, so text typed but not yet set survives.
    private void FillInputs()
    {
        var step = _sequence.GetStep(_selected);
        _refreshing = true;
        foreach (var row in _rows.Values)
        {
            var entry = step.Get(row.Instruction.Id);
            row.Input.Text = entry is null ? "" : entry.Target.ToString("0.##", CultureInfo.InvariantCulture);
            row.Linked.IsChecked = entry?.Linked ?? false;
            row.Error = null;
        }
        _refreshing = false;
    }

    // The "applies in this step" column: the target after carry-over.
    private void RefreshEffective()
    {
        foreach (var row in _rows.Values)
        {
            var resolved = _sequence.Resolve(_selected, row.Instruction);
            row.Resolved = resolved;

            if (resolved.Target is not { } target)
            {
                row.Effective.Text = "-";
                row.Effective.Foreground = Brushes.Gray;
            }
            else if (resolved.IsNew)
            {
                row.Effective.Text = row.Instruction.Format(target) + (resolved.IsLinked ? "  (linked)" : "");
                row.Effective.Foreground = SystemColors.ControlTextBrush;
            }
            else
            {
                row.Effective.Text = $"{row.Instruction.Format(target)}  (from step {resolved.OriginStep})";
                row.Effective.Foreground = Brushes.Gray;
            }
            RenderRow(row);
        }
    }

    // Runs on the timer, and straight away after an edit.
    private void Evaluate()
    {
        var evaluation = _monitor.Evaluate(DateTime.UtcNow);
        Render(evaluation);
    }

    private void RenderLast()
    {
        if (_monitor.Last is { } last) Render(last);
        else Evaluate();
    }

    private void Render(StepEvaluation evaluation)
    {
        var live = _selected == evaluation.StepIndex;   // live status only makes sense for the active step
        foreach (var result in evaluation.Results)
        {
            if (!_rows.TryGetValue(result.Id, out var row)) continue;
            row.LastResult = live ? result : null;
            RenderRow(row);
        }

        StepStatusText.Text = Describe(evaluation);
        EditingText.Text = $"Editing step {_selected + 1} of {_sequence.Count}" +
            (_selected == _sequence.ActiveIndex ? " (the active step)" : _selected < _sequence.ActiveIndex ? " (already done)" : " (upcoming)");

        PreviousButton.IsEnabled = _monitor.CanGoPrevious;
        NextButton.IsEnabled = _monitor.CanGoNext;
        CurrentButton.IsEnabled = _selected != _sequence.ActiveIndex;
    }

    private string Describe(StepEvaluation evaluation)
    {
        var text = evaluation.AdvancedFromStep is { } from ? $"Step {from + 1} complete. " : "";
        text += $"Active step {evaluation.StepIndex + 1} of {evaluation.StepCount}: ";

        if (evaluation.GatesTotal == 0)
            return text + (evaluation.IsLastStep ? "no linked instructions." : "no linked instructions, use Next step to move on.");
        if (evaluation.Complete)
            return text + (evaluation.IsLastStep ? "all linked instructions met. Sequence complete."
                : _monitor.AutoAdvance ? "linked instructions met." : "linked instructions met, ready for the next step.");
        if (evaluation.WaitingForData)
            return text + "waiting for simulator data.";
        return text + $"{evaluation.GatesMet} of {evaluation.GatesTotal} linked instructions met.";
    }

    private static void RenderRow(InstructionRow row)
    {
        var result = row.LastResult;
        row.Now.Text = result?.Current is { } current ? row.Instruction.Format(current) : "-";

        if (row.Error is { } error)
        {
            row.Status.Text = error;
            row.Status.Foreground = Brushes.Firebrick;
            return;
        }

        if (result is null)
        {
            // Not the active step: nothing is being compared.
            row.Status.Text = row.Resolved?.Target is null ? "not set" : "(not the active step)";
            row.Status.Foreground = Brushes.Gray;
            return;
        }

        switch (result.Status)
        {
            case InstructionStatus.Matching:
                row.Status.Text = "MATCHING: " + result.Message;
                row.Status.Foreground = Brushes.SeaGreen;
                break;
            case InstructionStatus.NotMatching:
                row.Status.Text = "NOT MATCHING: " + result.Message;
                row.Status.Foreground = Brushes.Firebrick;
                break;
            case InstructionStatus.NoData:
                row.Status.Text = "NO DATA: waiting for the simulator";
                row.Status.Foreground = Brushes.DarkOrange;
                break;
            default:
                row.Status.Text = "not set";
                row.Status.Foreground = Brushes.Gray;
                break;
        }
    }
}
