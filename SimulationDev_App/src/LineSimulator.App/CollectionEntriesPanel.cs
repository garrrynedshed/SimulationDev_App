using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Edits the entries of a Data collection block, one for each CSV column. The block's columns text is the only copy.
/// The properties panel keeps one of these while the block stays selected, so the choices in it last.
internal sealed class CollectionEntriesPanel : StackPanel
{
    private sealed record Choice(string Text, string Label, bool Mine) { public override string ToString() => Label; }

    private readonly Workspace workspace;
    private readonly Action<Action> keepPanel;
    private readonly string id;
    private readonly long model;
    private readonly ListBox entries = new() { MaxHeight = 140 }, names = new() { Height = 140 };
    private readonly TextBox value, heading, unit, decimals, search = new() { Padding = new(5, 3, 5, 3), IsUndoEnabled = false };
    private readonly ComboBox show = new() { ItemsSource = new[] { "All names", "My names", "Built-in names" }, SelectedIndex = 0, Padding = new(6, 3, 6, 3) };
    private readonly Button up, down, remove, add, formula, insert;
    private readonly TextBlock empty = Ui.Say("No entries yet. The file has Repeat, Time (s) and Part.", 12, Ui.Muted), message = Ui.Say("", 13, bold: true),
        noBars = Ui.Say("| separates the saved fields, so it can only be used inside quotes in Value.", 12, Ui.Error), noNames = Ui.Say("", 12, Ui.Muted);
    private readonly StackPanel details = new();

    private IReadOnlyList<Fault> faults = [];
    private ModelDoc? named;
    private Choice[]? choices = []; // null while the definitions have an error
    private (string, string, string, bool)[] listed = [];
    private (string Columns, int Entry) loaded = ("", -1);
    private int selected = -1;
    private bool updating;

    /// <param name="keepPanel">Makes a change without rebuilding the properties panel, so that the focus stays.</param>
    public CollectionEntriesPanel(Workspace workspace, string id, Action<Action> keepPanel)
    {
        (this.workspace, this.id, this.keepPanel, model) = (workspace, id, keepPanel, workspace.Editor.LoadRevision);
        value = Box("Value", "A name from the list, or a formula. ResourceUtilization(\"Staff\") gives percent busy since warm-up, and "
            + "ResourceUtilization(\"Staff\", 18) gives it for 18:00 to 19:00. With no staffed time, the CSV value is blank.", (e, t) => e with { Value = t });
        value.TextWrapping = TextWrapping.Wrap;
        heading = Box("Heading", "Leave blank to use the value as the heading.", (e, t) => e with { Heading = t });
        unit = Box("Unit", "Added to the heading in brackets.", (e, t) => e with { Unit = t });
        decimals = Box("Decimals", "0 to 15. Leave blank to keep all digits.", (e, t) => e with { Decimals = t });
        up = Small("Up", () => Move(-1));
        down = Small("Down", () => Move(1));
        remove = Small("Remove", Remove);
        add = Small("Add entry", AddName);
        formula = Small("Add formula", () => { Append(new("")); value.Focus(); });
        insert = Small("Insert in value", Insert);

        Children.Add(Ui.Say("Entries, one CSV column each").With(new(0, 8, 0, 2)));
        Children.Add(empty);
        Children.Add(entries);
        Children.Add(message);
        Children.Add(Buttons(up, down, remove));
        details.Children.Add(Labelled("Value", value));
        details.Children.Add(Labelled("Heading", heading));
        var last = new Grid();
        foreach (var width in new GridLength[] { new(1, GridUnitType.Star), new(46) }) last.ColumnDefinitions.Add(new() { Width = width });
        var places = Ui.Say("Decimals").With(new(8, 3, 6, 0));
        var left = new DockPanel();
        DockPanel.SetDock(places, Dock.Right);
        left.Children.Add(places);
        left.Children.Add(unit);
        Grid.SetColumn(decimals, 1);
        last.Children.Add(left);
        last.Children.Add(decimals);
        details.Children.Add(Labelled("Unit", last));
        details.Children.Add(noBars);
        details.Children.Add(Ui.Say("List times are in seconds. If your formula changes the unit, change it here too.", 12, Ui.Muted).With(new(0, 4, 0, 0)));
        Children.Add(details);
        Children.Add(Ui.Say("Add an entry", bold: true).With(new(0, 10, 0, 0)));
        Children.Add(Labelled("Show", show));
        Children.Add(Labelled("Search", search));
        Children.Add(names.With(new(0, 4, 0, 0)));
        Children.Add(noNames);
        Children.Add(Buttons(add, formula, insert));
        noBars.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(entries, "Entries, one CSV column each");
        AutomationProperties.SetName(names, "Names");
        AutomationProperties.SetName(show, "Show");
        AutomationProperties.SetName(search, "Search names");
        ScrollViewer.SetHorizontalScrollBarVisibility(entries, ScrollBarVisibility.Disabled);

        entries.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            workspace.Editor.EndMerge();
            selected = entries.SelectedIndex;
            Update();
        };
        names.SelectionChanged += (_, _) => { if (!updating) Enable(); };
        names.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(names, (DependencyObject)e.OriginalSource) != null) AddName();
        };
        names.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddName(); } };
        // The selection stays plain to see while a box below has the focus.
        var bold = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true, Setters = { new Setter(Control.FontWeightProperty, FontWeights.SemiBold) } };
        foreach (var list in new[] { entries, names })
        {
            list.ItemContainerStyle = new(typeof(ListBoxItem), (Style)FindResource(typeof(ListBoxItem))) { Triggers = { bold } };
            list.GotKeyboardFocus += (_, e) =>
            {
                // The arrow keys start from the item that has the focus.
                if (e.NewFocus == list && list.SelectedIndex >= 0 && list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is UIElement item) item.Focus();
            };
        }
        show.SelectionChanged += (_, _) => Filter(highlight: true);
        search.TextChanged += (_, _) => Filter(highlight: true);
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Down or Key.Escape)) return;
            e.Handled = true;
            if (e.Key == Key.Down)
            {
                if (names.SelectedIndex < 0 && names.HasItems) names.SelectedIndex = 0;
                names.UpdateLayout();
                names.Focus();
            }
            else if (e.Key == Key.Escape) search.Clear();
            else if (names.SelectedItem != null) { AddName(); search.Clear(); }
        };
    }

    public bool IsFor(string block) => block == id && model == workspace.Editor.LoadRevision;

    /// The controls under the names the properties panel finds them by.
    public IEnumerable<(string Key, Control Input)> Inputs =>
    [
        ("columns", entries), ("columns value", value), ("columns heading", heading), ("columns unit", unit), ("columns decimals", decimals),
        ("columns up", up), ("columns down", down), ("columns remove", remove), ("columns show", show), ("columns search", search),
        ("columns names", names), ("columns add", add), ("columns formula", formula), ("columns insert", insert)
    ];

    public void SelectFirstWrong()
    {
        if (faults.Count > 0) entries.SelectedIndex = faults[0].Entry - 1;
    }

    public void ShowFaults(IEnumerable<Fault> wrong)
    {
        faults = [.. wrong];
        Update();
    }

    // ---------------------------------------------------------------- showing
    private string Columns => workspace.Doc.Find(id)?.Choice("columns") ?? "";

    /// Shows the saved entries. A box being typed in keeps its text, which can differ from the saved text by a space or a closing quote.
    private void Update()
    {
        string columns = Columns;
        var all = CollectionEntry.Lines(columns).Select(CollectionEntry.Read).ToArray();
        selected = Math.Min(selected, all.Length - 1);
        updating = true;
        var items = all.Select((e, i) =>
        {
            var fault = faults.FirstOrDefault(f => f.Entry == i + 1);
            string shown = e.Heading != "" ? e.Heading : e.Value;
            return ($"{(fault != null ? "! " : "")}{i + 1}. {shown}{(e.Unit != "" ? $" ({e.Unit})" : "")}", e.Value,
                $"Entry {i + 1}, {(shown != "" ? shown : "empty")}{(fault != null ? ", wrong" : "")}", fault is { Missing: false });
        }).ToArray();
        if (!items.SequenceEqual(listed))
        {
            bool focused = entries.IsKeyboardFocusWithin;
            listed = items;
            entries.ItemsSource = items.Select(i =>
            {
                var text = Ui.Say(i.Item1, color: i.Item4 ? Ui.Error : null);
                text.ClearValue(TextBlock.FontWeightProperty);
                (text.TextWrapping, text.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
                var item = new ListBoxItem { Content = text, ToolTip = i.Value == "" ? null : i.Value };
                AutomationProperties.SetName(item, i.Item3);
                return item;
            }).ToArray();
            entries.SelectedIndex = selected;
            entries.UpdateLayout();
            if (focused) entries.Focus();
        }
        if (entries.SelectedIndex != selected) entries.SelectedIndex = selected;
        if (loaded != (columns, selected))
        {
            if (selected >= 0)
            {
                entries.ScrollIntoView(entries.SelectedItem);
                (value.Text, heading.Text, unit.Text, decimals.Text) = (all[selected].Value, all[selected].Heading, all[selected].Unit, all[selected].Decimals);
                value.SelectAll();
            }
            noBars.Visibility = Visibility.Collapsed;
            loaded = (columns, selected);
        }
        updating = false;
        var problem = faults.FirstOrDefault(f => f.Entry == selected + 1) ?? faults.FirstOrDefault();
        (message.Text, message.Foreground) = (problem?.Fix ?? "", problem is { Missing: false } ? Ui.Error : Ui.Ink);
        Show(message, problem != null);
        Show(empty, all.Length == 0);
        Show(entries, all.Length > 0);
        Show(details, selected >= 0);
        if (named != workspace.Doc) ReadNames();
        else Enable();
    }

    private void ReadNames()
    {
        var doc = named = workspace.Doc;
        try
        {
            var (mine, builtIn) = CollectionEntry.Names(doc);
            choices = [.. mine.Select(n => new Choice(n, n, true)), .. builtIn.Select(n => new Choice(n, Label(n), false))];
        }
        catch (FormatException) { choices = null; }
        Filter();

        // A block whose name has a space is read by its ID, so its name is shown too.
        string Label(string name) => Regex.Match(name, @"^(?:STATE\()?(e[0-9]+)[.)]") is { Success: true } m && doc.Find(m.Groups[1].Value) is { } block
            ? $"{name} ({block.DisplayName})" : name;
    }

    /// <param name="highlight">Highlights the best match. With nothing to search for, nothing is highlighted, so that a second Enter adds nothing.</param>
    private void Filter(bool highlight = false)
    {
        string text = search.Text.Trim();
        var group = choices?.Where(n => show.SelectedIndex == 0 || n.Mine == (show.SelectedIndex == 1)).ToArray() ?? [];
        var found = group.Where(n => n.Label.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!found.SequenceEqual(names.Items.Cast<Choice>()))
        {
            updating = true;
            var before = names.SelectedItem;
            names.ItemsSource = found;
            names.SelectedItem = before;
            updating = false;
        }
        if (highlight) names.SelectedItem = text == "" ? null
            : found.FirstOrDefault(n => n.Text.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? found.FirstOrDefault();
        if (names.SelectedItem != null) names.ScrollIntoView(names.SelectedItem);
        noNames.Text = choices == null ? "Fix the variables and formulas to list names."
            : group.Length == 0 ? "None yet. Add variables in Variables and Formulas, or attributes in Run settings."
            : "No names match.";
        Show(noNames, found.Length == 0);
        Show(names, found.Length > 0);
        Enable();
    }

    private void Enable()
    {
        bool chosen = names.SelectedItem != null;
        (up.IsEnabled, down.IsEnabled, remove.IsEnabled) = (selected > 0, selected >= 0 && selected < listed.Length - 1, selected >= 0);
        (add.IsEnabled, insert.IsEnabled) = (chosen, chosen && selected >= 0);
    }

    // ---------------------------------------------------------------- changing
    /// Changes the saved lines and leaves the others as they were written. Blank lines are not entries.
    private void Change(Action<List<string>> change, int select, bool typing = false)
    {
        var lines = Columns.Replace("\r\n", "\n").Split('\n').Where(line => line.Trim() != "").ToList();
        change(lines);
        string columns = string.Join("\n", lines);
        selected = select;
        if (typing) loaded = (columns, select);
        else workspace.Editor.EndMerge();
        keepPanel(() => workspace.Editor.SetValue(id, "columns", LineSimulator.Model.Value.Choice(columns)));
        if (!typing) workspace.Editor.EndMerge();
        Update();
    }

    private void Append(CollectionEntry entry) => Change(lines => lines.Add(entry.Write()), listed.Length);
    private void AddName()
    {
        if (names.SelectedItem is Choice name) Append(new(name.Text, Unit: UnitOf(name.Text)));
    }

    private void Insert()
    {
        if (names.SelectedItem is not Choice name || selected < 0) return;
        bool whole = value.SelectionLength == value.Text.Length;
        int caret = value.SelectionStart + name.Text.Length;
        string text = value.Text.Remove(value.SelectionStart, value.SelectionLength).Insert(value.SelectionStart, name.Text);
        Change(lines =>
        {
            var entry = CollectionEntry.Read(lines[selected]) with { Value = CollectionEntry.CleanValue(text) };
            lines[selected] = (whole ? entry with { Unit = UnitOf(name.Text) } : entry).Write();
        }, selected);
        value.Select(Math.Min(caret, value.Text.Length), 0);
        value.Focus();
    }

    private void Move(int by)
    {
        Change(lines => (lines[selected], lines[selected + by]) = (lines[selected + by], lines[selected]), selected + by);
        if (!(by < 0 ? up : down).IsEnabled) entries.Focus();
    }
    private void Remove()
    {
        Change(lines => lines.RemoveAt(selected), Math.Min(selected, listed.Length - 2));
        if (!remove.IsEnabled) entries.Focus();
    }

    private static string UnitOf(string name) => name.StartsWith("ResourceUtilization(", StringComparison.Ordinal) ? "%"
        : name is "TimeNow" or "TNOW" or "TFIN" or "LineEntry" or "ElapsedInLine" or "WaitingTime" or "WorkingTime" or "BlockedTime"
            or "Entity.CreateTime" or "Entity.WaitTime" ? "s" : "";

    // ---------------------------------------------------------------- parts
    private TextBox Box(string label, string tip, Func<CollectionEntry, string, CollectionEntry> set)
    {
        var box = new TextBox { MaxLength = 32000, Padding = new(5, 3, 5, 3), IsUndoEnabled = false, ToolTip = tip };
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetHelpText(box, tip);
        Func<string, string> clean = label == "Value" ? CollectionEntry.CleanValue : text => text.Replace("|", "");
        box.TextChanged += (_, _) =>
        {
            if (updating || selected < 0) return;
            string text = clean(box.Text);
            Show(noBars, text != box.Text);
            if (text != box.Text)
            {
                int caret = clean(box.Text[..box.CaretIndex]).Length;
                updating = true;
                box.Text = text;
                box.CaretIndex = Math.Min(caret, text.Length);
                updating = false;
            }
            Change(lines => lines[selected] = set(CollectionEntry.Read(lines[selected]), text).Write(), selected, typing: true);
        };
        box.LostKeyboardFocus += (_, _) => workspace.Editor.EndMerge();
        return box;
    }
    private static Button Small(string text, Action click)
    {
        var button = Ui.Button(text, click).With(new(0, 4, 6, 0));
        button.Padding = new(8, 2, 8, 3);
        return button;
    }
    private static WrapPanel Buttons(params Button[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var b in buttons) panel.Children.Add(b);
        return panel;
    }
    private static DockPanel Labelled(string label, UIElement input)
    {
        var row = new DockPanel { Margin = new(0, 4, 0, 0) };
        var text = Ui.Say(label).With(new(0, 3, 0, 0));
        text.Width = 58;
        row.Children.Add(text);
        row.Children.Add(input);
        return row;
    }
    private static void Show(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
}
