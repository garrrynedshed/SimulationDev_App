using LineSimulator.Engine;
using LineSimulator.Model;
using Element = LineSimulator.Engine.Element;

namespace LineSimulator.Tests;

/// Arena's Basic Process modules and options beyond what the original elements offered.
internal static class BasicProcessTests
{
    internal static void Run()
    {
        Check.Title("Basic Process: N-way Decide");
        NWayDecide();
        Check.Title("Basic Process: Record");
        Record();
        Check.Title("Basic Process: Batch and Separate");
        BatchAndSeparate();
        Check.Title("Basic Process: Create options");
        CreateOptions();
        Check.Title("Basic Process: Process actions, queue order and resource sets");
        ProcessActionsAndQueues();
    }

    /// Notes which part starts work, in order, and with which resource.
    private sealed class Starts : ISimulationListener
    {
        public readonly List<(long Part, string Resource)> Started = [];
        public void WorkStarted(Part part, Process at, long microseconds) => Started.Add((part.Id, part.HeldResource?.Key ?? ""));
    }

    /// Notes each part as it is made.
    private sealed class Arrivals : ISimulationListener
    {
        public readonly List<(long Microseconds, string Type)> Made = [];
        public void PartCreated(Part part, Element at, long microseconds) => Made.Add((microseconds, part.EntityType));
    }

    private static string Output(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "output", ""));
    private static string Neither(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "neither", ""));
    private static long Entered(Simulation sim, Structure s, string id) => ((Element)sim[s.KeyOf(id)]).Entered;
    private static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }

    private static void NWayDecide()
    {
        // By chance: 20%, 30% and the remaining 50% to Else.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 10, "s"));
        string decide = b.Add("decide", "Route");
        string a = Output(b, "A"), c = Neither(b, "C"), d = Neither(b, "D");
        b.Line(create, decide, a);
        b.Editor.Connect(decide, 1, d);
        b.Editor.SetValue(decide, "decideMode", Value.Choice("nchance"));
        var labels = b.Editor.Doc.Find(decide)!.ExitLabels;
        Check.That("Switching to N ways keeps Yes on the first branch and No on Else",
            labels.SequenceEqual(["Branch 1", "Else"]) && b.Editor.Doc.Find(decide)!.To.SequenceEqual([a, d]), string.Join(",", labels));
        b.Editor.SetValue(decide, "chances", Value.Choice("20\n30"));
        var route = b.Editor.Doc.Find(decide)!;
        Check.That("A second branch adds an exit before Else", route.ExitLabels.SequenceEqual(["20%", "30%", "Else"])
            && route.To.SequenceEqual([a, null, d]), string.Join(",", route.To.Select(t => t ?? "-")));
        Check.That("The new exit must be connected", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "to1" && f.Fix.Contains("\"30%\""))));
        b.Editor.Connect(decide, 1, c);
        var doc = b.Doc(200, 0, 1);
        Ready(doc, "N-way by chance is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("N-way Decide survives saving and opening", reopened.Find(decide)!.To.SequenceEqual(doc.Find(decide)!.To)
            && new Structure(reopened).Signature == new Structure(doc).Signature);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 200 * 3600);
        double total = sim.Created;
        double[] shares = [Entered(sim, structure, a) / total, Entered(sim, structure, c) / total, Entered(sim, structure, d) / total];
        Check.That("Parts split 20%, 30% and 50%", Math.Abs(shares[0] - .2) < .01 && Math.Abs(shares[1] - .3) < .01 && Math.Abs(shares[2] - .5) < .01,
            string.Join(", ", shares.Select(x => x.ToString("0.000"))));

        foreach (var (chances, says) in new[] { ("60\n50", "more than 100"), ("20\nlots", "Line 2"), ("-5", "Line 1") })
        {
            b.Editor.SetValue(decide, "chances", Value.Choice(chances));
            Check.That($"Percents \"{chances.Replace('\n', ',')}\" are refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "chances" && f.Fix.Contains(says))));
        }

        // By condition: the first true condition wins, Else takes the rest.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 10, "s"));
        string assign = b.Add("assign", "Kind");
        b.Editor.SetValue(assign, "lines", Value.Choice("K = MOD(Entity.SerialNumber, 4)"));
        decide = b.Add("decide", "Route", ("decideMode", "ncondition", ""));
        b.Editor.SetValue(decide, "conditions", Value.Choice("K == 0\nK <= 1"));
        a = Output(b, "Zero"); c = Neither(b, "One"); d = Neither(b, "Rest");
        b.Line(create, assign, decide, a);
        b.Editor.Connect(decide, 1, c);
        b.Editor.Connect(decide, 2, d);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute K number"));
        doc = b.Doc(10, 0, 1);
        Ready(doc, "N-way by condition is ready");
        Check.Same("Its exits are If 1, If 2 and Else", "If 1,If 2,Else", string.Join(",", doc.Find(decide)!.ExitLabels));
        structure = new Structure(doc);
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 10 * 3600);
        long zero = Entered(sim, structure, a), one = Entered(sim, structure, c), rest = Entered(sim, structure, d);
        Check.That("Conditions are checked in order", zero > 0 && Math.Abs(zero - one) <= 1 && Math.Abs(rest - 2 * zero) <= 2, $"{zero}, {one}, {rest}");
        b.Editor.SetValue(decide, "conditions", Value.Choice("K == 0\nMissing > 1"));
        Check.That("An unknown name in a condition is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "conditions" && f.Fix.Contains("Missing"))));
        b.Editor.SetValue(decide, "conditions", Value.Blank);
        Check.That("A Decide without conditions asks for one", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "conditions" && f.Missing)));
        b.Editor.SetValue(decide, "decideMode", Value.Choice("percent"));
        Check.That("Back to two ways keeps the first branch and Else", b.Editor.Doc.Find(decide)!.To.SequenceEqual([a, d]));

        var json = System.Text.Json.Nodes.JsonNode.Parse(ModelFile.Write(doc))!;
        json["simulation"]!["elements"]!.AsArray().First(e => (string?)e!["id"] == decide)!["to"]!.AsArray().RemoveAt(1);
        Check.That("A file whose connections do not match the branches is refused", Check.Throws<ModelFileException>(() => ModelFile.Read(json.ToJsonString())) != null);
        string twoWay = ModelFile.Write(doc with { Elements = [b.Editor.Doc.Find(decide)!] });
        Check.That("A two-way Decide still saves without the new fields", !twoWay.Contains("\"chances\"") && !twoWay.Contains("\"conditions\""));
    }

    private static void Record()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 30, "s"));
        string count = b.Add("record", "Count in", ("recordType", "count", ""));
        b.Editor.SetValue(count, "statistic", Value.Choice("Arrivals"));
        string press = b.Station("Press", 20);
        string flow = b.Add("record", "Flow time", ("recordType", "interval", ""));
        b.Editor.SetValue(flow, "since", Value.Choice("Entity.CreateTime"));
        string gap = b.Add("record", "Gap", ("recordType", "between", ""));
        string weight = b.Add("record", "Weigh", ("recordType", "expression", ""));
        b.Editor.SetValue(weight, "expression", Value.Choice("1 + MOD(Entity.SerialNumber, 2)"));
        b.Editor.SetValue(weight, "statistic", Value.Choice("Weight"));
        string half = b.Add("record", "Count weight", ("recordType", "count", ""));
        b.Editor.SetValue(half, "value", Value.Choice("0.5"));
        b.Editor.SetValue(half, "statistic", Value.Choice("Arrivals"));
        string done = Output(b, "Done");
        b.Line(create, count, press, flow, gap, weight, half, done);
        var doc = b.Doc(10, 1, 3);
        if (!Ready(doc, "Model with Record elements is ready")) return;

        // One repeat, compared with values worked out independently as parts pass.
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        long passed = 0, gaps = 0;
        double flowSum = 0, gapSum = 0, weightSum = 0;
        double? lastPass = null;
        sim[structure.KeyOf(half)].InsertAfter(new Assign(sim, "Watch", p =>
        {
            if (sim.Recording)
            {
                passed++;
                flowSum += sim.Seconds - p.CreatedAt / 1e6;
                weightSum += 1 + p.Id % 2;
                if (lastPass is double previous) { gaps++; gapSum += sim.Seconds - previous; }
            }
            lastPass = sim.Seconds;
        }));
        long counted = 0;
        sim[structure.KeyOf(count)].InsertAfter(new Assign(sim, "Watch count", _ => { if (sim.Recording) counted++; }));
        sim.Run(3600, 10 * 3600);
        var stats = sim.Statistics;
        Check.That("A counter adds its value for each part after the warm-up", stats.CounterValue("Arrivals") == counted + 0.5 * passed,
            $"{stats.CounterValue("Arrivals")} = {counted} + {passed}/2");
        Check.That("Time interval records the time since Entity.CreateTime", stats.Tally("Flow time") is { } f && f.Count == passed && Math.Abs(f.Sum - flowSum) < 1e-6,
            $"{stats.Tally("Flow time")?.Count} of {passed}");
        Check.That("Time between records the gaps between parts", stats.Tally("Gap") is { } g && g.Count == gaps && Math.Abs(g.Sum - gapSum) < 1e-6);
        Check.That("Expression records the formula", stats.Tally("Weight") is { } w && w.Count == passed && w.Sum == weightSum && w.Minimum == 1 && w.Maximum == 2);

        var result = Experiment.Run(doc);
        Check.Same("The result lists every counter and tally", "Arrivals,Flow time,Gap,Weight", string.Join(",", result.Statistics.Select(x => x.Name)));
        var arrivals = result.Statistics[0];
        Check.That("A counter's average is over the repeats", arrivals.IsCounter && arrivals.Repeats == 3 && arrivals.Value is { HasInterval: true } e
            && e.Low <= e.Mean && e.Mean <= e.High && arrivals.Minimum <= e.Mean && e.Mean <= arrivals.Maximum);
        var weight3 = result.Statistics.Single(x => x.Name == "Weight");
        Check.That("A tally's average is the average of each repeat's average", !weight3.IsCounter && weight3.Value!.Mean > 1.4 && weight3.Value.Mean < 1.6
            && weight3.Minimum == 1 && weight3.Maximum == 2 && weight3.Observations > 3000, $"{weight3.Value?.Mean} from {weight3.Observations}");
        var copy = System.Text.Json.JsonSerializer.Deserialize<RunResult>(ModelTests.Json(result))!;
        Check.That("Recorded statistics travel from the worker", copy.Statistics.Count == 4 && copy.Statistics[3] == result.Statistics[3]);

        b.Editor.SetValue(weight, "statistic", Value.Choice("arrivals"));
        Check.That("One name cannot be both a counter and a tally", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "statistic" && f.Fix.Contains("already a counter"))));
        b.Editor.SetValue(weight, "statistic", Value.Choice("Weight"));
        b.Editor.SetValue(half, "value", Value.Choice("TAVG(Arrivals)"));
        Check.That("TAVG needs a tally", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Fix.Contains("no Record element collects a tally named 'Arrivals'"))));
        b.Editor.SetValue(half, "value", Value.Choice("TNUM(Gap) + TAVG(\"Flow time\") + NC(Arrivals) >= 0"));
        Ready(b.Editor.Doc, "TNUM, TAVG and NC accept names of Record statistics");
        b.Editor.SetValue(flow, "since", Value.Blank);
        Check.That("Time interval asks for its start time", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "since" && f.Missing)));
        Check.That("Record names appear among the formula names", ModelFormulas.Names(doc).Contains("NC(Arrivals)") && ModelFormulas.Names(doc).Contains("TAVG(Weight)"));

        // NC during the run: counters count during the warm-up too, and start again from 0 when it ends.
        foreach (double warmup in new[] { 0.0, 1.0 })
        {
            b = new ModelTests.Builder();
            create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 30, "s"));
            count = b.Add("record", "Arrivals", ("recordType", "count", ""));
            string decide = b.Add("decide", "First ten?", ("decideMode", "formula", ""));
            b.Editor.SetValue(decide, "condition", Value.Choice("NC(Arrivals) <= 10"));
            string early = Neither(b, "Early");
            press = b.Station("Press", 20);
            done = Output(b, "Done");
            b.Line(create, count, decide, early);
            b.Line(press, done);
            b.Editor.Connect(decide, 1, press);
            doc = b.Doc(5, warmup, 1);
            Ready(doc, "Model reading NC is ready");
            structure = new Structure(doc);
            sim = Experiment.Build(doc, 0);
            sim.Run(warmup * 3600, 5 * 3600);
            long expected = warmup == 0 ? 10 : 20;
            Check.Same($"NC reads the counter during the run, warm-up {warmup} h", expected, Entered(sim, structure, early));
        }
    }

    private static void BatchAndSeparate()
    {
        // Temporary batches of four go through an oven together, then come apart.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s"));
        string weigh = b.Add("assign", "Weigh");
        b.Editor.SetValue(weigh, "lines", Value.Choice("W = 1 + MOD(Entity.SerialNumber, 3)"));
        string batch = b.Add("batch", "Load", ("batchSize", 4, ""), ("saveCriterion", "sum", ""));
        b.Editor.SetValue(batch, "batchEntityType", Value.Choice("Tray"));
        string load = b.Add("record", "Load weight", ("recordType", "expression", ""));
        b.Editor.SetValue(load, "expression", Value.Choice("W"));
        string oven = b.Station("Oven", 60);
        string split = b.Add("separate", "Unload", ("separateType", "split", ""));
        string done = Output(b, "Done");
        b.Line(create, weigh, batch, load, oven, split, done);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute W number"));
        Check.Same("Splitting a batch leaves one exit", 1, b.Editor.Doc.Find(split)!.To.Length);
        var doc = b.Doc(10, 0, 1);
        if (!Ready(doc, "Model with a temporary batch is ready")) return;
        Check.That("Batch and Separate survive saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == new Structure(doc).Signature);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        int restored = 0, wrongSerial = 0, wrongType = 0;
        sim[structure.KeyOf(batch)].InsertAfter(new Assign(sim, "Tray?", p => { if (p.EntityType != "Tray") wrongType++; }));
        var watch = new Assign(sim, "Watch", p => { restored++; if (p.SerialNumber != p.Id || p.EntityType != "") wrongSerial++; });
        sim[structure.KeyOf(split)].InsertAfter(watch);
        sim.Run(0, 10 * 3600);
        long trays = ((Element)sim[structure.KeyOf(oven)]).Entered, outParts = Entered(sim, structure, done);
        Check.That("Four parts make a batch and come out together", trays > 100 && outParts % 4 == 0 && restored == outParts && outParts >= 4 * (trays - 1), $"{trays} trays, {outParts} parts out");
        Check.That("A batch is a new entity of the type given; its parts keep their own", wrongType == 0 && wrongSerial == 0);
        Check.That("Every part is accounted for", sim.Created == sim.Disposed + sim.Consumed + sim.Stored + sim.Inside && sim.Consumed == outParts / 4 && sim.Stored % 4 == 0,
            $"{sim.Created} = {sim.Disposed} + {sim.Consumed} + {sim.Stored} + {sim.Inside}");
        var weights = sim.Statistics.Tally("Load weight")!;
        Check.That("Sum adds the attribute over the batch", weights.Minimum >= 4 && weights.Maximum <= 12 && Math.Abs(weights.Mean!.Value - 8) < 0.2, $"{weights.Mean:0.###}");

        var result = Experiment.Run(doc with { Settings = doc.Settings.SetItem("repeats", new(2)) });
        Check.That("Results balance with batches", result.PartsIn == result.PartsOut + result.PartsInside + result.PartsEnded + result.PartsInBatches && result.PartsEnded > 0,
            $"{result.PartsIn} = {result.PartsOut} + {result.PartsInside} + {result.PartsEnded} + {result.PartsInBatches}");
        Check.That("Parts waiting in a batch are measured", result.Measures.Any(m => m.Kind == MeasureKind.PartsInBuffer && m.Key == structure.KeyOf(batch)));

        var traced = Experiment.Build(doc, 0);
        var trace = traced.RunWithAnimationTrace(0, 3600)!;
        var moves = trace.Frames.SelectMany(f => f.Movements).ToList();
        Check.That("Animation shows parts going into a batch and coming out again",
            moves.Any(m => m.Kind == AnimationMovementKind.Disposed && m.Key == structure.KeyOf(batch))
            && moves.Any(m => m.Kind == AnimationMovementKind.Created && m.Key == structure.KeyOf(split)));

        // The save criterion decides which values a permanent batch keeps.
        foreach (var (save, minimum) in new[] { ("first", 1.0), ("last", 2.0), ("sum", 3.0), ("product", 2.0) })
        {
            b = new ModelTests.Builder();
            create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s"));
            weigh = b.Add("assign", "Number");
            b.Editor.SetValue(weigh, "lines", Value.Choice("W = Entity.SerialNumber"));
            batch = b.Add("batch", "Pair", ("batchType", "permanent", ""), ("batchSize", 2, ""), ("saveCriterion", save, ""));
            load = b.Add("record", "Kept", ("recordType", "expression", ""));
            b.Editor.SetValue(load, "expression", Value.Choice("W"));
            done = Output(b, "Done");
            b.Line(create, weigh, batch, load, b.Station("Press", 30), done);
            b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute W number"));
            doc = b.Doc(2, 0, 1);
            Ready(doc, $"Permanent batch keeping the {save} is ready");
            structure = new Structure(doc);
            sim = Experiment.Build(doc, 0);
            sim.Run(0, 2 * 3600);
            Check.That($"Save criterion {save}: the first batch keeps {minimum}", sim.Statistics.Tally("Kept")!.Minimum == minimum, $"{sim.Statistics.Tally("Kept")!.Minimum}");
            if (save == "first")
                Check.That("A permanent batch ends its parts", sim.Consumed == 2 * ((Element)sim[structure.KeyOf(batch)]).Produced && sim.Stored == 0
                    && sim.Created == sim.Disposed + sim.Consumed + sim.Inside);
        }

        // Batching by value: only parts of the same color go together.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s"));
        weigh = b.Add("assign", "Paint");
        b.Editor.SetValue(weigh, "lines", Value.Choice("Color = PICK(50, \"Red\", 50, \"Blue\")"));
        batch = b.Add("batch", "Pair", ("batchSize", 2, ""), ("batchRule", "attribute", ""));
        string count = b.Add("record", "Waiting", ("recordType", "expression", ""));
        split = b.Add("separate", "Apart", ("separateType", "split", ""));
        done = Output(b, "Done");
        b.Line(create, weigh, batch, count, split, done);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Color text"));
        Check.That("Batching by value asks which value", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "batchBy" && f.Missing)));
        b.Editor.SetValue(batch, "batchBy", Value.Choice("Color"));
        b.Editor.SetValue(count, "expression", Value.Choice("NQ(Pair)"));
        doc = b.Doc(5, 0, 1);
        Ready(doc, "Model batching by color is ready");
        structure = new Structure(doc);
        sim = Experiment.Build(doc, 0);
        var colors = new List<string>();
        var data = new ModelFormulas(doc, sim, structure);
        var color = data.Reader("Color");
        sim[structure.KeyOf(split)].InsertAfter(new Assign(sim, "Look", p => colors.Add((string)color(p)!)));
        sim.Run(0, 5 * 3600);
        Check.That("Parts of one batch share their color", colors.Count > 100 && colors.Chunk(2).All(pair => pair.Length == 2 && pair[0] == pair[1]), $"{colors.Count} parts");
        var queue = sim.Statistics.Tally("Waiting")!;
        Check.That("NQ of a Batch counts the parts still waiting for theirs", queue.Minimum == 0 && queue.Maximum <= 2, $"{queue.Minimum} to {queue.Maximum}");

        // Copies leave by Duplicate and keep the original's serial number and values.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s"));
        weigh = b.Add("assign", "Number");
        b.Editor.SetValue(weigh, "lines", Value.Choice("W = Entity.SerialNumber"));
        string copy = b.Add("separate", "Copy");
        b.Editor.SetValue(copy, "copies", Value.Choice("2.9"));
        string originals = Output(b, "Originals"), copies = Neither(b, "Copies");
        b.Line(create, weigh, copy, originals);
        b.Editor.Connect(copy, 1, copies);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute W number"));
        doc = b.Doc(5, 0, 1);
        Ready(doc, "Model with copies is ready");
        structure = new Structure(doc);
        sim = Experiment.Build(doc, 0);
        data = new ModelFormulas(doc, sim, structure);
        var w = data.Reader("W");
        int sameSerial = 0, seen = 0;
        sim[structure.KeyOf(copy)].InsertAfter(new Assign(sim, "Look", p => { seen++; if (p.SerialNumber != p.Id && (double)w(p)! == p.SerialNumber) sameSerial++; }), 1);
        sim.Run(0, 5 * 3600);
        Check.That("Each part leaves with two copies (2.9 is cut to 2)", Entered(sim, structure, copies) == 2 * Entered(sim, structure, originals) && seen == Entered(sim, structure, copies),
            $"{Entered(sim, structure, originals)} originals, {Entered(sim, structure, copies)} copies");
        Check.That("Copies keep Entity.SerialNumber and attributes", sameSerial == seen && seen > 0);
        b.Editor.SetValue(copy, "separateType", Value.Choice("split"));
        Check.That("Switching to split keeps the Original connection", b.Editor.Doc.Find(copy)!.To.SequenceEqual([originals]));

        // Mistakes stop the run with a clear message.
        b = new ModelTests.Builder();
        b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s")), b.Add("separate", "Apart", ("separateType", "split", "")), Output(b, "Done"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("Splitting a part that is not a batch is explained", problem?.Message.Contains("is not a temporary batch") == true, problem?.Message ?? "no problem");
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 20, "s"));
        string pool = b.Add("resource", "Crane", ("count", 2, ""));
        string seize = b.Add("seize", "Hook", ("resource", pool, ""));
        batch = b.Add("batch", "Pair", ("batchType", "permanent", ""), ("batchSize", 2, ""));
        b.Line(create, seize, batch, Output(b, "Done"));
        problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A part cannot end in a batch while holding a resource", problem?.Message.Contains("still holding a resource") == true, problem?.Message ?? "no problem");
    }

    private static bool Near(string what, double expected, double actual, double tolerance) =>
        Check.That(what, Math.Abs(actual - expected) <= tolerance, $"expected {expected} +/-{tolerance}; actual {actual}");

    private static void CreateOptions()
    {
        // Entity type and parts per arrival: an arrival every minute, three parts each.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "Orders", ("arrivals", "distribution", ""), ("interval", 60, "s"));
        b.Editor.SetValue(create, CreateArrivals.EntityType, Value.Choice("Rush"));
        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("3"));
        b.Line(create, Output(b, "Done"));
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Limit number = 7"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Model with an entity type and parts per arrival is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Create options survive saving and opening", reopened.Find(create)!.Choice(CreateArrivals.PerArrival) == "3"
            && reopened.Find(create)!.Choice(CreateArrivals.EntityType) == "Rush" && new Structure(reopened).Signature == new Structure(doc).Signature);
        var made = new Arrivals();
        var sim = Experiment.Build(doc, 0, made);
        sim.Run(0, 3600);
        var source = (Create)sim[new Structure(doc).KeyOf(create)];
        Check.That("Three parts come at each arrival", source.Arrivals == 60 && sim.Created == 180, $"{source.Arrivals} arrivals, {sim.Created} parts");
        Check.That("Its parts take the Create's entity type", made.Made.Count == 180 && made.Made.All(m => m.Type == "Rush"));

        foreach (var (most, parts) in new[] { ("25", 75L), ("Limit", 21L), ("Infinite", 180L), ("0", 0L) })
        {
            b.Editor.SetValue(create, CreateArrivals.Max, Value.Choice(most));
            doc = b.Doc(1, 0, 1);
            sim = Experiment.Build(doc, 0);
            sim.Run(0, 3600);
            Check.That($"Stop after {most} arrivals", Checker.Check(doc).Count == 0 && sim.Created == parts, $"{sim.Created} parts");
        }
        b.Editor.SetValue(create, CreateArrivals.Max, Value.Choice("-1"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A negative limit stops the run with a clear message", problem?.Message.Contains("the most arrivals must be 0 or more") == true, problem?.Message ?? "no problem");
        b.Editor.SetValue(create, CreateArrivals.Max, Value.Blank);

        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("DISC(0.5, 1, 1.0, 2)"));
        sim = Experiment.Build(b.Doc(100, 0, 1), 0);
        sim.Run(0, 100 * 3600);
        Near("Parts per arrival is a formula, worked out at each arrival: 1 or 2 parts, 1.5 on average", 9000, sim.Created, 200);
        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("Lots"));
        Check.That("An unknown name in parts per arrival is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == CreateArrivals.PerArrival)));
        b.Editor.SetValue(create, CreateArrivals.PerArrival, Value.Choice("-2"));
        problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A negative number of parts stops the run", problem?.Message.Contains("must be from 0 to 1,000,000") == true, problem?.Message ?? "no problem");
        b.Editor.SetValue(create, CreateArrivals.EntityType, Value.Choice("\"Rush\""));
        Check.That("An entity type in quotes is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == CreateArrivals.EntityType && f.Fix.Contains("without quotes"))));

        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min"));
        b.Line(create, Output(b, "Out"));
        string text = ModelFile.Write(b.Doc(1, 0, 1));
        Check.That("A Create that does not use the options saves without them", new[] { CreateArrivals.PerArrival, CreateArrivals.Max,
            CreateArrivals.EntityType, CreateArrivals.ScheduleField }.All(key => !text.Contains($"\"{key}\"")));

        // An always-available Create with a limit makes that many parts, even with nothing to hold them back.
        b = new ModelTests.Builder();
        create = b.Add("create", "Jobs");
        string pool = b.Add("resource", "Fitter", ("count", 1, ""));
        string fit = b.Add("process", "Fit", ("resource", pool, ""), ("work", 1, "min"));
        b.Line(create, fit, Output(b, "Fitted"));
        Check.That("Without a limit, an endless supply of parts is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "arrivals")));
        b.Editor.SetValue(create, CreateArrivals.Max, Value.Choice("30"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "With a limit of 30, the jobs may all come at once");
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 3600);
        Check.That("Thirty jobs wait at the start and are done within the hour", sim.Created == 30 && sim.Disposed == 30, $"{sim.Created} made, {sim.Disposed} done");

        // Arrivals by formula, worked out again before each arrival.
        b = new ModelTests.Builder();
        create = b.Add("create", "Calls", ("arrivals", CreateArrivals.Formula, ""));
        b.Editor.SetValue(create, "interval", new Value(null, "IF(TNOW < 3600, 60, 600)", "s"));
        b.Line(create, Output(b, "Answered"));
        doc = b.Doc(2, 0, 1);
        Ready(doc, "Model with arrivals by formula is ready");
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 7200);
        Check.Same("The formula is worked out before each arrival: 60 calls in the first hour, 6 in the second", 66L, sim.Created);
        b.Editor.SetValue(create, "interval", new Value(null, "UNIF(30, 90)", "s"));
        sim = Experiment.Build(b.Doc(1000, 0, 1), 0);
        sim.Run(0, 1000 * 3600);
        Near("UNIF(30, 90) between arrivals gives one a minute", 60_000, sim.Created, 400);
        b.Editor.SetValue(create, "interval", new Value(5, "", "min"));
        Check.That("A formula must be in seconds", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "interval" && f.Fix.Contains("in seconds"))));
        b.Editor.SetValue(create, "interval", Value.Blank with { Unit = "s" });
        Check.That("A blank formula is asked for", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "interval" && f.Missing)));
        foreach (var (formula, says) in new[] { ("-5", "must be 0 s or more"), ("0", "times in a row") })
        {
            b.Editor.SetValue(create, "interval", new Value(null, formula, "s"));
            problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That($"A time between arrivals of {formula} s stops the run", problem?.Message.Contains(says) == true, problem?.Message ?? "no problem");
        }

        // Arrivals by schedule: at random, 60 an hour in the morning and 30 in the afternoon, every day.
        b = new ModelTests.Builder();
        create = b.Add("create", "Visitors", ("arrivals", CreateArrivals.Schedule, ""));
        b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Choice("08:00-12:00 60\n13:00-17:00 30"));
        b.Line(create, Output(b, "Seen"));
        doc = b.Doc(240, 0, 1);
        Ready(doc, "Model with arrivals by schedule is ready");
        Check.That("A schedule hides the time between arrivals and the first arrival", !doc.Find(create)!.ShownFields.Any(f => f.Key is "interval" or "firstArrival"));
        made = new Arrivals();
        sim = Experiment.Build(doc, 0, made);
        sim.Run(0, 240 * 3600);
        static double Hour(long microseconds, double start = 0) => (microseconds / 3.6e9 + start) % 24;
        int morning = made.Made.Count(m => Hour(m.Microseconds) is >= 8 and < 12), afternoon = made.Made.Count(m => Hour(m.Microseconds) is >= 13 and < 17);
        Check.That("No one arrives outside the periods", morning + afternoon == made.Made.Count, $"{made.Made.Count - morning - afternoon} outside");
        Near("60 an hour in the morning, over ten days", 2400, morning, 200);
        Near("30 an hour in the afternoon", 1200, afternoon, 140);

        b.Editor.SetValue(Editor.SettingsId, "scheduleClockStart", Value.Choice("06:00"));
        made = new Arrivals();
        sim = Experiment.Build(b.Doc(240, 0, 1), 0, made);
        sim.Run(0, 240 * 3600);
        Check.That("The schedule follows the clock time at which the run starts: nobody before 08:00, two hours in",
            made.Made.Count > 0 && made.Made[0].Microseconds >= 7_200_000_000 && made.Made.All(m => Hour(m.Microseconds, 6) is >= 8 and < 12 or >= 13 and < 17));
        b.Editor.SetValue(Editor.SettingsId, "scheduleClockStart", Value.Blank);

        b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Choice("22:00-02:00 10"));
        made = new Arrivals();
        sim = Experiment.Build(b.Doc(240, 0, 1), 0, made);
        sim.Run(0, 240 * 3600);
        Check.That("A period may cross midnight", made.Made.All(m => Hour(m.Microseconds) is >= 22 or < 2));
        Near("10 an hour for four hours a night", 400, made.Made.Count, 80);

        b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Choice("00:00-24:00 60"));
        made = new Arrivals();
        sim = Experiment.Build(b.Doc(100, 0, 1), 0, made);
        sim.Run(0, 100 * 3600);
        var gaps = made.Made.Zip(made.Made.Skip(1), (a, c) => (c.Microseconds - a.Microseconds) / 1e6).ToList();
        double mean = gaps.Average(), spread = Math.Sqrt(gaps.Sum(g => (g - mean) * (g - mean)) / (gaps.Count - 1));
        Check.That("A steady rate gives exponential gaps: mean and standard deviation both 60 s", Math.Abs(mean - 60) < 3 && Math.Abs(spread - 60) < 4,
            $"mean {mean:0.0} s, standard deviation {spread:0.0} s");

        foreach (var (lines, says) in new[] { ("8-12 60", "Line 1"), ("08:00-12:00 lots", "Line 1"), ("08:00-12:00 20\n09:00-09:00 5", "Line 2"),
            ("08:00-12:00 0", "at least one period"), ("25:00-26:00 5", "HH:mm"), ("08:00-12:00 2000000", "at most 1,000,000") })
        {
            b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Choice(lines));
            Check.That($"Schedule \"{lines.Replace('\n', ',')}\" is refused",
                Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == CreateArrivals.ScheduleField && f.Fix.Contains(says))));
        }
        b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Blank);
        Check.That("A blank schedule is asked for", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == CreateArrivals.ScheduleField && f.Missing)));

        // Faster arrivals are tested as a way to raise output, as for other random arrivals.
        b = new ModelTests.Builder();
        create = b.Add("create", "Orders", ("arrivals", CreateArrivals.Schedule, ""));
        b.Editor.SetValue(create, CreateArrivals.ScheduleField, Value.Choice("00:00-24:00 30"));
        pool = b.Add("resource", "Packer", ("count", 1, ""));
        b.Line(create, b.Add("process", "Pack", ("resource", pool, ""), ("work", 1, "min")), Output(b, "Packed"));
        var result = Experiment.Run(b.Doc(200, 0, 5));
        Check.That("Arrivals by schedule can limit output", result.IsClear && result.Limiting.Single() == Experiment.Arrivals, string.Join(", ", result.Limiting));
    }

    private static void ProcessActionsAndQueues()
    {
        // Delay: every part works at once, for its own time, without a resource.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 60, "s"));
        string soak = b.Add("process", "Soak", (ProcessActions.Field, ProcessActions.Delay, ""), ("work", 10, "min"));
        b.Line(create, soak, Output(b, "Out"));
        var doc = b.Doc(2, 0, 1);
        Ready(doc, "A Process that only works needs no resource");
        Check.That("It hides the resource, queue and interruption fields", !doc.Find(soak)!.ShownFields.Any(f => f.Key is "resource" or "resourceMode"
            or "units" or "additionalResources" or "priority" or ProcessActions.Ranking or "preemption" or "interruptible"));
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 7200);
        Check.That("Ten parts soak at once, each for ten minutes", sim.Disposed == 110 && ((Element)sim[structure.KeyOf(soak)]).Inside == 10,
            $"{sim.Disposed} out, {((Element)sim[structure.KeyOf(soak)]).Inside} soaking");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("The action survives saving and opening", ProcessActions.Of(reopened.Find(soak)!) == ProcessActions.Delay
            && new Structure(reopened).Signature == structure.Signature);
        var result = Experiment.Run(b.Doc(20, 0, 3));
        Check.That("A model with a Process that only works runs with repeats", result.Output.Mean > 0 && !result.Limiting.Contains(structure.KeyOf(soak)));

        // Seize Delay: the part keeps the crane after the work, while it is carried, until a Release gives it back.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 300, "s"));
        string crane = b.Add("resource", "Crane", ("count", 1, ""));
        string lift = b.Add("process", "Lift", (ProcessActions.Field, ProcessActions.SeizeDelay, ""), ("resource", crane, ""), ("work", 60, "s"));
        string carry = b.Add("travel", "Carry", ("travelTime", 120, "s"));
        string drop = b.Add("release", "Drop", ("resource", crane, ""));
        string done = Output(b, "Done");
        b.Line(create, lift, carry, drop, done);
        doc = b.Doc(10, 0, 1);
        Ready(doc, "Model that keeps the crane until a Release is ready");
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 36000);
        var inUse = sim.Resources.Single().InUse.Mean;
        Check.That("The crane is busy for the lift and the carry: 3 of every 5 minutes", Math.Abs(inUse - 0.6) < 0.01, $"{inUse:0.000}");
        b = new ModelTests.Builder();
        crane = b.Add("resource", "Crane", ("count", 1, ""));
        b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 300, "s")),
            b.Add("process", "Lift", (ProcessActions.Field, ProcessActions.SeizeDelay, ""), ("resource", crane, ""), ("work", 60, "s")), Output(b, "Done"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A part that leaves still holding the crane stops the run", problem?.Message.Contains("still holding a resource") == true, problem?.Message ?? "no problem");

        // Delay Release: a Seize takes the crane; the Process works, then gives it back.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 300, "s"));
        crane = b.Add("resource", "Crane", ("count", 1, ""));
        string hook = b.Add("seize", "Hook", ("resource", crane, ""));
        string lower = b.Add("process", "Lower", (ProcessActions.Field, ProcessActions.DelayRelease, ""), ("resource", crane, ""), ("work", 120, "s"));
        b.Line(create, hook, lower, Output(b, "Done"));
        doc = b.Doc(10, 0, 1);
        Ready(doc, "Model that gives back the crane after the work is ready");
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 36000);
        inUse = sim.Resources.Single().InUse.Mean;
        Check.That("The crane is busy from the Seize to the end of the work: 2 of every 5 minutes", Math.Abs(inUse - 0.4) < 0.01, $"{inUse:0.000}");
        b = new ModelTests.Builder();
        crane = b.Add("resource", "Crane", ("count", 1, ""));
        b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 300, "s")),
            b.Add("process", "Lower", (ProcessActions.Field, ProcessActions.DelayRelease, ""), ("resource", crane, ""), ("work", 120, "s")), Output(b, "Done"));
        problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("Giving back a crane the part does not hold stops the run", problem?.Message.Contains("cannot give back") == true, problem?.Message ?? "no problem");

        // A set of resources is for a Process that takes and gives back its resource in one go.
        string press = b.Add("process", "Press", ("resourceMode", "cyclic", ""), (ProcessActions.Field, ProcessActions.SeizeDelay, ""));
        Check.That("Keeping the resource needs one resource, not a set", !b.Editor.Doc.Find(press)!.Cyclic
            && b.Editor.Doc.Find(press)!.ShownFields.Any(f => f.Key == "resource") && !b.Editor.Doc.Find(press)!.ShownFields.Any(f => f.Key == "resourceMode"));

        // Queue order: five parts come a second apart; the first is served for 10 s while the rest wait.
        long[] Order(string ranking, string priority)
        {
            var q = new ModelTests.Builder();
            string arrivals = q.Add("create", "In", ("arrivals", CreateArrivals.Formula, ""));
            q.Editor.SetValue(arrivals, "interval", new Value(null, "IF(TNOW < 5, 1, 1000)", "s"));
            string server = q.Add("resource", "Server", ("count", 1, ""));
            string serve = q.Add("process", "Serve", ("resource", server, ""), ("work", 10, "s"), (ProcessActions.Ranking, ranking, ""));
            q.Editor.SetValue(serve, "priority", Value.Choice(priority));
            q.Line(arrivals, serve, Output(q, "Out"));
            var starts = new Starts();
            var run = Experiment.Build(q.Doc(1, 0, 1), 0, starts);
            run.Run(0, 3600);
            return [.. starts.Started.Take(5).Select(s => s.Part)];
        }
        Check.Same("First in, first out", "1,2,3,4,5", string.Join(",", Order(ProcessActions.LowFirst, "")));
        Check.Same("Last in, first out", "1,5,4,3,2", string.Join(",", Order(ProcessActions.LastInFirstOut, "")));
        const string Odd = "MOD(Entity.SerialNumber, 2) * 10 + Entity.SerialNumber";
        Check.Same("Lowest priority first (2, 13, 4, 15)", "1,2,4,3,5", string.Join(",", Order(ProcessActions.LowFirst, Odd)));
        Check.Same("Highest priority first", "1,5,3,4,2", string.Join(",", Order(ProcessActions.HighFirst, Odd)));
        b = new ModelTests.Builder();
        string pool = b.Add("resource", "Server", ("count", 1, ""));
        string serving = b.Add("process", "Serve", ("resource", pool, ""), ("work", 10, "s"), (ProcessActions.Ranking, ProcessActions.HighFirst, ""));
        b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min")), serving, Output(b, "Out"));
        Check.That("Highest first asks for the priority formula", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "priority" && f.Missing)));

        // Last in, first out at a Seize.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", CreateArrivals.Formula, ""));
        b.Editor.SetValue(create, "interval", new Value(null, "IF(TNOW < 5, 1, 1000)", "s"));
        crane = b.Add("resource", "Crane", ("count", 1, ""));
        hook = b.Add("seize", "Hook", ("resource", crane, ""), (ProcessActions.Ranking, ProcessActions.LastInFirstOut, ""));
        lower = b.Add("process", "Lower", (ProcessActions.Field, ProcessActions.DelayRelease, ""), ("resource", crane, ""), ("work", 10, "s"));
        b.Line(create, hook, lower, Output(b, "Done"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "Seize with last in, first out is ready");
        structure = new Structure(doc);
        sim = Experiment.Build(doc, 0);
        var hooked = new List<long>();
        sim[structure.KeyOf(hook)].InsertAfter(new Assign(sim, "Look", p => hooked.Add(p.Id)));
        sim.Run(0, 3600);
        Check.Same("The part that came last takes the crane first", "1,5,4,3,2", string.Join(",", hooked.Take(5)));

        // Which member of a set: three single machines, parts far enough apart that all are free each time.
        string[] Members(string rule, int parts)
        {
            var m = new ModelTests.Builder();
            string arrivals = m.Add("create", "In", ("arrivals", "distribution", ""), ("interval", 100, "s"));
            string[] ids = [m.Add("resource", "A", ("count", 1, "")), m.Add("resource", "B", ("count", 1, "")), m.Add("resource", "C", ("count", 1, ""))];
            string work = m.Add("process", "Work", ("resourceMode", "cyclic", ""), ("resourceMembers", string.Join("\n", ids), ""), ("work", 10, "s"),
                (ProcessActions.SetRule, rule, ""));
            m.Line(arrivals, work, Output(m, "Out"));
            var model = m.Doc(parts / 36.0, 0, 1);
            var shape = new Structure(model);
            var names = ids.ToDictionary(shape.KeyOf, id => model.Find(id)!.Name);
            var starts = new Starts();
            var run = Experiment.Build(model, 0, starts);
            run.Run(0, parts * 100);
            return [.. starts.Started.Select(s => names[s.Resource])];
        }
        Check.Same("Each in turn", "A,B,C,A,B,C", string.Join(",", Members(ProcessActions.Cyclic, 6)));
        Check.Same("The first free one in the list", "A,A,A,A,A,A", string.Join(",", Members(ProcessActions.Preferred, 6)));
        var random = Members(ProcessActions.Random, 3000);
        var shares = random.CountBy(name => name).ToDictionary(c => c.Key, c => c.Value / (double)random.Length);
        Check.That("Any free one, at random: each about a third", shares.Count == 3 && shares.Values.All(x => Math.Abs(x - 1 / 3.0) < 0.03)
            && random.Zip(random.Skip(1)).Any(pair => pair.First == pair.Second), string.Join(", ", shares.OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Value:0.000}")));

        b = new ModelTests.Builder();
        pool = b.Add("resource", "People", ("count", 1, ""));
        b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min")), b.Add("process", "Pack", ("resource", pool, ""), ("work", 30, "s")),
            Output(b, "Out"));
        string text = ModelFile.Write(b.Doc(1, 0, 1));
        Check.That("A Process that does not use the new choices saves without them",
            new[] { ProcessActions.Field, ProcessActions.Ranking, ProcessActions.SetRule }.All(key => !text.Contains($"\"{key}\"")));
    }
}
