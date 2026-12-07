using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's category overview: entities by type, work in process, queues and resources. Times are fixed, so every
/// figure can be worked out by hand.
internal static class ReportTests
{
    /// Runs end at 3590 s: after the last part is out, and before the next arrival at 3600 s.
    private const double Hours = 3590 / 3600.0, Seconds = 3590;

    internal static void Run()
    {
        Check.Title("Report: parts in the model, queues and resources");
        Entities();
        SeizeQueue();
        TypeChanges();
        Warmup();
    }

    private static bool Near(double? actual, double expected) => actual is double a && Math.Abs(a - expected) < 1e-9 * Math.Max(1, Math.Abs(expected));

    /// Two jobs every 100 s from time 0, for one machine that takes 40 s a job: the first waits 0 s and the second 40 s.
    private static (ModelTests.Builder Builder, string Cut, string Machine) TwoJobs()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "Jobs", ("arrivals", "distribution", ""), ("interval", 100, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("2"));
        b.Editor.SetValue(create, CreateArrivals.EntityType, Value.Choice("Job"));
        string machine = b.Add("resource", "Machine", ("count", 1, ""));
        string cut = b.Add("process", "Cut", ("resource", machine, ""), ("work", 40, "s"));
        b.Line(create, cut, b.Add("dispose", "Out", ("countAs", "output", "")));
        return (b, cut, machine);
    }

    private static void Entities()
    {
        var (b, cut, machine) = TwoJobs();
        var doc = b.Doc(Hours, 0, 2);
        var structure = new Structure(doc);
        var result = Experiment.Run(doc);
        Check.That("All parts first, then each entity type", result.Entities.Select(e => e.Type ?? "(all)").SequenceEqual(["(all)", "Job"]),
            string.Join(", ", result.Entities.Select(e => e.Type ?? "(all)")));
        var all = result.Entities[0];
        Check.That("72 parts in and 72 out in each repeat", all.In.Mean == 72 && all.Out.Mean == 72 && result.Entities[1].In.Mean == 72 && result.Entities[1].Out.Mean == 72,
            $"{all.In.Mean} in, {all.Out.Mean} out");
        Check.That("Time in the model: 60 s on average, of which 40 s working, 20 s waiting and none blocked",
            Near(all.TotalSeconds?.Mean, 60) && Near(all.WorkingSeconds?.Mean, 40) && Near(all.WaitingSeconds?.Mean, 20) && Near(all.BlockedSeconds?.Mean, 0),
            $"{all.TotalSeconds?.Mean} s, {all.WorkingSeconds?.Mean} working, {all.WaitingSeconds?.Mean} waiting, {all.BlockedSeconds?.Mean} blocked");
        Check.That("Shortest and longest time in the model: 40 s and 80 s", all.MinimumSeconds == 40 && all.MaximumSeconds == 80, $"{all.MinimumSeconds}, {all.MaximumSeconds}");
        Check.That("Work in process: 2 parts for 40 s and 1 for 40 s in every 100 s", Near(all.WorkInProcess.Mean, 36 * 120 / Seconds), $"{all.WorkInProcess.Mean}");
        Check.That("The type Job has the same figures, as every part is a Job", result.Entities[1] == all with { Type = "Job" });
        var waiting = result.Measures.Single(m => m.Kind == MeasureKind.PartsWaiting && m.Key == structure.KeyOf(cut));
        Check.That("Cut's queue: one part waits for 40 s in every 100 s", Near(waiting.Value.Mean, 36 * 40 / Seconds), $"{waiting.Value.Mean}");
        var busy = result.Measures.Single(m => m.Kind == MeasureKind.ResourceBusy && m.Key == structure.KeyOf(machine));
        Check.That("The machine is busy 80 s in every 100 s", Near(busy.Value.Mean, 36 * 80 / Seconds), $"{busy.Value.Mean}");
        var copy = System.Text.Json.JsonSerializer.Deserialize<RunResult>(ModelTests.Json(result))!;
        Check.That("Entity statistics travel from the worker", copy.Entities.SequenceEqual(result.Entities));

        b.Editor.SetValue(doc.Elements.Single(e => e.Type == ElementTypes.Create).Id, CreateArrivals.EntityType, Value.Blank);
        result = Experiment.Run(b.Doc(Hours, 0, 2));
        Check.That("Without entity types there is one line, for all parts", result.Entities.Count == 1 && result.Entities[0].Type == null && result.Entities[0].Out.Mean == 72);
    }

    /// The same jobs with Seize, Delay and Release: the queue is at the Seize.
    private static void SeizeQueue()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "Jobs", ("arrivals", "distribution", ""), ("interval", 100, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("2"));
        string crane = b.Add("resource", "Crane", ("count", 1, ""));
        string hook = b.Add("seize", "Hook", ("resource", crane, ""));
        b.Line(create, hook, b.Add("process", "Lift", (ProcessActions.Field, ProcessActions.Delay, ""), ("work", 40, "s")),
            b.Add("release", "Drop", ("resource", crane, "")), b.Add("dispose", "Out", ("countAs", "output", "")));
        var doc = b.Doc(Hours, 0, 1);
        var result = Experiment.Run(doc);
        var waiting = result.Measures.Single(m => m.Kind == MeasureKind.PartsWaiting && m.Key == new Structure(doc).KeyOf(hook));
        Check.That("A Seize measures its queue too", Near(waiting.Value.Mean, 36 * 40 / Seconds), $"{waiting.Value.Mean}");
        var all = result.Entities[0];
        Check.That("Waiting at a Seize and working in a Delay count in the part's time", Near(all.WaitingSeconds?.Mean, 20) && Near(all.WorkingSeconds?.Mean, 40)
            && Near(all.TotalSeconds?.Mean, 60), $"{all.WaitingSeconds?.Mean} waiting, {all.WorkingSeconds?.Mean} working");
    }

    /// A part a minute is sawn for 20 s as Raw, becomes Cut, and is sanded for 30 s.
    private static void TypeChanges()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 60, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(create, CreateArrivals.EntityType, Value.Choice("Raw"));
        string mark = b.Add("assign", "Mark");
        b.Editor.SetValue(mark, "lines", Value.Choice("Entity.Type = \"Cut\""));
        b.Line(create, b.Station("Saw", 20), mark, b.Station("Sand", 30), b.Add("dispose", "Out", ("countAs", "output", "")));
        var result = Experiment.Run(b.Doc(Hours, 0, 1));
        var types = result.Entities.ToDictionary(e => e.Type ?? "(all)");
        Check.That("Lines for all parts, Cut and Raw, in that order", result.Entities.Select(e => e.Type ?? "(all)").SequenceEqual(["(all)", "Cut", "Raw"]));
        Check.That("A part counts in under the type it was made with, and out under the type it left with",
            types["Raw"].In.Mean == 60 && types["Raw"].Out.Mean == 0 && types["Cut"].In.Mean == 0 && types["Cut"].Out.Mean == 60 && types["(all)"].Out.Mean == 60,
            $"Raw {types["Raw"].In.Mean} in, {types["Raw"].Out.Mean} out; Cut {types["Cut"].In.Mean} in, {types["Cut"].Out.Mean} out");
        Check.That("Work in process moves with the part when its type changes: 20 s as Raw and 30 s as Cut in every minute",
            Near(types["Raw"].WorkInProcess.Mean, 60 * 20 / Seconds) && Near(types["Cut"].WorkInProcess.Mean, 60 * 30 / Seconds)
            && Near(types["(all)"].WorkInProcess.Mean, 60 * 50 / Seconds), $"Raw {types["Raw"].WorkInProcess.Mean}, Cut {types["Cut"].WorkInProcess.Mean}");
        Check.That("Times count under the type a part left with", types["Raw"].TotalSeconds == null && Near(types["Cut"].TotalSeconds?.Mean, 50)
            && Near(types["Cut"].WorkingSeconds?.Mean, 50));
    }

    /// The two jobs, with a warm-up of 1850 s: only what happens after it counts.
    private static void Warmup()
    {
        var (b, _, _) = TwoJobs();
        var result = Experiment.Run(b.Doc(Hours, 1850 / 3600.0, 1));
        var all = result.Entities[0];
        // In: the arrivals from 1900 s to 5400 s. Out: the second job of 1800 s at 1880 s, all of 1900 s to 5300 s, and the
        // first of 5400 s at the end, 5440 s.
        Check.That("Parts in and out after the warm-up", all.In.Mean == 72 && all.Out.Mean == 72, $"{all.In.Mean} in, {all.Out.Mean} out");
        Check.That("Their time in the model counts from when they were made, also before the warm-up ended",
            Near(all.TotalSeconds?.Mean, 60) && all.MinimumSeconds == 40 && all.MaximumSeconds == 80, $"{all.TotalSeconds?.Mean} s");
        Check.That("Work in process is averaged over the measured time only", Near(all.WorkInProcess.Mean, (30 + 35 * 120 + 80) / Seconds), $"{all.WorkInProcess.Mean}");
    }
}
