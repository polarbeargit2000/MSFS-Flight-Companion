using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using FlightCompanion.Checklist;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop.Panels;

/// <summary>
/// Shows the Checklist module working: pick a checklist and a section, then step through the items
/// with Previous item / Checked / Next item. Checklists are read from the checklists folder in the data folder.
/// </summary>
public partial class ChecklistPanel : UserControl
{
    private static readonly string ChecklistDir = Path.Combine(AppPaths.DataDir, "checklists");

    private readonly ChecklistSession _session = new();
    private List<ChecklistDefinition> _lists = new();
    private bool _updating;
    private bool _loaded;

    public ChecklistPanel()
    {
        InitializeComponent();
        _session.Changed += Render;
        Loaded += (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            Reload();
        };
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
