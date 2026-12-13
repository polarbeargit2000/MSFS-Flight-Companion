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
/// Shows the Instructions module working. The user types a target for each instruction and presses Set; the targets are
/// held in memory only. Once a second the panel compares every target with the latest simulator values and shows
/// whether it is matching and, if not, what to do about it (turn left, climb, reduce speed...).
/// The host feeds simulator values through <see cref="Update"/>; this panel never references the simulator module.
/// Rows are built from the instruction store, so instructions added to the store later appear without new XAML
/// (a new category also needs its own tab).
/// </summary>
public partial class InstructionsPanel : UserControl
{
    private static readonly TimeSpan EvaluateInterval = AppTiming.InstructionCheck;

    private readonly InstructionStore _store = new();
    private readonly InstructionMonitor _monitor;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, InstructionRow> _rows = new();

    /// <summary>The instructions held in memory, for other modules that need to read the current targets.</summary>
    public InstructionStore Store => _store;

    public InstructionsPanel()
    {
        _monitor = new InstructionMonitor(_store) { StaleAfter = AppTiming.InstructionDataStaleAfter };
        _monitor.ResultChanged += result =>
            DebugLog.Instance.Write("instruction", $"{result.Name}: {result.Status} - {result.Message}");

        _timer = new DispatcherTimer { Interval = EvaluateInterval };
        _timer.Tick += (_, _) => Evaluate();

        InitializeComponent();
        BuildRows(InstructionCategory.FlightAttitude, AttitudeGrid);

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

    private sealed class InstructionRow
    {
        public required Instruction Instruction { get; init; }
        public required TextBox Input { get; init; }
        public required TextBlock Now { get; init; }
        public required TextBlock Status { get; init; }
        public string? Error { get; set; }
        public InstructionResult? LastResult { get; set; }
    }

    private void BuildRows(InstructionCategory category, Grid grid)
    {
        foreach (var instruction in _store.InCategory(category))
        {
            var rowIndex = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tip = $"{instruction.Name} target, {instruction.MinValue:0.##} to {instruction.MaxValue:0.##} {instruction.Unit}. " +
                      $"Counts as matching within {instruction.Tolerance:0.##} {instruction.Unit} of the target.";

            var name = new TextBlock
            {
                Text = instruction.Name, ToolTip = tip,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4)
            };
            var input = new TextBox
            {
                Width = 70, ToolTip = tip,
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4)
            };
            var unit = new TextBlock
            {
                Text = instruction.Unit, Foreground = Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
            };
            var setButton = new Button { Content = "Set", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 4, 4) };
            var clearButton = new Button { Content = "Clear", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 0, 4) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 0) };
            buttons.Children.Add(setButton);
            buttons.Children.Add(clearButton);
            var now = new TextBlock
            {
                Text = "-", FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center
            };
            var status = new TextBlock
            {
                Text = "not set", Foreground = Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            };

            Place(grid, rowIndex, name, input, unit, buttons, now, status);

            var row = new InstructionRow { Instruction = instruction, Input = input, Now = now, Status = status };
            _rows[instruction.Id] = row;

            setButton.Click += (_, _) => SetTarget(row);
            clearButton.Click += (_, _) => ClearTarget(row);
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetTarget(row); };
            input.TextChanged += (_, _) => row.Error = null;   // a typed-over message should not linger
        }
    }

    private static void Place(Grid grid, int rowIndex, params UIElement[] cells)
    {
        for (var column = 0; column < cells.Length; column++)
        {
            Grid.SetRow(cells[column], rowIndex);
            Grid.SetColumn(cells[column], column);
            grid.Children.Add(cells[column]);
        }
    }

    private void SetTarget(InstructionRow row)
    {
        var instruction = row.Instruction;
        if (!double.TryParse(row.Input.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            row.Error = $"Enter a number for {instruction.Name.ToLowerInvariant()} ({instruction.Unit})";
            Render(row);
            return;
        }
        if (!instruction.TrySet(value, out var error))
        {
            row.Error = error;
            Render(row);
            return;
        }

        row.Error = null;
        DebugLog.Instance.Write("instruction", $"set {instruction.Name} = {instruction.Format(instruction.Target!.Value)}");
        Evaluate();
    }

    private void ClearTarget(InstructionRow row)
    {
        row.Instruction.Clear();
        row.Input.Text = "";
        row.Error = null;
        DebugLog.Instance.Write("instruction", $"cleared {row.Instruction.Name}");
        Evaluate();
    }

    private void OnClearAll(object sender, RoutedEventArgs e)
    {
        _store.ClearAll();
        foreach (var row in _rows.Values)
        {
            row.Input.Text = "";
            row.Error = null;
        }
        DebugLog.Instance.Write("instruction", "cleared all instructions");
        Evaluate();
    }

    // Runs every second, and straight away when a target is set or cleared.
    private void Evaluate()
    {
        var results = _monitor.Evaluate(DateTime.UtcNow);
        foreach (var result in results)
        {
            if (!_rows.TryGetValue(result.Id, out var row)) continue;
            row.LastResult = result;
            Render(row);
        }

        var summary = InstructionMonitor.Summarize(results);
        SummaryText.Text =
            summary.Active == 0 ? "No instructions set." :
            summary.NoData > 0 ? $"{summary.Active} set. Waiting for simulator data." :
            $"{summary.Active} set: {summary.Matching} matching, {summary.NotMatching} not matching.";
    }

    private static void Render(InstructionRow row)
    {
        var result = row.LastResult;
        if (result is not null)
            row.Now.Text = result.Current is { } current ? row.Instruction.Format(current) : "-";

        if (row.Error is { } error)
        {
            row.Status.Text = error;
            row.Status.Foreground = Brushes.Firebrick;
            return;
        }
        if (result is null) return;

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
