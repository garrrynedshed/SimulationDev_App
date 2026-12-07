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
}
