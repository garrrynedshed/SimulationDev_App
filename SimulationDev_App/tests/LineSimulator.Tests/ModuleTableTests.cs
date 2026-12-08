using System.Globalization;
using LineSimulator.Model;
using static LineSimulator.Tests.AdvancedTransferTests;

namespace LineSimulator.Tests;

/// Arena's spreadsheet view: the elements of one type in a table, one row each, read and changed a cell at a time.
internal static class ModuleTableTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    /// The field that names a saved distribution.
    private static readonly string Distribution = ElementTypes.Get(ElementTypes.Process).Fields.First(f => f.Kind == FieldKind.Distribution).Key;

    internal static void Run()
    {
        Check.Title("Spreadsheet view: one row for each element of a type");
        Table();
        Typing();
        Lists();
        EveryType();
    }

    private static int Column(ModuleTable table, string key) => table.Columns.ToList().FindIndex(c => c.Field.Key == key);
    private static ModuleTable.Cell Cell(ModuleTable table, string id, string key) =>
        table.Rows.First(r => r.Id == id).Cells[Column(table, key)];

    private static void Table()
    {
        var b = new ModelTests.Builder();
        string lathe = b.Add(ElementTypes.Resource, "Lathe");
        b.Add(ElementTypes.Resource, "Mill");
        string turn = b.Add(ElementTypes.Process, "Turn", ("work", 5, "min"));
        b.Editor.SetValue(turn, "resource", Value.Choice(lathe));
        string drill = b.Add(ElementTypes.Process, "Drill", ("resourceMode", "cyclic", ""));
        var table = new ModuleTable(b.Editor.Doc, ElementTypes.Process, Invariant);

        Check.That("There is a row for each Process, in the order they were added, and a column for each of its fields",
            table.Rows.Select(r => r.Name).SequenceEqual(["Turn", "Drill"]) && table.Columns.Count == ElementTypes.Get(ElementTypes.Process).Fields.Length
            && table.Rows.All(r => r.Cells.Count == table.Columns.Count), string.Join(", ", table.Rows.Select(r => r.Name)));
        string shown = $"{Cell(table, turn, "resourceMode").Text}; {Cell(table, turn, "resource").Text}; {Cell(table, turn, "work").Text}";
        Check.That("A cell shows a choice by its label, a resource by its name, and a time with its unit", shown == "One resource; Lathe; 5 min", shown);
        Check.That("A field that does not apply, given the element's other choices, has a blank cell: a Process that uses a set of resources has no single resource",
            Cell(table, drill, "resource") is { Applies: false, Text: "" } && Cell(table, drill, "resourceMembers").Applies
            && !Cell(table, turn, "resourceMembers").Applies);
        Check.That("Lists are chosen from; a saved distribution is chosen in the properties panel; times and formulas are typed",
            table.Columns[Column(table, "resourceMode")].Editing == ModuleTable.Editing.List
            && table.Columns[Column(table, "resource")].Editing == ModuleTable.Editing.List
            && table.Columns[Column(table, Distribution)].Editing == ModuleTable.Editing.Panel
            && table.Columns[Column(table, "work")].Editing == ModuleTable.Editing.Text
            && table.Columns[Column(table, "priority")].Editing == ModuleTable.Editing.Text);
        var decide = new ModuleTable(b.Editor.Doc, ElementTypes.Decide, Invariant);
        Check.That("A heading carries the field's unit, and a type with no elements has no rows",
            decide.Columns[Column(decide, "yes")].Header == "Parts that go to Yes (%)" && table.Columns[Column(table, "work")].Header == "Work takes"
            && decide.Rows.Count == 0, decide.Columns[Column(decide, "yes")].Header);
        Check.That("Every type that stands on the canvas has a table; a breakdown, dropped onto a station, does not",
            ModuleTable.Types.Any(t => t.Key == ElementTypes.Set) && ModuleTable.Types.Any(t => t.Key == ElementTypes.Resource)
            && !ModuleTable.Types.Any(t => t.Key is ElementTypes.Breakdown or ElementTypes.Changeover));
    }

    private static void Typing()
    {
        var b = new ModelTests.Builder();
        string lathe = b.Add(ElementTypes.Resource, "Lathe"), mill = b.Add(ElementTypes.Resource, "Mill");
        string turn = b.Add(ElementTypes.Process, "Turn", ("work", 5, "min"));
        b.Editor.SetValue(turn, "resource", Value.Choice(lathe));
        var editor = b.Editor;
        Value Work() => editor.Doc.Find(turn)!["work"];
        string? Type(string key, string text) => ModuleTable.Apply(editor, turn, key, text, Invariant);

        var typed = new[] { Type("work", "10 min"), Type("work", "2h"), Type("work", "90 s") };
        Check.That("A time typed with a unit takes that unit: 10 min, 2h, 90 s", typed.All(t => t == null) && Work() == new Value(90, "", "s"), $"{Work()}");
        Check.That("A time typed without a unit keeps the unit it had", Type("work", "30") == null && Work() == new Value(30, "", "s"), $"{Work()}");
        editor.Undo();
        var undone = Work();
        editor.Undo();
        Check.That("Each change to a cell is its own Undo step, even in the same cell", undone == new Value(90, "", "s") && Work() == new Value(2, "", "h"),
            $"{undone}, then {Work()}");
        editor.Redo();
        editor.Redo();
        Check.That("The table shows the change", Cell(new ModuleTable(editor.Doc, ElementTypes.Process, Invariant), turn, "work").Text == "30 s",
            Cell(new ModuleTable(editor.Doc, ElementTypes.Process, Invariant), turn, "work").Text);
        Check.That("A number in the user's own format is read as in the properties panel: 1,5 min in German is 1.5 minutes, and shows as 1,5 min",
            ModuleTable.Apply(editor, turn, "work", "1,5 min", new CultureInfo("de-DE")) == null && Work() == new Value(1.5, "", "min")
            && Cell(new ModuleTable(editor.Doc, ElementTypes.Process, new CultureInfo("de-DE")), turn, "work").Text == "1,5 min", $"{Work()}");
        Check.That("What is not a number is kept as typed, and the checks say what is wrong, as in the properties panel",
            Type("work", "12 hours") == null && Work() == new Value(null, "12 hours", "min") && Fault(editor.Doc, turn, "work") != null,
            $"{Work()}; {Fault(editor.Doc, turn, "work") ?? "no fault"}");

        Check.That("A choice can be typed by its label or by its code, in any case",
            Type("workVaries", "random") == null && editor.Doc.Find(turn)!.Choice("workVaries") == "random"
            && Type("workVaries", "FORMULA (seconds)") == null && editor.Doc.Find(turn)!.Choice("workVaries") == "formula",
            editor.Doc.Find(turn)!.Choice("workVaries"));
        Check.That("A formula time is kept as text, in seconds, and shown as typed",
            Type("work", " TRIA(5, 8, 12) ") == null && Work() == new Value(null, "TRIA(5, 8, 12)", "s")
            && Cell(new ModuleTable(editor.Doc, ElementTypes.Process, Invariant), turn, "work").Text == "TRIA(5, 8, 12)", $"{Work()}");
        Check.That("A resource is typed by its name, in any case", Type("resource", "mill") == null && editor.Doc.Find(turn)!.Choice("resource") == mill);
        Check.That("A name that is not on the list is refused, and the cell says what it can be",
            Type("resource", "Drill press") == "Choose one of: Lathe, Mill." && editor.Doc.Find(turn)!.Choice("resource") == mill
            && Type("workVaries", "sometimes")?.StartsWith("Choose one of: The same for every part, ") == true, Type("resource", "Drill press") ?? "taken");
        Check.That("A field that does not apply to the element as it is set up is refused",
            Type("resourceMembers", "R1") == "\"Ordered Resource IDs (one per line)\" does not apply to Turn as it is set up.", Type("resourceMembers", "R1") ?? "taken");
        Check.That("A saved distribution is chosen in the properties panel",
            Type("workVaries", "Saved distribution") == null && Type(Distribution, "Lathe times") == "Choose a saved distribution in the properties panel.",
            Type(Distribution, "Lathe times") ?? "taken");
        Check.That("The first column renames the element, without spaces at the ends",
            Type(ModuleTable.NameKey, "  Turning ") == null && editor.Doc.Find(turn)!.Name == "Turning");
        Check.That("A whole number is typed in its column", ModuleTable.Apply(editor, lathe, "count", "3", Invariant) == null
            && editor.Doc.Find(lathe)!["count"].Number == 3, $"{editor.Doc.Find(lathe)!["count"]}");

        string cells = b.Add(ElementTypes.Set, "Cells");
        Check.That("A list of members keeps one per line",
            ModuleTable.Apply(editor, cells, SetBlock.Members, "Cell A\r\nCell B\r\n", Invariant) == null
            && editor.Doc.Find(cells)!.Choice(SetBlock.Members) == "Cell A\nCell B", editor.Doc.Find(cells)!.Choice(SetBlock.Members).Replace("\n", " | "));
        // Parts arrive by a specified distribution, which holds a number here, as a constant gap.
        string parts = Parts(b, 1);
        editor.SetValue(parts, "interval", new(30.5, "", "s"));
        string gap = Cell(new ModuleTable(editor.Doc, ElementTypes.Create, new CultureInfo("de-DE")), parts, "interval").Text;
        Check.That("A formula is shown with a decimal point whatever the culture, as in the properties panel", gap == "30.5", gap);

        var before = editor.Doc;
        editor.Locked = true;
        string[] refused = [ModuleTable.Apply(editor, turn, "work", "1", Invariant) ?? "", ModuleTable.Choose(editor, turn, "workVaries", "random") ?? ""];
        bool added = ModuleTable.AddRow(editor, ElementTypes.Process) != null;
        editor.Locked = false;
        Check.That("While a run goes on, the table changes nothing", refused.All(r => r == "Stop the run before changing the model.") && !added
            && ReferenceEquals(editor.Doc, before), string.Join("; ", refused));
        Check.That("A row whose element has gone says so", ModuleTable.Apply(editor, "gone", "work", "1", Invariant) == "That element is no longer in the model.");
    }

    private static void Lists()
    {
        var b = new ModelTests.Builder();
        string lathe = b.Add(ElementTypes.Resource, "Lathe");
        string turn = b.Add(ElementTypes.Process, "Turn");
        b.Add(ElementTypes.Station, "Wash");
        var editor = b.Editor;
        var resource = ElementTypes.Get(ElementTypes.Process).Fields.First(f => f.Key == "resource");
        Check.That("A list of resources offers each Resource by its name, and nothing else",
            ModuleTable.Choices(editor.Doc, resource).Select(o => (o.Code, o.Label)).SequenceEqual([(lathe, "Lathe")]),
            string.Join(", ", ModuleTable.Choices(editor.Doc, resource).Select(o => o.Label)));
        Check.That("Choosing from a list changes the model", ModuleTable.Choose(editor, turn, "resource", lathe) == null
            && editor.Doc.Find(turn)!.Choice("resource") == lathe);
        Check.That("A choice that is no longer on the list is refused", ModuleTable.Choose(editor, turn, "resource", "R99") == "That choice is no longer available.");
        Check.That("A typed field has no list", ModuleTable.Choose(editor, turn, "work", "5") == "Turn has no list to choose from here.");
        ModuleTable.Choose(editor, turn, "workVaries", "random");
        ModuleTable.Choose(editor, turn, "workVaries", "formula");
        editor.Undo();
        Check.That("Each choice is its own Undo step", editor.Doc.Find(turn)!.Choice("workVaries") == "random", editor.Doc.Find(turn)!.Choice("workVaries"));

        var others = editor.Doc.Elements;
        string? id = ModuleTable.AddRow(editor, ElementTypes.Process);
        var row = id == null ? null : editor.Doc.Find(id);
        Check.That("Adding a row places a new element of the type on the canvas, below the others",
            row is { Type: ElementTypes.Process } && row.X == others.Min(e => e.X) && row.Y == others.Max(e => e.Y) + 120
            && new ModuleTable(editor.Doc, ElementTypes.Process, Invariant).Rows.Count == 2, row == null ? "none" : $"{row.X}, {row.Y}");
    }

    private static void EveryType()
    {
        // One of each type, as it is when first placed.
        var editor = new Editor();
        foreach (var t in ModuleTable.Types) editor.Add(t.Key, 150 * editor.Doc.Elements.Count, 60);
        var problems = new List<string>();
        int cells = 0;
        foreach (var t in ModuleTable.Types)
        {
            ModuleTable table;
            try { table = new ModuleTable(editor.Doc, t.Key, Invariant); }
            catch (Exception ex)
            {
                problems.Add($"{t.Name}: {ex.Message}");
                continue;
            }
            if (table.Rows.Count != 1 || table.Rows[0].Cells.Count != table.Columns.Count) problems.Add($"{t.Name}: {table.Rows.Count} rows");
            foreach (var row in table.Rows)
            {
                var e = editor.Doc.Find(row.Id)!;
                var typed = new List<(string Key, string Text)> { (ModuleTable.NameKey, row.Name) };
                for (int c = 0; c < table.Columns.Count; c++)
                {
                    var (field, cell) = (table.Columns[c].Field, row.Cells[c]);
                    bool listed = field.Kind == FieldKind.Choice && field.Options.Any(o => o.Code == e[field.Key].Text);
                    if (cell.Applies && (table.Columns[c].Editing == ModuleTable.Editing.Text || listed)) typed.Add((field.Key, cell.Text));
                }
                foreach (var (key, text) in typed)
                {
                    var before = editor.Doc;
                    cells++;
                    if (ModuleTable.Apply(editor, row.Id, key, text, Invariant) is { } said) problems.Add($"{t.Name} {key}: {said}");
                    else if (!ReferenceEquals(editor.Doc, before)) problems.Add($"{t.Name} {key}: \"{text}\" changed {before.Find(row.Id)![key]} to {editor.Doc.Find(row.Id)![key]}");
                }
            }
        }
        Check.That($"Every type has a table, and typing back what each of its {cells} cells shows, as first placed, changes nothing",
            problems.Count == 0 && cells > 100, string.Join("; ", problems));
    }
}
