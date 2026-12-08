using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Process Analyzer: controls, scenarios that set them, runs with the same random numbers, and the best scenario.
internal static class ProcessAnalyzerTests
{
    internal static void Run()
    {
        Check.Title("Process Analyzer: controls and scenarios");
        var (doc, staff, work) = Model();
        Controls(doc, staff, work);
        Check.Title("Process Analyzer: scenarios run with the same random numbers, and the best of them");
        Scenarios(doc, staff);
        Files(staff);
    }

    // Parts arrive about once a minute, and the staff work on each for about 45 s.
    private static (ModelDoc Doc, string Staff, string Work) Model()
    {
        var b = new ModelTests.Builder();
        string staff = b.Add("resource", "Staff", ("count", 1, ""));
        string work = b.Add("process", "Work", ("resource", staff, ""), ("work", 45, "s"), ("workVaries", "random", ""));
        b.Line(b.Add("create", "Parts", ("arrivals", "random", ""), ("interval", 1, "min")), work, b.Add("dispose", "Out", ("countAs", "output", "")));
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Target number = 5\nvariable Label text = \"none\"\nvariable Demand(2) number = 1, 2"));
        return (b.Doc(8, 0, 5), staff, work);
    }

    private static void Controls(ModelDoc doc, string staff, string work)
    {
        var controls = ProcessAnalyzer.Controls(doc);
        ControlChoice? Find(string id, string field) => controls.FirstOrDefault(c => c.Control == new ScenarioControl(id, field));
        Check.That("The controls include the Staff's count and the work time, with their values in the model",
            Find(staff, "count") is { Label: "Staff: How many units", Value: 1 } && Find(work, "work") is { Label: "Work: Work takes (s)", Value: 45 },
            string.Join("; ", controls.Select(c => $"{c.Label} = {c.Value}")));
        Check.That("A variable that starts at a number is a control; a text variable and an array are not",
            Find(ScenarioControl.Variables, "Target") is { Label: "Variable Target: starting value", Value: 5 }
            && controls.Count(c => c.Control.ElementId == ScenarioControl.Variables) == 1);

        ScenarioControl[] chosen = [new(staff, "count"), new(work, "work"), new(ScenarioControl.Variables, "Target")];
        var applied = ProcessAnalyzer.Apply(doc, chosen, [3, 30, 7.5]);
        Check.That("A scenario's values go into the model, and a time keeps its unit",
            applied.Find(staff)!["count"].Number == 3 && applied.Find(work)!["work"] == new Value(30, "", "s"), $"{applied.Find(work)!["work"]}");
        Check.That("A variable's starting value is written into its declaration, and the other lines stay",
            applied.Settings["declarations"].Text == "variable Target number = 7.5\nvariable Label text = \"none\"\nvariable Demand(2) number = 1, 2",
            applied.Settings["declarations"].Text);
        Check.That("The model itself is unchanged", doc.Find(staff)!["count"].Number == 1);

        string? Says(Func<ModelDoc> apply) => Check.Throws<FormatException>(() => apply())?.Message;
        (string What, string? Says, string Expected)[] problems = [
            ("A scenario needs a value for each control", Says(() => ProcessAnalyzer.Apply(doc, chosen, [3, 30])), "Give the scenario 3 values, one for each control."),
            ("Each value is a number", Says(() => ProcessAnalyzer.Apply(doc, chosen, [3, double.NaN, 1])), "Enter a number for control 2."),
            ("A control for an element the model no longer has", Says(() => ProcessAnalyzer.Apply(doc, [new("e999", "count")], [2])),
                "Control 1 names an element or field the model no longer has. Remove the control."),
            ("A control for a variable the model no longer has", Says(() => ProcessAnalyzer.Apply(doc, [new(ScenarioControl.Variables, "Label")], [2])),
                "The model has no variable Label with a number to start from. Remove the control.")];
        foreach (var (what, says, expected) in problems) Check.That(what, says == expected, says ?? "accepted");
    }

    private static void Scenarios(ModelDoc doc, string staff)
    {
        var set = new ScenarioSet([new(staff, "count")], [
            new("One person", [1]), new("Two people", [2]), new("Three people", [3]), new("One person again", [1]), new("Half a person", [1.5])]);
        var progress = new List<int>();
        var runs = ProcessAnalyzer.RunAsync(doc, set, (scenario, stop) => Task.FromResult(Experiment.Run(scenario, stop: stop, limits: false)), progress.Add)
            .GetAwaiter().GetResult();
        Check.That("Each scenario runs in turn", runs.Count == 5 && progress.SequenceEqual([0, 1, 2, 3, 4, 5]), string.Join(", ", progress));
        Check.That("A scenario with a value the model cannot take reports it, and the others still run",
            runs[4] is { Result: null, Problem: { } problem } && problem.StartsWith("The model is not finished. Staff:")
            && runs.Take(4).All(r => r.Result != null), runs[4].Problem ?? "no problem");
        Check.That("The same values give the same results, repeat by repeat: the scenarios share their random numbers",
            runs[0].Response("parts/time")!.SequenceEqual(runs[3].Response("parts/time")!));
        double Mean(int i, string key) => runs[i].Response(key)!.Average();
        Check.That("More people, less waiting", Mean(0, "parts/waiting") > Mean(1, "parts/waiting") && Mean(1, "parts/waiting") >= Mean(2, "parts/waiting"),
            string.Join(", ", Enumerable.Range(0, 3).Select(i => $"{Mean(i, "parts/waiting"):0.#} s")));
        var compared = OutputAnalyzer.CompareMeans(runs[0].Response("parts/time")!, runs[1].Response("parts/time")!, paired: true);
        Check.That("A paired comparison shows a second person shortens the time in the model", compared.Differs && compared.Low > 0,
            $"{compared.Difference:0.#} s [{compared.Low:0.#}, {compared.High:0.#}]");

        var best = ProcessAnalyzer.Best(runs, "parts/time", higherIsBetter: false);
        int lowest = Enumerable.Range(0, 4).MinBy(i => Mean(i, "parts/time"));
        Check.That("The best scenario for the time in the model has the lowest mean; one person is not among the best",
            best.Contains(lowest) && !best.Contains(0) && !best.Contains(3) && !best.Contains(4), string.Join(", ", best.Select(i => runs[i].Scenario.Name)));
        var near = ProcessAnalyzer.Best(runs, "parts/time", higherIsBetter: false, tolerance: 60);
        Check.That("Within a minute of the best: two and three people", near.Order().SequenceEqual([1, 2]), string.Join(", ", near.Select(i => runs[i].Scenario.Name)));
        Check.That("A response no scenario has: none is best", ProcessAnalyzer.Best(runs, "no such response", higherIsBetter: true).Count == 0);
    }

    private static void Files(string staff)
    {
        var set = new ScenarioSet([new(staff, "count"), new(ScenarioControl.Variables, "Target")], [new("Base", [1, 5]), new("More", [2, 6.25])]);
        var loaded = ProcessAnalyzer.Load(ProcessAnalyzer.Save(set));
        Check.That("Scenarios saved to a file read back the same", loaded.Controls.SequenceEqual(set.Controls)
            && loaded.Scenarios.Select(s => s.Name).SequenceEqual(["Base", "More"]) && loaded.Scenarios[1].Values.SequenceEqual([2, 6.25]));
        string? Says(string json) => Check.Throws<FormatException>(() => ProcessAnalyzer.Load(json))?.Message;
        Check.That("A file that is not a set of scenarios is refused", Says("{") == "The file is not a set of scenarios.", Says("{") ?? "accepted");
        Check.That("A scenario without a value for each control is refused",
            Says("""{"Controls":[{"ElementId":"e1","Field":"count"}],"Scenarios":[{"Name":"Base","Values":[]}]}""")
                == "The file's scenarios do not each have a value for each control.");
    }
}
