using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

/// Several entries in one Data collection block: the student's worked case, random formulas, and the entry list in the real window.
internal static class EntriesCheck
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    /// Create (every 60 s) > Assign > Process Press (95 s, one Staff) > Data collection > Dispose, for 0.1 h.
    private static (Editor Editor, string Block, string Process) Line(string entries)
    {
        var editor = new Editor();
        string Add(string type, string name, params (string Key, Value Value)[] values)
        {
            string id = editor.Add(type, 0, 0)!;
            editor.Rename(id, name);
            foreach (var (key, value) in values) editor.SetValue(id, key, value);
            return id;
        }
        string staff = Add("resource", "Staff", ("count", new(1)));
        string[] line =
        [
            Add("create", "In", ("arrivals", Value.Choice("distribution")), ("firstArrival", Value.Choice("interval")), ("interval", new(60, "", "s"))),
            Add("assign", "Weigh", ("lines", Value.Choice("Made = Made + 1\nWeight = 2.5 + 0.5 * Made"))),
            Add("process", "Press", ("resource", Value.Choice(staff)), ("work", new(95, "", "s"))),
            Add("collection", "Results", ("csvFile", Value.Choice("entries.csv")), ("csvStyle", Value.Choice("standard")), ("columns", Value.Choice(entries))),
            Add("dispose", "Out")
        ];
        for (int i = 0; i < line.Length - 1; i++) editor.Connect(line[i], 0, line[i + 1]);
        editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Made number = 0\nattribute Weight number"));
        editor.SetValue(Editor.SettingsId, "hours", new(0.1));
        editor.SetValue(Editor.SettingsId, "warmup", new(0));
        editor.SetValue(Editor.SettingsId, "repeats", new(1));
        return (editor, line[3], line[2]);
    }

    private const string Worked = "Made | Parts made\nWeight | Weight | kg | 2\nWaitingTime | Waited | s | 0\nPartsInLine | In line";
    private static readonly string[] WorkedCsv =
    [
        "Repeat,Time (s),Part,Parts made,Weight (kg),Waited (s),In line",
        "1,155,1,2,3.00,0,2", "1,250,2,4,3.50,35,3", "1,345,3,5,4.00,70,3"
    ];

    private static async Task<(string[] Rows, RunResult Result)> Run(ModelDoc doc, string directory)
    {
        var problems = Checker.Check(doc, directory);
        Require(problems.Count == 0, string.Join("\n", problems.SelectMany(p => p.Faults)));
        var result = await new WorkerClient(Path.Combine(AppContext.BaseDirectory, "LineSimulator.Worker.exe")).RunAsync(doc, _ => { }, default, directory);
        Require(result.CsvErrors.Count == 0, string.Join("\n", result.CsvErrors.Values));
        return (File.ReadAllLines(Path.Combine(directory, "entries.csv")), result);
    }

    public static async Task Model(string directory)
    {
        var (editor, block, process) = Line(Worked);
        var (rows, _) = await Run(editor.Doc, directory);
        Require(rows.SequenceEqual(WorkedCsv), "Worked case:\n" + string.Join("\n", rows));
        Console.WriteLine("Worked case: four entries in one block give the hand-calculated CSV exactly.");

        // Lines are read and written without changing their meaning.
        const string quoted = "ResourceUtilization(\"Shared | staff\",23)";
        foreach (var (line, entry, written) in new (string, CollectionEntry, string)[]
        {
            ("Made", new("Made"), "Made"),
            ("Serial | Number | | 2", new("Serial", "Number", "", "2"), "Serial | Number |  | 2"),
            (quoted + " | Before | %", new(quoted, "Before", "%"), quoted + " | Before | %"),
            ("IF(Made > 2, \"a|b\", \"c\")|Kind", new("IF(Made > 2, \"a|b\", \"c\")", "Kind"), "IF(Made > 2, \"a|b\", \"c\") | Kind"),
            ("a | b | c | 2 | x", new("a", "b", "c", "2 | x"), "a | b | c | 2 | x"),
            ("|", new(""), "|"),
            ("| Heading", new("", "Heading"), "| Heading")
        })
        {
            Require(CollectionEntry.Read(line) == entry, $"Read '{line}' as {CollectionEntry.Read(line)}");
            Require(CollectionEntry.Read(entry.Write()) == entry && entry.Write().Trim() == written, $"Wrote '{entry.Write()}' for '{line}'");
        }
        Require(new CollectionEntry("NC(\"Do", "Heading").Write() == "NC(\"Do\" | Heading", "An open quote took in the heading");

        // Every wrong entry is reported by its number.
        editor.SetValue(block, "columns", Value.Choice("Made\nWieght\n|\nWeight | | | 99\na | b | c | 2 | x"));
        var faults = Checker.Check(editor.Doc).Single(p => p.Id == block).Faults;
        Require(faults.Select(f => (f.Field, f.Entry, f.Missing)).SequenceEqual([("columns", 2, false), ("columns", 3, true), ("columns", 4, false), ("columns", 5, false)])
            && faults[0].Fix == "Entry 2: Unknown value 'Wieght'." && faults[1].Fix == "Entry 3: choose a name or type a formula.", string.Join("\n", faults));
        Console.WriteLine("Entries: quoted |, formulas, extra fields and empty entries read and written; each wrong entry reported by number.");

        // A Formulas-block formula draws from its own stream, so recording one would change what the line gets.
        string formulas = editor.Add("formulas", 0, 0)!;
        editor.SetValue(formulas, "definitions", DefinitionBlocks.Write([new("Work", "formula", "UNIF(20, 60)"), new("Twice", "formula", "Work * 2"),
            new("Fixed", "formula", "Weight * 2"), new("Both", "set", "Fixed\nWork"), new("Steady", "set", "Fixed\nFixed"), new("Numbered", "formula", "EXPO(10, 3)")]));
        editor.SetValue(Editor.SettingsId, "declarations", Value.Choice(editor.Doc.Settings["declarations"].Text + "\nexpression Through = Work + 1\nattribute Drawn number"));
        foreach (string refused in new[] { "Work", "Twice", "Both(1)", "Both(Made)", "Numbered", "Through", "Work + 1", "IF(Made > 0, Twice, 0)", "UNIF(0, 1)" })
            foreach (string order in new[] { refused, "Fixed\n" + refused, refused + "\n" + refused })
            {
                editor.SetValue(block, "columns", Value.Choice(order));
                var wrong = Checker.Check(editor.Doc).SingleOrDefault(p => p.Id == block)?.Faults ?? [];
                int expected = order == refused ? 1 : order.StartsWith("Fixed") ? 1 : 2;
                Require(wrong.Count == expected && wrong.All(f => f.Field == "columns" && !f.Missing), $"'{order}': {string.Join("; ", wrong)}");
                if (refused == "Work")
                    Require(wrong[^1].Fix.Contains("'Work' draws random numbers"), wrong[^1].Fix);
            }
        editor.SetValue(block, "columns", Value.Choice("Fixed"));
        foreach (string field in new[] { "hourlyArrival", "hourlyWait", "visitFirstContact" })
        {
            editor.SetValue(block, "hourlyArrival", Value.Choice("LineEntry"));
            editor.SetValue(block, "hourlyWait", Value.Choice("WaitingTime"));
            editor.SetValue(block, "completedVisit", Value.Choice("yes"));
            editor.SetValue(block, field, Value.Choice("Work"));
            Require(Checker.Check(editor.Doc).Single(p => p.Id == block).Faults.Single().Field == field, $"{field} accepted a random formula");
            editor.SetValue(block, "visitFirstContact", Value.Blank);
        }
        foreach (string field in new[] { "hourlyArrival", "hourlyWait" }) editor.SetValue(block, field, Value.Blank);
        editor.SetValue(block, "completedVisit", Value.Choice("no"));
        var names = CollectionEntry.Names(editor.Doc);
        Require(names.Mine.SequenceEqual(["Made", "Weight", "Drawn", "Fixed", "Steady(1)"]), "My names: " + string.Join(", ", names.Mine));

        // The same formulas still work in Process and Assign, and recording the assigned value changes nothing.
        editor.SetValue(process, "workVaries", Value.Choice("formula"));
        editor.SetValue(process, "work", new(null, "Both(2) + Twice", "s"));
        string assign = editor.Doc.Elements.Single(e => e.Type == "assign").Id;
        editor.SetValue(assign, "lines", Value.Choice(editor.Doc.Find(assign)!.Choice("lines") + "\nDrawn = Work"));
        editor.SetValue(block, "columns", Value.Choice("Drawn\nFixed\nSteady(2)"));
        editor.SetValue(Editor.SettingsId, "hours", new(2));
        var (drawn, with) = await Run(editor.Doc, directory);
        Require(drawn.Length > 30 && drawn.Skip(1).Select(r => r.Split(',')[3]).Distinct().Count() == drawn.Length - 1, "Random formulas in Process and Assign");
        editor.SetValue(block, "columns", Value.Blank);
        var (_, without) = await Run(editor.Doc, directory);
        Require(JsonSerializer.Serialize(without with { Signature = with.Signature, AnimationTrace = null }) == JsonSerializer.Serialize(with with { AnimationTrace = null }),
            "Recording named formulas changed the results");
        Console.WriteLine("Random formulas: refused in Data collection directly, through a formula and through a set; still drawn in Process and Assign.");
    }

    // ---------------------------------------------------------------- the real window
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    public static void Window(MainWindow window, Workspace workspace, string directory, string? picture)
    {
        string model = Path.Combine(directory, "entries.model");
        var (editor, block, _) = Line("");
        string record = editor.Add("record", 0, 0)!;
        editor.Rename(record, "Good parts");
        editor.Rename(editor.Doc.Elements.Single(e => e.Type == "process").Id, "Big press");
        string into = editor.Doc.Elements.Single(e => e.Type == "collection").To[0]!;
        editor.Connect(block, 0, record);
        editor.Connect(record, 0, into);
        workspace.Editor.Load(editor.Doc);
        workspace.Save(model);
        var properties = window.Simulation.Properties;
        T Control<T>(string key) where T : Control { Pump(); return (T)properties.Input("columns" + key)!; }
        string Columns() => workspace.Doc.Find(block)!.Choice("columns");
        void Click(string key)
        {
            var button = Control<Button>(" " + key);
            Require(button.IsEnabled, key + " is disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        string[] Listed() => [.. Control<ListBox>(" names").Items.Cast<object>().Select(n => n.ToString()!)];
        void Press(string key, Key pressed)
        {
            var target = Control<Control>(" " + key);
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, pressed) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
        void Search(string text) => Control<TextBox>(" search").Text = text;
        void Show(int group) => Control<ComboBox>(" show").SelectedIndex = group;
        bool Shown(string text)
        {
            Pump();
            return Texts(properties).Any(t => t.Contains(text, StringComparison.Ordinal));
        }
        void Select(int entry) { Control<ListBox>("").SelectedIndex = entry; Pump(); }

        window.Simulation.Select(block);
        var opened = workspace.Doc;
        Require(Shown("No entries yet. The file has Repeat, Time (s) and Part."), "Empty state");

        // Acceptance step 2: the filters and the search.
        Show(1);
        Require(Listed().SequenceEqual(["Made", "Weight"]), "My names: " + string.Join(", ", Listed()));
        Show(2);
        string[] builtIn = Listed();
        Require(!builtIn.Contains("Made") && !builtIn.Contains("Weight") && new[] { "WaitingTime", "PartsInLine", "NC(\"Good parts\")", "ResourceUtilization(\"Staff\")" }.All(builtIn.Contains),
            "Built-in names: " + string.Join(", ", builtIn));
        Search("big press");
        string process = workspace.Doc.Elements.Single(e => e.Type == "process").Id;
        Require(Listed().SequenceEqual([$"{process}.Count (Big press)"]), "Search by block name: " + string.Join(", ", Listed()));
        Search("made");
        Require(Listed().Length == 0 && Shown("No names match."), "Built-in names found a user name");
        Show(1);
        Require(Listed().SequenceEqual(["Made"]), "Search in My names");
        Require(workspace.Doc == opened && !workspace.Editor.CanUndo, "Selecting, filtering or searching changed the model");

        // Step 1: add a variable, an attribute and two built-in names without typing column text.
        Click("add");
        Search("weight");
        Press("search", Key.Enter);
        Require(Control<TextBox>(" search").Text == "", "Enter keeps the search text");
        Press("search", Key.Enter);
        Show(2);
        Search("WAITINGTIME");
        Press("search", Key.Enter);
        Search("partsinline");
        Click("add");
        Require(Columns() == "Made\nWeight\nWaitingTime |  | s\nPartsInLine", "Added: " + Columns());

        // Typing headings, units and decimals.
        foreach (var (entry, key, text) in new[] { (0, "heading", "Parts made"), (1, "heading", "Weight"), (1, "unit", "kg"), (1, "decimals", "2"),
            (2, "heading", "Waited"), (2, "decimals", "0"), (3, "heading", "In | line") })
        {
            Select(entry);
            var box = Control<TextBox>(" " + key);
            for (int i = 1; i <= text.Length; i++) { box.CaretIndex = box.Text.Length; box.SelectedText = text[i - 1].ToString(); }
            Require(Control<TextBox>(" " + key) == box, "Typing rebuilt the box");
            workspace.Editor.EndMerge();
        }
        Require(Columns() == "Made | Parts made\nWeight | Weight | kg | 2\nWaitingTime | Waited | s | 0\nPartsInLine | In  line", "Typed: " + Columns());
        Control<TextBox>(" heading").Text = "In line";
        Require(Columns() == Worked && workspace.Problems.Count == 0, "Entries: " + Columns());

        if (picture != null)
        {
            Search("");
            Select(2);
            Save(properties, picture);
        }

        // Step 3: reorder, remove, undo, redo, save and reopen.
        var lines = Worked.Split('\n');
        Select(0);
        Require(!Control<Button>(" up").IsEnabled, "Up on the first entry");
        Click("down");
        string moved = string.Join("\n", lines[1], lines[0], lines[2], lines[3]);
        Require(Columns() == moved && Control<ListBox>("").SelectedIndex == 1, "Move down");
        Select(2);
        Click("remove");
        string removed = string.Join("\n", lines[1], lines[0], lines[3]);
        Require(Columns() == removed && Control<ListBox>("").SelectedIndex == 2, "Remove");
        Show(2);
        Search("time");
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Require(Columns() == moved && Control<ListBox>("").Items.Count == 4, "Undo remove");
        Require(Control<ListBox>("").SelectedIndex == 2 && Control<ComboBox>(" show").SelectedIndex == 2 && Control<TextBox>(" search").Text == "time", "Undo lost the choices in the panel");
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Require(Columns() == Worked, "Undo move");
        window.Shortcut(Key.Y, ModifierKeys.Control);
        window.Shortcut(Key.Y, ModifierKeys.Control);
        Require(Columns() == removed, "Redo");
        workspace.Save(model);
        workspace.Open(model);
        window.Simulation.Select(block);
        Require(Columns() == removed && Control<ListBox>("").Items.Count == 3 && !workspace.Editor.CanUndo, "Save and reopen");
        Require(Control<TextBox>(" search").Text == "" && Control<ListBox>("").SelectedIndex == -1, "Another model kept the choices in the panel");

        // Insert in value swaps the name and its unit as one step.
        Select(2);
        Show(0);
        Search("ElapsedInLine");
        Click("insert");
        Require(Columns().EndsWith("\nElapsedInLine | In line | s"), "Swap a name: " + Columns());
        Control<TextBox>(" value").Select(0, 0);
        Control<TextBox>(" value").SelectedText = "60 + ";
        Require(Columns().EndsWith("\n60 + ElapsedInLine | In line | s"), "Formula: " + Columns());

        // Quotes and |.
        var value = Control<TextBox>(" value");
        value.Text = "ResourceUtilization(\"St";
        Require(Columns().EndsWith("\nResourceUtilization(\"St\" | In line | s") && value.Text.EndsWith("St"), "Open quote: " + Columns());
        value.Text = "IF(Made > 2, \"a|b\", \"c\")";
        Require(Columns().EndsWith("\nIF(Made > 2, \"a|b\", \"c\") | In line | s") && workspace.Problems.Count == 0, "Quoted |: " + Columns());
        Require(!Shown("| separates the saved fields"), "Quoted | refused");
        value.Text = "Made | 2";
        Require(Columns().EndsWith("\nMade  2 | In line | s") && Shown("| separates the saved fields"), "Plain |: " + Columns());

        // Step 6: wrong and empty entries are marked by number.
        Click("formula");
        Require(Columns().EndsWith("\n|") && Shown("Entry 4: choose a name or type a formula."), "Empty formula entry: " + Columns());
        Control<TextBox>(" value").Text = "Wieght";
        Require(Shown("Entry 4: Unknown value 'Wieght'.") && Shown("! 4. Wieght"), "Wrong entry: " + string.Join(" / ", Texts(properties)));
        Select(0);
        Require(Shown("Entry 3: "), "The first wrong entry is named");
        properties.FocusField("columns");
        Pump();
        Require(Control<ListBox>("").SelectedIndex == 2, "The problem list selects the first wrong entry");
        bool Focused(string key) { Pump(); return Control<Control>(key).IsKeyboardFocusWithin; }
        Require(Keyboard.FocusedElement is ListBoxItem && Focused(""), "The wrong entry has the focus");
        Search("e");
        Control<TextBox>(" search").Focus();
        Press("search", Key.Down);
        Require(Keyboard.FocusedElement is ListBoxItem && Focused(" names"), "Down moves from Search to the names");
        Control<Button>(" up").Focus();
        Click("up");
        Require(Focused(" up"), "Up keeps the focus");
        Click("up");
        Require(Keyboard.FocusedElement is ListBoxItem && Focused(""), "At the top, the focus goes to the entries");
        Control<TextBox>(" heading").Focus();
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Require(Focused(" heading"), "Undo keeps the focus in a box");
        Control<ListBox>("").Focus();
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Require(Keyboard.FocusedElement is ListBoxItem && Focused(""), "Undo keeps the focus in the entries");

        // Existing lines stay as written when another one changes, including Windows line ends.
        string own = "Made|Parts made\r\n\r\nResourceUtilization(\"A | B\")  |  Busy|%\r\nWeight";
        workspace.Editor.SetValue(block, "columns", Value.Choice(own));
        opened = workspace.Doc;
        window.Simulation.Select(workspace.Doc.Elements[0].Id);
        window.Simulation.Select(block);
        for (int i = 0; i < 3; i++) Select(i);
        Require(workspace.Doc == opened, "Showing an existing model changed it");
        Control<TextBox>(" heading").Text = "kg";
        Require(Columns() == "Made|Parts made\nResourceUtilization(\"A | B\")  |  Busy|%\nWeight | kg", "Other lines: " + Columns());
        workspace.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable"));
        Require(Shown("Fix the variables and formulas to list names."), "Definitions error");
        workspace.Editor.SetValue(Editor.SettingsId, "declarations", Value.Blank);
        Show(1);
        Search("");
        Require(Shown("None yet. Add variables in Variables and Formulas, or attributes in Run settings."), "No names of your own");
        Console.WriteLine("Windows entry list: filters, search, add, type, reorder, remove, undo/redo, save/reopen, formulas, quoted | and wrong entries verified.");
    }

    private static IEnumerable<string> Texts(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is TextBlock text) yield return text.Text;
            foreach (string nested in Texts(child)) yield return nested;
        }
    }

    private static void Save(PropertiesPanel panel, string path)
    {
        panel.ScrollToVerticalOffset(150);
        Pump();
        var image = new RenderTargetBitmap((int)(panel.ActualWidth * 2), (int)(panel.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        var copy = new DrawingVisual();
        using (var d = copy.RenderOpen()) d.DrawRectangle(new VisualBrush(panel) { Stretch = Stretch.None }, null, new(panel.RenderSize));
        image.Render(copy);
        using var file = File.Create(path);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(file);
    }
}
