using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Arena's spreadsheet view: every element of one type in a table, one row each, with its fields in columns. A typed cell
/// changes the model when Enter is pressed or the cell is left; a list cell changes it when a choice is made. Each change
/// is undone on its own.
internal sealed class SpreadsheetPanel : DockPanel
{
    private sealed record Choice(string Code, string Label) { public override string ToString() => Label; }

    private readonly Workspace workspace;
    private readonly ComboBox types = new() { MinWidth = 230, Padding = new(6, 3, 6, 3) };
    private readonly Button add;
    private readonly TextBlock status = Ui.Say("", 13, Ui.Error);
    private readonly ScrollViewer body = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Ui.White
    };
    private readonly Dictionary<(string Id, string Key), Control> cells = [];
    private ModelDoc? shownDoc;
    private string shownType = "";
    private bool shownLocked, building, pending;
    private (string Id, string Key)? focused;

    /// A row was chosen: the view selects its element, so that its properties show beside the table.
    internal event Action<string>? RowSelected;

    internal SpreadsheetPanel(Workspace workspace)
    {
        this.workspace = workspace;
        Background = Ui.White;
        AutomationProperties.SetName(types, "Element type");
        add = Ui.Button("Add row", AddRow);
        var top = Ui.Row(Ui.Say("Type").With(new(0, 4, 8, 0)), types, add.With(new(10, 0, 0, 0)));
        var head = Ui.Stack(top,
            Ui.Say("One row for each element of the type, as in Arena's spreadsheet view. A grey cell does not apply to that element as it is set up. "
                + "Press Enter or leave a cell to change the model. To delete an element, select its row and choose Remove.", 12, Ui.Muted).With(new(0, 6, 0, 0)),
            status.With(new(0, 4, 0, 0))).With(new(14, 10, 14, 8));
        SetDock(head, Dock.Top);
        Children.Add(head);
        Children.Add(body);
        types.SelectionChanged += (_, _) =>
        {
            if (building) return;
            status.Text = "";
            focused = null;
            Refresh();
        };
        IsVisibleChanged += (_, _) => Refresh();
    }

    /// Rebuilds the table, after the current input, when the model or the chosen type has changed.
    internal void Refresh()
    {
        if (pending) return;
        pending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            pending = false;
            Rebuild();
        });
    }

    private void Rebuild()
    {
        if (!IsVisible) return;
        var doc = workspace.Doc;
        bool locked = workspace.Editor.Locked;
        RefreshTypes(doc);
        string type = (types.SelectedItem as Choice)?.Code ?? "";
        if (ReferenceEquals(doc, shownDoc) && type == shownType && locked == shownLocked) return;
        (shownDoc, shownType, shownLocked) = (doc, type, locked);
        add.IsEnabled = !locked && type != "";
        building = true;
        try
        {
            cells.Clear();
            body.Content = type == "" ? null : Build(new ModuleTable(doc, type, CultureInfo.CurrentCulture), doc, locked);
        }
        finally { building = false; }
        if (focused is { } at && cells.TryGetValue(at, out var cell)) cell.Focus();
    }

    /// Every type that can have rows, with the number of elements of each.
    private void RefreshTypes(ModelDoc doc)
    {
        var counts = doc.Elements.CountBy(e => e.Type).ToDictionary();
        Choice[] list = [.. ModuleTable.Types.Select(t => new Choice(t.Key, counts.GetValueOrDefault(t.Key) is var n and > 0 ? $"{t.Name} ({n})" : t.Name))];
        if (types.ItemsSource is Choice[] old && old.SequenceEqual(list)) return;
        string current = (types.SelectedItem as Choice)?.Code ?? doc.Elements.FirstOrDefault()?.Type ?? ElementTypes.Create;
        building = true;
        try
        {
            types.ItemsSource = list;
            types.SelectedItem = list.FirstOrDefault(c => c.Code == current) ?? list.FirstOrDefault();
        }
        finally { building = false; }
    }

    private Grid Build(ModuleTable table, ModelDoc doc, bool locked)
    {
        var grid = new Grid { Margin = new(14, 0, 14, 14) };
        int columns = table.Columns.Count + 1;
        for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Place(grid, Header("Name", null), 0, 0);
        for (int c = 0; c < table.Columns.Count; c++)
            Place(grid, Header(table.Columns[c].Header, table.Columns[c].Field.Arena), 0, c + 1);
        if (table.Rows.Count == 0)
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var none = Ui.Say($"There is no {ElementTypes.Get(table.Type).Name} in the model. Add a row to place one on the canvas.", 13, Ui.Muted).With(new(2, 6, 0, 0));
            Grid.SetColumnSpan(none, columns);
            Place(grid, none, 1, 0);
            return grid;
        }
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            var e = doc.Find(row.Id)!;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Place(grid, TextCell(row.Id, ModuleTable.NameKey, row.Name, false, locked, "Name"), r + 1, 0);
            for (int c = 0; c < table.Columns.Count; c++)
            {
                var column = table.Columns[c];
                var cell = row.Cells[c];
                FrameworkElement control = !cell.Applies ? Blank()
                    : column.Editing == ModuleTable.Editing.List ? ListCell(row.Id, column, doc, e, locked)
                    : column.Editing == ModuleTable.Editing.Panel ? Fixed(cell.Text)
                    : TextCell(row.Id, column.Field.Key, cell.Text, column.Field.Kind == FieldKind.Script && ModuleTable.TakesLines(column.Field), locked, column.Header);
                Place(grid, control, r + 1, c + 1);
            }
        }
        return grid;
    }

    private static void Place(Grid grid, UIElement child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private static TextBlock Header(string text, string? arena)
    {
        var header = Ui.Say(text, 12, Ui.Muted, bold: true);
        (header.MaxWidth, header.Margin, header.VerticalAlignment) = (200, new(2, 0, 8, 5), VerticalAlignment.Bottom);
        if (arena != null) header.ToolTip = $"In Arena: {arena}";
        return header;
    }

    /// A field that does not apply to this element as it is set up.
    private static Border Blank() => new() { Background = Ui.Face, MinWidth = 90, MinHeight = 28, Margin = new(0, 0, 4, 4), ToolTip = "Does not apply, given the element's other choices." };

    /// A value chosen in the properties panel, such as a saved distribution.
    private static TextBlock Fixed(string text)
    {
        var shown = Ui.Say(text, 13, Ui.Muted);
        (shown.MaxWidth, shown.Margin, shown.ToolTip) = (220, new(4, 4, 8, 4), "Choose this in the properties panel.");
        return shown;
    }

    private TextBox TextCell(string id, string key, string text, bool lines, bool locked, string label)
    {
        var box = new TextBox
        {
            Text = text, MinWidth = 90, MaxWidth = 320, Padding = new(5, 3, 5, 3), Margin = new(0, 0, 4, 4), IsReadOnly = locked, AcceptsReturn = lines,
            TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Top, IsUndoEnabled = false
        };
        if (lines) box.MinHeight = 48;
        AutomationProperties.SetName(box, label);
        cells[(id, key)] = box;
        box.GotKeyboardFocus += (_, _) => Chosen(id, key);
        box.LostKeyboardFocus += (_, _) => Commit(id, key, box.Text, text);
        box.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && !lines)
            {
                args.Handled = true;
                Commit(id, key, box.Text, text);
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                box.Text = text;
            }
        };
        return box;
    }

    private ComboBox ListCell(string id, ModuleTable.Column column, ModelDoc doc, Element e, bool locked)
    {
        string key = column.Field.Key, current = e[key].Text;
        Choice[] choices = [.. ModuleTable.Choices(doc, column.Field).Select(o => new Choice(o.Code, o.Label))];
        if (!choices.Any(c => c.Code == current)) choices = [new(current, current == "" ? "Choose" : "Unavailable selection"), .. choices];
        var combo = new ComboBox
        {
            ItemsSource = choices, SelectedItem = choices.First(c => c.Code == current), MinWidth = 110, MaxWidth = 260, Padding = new(6, 3, 6, 3),
            Margin = new(0, 0, 4, 4), IsEnabled = !locked, VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetName(combo, column.Header);
        cells[(id, key)] = combo;
        combo.GotKeyboardFocus += (_, _) => Chosen(id, key);
        combo.SelectionChanged += (_, _) =>
        {
            if (building || combo.SelectedItem is not Choice c || c.Code == current) return;
            status.Text = ModuleTable.Choose(workspace.Editor, id, key, c.Code) ?? "";
        };
        return combo;
    }

    private void Chosen(string id, string key)
    {
        if (building) return;
        focused = (id, key);
        RowSelected?.Invoke(id);
    }

    private void Commit(string id, string key, string text, string was)
    {
        if (building || text == was) return;
        status.Text = ModuleTable.Apply(workspace.Editor, id, key, text, CultureInfo.CurrentCulture) ?? "";
    }

    private void AddRow()
    {
        if (types.SelectedItem is not Choice c) return;
        if (ModuleTable.AddRow(workspace.Editor, c.Code) is { } id)
        {
            focused = (id, ModuleTable.NameKey);
            RowSelected?.Invoke(id);
        }
    }
}
