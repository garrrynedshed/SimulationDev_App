using System.Globalization;
using LineSimulator.Model;

internal static class SavedDistributionChecks
{
    internal static void Run(ModelDoc original, string source, string process, Action<bool, string> check,
        Func<ModelDoc, Trace> observe)
    {
        var editor = new Editor();
        editor.Load(original);
        var station = editor.Insert(ElementTypes.Station, source, 0, 0, 0)!;
        Succeed(editor.ApplyFit(station, "uniform", 3, 5));
        var inlineStation = editor.Doc;
        Succeed(editor.SelectDistribution(station, Save(editor, "Station cycles", "uniform", [3, 5])));
        var savedStation = ModelFile.Read(ModelFile.Write(editor.Doc));
        var inlineRun = Experiment.Build(inlineStation, 0);
        var savedRun = Experiment.Build(savedStation, 0);
        inlineRun.Run(0, 2000);
        savedRun.Run(0, 2000);
        check(Checker.Check(savedStation).Count == 0 && savedRun.Disposed > 0 &&
            inlineRun.Fingerprint() == savedRun.Fingerprint() &&
            new Structure(inlineStation).Signature == new Structure(savedStation).Signature,
            "Station saved cycle matches inline seeded distribution after reopen");
        editor.Load(original);
        var secondSource = editor.Add(ElementTypes.Create, 0, 0)!;
        Succeed(editor.Connect(secondSource, 0, original.Find(source)!.To[0]));
        Succeed(editor.ApplyFit(source, "exponential", 4));
        Succeed(editor.ApplyFit(secondSource, "exponential", 7));
        Succeed(editor.ApplyFit(process, "triangular", 1, 2, 3));
        editor.SetValue(source, "firstArrival", Value.Choice("zero"));
        var inline = editor.Doc;
        var inlineTrace = observe(inline);
        var arrival = Save(editor, "Admissions", "exponential", [4], new("Within-repeat admission gaps"));
        double[] seconds = [1, 2, 3];
        var service = Save(editor, "Inspection", "triangular", seconds, new("Observed service"));
        seconds[1] = 100;
        Succeed(editor.SelectDistribution(source, arrival));
        Succeed(editor.SelectDistribution(process, service));
        var saved = editor.Doc;
        var reopened = ModelFile.Read(ModelFile.Write(saved));
        var savedTrace = observe(reopened);
        var inlineStructure = new Structure(inline);
        var savedStructure = new Structure(reopened);
        check(inlineStructure.Signature == savedStructure.Signature &&
            inlineStructure.KeyOf(source) == savedStructure.KeyOf(source) &&
            inlineStructure.KeyOf(secondSource) == savedStructure.KeyOf(secondSource) &&
            inlineStructure.KeyOf(process) == savedStructure.KeyOf(process),
            "Saved timings preserve canonical signature and separate source and service streams");
        check(Checker.Check(reopened).Count == 0 && inlineTrace.Arrivals.SequenceEqual(savedTrace.Arrivals) &&
            inlineTrace.Services.SequenceEqual(savedTrace.Services) && savedTrace.Arrivals[0] == 0,
            "Shared downstream Process and two Creates match inline seeded traces after reopening");
        check(reopened.Distributions.Single(d => d.Id == service).Seconds.SequenceEqual(new double[] { 1, 2, 3 }),
            "Saved snapshot is independent of subsequent source parameter edits");

        var refit = Save(editor, "Inspection refit", "uniform", [2, 3]);
        Succeed(editor.RenameDistribution(service, "Original inspection"));
        check(refit != service && editor.Doc.Find(process)!.Choice("distributionId") == service &&
            new Structure(editor.Doc).Signature == savedStructure.Signature &&
            observe(editor.Doc).Services.SequenceEqual(savedTrace.Services),
            "A named refit and rename leave the selected fit, timing, and result freshness unchanged");
        check(editor.DeleteDistribution(service)?.Contains(editor.Doc.Find(process)!.DisplayName) == true,
            "A referenced fit cannot be deleted and identifies its owning block");
        Succeed(editor.SelectDistribution(process, refit));
        check(new Structure(editor.Doc).Signature != savedStructure.Signature,
            "Switching to a refit invalidates results when effective timing changes");
        editor.Undo();
        check(editor.Doc.Find(process)!.Choice("distributionId") == service, "One undo restores fit selection");
        editor.Redo();
        Succeed(editor.DeleteDistribution(service));
        editor.Undo();
        check(editor.Doc.Distributions.Any(d => d.Id == service), "Undo restores an unreferenced deleted fit");

        var broken = editor.Doc with { Distributions = [.. editor.Doc.Distributions.Where(d => d.Id != refit)] };
        check(Checker.Check(ModelFile.Read(ModelFile.Write(broken))).Single(problem => problem.Id == process)
            .Faults.Any(fault => fault.Field == "distributionId" && fault.Fix.Contains(refit)),
            "A missing saved fit on a loaded model is reported against its block");
        var zero = Save(editor, "Zero duration", "fixed", [0]);
        var before = editor.Doc;
        check(!editor.Doc.Distributions.Single(d => d.Id == zero).IsValidForCreate &&
            editor.SelectDistribution(source, zero) != null && ReferenceEquals(before, editor.Doc),
            "Zero service fit cannot replace an arrival schedule");
        Succeed(editor.SelectDistribution(process, zero));
        check(Checker.Check(editor.Doc).Count == 0, "Zero duration is valid for Process");
        editor.Locked = true;
        before = editor.Doc;
        check(editor.SaveDistribution("Locked", "fixed", [1], new(""), out _) != null &&
            editor.SelectDistribution(process, refit) != null && editor.RenameDistribution(refit, "Locked") != null &&
            editor.DeleteDistribution(refit) != null && ReferenceEquals(before, editor.Doc), "A run locks catalog and timing edits");

        editor.Locked = false;
        editor.Load(original);
        check(ModelFile.Read(ModelFile.Write(original)).Distributions.IsEmpty, "Old files reopen with an empty fit catalog");
        Succeed(editor.SelectDistribution(source, Save(editor, "Ten-second gaps", "fixed", [10])));
        Succeed(editor.SelectDistribution(process, Save(editor, "Three-second service", "fixed", [3])));
        var temp = Directory.CreateTempSubdirectory("saved-distributions-");
        try
        {
            string workerFile = OperatingSystem.IsWindows() ? "LineSimulator.Worker.exe" : "LineSimulator.Worker";
            var worker = new WorkerClient(Path.Combine(AppContext.BaseDirectory, workerFile));
            var result = worker.RunAsync(ModelFile.Read(ModelFile.Write(editor.Doc)), _ => { }, default, temp.FullName)
                .GetAwaiter().GetResult();
            check(result.CsvErrors.Count == 0 && result.PartsIn == 8640 && result.PartsOut == 8637,
                "Worker replays saved fixed fits across three repeats: 8640 arrivals and 8637 completed services");
            var arrivals = Rows("fit-arrivals.csv");
            var services = Rows("fit-service.csv");
            check(arrivals.GroupBy(row => row[0]).All(repeat => repeat.Count() == 2880 && repeat
                    .Select((row, i) => double.Parse(row[1], CultureInfo.InvariantCulture) == (i + 1) * 10).All(equal => equal)) &&
                services.GroupBy(row => row[0]).All(repeat => repeat.Count() == 2879 && repeat.All(row => row[3] == "3")),
                "Worker CSV records ten-second arrival gaps and three-second work throughout");

            string[][] Rows(string file) => File.ReadLines(Path.Combine(temp.FullName, file)).Skip(1)
                .Select(row => row.Split(',')).ToArray();
        }
        finally { temp.Delete(true); }
    }

    private static string Save(Editor editor, string name, string family, double[] seconds, DistributionSource? source = null)
    {
        Succeed(editor.SaveDistribution(name, family, seconds, source ?? new("Time recording"), out var id));
        return id!;
    }

    private static void Succeed(string? error)
    {
        if (error != null) throw new InvalidOperationException(error);
    }
}
