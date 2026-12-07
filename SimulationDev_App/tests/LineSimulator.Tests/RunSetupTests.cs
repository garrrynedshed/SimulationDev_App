using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Run Setup: a stop condition, and runs that end when nothing is left to happen.
internal static class RunSetupTests
{
    internal static void Run()
    {
        Check.Title("Run setup: stop condition and early ends");
        StopCondition();
        NothingLeft();
    }

    /// A part every minute, counted as it passes.
    private static ModelTests.Builder Counting()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 60, "s"));
        string record = b.Add("record", "Count", ("recordType", RecordBlock.Count, ""));
        b.Editor.SetValue(record, "statistic", Value.Choice("Done"));
        b.Line(create, record, b.Add("dispose", "Out", ("countAs", "output", "")));
        return b;
    }

    private static void StopCondition()
    {
        var b = Counting();
        Check.That("A new model has no stop condition, and does not save one", Checker.Check(b.Doc(10, 0, 3)).Count == 0
            && b.Editor.Doc.Settings[ElementTypes.StopWhen].IsBlank && !ModelFile.Write(b.Doc(10, 0, 3)).Contains(ElementTypes.StopWhen));
        string before = new Structure(b.Doc(10, 0, 3)).Signature;
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("NC(Done) >= 100"));
        var doc = b.Doc(10, 0, 3);
        Check.That("Model with a stop condition is ready", Checker.Check(doc).Count == 0);
        Check.That("The stop condition survives saving and opening, and changes the results' signature",
            ModelFile.Read(ModelFile.Write(doc)).Settings[ElementTypes.StopWhen].Text == "NC(Done) >= 100" && new Structure(doc).Signature != before);

        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 10 * 3600);
        var output = (Dispose)sim.Nodes.Single(n => n is Dispose);
        Check.That("The run stops as soon as the condition is true: when the 100th part, which arrives at 100 min, is out",
            sim.Ending == RunEnding.StopCondition && output.Counted == 100 && sim.Seconds == 6000, $"{output.Counted} parts out after {sim.Seconds / 60:0.0} min");

        var result = Experiment.Run(doc);
        Check.That("Every repeat ended early, after 100 min", result.EndedEarly == 3 && result.MeasuredHours is { } h && Math.Abs(h.Mean - 100 / 60.0) < 1e-9,
            $"{result.EndedEarly} repeats, {result.MeasuredHours?.Mean:0.000} h on average");
        Check.That("Output is per hour of the time that was measured: 60 an hour, not 10 an hour", Math.Abs(result.Output.Mean - 60) < 1e-9, $"{result.Output.Mean}");
        var copy = System.Text.Json.JsonSerializer.Deserialize<RunResult>(ModelTests.Json(result))!;
        Check.That("The measured time travels from the worker", copy.EndedEarly == 3 && copy.MeasuredHours == result.MeasuredHours);

        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("TNOW >= 3600"));
        result = Experiment.Run(b.Doc(10, 0, 3));
        Check.That("TNOW stops the run after an hour", result.MeasuredHours is { } one && Math.Abs(one.Mean - 1) < 1e-9 && Math.Abs(result.Output.Mean - 60) < 1e-9,
            $"{result.MeasuredHours?.Mean:0.000} h, {result.Output.Mean} parts/h");
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(10, 2, 3)));
        Check.That("A run that stops during the warm-up measures nothing, and says so", problem?.Problem.Title == "Nothing was measured"
            && problem.Problem.Text.Contains("stop condition") && problem.Problem.Text.Contains("warm-up"), problem?.Message ?? "no problem");

        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("NC(Missing) > 1"));
        Check.That("A stop condition with an unknown name is refused",
            Checker.Check(b.Editor.Doc).Any(p => p.Id == Editor.SettingsId && p.Faults.Any(f => f.Field == ElementTypes.StopWhen)));
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Blank);
        result = Experiment.Run(b.Doc(10, 0, 3));
        Check.That("Without a stop condition every repeat runs its full time", result.EndedEarly == 0 && result.MeasuredHours?.Mean == 10,
            $"{result.EndedEarly} ended early, {result.MeasuredHours?.Mean} h");
    }

    private static void NothingLeft()
    {
        // Ten parts, a minute apart, each worked on for 30 s: the last leaves at 630 s, and then nothing is left to happen.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "Jobs", ("arrivals", "distribution", ""), ("interval", 60, "s"));
        b.Editor.SetValue(create, CreateArrivals.Max, Value.Choice("10"));
        b.Line(create, b.Station("Cut", 30), b.Add("dispose", "Out", ("countAs", "output", "")));
        var doc = b.Doc(10, 0, 1);
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 10 * 3600);
        Check.That("When nothing is left to happen, the run ends there, as in Arena", sim.Ending == RunEnding.NothingLeft && sim.Now == 630_000_000, $"{sim.Seconds} s");
        var result = Experiment.Run(doc);
        Check.That("Output is per hour of the time the jobs took", result.EndedEarly == 1 && Math.Abs(result.Output.Mean - 10 / (630 / 3600.0)) < 1e-9,
            $"{result.Output.Mean} parts/h over {result.MeasuredHours?.Mean} h");

        b.Editor.SetValue(create, CreateArrivals.Max, Value.Choice("0"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(10, 0, 1)));
        Check.That("A model in which nothing ever happens measures nothing, and says so", problem?.Problem.Title == "Nothing was measured"
            && problem.Problem.Text.Contains("Nothing was left to happen at the start"), problem?.Message ?? "no problem");
    }
}
