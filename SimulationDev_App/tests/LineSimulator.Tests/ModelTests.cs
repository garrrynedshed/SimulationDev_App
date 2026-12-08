using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Models built with the application's commands, run the way the application runs them.
internal static class ModelTests
{
    public static string Json(RunResult r) => JsonSerializer.Serialize(r);
    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "LineSimulator.Worker.exe");

    /// Adds, connects and fills in elements through Editor, like a user.
    public sealed class Builder
    {
        public readonly Editor Editor = new();
        public string Add(string type, string name, params (string Field, object Value, string Unit)[] values)
        {
            string id = Editor.Add(type, 150 * Editor.Doc.Elements.Count, 60)!;
            Editor.Rename(id, name);
            foreach (var (field, value, unit) in values) Editor.SetValue(id, field, value is string s ? Value.Choice(s) : new(Convert.ToDouble(value), "", unit));
            return id;
        }
        public Builder Line(params string[] ids)
        {
            for (int i = 1; i < ids.Length; i++) Editor.Connect(ids[i - 1], 0, ids[i]);
            return this;
        }
        public ModelDoc Doc(double hours, double warmup, int repeats, int seed = 1)
        {
            Editor.SetValue(Editor.SettingsId, "hours", new(hours));
            Editor.SetValue(Editor.SettingsId, "warmup", new(warmup));
            Editor.SetValue(Editor.SettingsId, "repeats", new(repeats));
            return Editor.Doc with { Seed = seed };
        }
        public string Station(string name, double seconds) => Add("station", name, ("cycle", seconds, "s"));
        public string Buffer(string name, int holds) => Add("buffer", name, ("holds", holds, ""));
    }

    private static readonly LineStation[] lineB = [
        new("S1", Dist.Exp(10), 200, Dist.Exp(20)),
        new("S2", Dist.Exp(12), 300, Dist.Exp(15), 3, Dist.Exp(3)),
        new("S3", Dist.Exp(11), 150, Dist.Exp(30), 4, Dist.Exp(14)),
        new("S4", Dist.Exp(12.5), 400, Dist.Exp(20)), // longest cycle time
        new("S5", Dist.Exp(10), 200, Dist.Exp(20))];

    private static ModelDoc LineB(int seed)
    {
        var b = new Builder();
        var ids = new List<string> { b.Add("create", "Parts in") };
        foreach (var s in lineB)
        {
            if (ids.Count > 1) ids.Add(b.Buffer($"Before {s.Name}", 2));
            string id = b.Add("station", s.Name, ("cycle", s.Cycle.MeanSeconds, "s"), ("cycleVaries", "random", ""),
                ("breakdownEvery", s.MeanOperatingSecondsToFailure, "s"), ("repair", s.Repair.MeanSeconds, "s"));
            b.Editor.Attach(id, "breakdown");
            if (s.ChangeoverEveryParts > 0)
            {
                b.Editor.Attach(id, "changeover");
                b.Editor.SetValue(id, "changeoverEvery", new(s.ChangeoverEveryParts));
                b.Editor.SetValue(id, "changeover", new(s.Changeover.MeanSeconds, "", "s"));
                b.Editor.SetValue(id, "changeoverVaries", Value.Choice("random"));
            }
            ids.Add(id);
        }
        ids.Add(b.Add("dispose", "Done"));
        return b.Line([.. ids]).Doc(500, 20, 30, seed);
    }

    public static void Run(int seed)
    {
        Check.Title("Statistics: Student t against published tables");
        foreach (var (p, n, t) in new[] { (0.95, 1, 12.706), (0.95, 2, 4.303), (0.95, 19, 2.093), (0.95, 29, 2.045), (0.99, 29, 2.756), (0.99, 30, 2.750), (0.99, 1, 63.657) })
            Check.That($"{p:P0}, {n} degrees of freedom", Math.Abs(Estimate.StudentT(p, n) - t) < 0.0006, $"expected {t}; actual {Estimate.StudentT(p, n):0.####}");

        Check.Title("M/M/1 queue: one part every 100 s, work 80 s, both random");
        {
            // Wait = 0.8 / (1/80 - 1/100) = 320 s. Output equals arrivals, 36 per hour, so arrivals are the limit.
            var b = new Builder();
            string worker = b.Add("resource", "Worker", ("count", 1, ""));
            var r = Experiment.Run(b.Line(b.Add("create", "Arrivals", ("arrivals", "random", ""), ("interval", 100, "s")),
                b.Add("process", "Work", ("resource", worker, ""), ("work", 80, "s"), ("workVaries", "random", "")), b.Add("dispose", "Done")).Doc(10000, 280, 30, seed));
            Check.Within("Average wait (s)", 320, r.Measures.Single(m => m.Kind == MeasureKind.WaitSeconds).Value, 0.02 * 320);
            Check.Within("Worker in use", 0.8, r.Measures.Single(m => m.Kind == MeasureKind.ResourceInUse).Value, 0.02 * 0.8);
            Check.Within("Output (parts/h)", 36, r.Output, 0.02 * 36);
            Check.That("Arrivals limit output", r.IsClear && r.Limiting.Single() == Experiment.Arrivals, string.Join(", ", r.Limiting));
            Balance(r);
        }

        Check.Title("Line A, the sample: breakdowns, changeovers, buffers of 200, hand-calculated");
        {
            // Seconds per part = cycle x (1 + repair / time to breakdown) + changeover / parts between changeovers.
            // S1 48.25, S2 54.04, S3 63.2, S4 53.5, S5 50.3. Large buffers: the line runs at the rate of S3.
            double before = 3600 / 63.2;
            var r = Experiment.Run(ModelFile.OpenSample() with { Seed = seed });
            CheckLine(r, before, "station 3", [0, 0, 3600 / 57.68 - before, 0, 0], 3600 / 57.68, 3600 / 59.6, 3600 / 59.2);
        }

        Check.Title("Line B: small buffers (2), all times random, solved exactly as a Markov chain");
        {
            // The solver itself: three equal random stations without buffers run at 22/39 (Hunt, 1956).
            double hunt = MarkovLine.Solve(new([.. Enumerable.Range(1, 3).Select(i => new LineStation($"S{i}", Dist.Exp(3600)))], [0, 0])).PerHour;
            Check.That("Solver against published 22/39", Math.Abs(hunt - 22.0 / 39) < 1e-6, $"{hunt:0.000000}");
            LineStation Cycle(LineStation s) => s with { Cycle = Dist.Exp(s.Cycle.MeanSeconds * 0.9) };
            LineStation[] With(int i, Func<LineStation, LineStation> change) => [.. lineB.Select((s, k) => k == i ? change(s) : s)];
            LineStation[][] cases = [lineB, .. Enumerable.Range(0, 5).Select(i => With(i, Cycle)), With(2, s => s with { Repair = Dist.Exp(15) }), With(2, s => s with { Changeover = Dist.Exp(7) })];
            var exact = new double[cases.Length];
            Parallel.For(0, cases.Length, i => exact[i] = MarkovLine.Solve(new(cases[i], [2, 2, 2, 2])).PerHour);
            var r = Experiment.Run(LineB(seed));
            CheckLine(r, exact[0], "station 3", [.. exact[1..6].Select(x => x - exact[0])], exact[3], exact[6], exact[7]);
        }

        Check.Title("When nothing clearly limits output, or something other than a station does");
        {
            var b = new Builder();
            var balanced = b.Line(b.Add("create", "In"), b.Station("A", 60), b.Buffer("B", 5), b.Station("C", 60), b.Add("dispose", "Out")).Doc(80, 8, 20, seed);
            var r = Experiment.Run(balanced);
            Check.That("Two equal fixed stations: not clear", !r.IsClear && r.Limiting.Count == 0, $"output {r.Output.Mean}, gains {string.Join(", ", r.Candidates.Select(c => c.Gain.Mean))}");

            // Two people share 1 + 2 min of work per part: 40 parts per hour.
            b = new();
            string people = b.Add("resource", "People", ("count", 2, ""));
            r = Experiment.Run(b.Line(b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min")), b.Add("process", "Sort", ("resource", people, ""), ("work", 1, "min")),
                b.Add("process", "Pack", ("resource", people, ""), ("work", 2, "min")), b.Add("dispose", "Out")).Doc(500, 50, 20, seed));
            Check.That("Two processes share people: the people limit output", r.IsClear && r.Limiting.Single() == "resource 1", string.Join(", ", r.Limiting));
            Balance(r);
        }

        Check.Title("Same seed, same result; the order of building, names and positions do not matter");
        {
            var doc = LineB(seed) with { };
            string first = Json(Experiment.Run(doc));
            Check.That("Same seed twice", first == Json(Experiment.Run(doc)));
            Check.That("Different seed differs", Json(Experiment.Run(doc with { Seed = seed + 1 })) is var other && JsonSerializer.Deserialize<RunResult>(other)!.Output != JsonSerializer.Deserialize<RunResult>(first)!.Output);
            var shuffled = doc with { Elements = [.. doc.Elements.Reverse().Select((e, i) => e with { X = 7 * i, Name = $"Renamed {i}" })] };
            Check.That("Elements in another order, renamed and moved", first == Json(Experiment.Run(shuffled)));

            var path = Path.Combine(Path.GetTempPath(), $"line-simulator-test-{Environment.ProcessId}.model");
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new("fr-CA"); // decimal comma
                ModelFile.Save(doc, path);
                CultureInfo.CurrentCulture = culture;
                var again = ModelFile.Open(path);
                Check.That("Saved and reopened: same file text", ModelFile.Write(again) == ModelFile.Write(doc));
                Check.That("Saved and reopened: identical results", first == Json(Experiment.Run(again)));
            }
            finally { CultureInfo.CurrentCulture = culture; File.Delete(path); }
        }

        Deadlocks(seed);
        Files();
        Editing();
        Worker(seed).GetAwaiter().GetResult();
    }

    private static void Balance(RunResult r) => Check.That("Parts in = parts out + parts inside", r.PartsIn == r.PartsOut + r.PartsInside && r.PartsIn > 0, $"{r.PartsIn} = {r.PartsOut} + {r.PartsInside}");

    private static void CheckLine(RunResult r, double output, string limit, double[] gains, double cycle, double repair, double changeover)
    {
        Check.Within("Output (parts/h), 2%", output, r.Output, 0.02 * output);
        Check.That("Limiting station", r.IsClear && r.Limiting.Single() == limit, $"expected {limit}; actual {string.Join(", ", r.Limiting)}, clear {r.IsClear}");
        for (int i = 0; i < 5; i++) Check.Within($"Gain from a 10% shorter cycle at S{i + 1}", gains[i], r.Candidates[i].Gain, 0.005 * output);
        foreach (var (kind, expected) in new[] { (ChangeKind.ShorterTime, cycle), (ChangeKind.ShorterRepair, repair), (ChangeKind.ShorterChangeover, changeover) })
            Check.Within($"Gain at {limit}: {kind}", expected - output, r.Improvements.Single(i => i.Kind == kind).Gain, 0.005 * output);
        Check.That("Station times add up to 100%", r.Stations.All(s => Math.Abs(s.Busy + s.Waiting + s.Blocked - 1) < 1e-9));
        Balance(r);
    }

    private static void Deadlocks(int seed)
    {
        Check.Title("Deadlocks name the elements and suggest a buffer");
        RunProblem? Problem(ModelDoc doc) => Check.Throws<RunProblemException>(() => Experiment.Run(doc))?.Problem;
        void Expect(string what, ModelDoc doc, params string[] texts)
        {
            var p = Problem(doc);
            Check.That(what, p != null && texts.All(t => (p.Title + " | " + p.Text).Contains(t)), p == null ? "no problem reported" : $"{p.Title} | {p.Text}");
        }
        (Builder, string Weld, string Check) Rework(int? before = null)
        {
            var b = new Builder();
            string weld = b.Station("Weld", 10), ok = b.Add("decide", "OK?", ("yes", 90, ""));
            b.Line(before is { } n ? [b.Add("create", "In"), b.Buffer("Rack", n), weld, ok, b.Add("dispose", "Out")] : [b.Add("create", "In"), weld, ok, b.Add("dispose", "Out")]);
            return (b, weld, ok);
        }
        var (direct, w, check) = Rework();
        direct.Editor.Connect(check, 1, w);
        Expect("Failed part straight back onto its own machine", direct.Doc(80, 8, 5, seed), "stuck at Weld", "Add a Buffer on the connection from Weld back to Weld");
        // The advice, followed: insert a buffer on that connection.
        string rework = direct.Editor.Insert("buffer", check, 1, 0, 300)!;
        direct.Editor.SetValue(rework, "holds", new(20));
        direct.Editor.Rename(rework, "Rework rack");
        Check.That("Following the advice solves it", Problem(direct.Doc(80, 8, 5, seed)) == null);
        direct.Editor.SetValue(rework, "holds", new(1));
        Expect("The same buffer, too small", direct.Doc(80, 8, 5, seed), "Weld", "Let Rework rack hold more parts");

        var (shared, w2, check2) = Rework(5);
        shared.Editor.Connect(check2, 1, shared.Editor.Doc.Elements.Single(e => e.Name == "Rack").Id);
        Expect("Back into a full buffer that new parts also use", shared.Doc(80, 8, 5, seed), "Weld", "Rack", "Add a Buffer on the connection from Weld back to Rack");

        var two = new Builder();
        string a = two.Station("Drill", 10), b2 = two.Station("Mill", 12), good = two.Add("decide", "Good?", ("yes", 95, ""));
        two.Line(two.Add("create", "In"), a, b2, good, two.Add("dispose", "Out")).Editor.Connect(good, 1, a);
        Expect("Loop over two stations", two.Doc(80, 8, 5, seed), "Drill", "Mill", "Add a Buffer on the connection from Mill back to Drill");

        var round = new Builder();
        string d1 = round.Add("decide", "Round", ("yes", 0, ""));
        round.Line(round.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min")), round.Buffer("Shelf", 3), d1, round.Add("dispose", "Out")).Editor.Connect(d1, 1, d1);
        round.Editor.Connect(d1, 1, round.Editor.Doc.Elements.Single(e => e.Name == "Shelf").Id);
        Expect("Loop without any work in it", round.Doc(80, 8, 5, seed), "Shelf");
    }

    private static void Files()
    {
        Check.Title("Files");
        string sample = ModelFile.Write(ModelFile.OpenSample() with { Animation = null, Notes = [] });
        Check.That("The sample has no problems", Checker.Check(ModelFile.OpenSample()).Count == 0);
        Check.That("Version number in the file", sample.Contains("\"version\": 1"));
        string? Refused(string text) => Check.Throws<ModelFileException>(() => ModelFile.Read(text))?.Message;
        void Refuses(string what, string text, string expected) => Check.That(what, Refused(text)?.Contains(expected) == true, Refused(text) ?? "opened");
        Refuses("Newer version refused", sample.Replace("\"version\": 1", "\"version\": 2"), "newer version");
        Refuses("Other file refused", "hello", "not a Line simulator model");
        Refuses("Cut-off file refused", sample[..(sample.Length / 2)], "not a Line simulator model");
        Refuses("Unknown unit refused", sample.Replace("\"unit\": \"min\"", "\"unit\": \"week\""), "unknown unit");
        Refuses("Missing value refused", sample.Replace("\"holds\": 200", "\"held\": 200"), "damaged");
        Refuses("Connection to nowhere refused", sample.Replace("\"e11\"\r\n", "\"e99\"\r\n").Replace("\"e11\"\n", "\"e99\"\n"), "connection from S5");

        var withAnimation = ModelFile.Read(sample.Replace("\"version\": 1,", "\"version\": 1, \"animation\": {\"floor\": [1, 2.5]},"));
        Check.That("Animation data is stored apart and kept", ModelFile.Read(ModelFile.Write(withAnimation)).Animation == "{\"floor\":[1,2.5]}");
        Check.That("and does not affect results", new Structure(withAnimation).Signature == new Structure(ModelFile.OpenSample()).Signature);

        var e = new Editor();
        string id = e.Add("station", 0, 0)!;
        e.SetValue(id, "cycle", Value.Parse("1,5", "s", CultureInfo.GetCultureInfo("en-US")));
        Check.That("\"1,5\" with a decimal point format is wrong, and stays wrong when saved", Checker.Check(ModelFile.Read(ModelFile.Write(e.Doc)))[0].Faults.Any(f => f.Field == "cycle" && !f.Missing));
        Check.Same("\"1,5\" with a decimal comma format", 1.5, Value.Parse("1,5", "s", CultureInfo.GetCultureInfo("fr-CA")).Number);
    }

    private static void Editing()
    {
        Check.Title("Checking and undo");
        var b = new Builder();
        string Found() => string.Join(" | ", Checker.Check(b.Editor.Doc).Select(p => $"{p.Name}: {string.Join(" ", p.Faults.Select(f => f.Fix))}"));
        void Expect(string what, string text) => Check.That(what, Found().Contains(text), Found());
        string create = b.Add("create", "In"), process = b.Add("process", "Pack"), done = b.Add("dispose", "Out");
        Expect("Not connected", "In: Connect it to the next element.");
        Expect("No resource yet", "Add a Resource to the canvas, then choose it here.");
        Expect("Blank time, with its unit", "Enter \"work takes\" in min.");
        string people = b.Add("resource", "People", ("count", 1.5, ""));
        Expect("Not a whole number", "People: \"how many\": enter a whole number, 1 or more.");
        b.Editor.SetValue(people, "count", new(1));
        b.Editor.SetValue(process, "resource", Value.Choice(people));
        b.Editor.SetValue(process, "work", new(2, "", "min"));
        b.Line(create, process, done);
        Expect("Unlimited parts into an unlimited queue", "No station limits how fast these parts enter");
        b.Editor.SetValue(create, "arrivals", Value.Choice("random"));
        b.Editor.SetValue(create, "interval", new(3, "", "min"));
        Check.Same("Finished model", "", Found());
        b.Editor.Rename(done, "pack");
        Expect("Same name twice", "Another element has the same name");
        b.Editor.Undo();
        b.Editor.SetValue(done, "countAs", Value.Choice("scrap"));
        Expect("No output", "Add a Dispose that counts its parts as output.");
        b.Editor.Undo();
        Check.That("An element cannot connect to itself or to a Create", b.Editor.Connect(process, 0, process) != null && b.Editor.Connect(process, 0, create) != null && b.Editor.Connect(process, 0, people) != null);

        string full = ModelFile.Write(b.Editor.Doc);
        b.Editor.Remove(people);
        Expect("Removing a resource clears it where it was used", "Add a Resource");
        b.Editor.Undo();
        Check.That("Undo restores the removed element and its uses", ModelFile.Write(b.Editor.Doc) == full);
        int steps = 0;
        while (b.Editor.CanUndo) { b.Editor.Undo(); steps++; }
        Check.Same("Undo everything", 0, b.Editor.Doc.Elements.Count);
        while (b.Editor.CanRedo) b.Editor.Redo();
        b.Editor.Undo(); // the last redo repeated the removal
        Check.That($"Redo all {steps} steps", ModelFile.Write(b.Editor.Doc) == full);
        foreach (string s in new[] { "1", "12", "12.5" }) b.Editor.SetValue(process, "work", Value.Parse(s, "min", CultureInfo.InvariantCulture));
        b.Editor.Undo();
        Check.Same("Typing in one field is undone in one step", 2.0, b.Editor.Doc.Find(process)!.Number("work"));

        var w = new Workspace(WorkerPath);
        Check.That("New model has no unsaved work", !w.HasUnsavedWork);
        w.OpenSample();
        Check.That("Nor does the sample, and it may be closed without asking", !w.HasUnsavedWork && w.MayClose(() => throw new InvalidOperationException(), () => false));
        w.Editor.Rename("e2", "Saw");
        Check.That("After a change: cancel keeps the model, \"don't save\" lets go, a failed save keeps it", w.HasUnsavedWork
            && !w.MayClose(() => SaveChoice.Cancel, () => true) && w.MayClose(() => SaveChoice.DontSave, () => false) && !w.MayClose(() => SaveChoice.Save, () => false));
        w.Editor.Undo();
        Check.That("Undoing the change means nothing is unsaved", !w.HasUnsavedWork);

        var example = Directory.CreateTempSubdirectory("line-example-test-");
        try
        {
            var path = Path.Combine(example.FullName, "installed.model");
            ModelFile.Save(w.Doc, path);
            w.OpenExample(path, "Student example");
            var output = w.CsvDirectory;
            try
            {
                Check.That("Examples open clean with isolated recording output", w.Title == "Student example" &&
                    !w.HasUnsavedWork && w.FilePath == null && Directory.Exists(output) && output != example.FullName);
                w.Save(Path.Combine(example.FullName, "edited.model"));
                Check.Same("Saving an example redirects recordings beside the saved model", example.FullName, w.CsvDirectory);
            }
            finally { Directory.Delete(output); }
        }
        finally { example.Delete(true); }
    }

    private static async Task Worker(int seed)
    {
        Check.Title("Worker process");
        var doc = LineB(seed);
        doc = doc with { Elements = doc.Elements.ConvertAll(e => e.Name == "S1" ? e with { Name = "Scie à métaux 锯" } : e) };
        var client = new WorkerClient(WorkerPath);
        var steps = new List<RunProgress>();
        var result = await client.RunAsync(doc, steps.Add, default);
        Check.That("Result is identical to the same run inside this program", Json(result) == Json(Experiment.Run(doc)));
        Check.That("Progress reaches the end of both steps", steps.Contains(new(1, 180, 180)) && steps.Contains(new(2, 60, 60)), $"{steps.Count} messages");

        var endless = doc with { Settings = doc.Settings.SetItem("hours", new(100_000)).SetItem("repeats", new(1000)) };
        async Task<(Exception? Error, double Seconds, int ProcessId)> Interrupt(Action<WorkerClient, CancellationTokenSource> how)
        {
            using var stop = new CancellationTokenSource();
            var started = new TaskCompletionSource();
            var run = client.RunAsync(endless, _ => started.TrySetResult(), stop.Token);
            await Task.WhenAny(started.Task, run);
            int id = client.Current!.Id;
            var clock = Stopwatch.StartNew();
            how(client, stop);
            try { await run; return (null, 0, id); }
            catch (Exception e) { return (e, clock.Elapsed.TotalSeconds, id); }
        }
        static bool Gone(int id)
        {
            try { using var p = Process.GetProcessById(id); return p.WaitForExit(2000); }
            catch (ArgumentException) { return true; }
        }
        var stopped = await Interrupt((_, stop) => stop.Cancel());
        Check.That("Stop ends a very long run and its process", stopped.Error is OperationCanceledException && stopped.Seconds < 2 && Gone(stopped.ProcessId), $"{stopped.Seconds:0.00} s");
        var crashed = await Interrupt((c, _) => Process.GetProcessById(c.Current!.Id).Kill());
        Check.That("A worker that dies gives a clear message", crashed.Error is RunProblemException p && p.Problem.Text.Contains("ended unexpectedly") && Gone(crashed.ProcessId), crashed.Error?.Message ?? "");
        var missing = await Task.Run(async () => { try { await new WorkerClient(WorkerPath + "x").RunAsync(doc, _ => { }, default); return null; } catch (RunProblemException e) { return e; } });
        Check.That("So does a missing worker", missing?.Problem.Text.Contains("could not be started") == true, missing?.Problem.Text ?? "");
        Check.That("And the next run works", Json(await client.RunAsync(doc, _ => { }, default)) == Json(result));

        // If the application disappears, its end of the pipe closes.
        using var orphan = Process.Start(new ProcessStartInfo(WorkerPath) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        _ = orphan.StandardOutput.ReadToEndAsync();
        orphan.StandardInput.WriteLine(JsonSerializer.Serialize(ModelFile.Write(endless)));
        orphan.StandardInput.Flush();
        bool running = !orphan.WaitForExit(700);
        orphan.StandardInput.Close();
        Check.That("A worker ends when the application is gone", running && orphan.WaitForExit(3000));
        if (!orphan.HasExited) orphan.Kill();

        var w = new Workspace(WorkerPath);
        w.Editor.Load(endless);
        var busy = w.RunAsync();
        while (w.Progress == null && !busy.IsCompleted) await Task.Delay(20);
        string before = ModelFile.Write(w.Doc);
        w.Editor.Rename("e1", "Changed");
        bool locked = ModelFile.Write(w.Doc) == before;
        Process.GetProcessById(w.Worker.Current!.Id).Kill();
        await busy;
        Check.That("Model is locked during a run, and kept when the worker dies", locked && w.State == RunState.Failed && ModelFile.Write(w.Doc) == before && !w.Editor.Locked);
    }
}
