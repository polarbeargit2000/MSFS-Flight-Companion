using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FlightCompanion.Checklist;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the Checklist module working: pick a checklist and a section, then step through the items
/// with Previous item / Checked / Next item. Checklists are read from the checklists folder in the data folder.
/// Auto-check (on by default, switch in the panel) verifies each step's simvar/lvar through <see cref="ReadVariable"/>,
/// checks the line when the variable is in the required state, and holds on a line it cannot verify until the
/// variable is correct or the user presses Checked. It stops when the section is complete.
/// </summary>
public partial class ChecklistPanel : UserControl
{
    private static string ChecklistDir => AppPaths.ChecklistDir;

    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromMilliseconds(600);

    private readonly ChecklistSession _session = new();
    private readonly AutoCheckRunner _auto;
    private readonly DispatcherTimer _autoTimer;
    private bool _autoBusy;
    private List<ChecklistDefinition> _lists = new();
    private bool _updating;
    private bool _loaded;

    /// <summary>
    /// Supplied by the host: reads the current value of a step's variable (null means no simulator link).
    /// The host decides where the value comes from; this panel never references the simulator module.
    /// </summary>
    public Func<ChecklistConfirm, Task<ConfirmReading>>? ReadVariable { get; set; }

    public ChecklistPanel()
    {
        // Created before InitializeComponent: the CheckBox is on by default and raises Checked while the XAML loads.
        _auto = new AutoCheckRunner(_session)
        {
            Reader = confirm => ReadVariable is { } read
                ? read(confirm)
                : Task.FromResult(ConfirmReading.Fail("no simulator link"))
        };
        _autoTimer = new DispatcherTimer { Interval = AutoCheckInterval };
        _autoTimer.Tick += OnAutoTick;
        _auto.StatusChanged += OnAutoStatus;
        _auto.ItemAutoChecked += (item, detail) =>
            DebugLog.Instance.Write("checklist", $"auto-checked: {item.Challenge} - {item.Response} ({detail})");
        _auto.SectionFinished += section =>
            DebugLog.Instance.Write("checklist", $"section complete: {section.Name} (auto-check finished)");

        InitializeComponent();
        _session.Changed += Render;
        Loaded += (_, _) =>
        {
            if (!_loaded)
            {
                _loaded = true;
                Reload();
            }
            UpdateAutoTimer();
        };
        Unloaded += (_, _) => _autoTimer.Stop();
    }

    private void Reload()
    {
        var previousId = _session.Definition?.Id;
        var status = new List<string>();

        try { Directory.CreateDirectory(ChecklistDir); }
        catch (Exception ex) { status.Add("Could not create the checklist folder: " + ex.Message); }

        var results = ChecklistLoader.LoadFolder(ChecklistDir);
        _lists = results.Where(r => r.Ok).Select(r => r.Definition!).OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var bad in results.Where(r => !r.Ok))
        {
            var name = Path.GetFileName(bad.Source);
            foreach (var error in bad.Errors)
            {
                status.Add($"{name}: {error}");
                DebugLog.Instance.Write("checklist", $"{name}: {error}");
            }
        }
        DebugLog.Instance.Write("checklist", $"{_lists.Count} checklist(s) loaded from {ChecklistDir}");

        _updating = true;
        try
        {
            ChecklistBox.Items.Clear();
            foreach (var d in _lists) ChecklistBox.Items.Add(d.Title);
            var index = previousId is null ? 0 : _lists.FindIndex(d => d.Id == previousId);
            ChecklistBox.SelectedIndex = _lists.Count == 0 ? -1 : Math.Max(0, index);
        }
        finally { _updating = false; }

        if (_lists.Count == 0)
        {
            status.Insert(0, $"No valid checklists found. Put checklist .json files in: {ChecklistDir} and press Reload.");
            _session.Clear();
        }
        else
        {
            LoadSelected();
        }
        StatusText.Text = string.Join(Environment.NewLine, status);
    }

    private void LoadSelected()
    {
        var index = ChecklistBox.SelectedIndex;
        if (index < 0 || index >= _lists.Count) return;
        var definition = _lists[index];

        _updating = true;
        try
        {
            SectionBox.Items.Clear();
            foreach (var s in definition.Sections) SectionBox.Items.Add(s.Name);
        }
        finally { _updating = false; }

        _session.Load(definition);   // raises Changed, which renders
        DebugLog.Instance.Write("checklist", $"selected checklist: {definition.Title}");
    }

    private void Render()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var item = _session.CurrentItem;
            var hasItem = item is not null;

            PreviousButton.IsEnabled = hasItem && _session.ItemIndex > 0;
            NextButton.IsEnabled = hasItem && _session.ItemIndex < _session.ItemCount - 1;
            CheckedButton.IsEnabled = hasItem;
            ResetButton.IsEnabled = _session.Definition is not null;

            ItemList.Items.Clear();
            if (_session.Definition is null || item is null)
            {
                SectionBox.Items.Clear();
                ProgressText.Text = "";
                ItemCounterText.Text = "";
                ChallengeText.Text = "No checklist loaded";
                ResponseText.Text = "";
                NoteText.Text = "";
                CheckedStateText.Text = "";
                return;
            }

            if (SectionBox.SelectedIndex != _session.SectionIndex) SectionBox.SelectedIndex = _session.SectionIndex;

            ProgressText.Text = $"{_session.CheckedCount} of {_session.ItemCount} checked";
            ItemCounterText.Text = $"Item {_session.ItemIndex + 1} of {_session.ItemCount}";
            ChallengeText.Text = item.Challenge;
            ResponseText.Text = item.Response;
            NoteText.Text = item.Note ?? "";

            var state = _session.IsCurrentChecked ? "\u2713 Checked" : "Not checked";
            if (_session.IsSectionComplete) state += "   |   Section complete";
            CheckedStateText.Text = state;

            var items = _session.Section!.Items;
            for (var i = 0; i < items.Count; i++)
            {
                var mark = _session.IsChecked(i) ? "[x]" : "[ ]";
                var response = items[i].Response.Length == 0 ? "" : "  " + items[i].Response;
                ItemList.Items.Add($"{mark} {i + 1,2}. {items[i].Challenge}{response}");
            }
            ItemList.SelectedIndex = _session.ItemIndex;
            ItemList.ScrollIntoView(ItemList.Items[_session.ItemIndex]);
        }
        finally { _updating = wasUpdating; }
    }

    private void OnAutoCheckChanged(object sender, RoutedEventArgs e)
    {
        // Raised once while the XAML loads (the box is checked by default), so use sender, not the named field.
        _auto.Enabled = (sender as CheckBox)?.IsChecked == true;
        UpdateAutoTimer();
        DebugLog.Instance.Write("checklist", _auto.Enabled ? "auto-check on" : "auto-check off");
    }

    private void UpdateAutoTimer()
    {
        if (_auto.Enabled && _loaded) _autoTimer.Start();
        else _autoTimer.Stop();
    }

    // One step per tick, so lines are checked one after another. The busy flag keeps slow reads from overlapping.
    private async void OnAutoTick(object? sender, EventArgs e)
    {
        if (_autoBusy) return;
        _autoBusy = true;
        try { await _auto.StepAsync(); }
        catch (Exception ex) { DebugLog.Instance.Write("error", "checklist auto-check: " + ex.Message); }
        finally { _autoBusy = false; }
    }

    private void OnAutoStatus(AutoCheckState state, string message)
    {
        if (AutoStatusText is null) return;
        AutoStatusText.Text = state switch
        {
            AutoCheckState.Off => "Auto-check is off. Use Checked / Next item manually.",
            AutoCheckState.Idle => "",
            _ => message
        };
        if (state == AutoCheckState.Holding) DebugLog.Instance.Write("checklist", "auto-check holding: " + message);
    }

    private void OnReload(object sender, RoutedEventArgs e) => Reload();

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ChecklistDir);
            Process.Start(new ProcessStartInfo("explorer.exe", ChecklistDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open the folder: " + ex.Message;
            DebugLog.Instance.Write("error", "checklist folder: " + ex.Message);
        }
    }

    private void OnChecklistChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating) LoadSelected();
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || SectionBox.SelectedIndex < 0) return;
        _session.SelectSection(SectionBox.SelectedIndex);
        DebugLog.Instance.Write("checklist", $"section: {_session.Section?.Name}");
    }

    private void OnItemListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || ItemList.SelectedIndex < 0) return;
        _session.GoTo(ItemList.SelectedIndex);
    }

    private void OnChecked(object sender, RoutedEventArgs e)
    {
        var item = _session.CurrentItem;
        if (item is null || !_session.Check()) return;
        DebugLog.Instance.Write("checklist", $"checked: {item.Challenge} - {item.Response}");
        if (_session.IsSectionComplete) DebugLog.Instance.Write("checklist", $"section complete: {_session.Section?.Name}");
    }

    private void OnNext(object sender, RoutedEventArgs e) => _session.Next();

    private void OnPrevious(object sender, RoutedEventArgs e) => _session.Previous();

    private void OnResetSection(object sender, RoutedEventArgs e)
    {
        _session.ResetSection();
        DebugLog.Instance.Write("checklist", $"section reset: {_session.Section?.Name}");
    }
}
