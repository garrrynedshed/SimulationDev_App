using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckModelDefinitions(LineSimulator.App.MainWindow window, Workspace ws, string temp, string evidence)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(evidence);
        window.Width = 1500;
        window.Height = 950;
        window.New();
        var view = window.Simulation;
        var tabs = Controls<TabControl>(view).Single();
        TabItem DefinitionsTab() => tabs.Items.Cast<TabItem>().Single(tab => Equals(tab.Header, "Variables and Formulas"));
        StackPanel Variables() => Named<StackPanel>(view, "Variable definitions");
        StackPanel Formulas() => Named<StackPanel>(view, "Formula definitions");
        void Palette(string label)
        {
            var button = Named<Button>(view, label);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Pump();
        }
        void Put(DependencyObject section, string label, string text)
        {
            Named<TextBox>(section, label).Text = text;
            Pump();
        }
        bool DefinitionFault(string text) => ws.Problems.Any(problem => problem.Faults.Any(fault =>
            fault.Field == DefinitionBlocks.Field && fault.Fix.Contains(text, StringComparison.OrdinalIgnoreCase)));

        Palette("Variables");
        string variablesId = view.Selected!;
        Palette("Formulas");
        string formulasId = view.Selected!;
        Must(ws.Doc.Find(variablesId) is { To.Length: 0 } variableBlock && !variableBlock.Kind.CanBeConnectedTo &&
            ws.Doc.Find(formulasId) is { To.Length: 0 } formulaBlock && !formulaBlock.Kind.CanBeConnectedTo, "Both palette entries place portless blocks");
        Click(view, "Edit formulas");
        Must(Equals(tabs.SelectedItem, DefinitionsTab()), "Block properties opens shared definitions tab");
        Click(Variables(), "Add variable");
        Put(Variables(), "Name, row 1", "Count");
        Put(Variables(), "Initial value, row 1", "5");
        Click(Formulas(), "Add formula");
        Put(Formulas(), "Name, row 1", "NextCount");
        Put(Formulas(), "Expression, row 1", "Count + 1");
        Must(DefinitionBlocks.Read(ws.Doc.Find(variablesId)).Single().Value == "5" &&
            DefinitionBlocks.Read(ws.Doc.Find(formulasId)).Single().Value == "Count + 1", "Tab edits the palette blocks' saved values");
        bool HasStatus(DependencyObject section, string text) =>
            Controls<TextBlock>(section).Any(label => label.Text.Contains(text, StringComparison.OrdinalIgnoreCase));
        Put(Formulas(), "Expression, row 1", "MissingName + 1");
        Must(DefinitionFault("MissingName") && HasStatus(Formulas(), "MissingName"), "Unknown names are shown and prevent running");
        Put(Formulas(), "Expression, row 1", "NextCount + 1");
        Must(DefinitionFault("Circular") && HasStatus(Formulas(), "Circular"), "Circular named references are shown");
        Put(Formulas(), "Expression, row 1", "Count + 1");
        Put(Formulas(), "Name, row 1", "COUNT");
        Must(DefinitionFault("Duplicate"), "Case-insensitive collisions are rejected");
        Put(Formulas(), "Name, row 1", "NextCount");
        Must(!DefinitionFault("Duplicate"), "Correcting definitions clears the error");
        Console.WriteLine("PASS native palette, portless definition blocks, shared tab, current values, and duplicate/unknown/circular validation");

        Click(Formulas(), "Add formula set");
        Put(Formulas(), "Formula set name, row 2", "Rates");
        Put(Formulas(), "Ordered formula names, row 2", "NextCount\nMissingFormula");
        Must(DefinitionFault("Member 2") && HasStatus(Formulas(), "MissingFormula"), "Missing member is reported by name and position");
        Put(Formulas(), "Ordered formula names, row 2", "NextCount\nNextCount");
        Must(!DefinitionFault("Member 2"), "Replacing the missing member clears validation");
        Put(Formulas(), "Expression, row 1", "Rates(1)");
        Must(DefinitionFault("Circular") && HasStatus(Formulas(), "Circular"), "Cycle through a formula set is detected");
        Put(Formulas(), "Expression, row 1", "Count + 1");
        Click(Formulas(), "Add formula");
        Put(Formulas(), "Name, row 3", "TextFormula");
        Put(Formulas(), "Expression, row 3", "\"example\"");
        Put(Formulas(), "Ordered formula names, row 2", "NextCount\nTextFormula");
        Must(DefinitionFault("same type"), "Mixed numeric and text members are rejected");

        var fileMenu = Controls<Menu>(window).Single().Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_File"));
        var samples = fileMenu.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_Samples"));
        var entry = samples.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "Variables and Formulas"));
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        string sample = Path.Combine(temp, "variables-formulas.model");
        Must(ws.Title == "Variables and Formulas" && ws.FilePath == null && !ws.HasUnsavedWork && ws.Problems.Count == 0,
            "Packaged teaching sample opens as a clean runnable working model");
        ws.Save(sample);
        int expectedJobs = 4;
        void Run(string[] expectedTimes, int meet)
        {
            var task = view.RunOrStopAsync();
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            Must(ws.Finished?.Result is { PartsOut: 8, CsvErrors.Count: 0 }, "Worker runs both repeats without CSV errors");
            string csv = Path.Combine(temp, "order-timing.csv");
            var lines = File.ReadAllLines(csv);
            var headings = lines[0].Split(',');
            int job = Array.IndexOf(headings, "Job"), met = Array.IndexOf(headings, "Meets target");
            Must(job >= 0 && met >= 0, "Sample recording columns");
            var records = lines.Skip(1).Select(line => line.Split(',')).ToArray();
            Must(records.Length == expectedJobs * 2 &&
                records.Chunk(expectedJobs).All(repeat => repeat.Select(r => r[1]).SequenceEqual(expectedTimes) &&
                    repeat.Select(r => r[job]).SequenceEqual(["1","2","3","4"]) &&
                    repeat.Count(r => r[met] == "1") == meet),
                "Worker result, named duration, target and repeat-local variable reset");
        }
        Run(["13","81","133","201"], 4);
        var baseline = ws.Structure.Signature;
        tabs.SelectedItem = DefinitionsTab();
        Pump();
        Capture(window, Path.Combine(evidence, "variables-formulas-tab.png"));
        Put(Variables(), "Initial value, row 2", "6");
        Must(ws.Structure.Signature != baseline && !ws.ResultIsCurrent, "Definition change invalidates results");
        ws.Save(sample);
        window.New();
        Must(window.OpenFile(sample, () => true, _ => throw new Exception("Expected native model")), "Reopen named definitions file");
        tabs.SelectedItem = DefinitionsTab();
        Pump();
        Must(Named<TextBox>(Variables(), "Initial value, row 2").Text == "6" &&
            Named<TextBox>(Formulas(), "Expression, row 1").Text.Contains("SecondsPerItem"), "Values and expressions round-trip");
        Run(["17","89","137","209"], 2);
        Console.WriteLine("PASS packaged sample and Worker: baseline 13/81/133/201 s (4 meet target), edited 17/89/137/209 s (2 meet); both repeats restarted Job at 1.");

        samples.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "Indexed formula sets"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        string setSample = Path.Combine(temp, "indexed-formula-sets.model");
        Must(ws.Title == "Indexed formula sets" && ws.FilePath == null && !ws.HasUnsavedWork && ws.Problems.Count == 0,
            "Packaged indexed formula sets sample opens as a clean runnable working model");
        ws.Save(setSample);
        window.New();
        Must(window.OpenFile(setSample, () => true, _ => throw new Exception("Expected native model")), "Reopen indexed formula sets");
        tabs.SelectedItem = DefinitionsTab();
        Pump();
        Must(Named<TextBox>(Formulas(), "Formula set name, row 3").Text == "ServiceTime" &&
            Named<TextBox>(Formulas(), "Ordered formula names, row 3").Text == "Regular\nExpress",
            "Formula sets preserve the member order on round trip");
        Capture(window, Path.Combine(evidence, "indexed-formula-sets-tab.png"));

        var runSet = view.RunOrStopAsync();
        Until(() => runSet.IsCompleted);
        runSet.GetAwaiter().GetResult();
        Must(ws.Finished?.Result is { PartsOut: 4, CsvErrors.Count: 0 }, "Indexed formula set sample Worker output");
        var setCsv = File.ReadAllLines(Path.Combine(temp, "formula-set-timing.csv"));
        var setHeaders = setCsv[0].Split(',');
        string[] resultColumns = ["Job", "Arrival", "Exit", "Service", "Mode at exit"];
        var setColumns = resultColumns.Select(column => Array.FindIndex(setHeaders, header => header == column || header.StartsWith(column + " ("))).ToArray();
        Must(setColumns.All(index => index >= 0), "Formula set recording column headings: " + setCsv[0]);
        var setRows = setCsv.Skip(1).Select(line => line.Split(','))
            .Select(cells => string.Join(",", setColumns.Select(index => cells[index]))).ToArray();
        Must(setRows.SequenceEqual(["2,5,7,2,2", "1,0,10,10,2", "2,5,7,2,2", "1,0,10,10,2"]),
            "Assign affects the next evaluation only and Mode resets by repeat: " + string.Join(" | ", setRows));

        ModelDoc validSet = ws.Doc;
        string serviceId = validSet.Elements.Single(element => element.Name == "Service").Id;
        foreach (string invalid in new[] { "0", "3", "1.5", "\"two\"", "1, 2" })
        {
            ws.Editor.Load(validSet);
            ws.Editor.SetValue(serviceId, "work", new(null, $"ServiceTime({invalid})", "s"));
            Must(ws.Problems.Any(problem => problem.Faults.Any(fault => fault.Fix.Contains("index", StringComparison.OrdinalIgnoreCase))),
                "Invalid literal index diagnosed before Worker run: " + invalid);
        }
        ws.Editor.Load(validSet);
        string modeId = validSet.Elements.Single(element => element.Type == ElementTypes.Variables).Id;
        var modeRows = DefinitionBlocks.Read(validSet.Find(modeId));
        modeRows[0] = modeRows[0] with { Value = "1.5" };
        ws.Editor.SetValue(modeId, DefinitionBlocks.Field, DefinitionBlocks.Write(modeRows));
        Must(ws.Problems.Count == 0, "Dynamic index validates before execution");
        var invalidSet = ws.Worker.RunAsync(ws.Doc, _ => { }, CancellationToken.None, exportCsv: false);
        Until(() => invalidSet.IsCompleted);
        try
        {
            invalidSet.GetAwaiter().GetResult();
            throw new Exception("The Worker accepted a fractional dynamic index.");
        }
        catch (RunProblemException problem)
        {
            Must(problem.ToString().Contains("whole index from 1 to 2") && problem.ToString().Contains("1.5"),
                "Dynamic index Worker diagnostic: " + problem);
        }
        Console.WriteLine("PASS indexed formula set UI, member validation, cycles, round trip, native Worker overlap/repeat reset, and invalid index diagnostics.");
    }
}
