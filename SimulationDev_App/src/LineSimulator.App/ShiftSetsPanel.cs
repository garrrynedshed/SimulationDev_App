using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed class ShiftSetsPanel : ScrollViewer
{
    private sealed record DraftRow(string Id, TextBox Name, TextBox Start, TextBox End, TextBlock Overnight);
    private readonly Workspace workspace;
    private readonly ListBox sets = new() { DisplayMemberPath = nameof(ShiftSet.Name), MinHeight = 100, MaxHeight = 160 };
    private readonly StackPanel fields = new(), rows = new();
    private readonly TextBox name = new();
    private readonly TextBlock status = Ui.Say("", 13, Ui.Error);
    private readonly Button addSet, removeSet, save;
    private readonly List<DraftRow> draftRows = [];
    private ShiftSet? original;
    private string? draftId;
    private bool syncing, dirty;
    private long loadRevision = -1;

    internal ShiftSetsPanel(Workspace workspace)
    {
        this.workspace = workspace;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        AutomationProperties.SetName(sets, "Shift sets");
        AutomationProperties.SetName(name, "Shift set name");
        addSet = Ui.Button("New shift set", () => Load(null, create: true));
        removeSet = Ui.Button("Delete shift set", Delete);
        var addRow = Ui.Button("Add shift", () => { AddRow(); dirty = true; draftRows[^1].Name.Focus(); });
        save = Ui.Button("Save shift set", Save, "MainButton");
        var cancel = Ui.Button("Discard draft", () => Load(sets.SelectedItem as ShiftSet));
        var headings = Ui.Row(Header("Shift name", 156), Header("Start (24h)", 82), Header("End (24h)", 82));
        foreach (var child in new UIElement[] { Ui.Say("Set name"), name, headings.With(new(0, 8, 0, 0)), rows,
            addRow.With(new(0, 6, 0, 5)), Ui.Say("Use HH:mm, with 24:00 available as an end time. The shifts must cover the full day. An end before the start crosses midnight.", 12, Ui.Muted),
            Ui.Row(save, cancel.With(new(6, 0, 0, 0))).With(new(0, 12, 0, 0)) }) fields.Children.Add(child);
        Content = Ui.Stack(Ui.Heading("Shift sets"), Ui.Say("Use these sets with the Shift Clock and Decide blocks.", 13, Ui.Muted),
            sets.With(new(0, 8, 0, 4)), Ui.Row(addSet, removeSet.With(new(6, 0, 0, 0))).With(new(0, 2, 0, 12)), fields, status.With(new(0, 6, 0, 0))).With(new(14));
        sets.SelectionChanged += (_, _) => { if (!syncing) Load(sets.SelectedItem as ShiftSet); };
        name.TextChanged += (_, _) => { if (!syncing) dirty = true; };
        Load(null);

        static TextBlock Header(string label, double width)
        {
            var heading = Ui.Say(label, 12);
            heading.Width = width;
            return heading;
        }
    }

    internal void Refresh()
    {
        var catalog = workspace.Doc.ShiftSets;
        if (loadRevision != workspace.Editor.LoadRevision)
        {
            loadRevision = workspace.Editor.LoadRevision;
            Load(catalog.FirstOrDefault());
        }
        var current = catalog.Find(set => set.Id == draftId);
        if (!ReferenceEquals(sets.ItemsSource, catalog))
        {
            syncing = true;
            sets.ItemsSource = catalog;
            sets.SelectedItem = current;
            syncing = false;
            if (!dirty && (original != current || draftId == null)) Load(current ?? catalog.FirstOrDefault());
            else if (dirty && current != original) status.Text = "This set changed in the model. Discard the draft to edit the current version.";
        }
        addSet.IsEnabled = fields.IsEnabled = !workspace.Editor.Locked;
        removeSet.IsEnabled = current != null && !workspace.Editor.Locked;
    }

    private void Load(ShiftSet? set, bool create = false)
    {
        syncing = true;
        original = set;
        draftId = set?.Id ?? (create ? NewId() : null);
        sets.SelectedItem = set;
        fields.Visibility = draftId != null ? Visibility.Visible : Visibility.Collapsed;
        removeSet.IsEnabled = set != null && !workspace.Editor.Locked;
        name.Text = set?.Name ?? "";
        rows.Children.Clear();
        draftRows.Clear();
        if (set != null)
            foreach (var member in set.Members) AddRow(member);
        else if (create) AddRow(new(NewId(), "Day", 0, 1440));
        status.Text = "";
        dirty = create;
        syncing = false;
        if (create) name.Focus();
    }

    private void AddRow(ShiftMember? member = null)
    {
        var row = new DraftRow(member?.Id ?? NewId(), Box("Shift name", member?.Name ?? "", 150),
            Box("Start time", member == null ? "" : ShowTime(member.StartMinute), 76),
            Box("End time", member == null ? "" : ShowTime(member.EndMinute), 76), Ui.Say("", 12, Ui.Muted));
        var line = new WrapPanel { Margin = new(0, 3, 0, 0) };
        var remove = Ui.Button("Remove", () => { draftRows.Remove(row); rows.Children.Remove(line); dirty = true; });
        AutomationProperties.SetName(remove, "Remove shift row");
        foreach (UIElement child in new UIElement[] { row.Name, row.Start, row.End, remove, row.Overnight.With(new(6, 4, 0, 0)) }) line.Children.Add(child);
        foreach (var input in new[] { row.Name, row.Start, row.End }) input.TextChanged += (_, _) =>
        {
            if (!syncing) dirty = true;
            ShowOvernight();
        };
        draftRows.Add(row);
        rows.Children.Add(line);
        ShowOvernight();

        void ShowOvernight() => row.Overnight.Text = ParseClock(row.Start.Text, false, out int start) &&
            ParseClock(row.End.Text, true, out int end) && start > end ? "Overnight" : "";
    }

    private void Save()
    {
        if (draftId == null) return;
        if (workspace.Doc.ShiftSets.Find(set => set.Id == draftId) != original)
        {
            status.Text = "This set changed in the model. Discard the draft to edit the current version.";
            return;
        }
        var members = new List<ShiftMember>();
        foreach (var row in draftRows)
        {
            if (!ParseClock(row.Start.Text, false, out int start) || !ParseClock(row.End.Text, true, out int end))
            {
                status.Text = $"Enter valid HH:mm start and end times for shift row {members.Count + 1}.";
                return;
            }
            members.Add(new(row.Id, row.Name.Text, start, end));
        }
        string id = draftId;
        string? error = workspace.Editor.SaveShiftSet(new(id, name.Text, [.. members]));
        if (error != null) { status.Text = error; return; }
        Load(workspace.Doc.ShiftSets.Find(set => set.Id == id));
    }

    private void Delete()
    {
        if (original is not { } set) return;
        string? error = workspace.Editor.RemoveShiftSet(set.Id);
        if (error != null) { status.Text = error; return; }
        Load(workspace.Doc.ShiftSets.FirstOrDefault());
    }

    private static TextBox Box(string label, string text, double width)
    {
        var box = new TextBox { Text = text, Width = width, Margin = new(0, 0, 6, 0) };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static string ShowTime(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    private static bool ParseClock(string text, bool end, out int minute)
    {
        minute = 0;
        text = text.Trim();
        if (end && text == "24:00") { minute = 1440; return true; }
        if (!TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
        minute = time.Hour * 60 + time.Minute;
        return true;
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
}
