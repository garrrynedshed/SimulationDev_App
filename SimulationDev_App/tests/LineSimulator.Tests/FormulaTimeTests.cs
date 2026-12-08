using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// As in Arena, every time field takes an expression: travel, changeover, breakdown and repair times as well as work,
/// cycle and arrival times.
internal static class FormulaTimeTests
{
    internal static void Run()
    {
        Check.Title("Formulas in every time field: Travel");
        Travel();
        Check.Title("Formulas in every time field: Station changeovers, breakdowns and repairs");
        Changeovers();
        Breakdowns();
    }

    private static Simulation Hour(ModelDoc doc)
    {
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 3600);
        return sim;
    }
    private static bool Faulted(ModelDoc doc, string id, string field, bool missing) =>
        Checker.Check(doc).Any(p => p.Id == id && p.Faults.Any(f => f.Field == field && f.Missing == missing));
    private static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }
    /// A time's formula, kept as the properties panel keeps it: text, in seconds.
    private static Value Formula(string text) => new(null, text, "s");
    private static string Show(Observations? o) => o == null ? "nothing" : $"{o.Count} values, {o.Minimum} to {o.Maximum}, {o.Mean} on average";

    /// Three parts at the start, whose Size an Assign sets to 10, 20 and 30.
    private static (ModelTests.Builder Builder, string Sized) SizedParts()
    {
        var b = new ModelTests.Builder();
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Size number"));
        string parts = b.Add("create", "Parts", ("arrivals", "distribution", ""), ("interval", 3600, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(parts, CreateArrivals.PerArrival, Value.Choice("3"));
        b.Editor.SetValue(parts, CreateArrivals.Max, Value.Choice("1"));
        string sized = b.Add("assign", "Size", ("lines", "Size = PartNumber * 10", ""));
        b.Line(parts, sized);
        return (b, sized);
    }

    private static void Travel()
    {
        var (b, sized) = SizedParts();
        string route = b.Add(ElementTypes.Travel, "Aisle", ("travelTime", 12, "s"));
        string trip = b.Add("record", "Trip", ("recordType", RecordBlock.Expression, ""), ("expression", "TNOW - Entity.CreateTime", ""));
        b.Line(sized, route, trip, b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Travel model is ready");
        Check.That("A travel time is the same for every trip unless chosen otherwise, which older versions can still open",
            doc.Find(route)!.Choice("travelTimeVaries") == ElementTypes.Same && !ModelFile.Write(doc).Contains("travelTimeVaries", StringComparison.Ordinal));
        Check.That("The same for every trip: 12 s each", Hour(doc).Statistics.Tally("Trip") is { Count: 3, Minimum: 12, Maximum: 12 });

        b.Editor.SetValue(route, "travelTimeVaries", Value.Choice("formula"));
        Check.That("Switching to a formula keeps the time as the formula", Checker.Check(b.Editor.Doc).Count == 0
            && Hour(b.Doc(1, 0, 1)).Statistics.Tally("Trip") is { Count: 3, Minimum: 12, Maximum: 12 });
        b.Editor.SetValue(route, "travelTime", Value.Blank);
        Check.That("A blank formula is asked for", Faulted(b.Editor.Doc, route, "travelTime", missing: true));
        b.Editor.SetValue(route, "travelTime", Formula("Weight"));
        Check.That("A formula with a name that is not declared is refused", Faulted(b.Editor.Doc, route, "travelTime", missing: false));
        b.Editor.SetValue(route, "travelTime", Formula("Size"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "A travel time formula is ready");
        var tally = Hour(doc).Statistics.Tally("Trip");
        Check.That("Each part travels for its Size in seconds, which the Assign just before it set: 10, 20 and 30 s",
            tally is { Count: 3, Minimum: 10, Maximum: 30, Mean: 20 }, Show(tally));
        string key = new Structure(doc).KeyOf(route);
        var trips = AnimationPreview.Capture(doc).Frames.SelectMany(f => f.Movements).Where(m => m.Kind == AnimationMovementKind.Entered && m.Key == key)
            .Select(m => m.TransitEndMicroseconds - m.Microseconds).ToList();
        Check.That("The animation shows each trip ending when it does", trips.SequenceEqual([10_000_000L, 20_000_000L, 30_000_000L]),
            string.Join(", ", trips));
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("The formula survives saving and opening", reopened.Find(route)!.Choice("travelTimeVaries") == "formula"
            && new Structure(reopened).Signature == new Structure(doc).Signature);

        b.Editor.SetValue(route, "travelTime", Formula("Size - 15"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A trip time below 0 stops the run, naming the Travel and its time", problem?.Problem.Text.StartsWith(
            "Aisle, travel time 'Size - 15': It came out as -5 s. Times cannot be negative.", StringComparison.Ordinal) == true, problem?.Message ?? "no problem");

        b.Editor.SetValue(route, "travelTimeVaries", Value.Choice(ElementTypes.Random));
        b.Editor.SetValue(route, "travelTime", new(12, "", "s"));
        var random = Hour(b.Doc(1, 0, 1)).Statistics.Tally("Trip");
        Check.That("Random, on average: each trip takes its own time", random is { Count: 3 } && random.Minimum < random.Maximum, Show(random));
    }

    private static void Changeovers()
    {
        // Each part takes 10 s. After each one, a changeover as long as that part's Size.
        var (b, sized) = SizedParts();
        string press = b.Station("Press", 10);
        b.Line(sized, press, b.Add("record", "Done", ("recordType", RecordBlock.Expression, ""), ("expression", "TNOW", "")), b.Add("dispose", "Out"));
        b.Editor.SetAttached(press, ElementTypes.Changeover, true);
        b.Editor.SetValue(press, "changeoverEvery", new(1));
        b.Editor.SetValue(press, "changeoverVaries", Value.Choice("formula"));
        b.Editor.SetValue(press, "changeover", Formula("Size"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A changeover formula is ready");
        var done = Hour(doc).Statistics.Tally("Done");
        Check.That("A changeover formula reads the part that just left: changeovers of 10 s and 20 s, so parts leave at 10, 30 and 60 s",
            done is { Count: 3, Minimum: 10, Maximum: 60, Mean: { } mean } && Math.Abs(mean - 100.0 / 3) < 1e-9, Show(done));
    }

    private static void Breakdowns()
    {
        // One part, with 100 s of work.
        var b = new ModelTests.Builder();
        string one = b.Add("create", "One", ("arrivals", "distribution", ""), ("interval", 3600, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(one, CreateArrivals.Max, Value.Choice("1"));
        string mill = b.Station("Mill", 100);
        b.Line(one, mill, b.Add("record", "Done", ("recordType", RecordBlock.Expression, ""), ("expression", "TNOW", "")), b.Add("dispose", "Out"));
        b.Editor.SetAttached(mill, ElementTypes.Breakdown, true);
        var station = b.Editor.Doc.Find(mill)!;
        Check.That("Breakdowns and repairs are random unless chosen otherwise, as they always were, which older versions can still open",
            station.Choice("breakdownEveryVaries") == ElementTypes.Random && station.Choice("repairVaries") == ElementTypes.Random
            && !ModelFile.Write(b.Doc(1, 0, 1)).Contains("Varies\": \"random", StringComparison.Ordinal));
        b.Editor.SetValue(mill, "breakdownEvery", new(30, "", "s"));
        b.Editor.SetValue(mill, "breakdownEveryVaries", Value.Choice(ElementTypes.Same));
        b.Editor.SetValue(mill, "repair", new(5, "", "s"));
        b.Editor.SetValue(mill, "repairVaries", Value.Choice(ElementTypes.Same));
        Ready(b.Doc(1, 0, 1), "Regular breakdowns are ready");
        var done = Hour(b.Doc(1, 0, 1)).Statistics.Tally("Done");
        Check.That("The same every time: down for 5 s after every 30 s of work, so the part is done at 115 s", done is { Count: 1, Mean: 115 }, Show(done));

        b.Editor.SetValue(mill, "repairVaries", Value.Choice("formula"));
        b.Editor.SetValue(mill, "repair", Formula("TNOW / 10"));
        done = Hour(b.Doc(1, 0, 1)).Statistics.Tally("Done");
        // Down at 30 s for 3 s, at 63 s for 6.3 s, and at 99.3 s for 9.93 s.
        Check.That("A repair formula is worked out at each breakdown: the part is done at 119.23 s", done is { Count: 1, Mean: { } repaired }
            && Math.Abs(repaired - 119.23) < 1e-6, Show(done));
        b.Editor.SetValue(mill, "breakdownEveryVaries", Value.Choice("formula"));
        b.Editor.SetValue(mill, "breakdownEvery", Formula("20 + TNOW / 10"));
        Ready(b.Doc(1, 0, 1), "Breakdown and repair formulas are ready");
        done = Hour(b.Doc(1, 0, 1)).Statistics.Tally("Done");
        Check.That("So is a formula for the working time to each breakdown: the part is done at 124.66 s", done is { Count: 1, Mean: { } broken }
            && Math.Abs(broken - 124.659522) < 1e-5, Show(done));
        b.Editor.SetValue(mill, "breakdownEvery", Formula("0"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A working time to a breakdown of 0 stops the run, and says why", problem?.Problem.Text.Contains("Mill: the working time to a breakdown came out as 0 s") == true,
            problem?.Message ?? "no problem");
    }
}
