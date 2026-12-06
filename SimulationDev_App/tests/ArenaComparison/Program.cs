using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using LineSimulator.App;
using LineSimulator.Model;

internal static class Program
{
    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static string Verified(string path, string expected)
    {
        if (Hash(path) != expected) throw new InvalidDataException($"Input hash differs: {path}");
        return path;
    }

    private static Observation Run(ModelDoc doc,int index)
    {
        var sim = Experiment.Build(doc,index);
        sim.Run(doc.Setting("warmup") * 3600,doc.Setting("hours") * 3600);
        var structure = new Structure(doc);
        var seizures = sim.Resources.ToDictionary(r => structure.ByKey(r.Key)!.Name,r => r.Seizures);
        if (!seizures.Keys.ToHashSet().SetEquals(Observation.Members) || sim.Created != sim.Disposed + sim.Inside)
            throw new InvalidDataException("Resource names or part conservation failed.");
        var run = new Observation(sim.Created,sim.Disposed,Observation.Members.Select(m => seizures[m]).ToArray());
        run.Check();
        return run;
    }

    // The worker path is the same published executable used by the window. Check its serialized single-run result.
    private static async Task<Observation> WorkerRun(string package, ModelDoc doc)
    {
        var engine = Run(doc,0);
        var result = await new WorkerClient(Path.Combine(package,"LineSimulator.Worker.exe")).RunAsync(doc,_ => { },default);
        var structure = new Structure(doc);
        var counts = result.Measures.Where(m => m.Kind == MeasureKind.ResourceSeizures)
            .ToDictionary(m => structure.ByKey(m.Key)!.Name,m => m.Value.Mean);
        if (result.Output.Mean != engine.Out / 8.0 || result.PartsIn != engine.In || result.PartsOut != engine.Out ||
            result.PartsInside != engine.In-engine.Out || !Observation.Members.Select(n => counts[n]).SequenceEqual(engine.Seizures.Select(n => (double)n)))
            throw new InvalidDataException("Published worker and baseline engine counters differ.");
        return new Observation(result.PartsIn,result.PartsOut,Observation.Members.Select(n => checked((long)counts[n])).ToArray());
    }

    private static void CheckStudentSummary(string path, Observation[] arena)
    {
        string[] names = ["Arrivals","Completed orders", .. Observation.Members.Select(m => m + " seizures")];
        int[] metrics = [0,1,3,4,5,6,7];
        var lines = File.ReadAllLines(path);
        for (int i = 0; i < names.Length; i++)
        {
            var row = lines.Single(line => line.StartsWith($"| {names[i]} |",StringComparison.Ordinal)).Split('|');
            int j = metrics[i];
            if (double.Parse(row[2]) != arena[0].Metrics[j] || double.Parse(row[3]) != Math.Round(arena.Average(r => r.Metrics[j]),2))
                throw new InvalidDataException($"Student summary and raw Arena report differ for {names[i]}.");
        }
    }

    [MTAThread]
    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        bool gui = args.Contains("--gui");
        args = args.Where(a => a != "--gui").ToArray();
        if (args.Length > 3) throw new ArgumentException("Arguments: [published app directory] [Arena evidence directory] [installed DOE]");
        string package = Path.GetFullPath(args.ElementAtOrDefault(0) ?? "tests/ArenaComparison/bin/published");
        string arenaRoot = args.ElementAtOrDefault(1) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            @".codex\visualizations\2026\12\06\01a24cb5-26a7-73f1-b7dd-caf8eb9861e3\arena-sets\live-25caaed79d6b4ad8b599ce6f33982470");
        string doe = args.ElementAtOrDefault(2) ?? Path.Combine(Environment.GetEnvironmentVariable("PUBLIC")!,
            @"Documents\Rockwell Software\Arena\Smarts\Resources\Using Resource Sets.doe");
        const string identity = "B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB";
        Verified(doe,identity);
        foreach (var dll in new[]{"LineSimulator.dll","LineSimulator.Engine.dll","LineSimulator.Model.dll"})
            Verified(Path.Combine(AppContext.BaseDirectory,dll),Hash(Path.Combine(package,dll)));
        string Original(string filename) => Path.Combine(arenaRoot,"Using Resource Sets SIMAN",filename);
        var original = ArenaReports.Read(Verified(Original("test.out"),"0AE0A831147DB0D718F8FB5943766A92FEBA478211FD67B3E2E4D4D4428B90FD"),1).Single();
        var arena = ArenaReports.Read(Verified(Path.Combine(arenaRoot,"Using Resource Sets ensemble 100","test.out"),
            "997905BB206EBF3D4548B257EC27A7A77063B4C89824385AD006697E6684C2D0"),100);
        if (!original.Metrics.SequenceEqual(arena[0].Metrics)) throw new InvalidDataException("Arena replication 1 differs from published run.");
        CheckStudentSummary("project/using-resource-sets-arena.md",arena);

        var temp = Directory.CreateTempSubdirectory("arena-comparison-");
        try
        {
            ModelDoc doc;
            string cached = DoeSimanExport.CacheModPath(doe);
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            var staged = new List<string>();
            try
            {
                foreach (string extension in new[]{".mod",".exp"})
                {
                    string path = Path.ChangeExtension(cached,extension);
                    if (!File.Exists(path))
                    {
                        File.Copy(Original("test" + extension), path, false);
                        staged.Add(path);
                    }
                }
                DoeSimanExport.ReadVerified(doe,cached);
                doc = DoeImport.TryRead(doe) ?? throw new InvalidDataException("Published importer declined the installed DOE.");
                if (gui)
                {
                    using var window = new PublishedWindow(package);
                    var expected = Run(doc,0);
                    window.OpenAndRun(doe,expected.Out / 8.0);
                    Verified(doe,identity);
                    Console.WriteLine($"GUI PASS: installed DOE opened and ran in the published executable; displayed {expected.Out/8.0:F1} good parts/h.");
                    return;
                }
            }
            finally { foreach (string path in staged) File.Delete(path); }
            if (doc.Setting("warmup") != 0 || doc.Setting("hours") != 8 || doc.Setting("repeats") != 1)
                throw new InvalidDataException("The imported experiment does not match the Arena horizon, warm-up or repeat count.");
            var single = WorkerRun(package,doc).GetAwaiter().GetResult();
            var app = new Observation[100];
            Parallel.ForEachAsync(Enumerable.Range(0,app.Length),new ParallelOptions { MaxDegreeOfParallelism = 4 },async (i,_) =>
            {
                app[i] = await WorkerRun(package,doc with { Seed = checked(doc.Seed + i + 1) });
            }).GetAwaiter().GetResult();
            string model = File.ReadAllText(Verified(Original("test.mod"),"70B0463578534A9070C84F84A76B09BB2B8FFABD27CDE63A12408FCD932B73E2"));
            string experiment = Verified(Original("test.exp"),"1837C5E2AB12D00D180109E80FC3499451FDD651D06E493D1EADE7999F6A81F6");
            string changed = model.Replace("EXPO(1)","EXPO(2)",StringComparison.Ordinal);
            if (changed == model || model.Split("EXPO(1)").Length != 2) throw new InvalidDataException("Expected one interarrival expression.");
            string modifiedMod = Path.Combine(temp.FullName,"Changed arrivals.mod");
            File.WriteAllText(modifiedMod,changed,new UTF8Encoding(false));
            File.Copy(experiment,Path.ChangeExtension(modifiedMod,".exp"));
            var slower = DoeImport.TryRead(modifiedMod) ?? throw new InvalidDataException("Published importer declined the changed SIMAN pair.");
            var altered = WorkerRun(package,slower).GetAwaiter().GetResult();
            if (altered.In >= single.In || altered.Out >= single.Out ||
                slower.Elements.Single(e => e.Type == ElementTypes.Create).Seconds("interval") != 120)
                throw new InvalidDataException("Changing the SIMAN interarrival mean did not reduce arrivals and completions.");
            Verified(doe,identity);
            var report = new StringBuilder("# Using Resource Sets — published app and Arena\n\n")
                .AppendLine($"Headless study through the published DoeImport.TryRead entry point and LineSimulator.Worker.exe. Every reported app observation came from a separate worker process and matched a direct baseline run in the same published production engine. The DOE retained SHA-256 `{identity}`.")
                .AppendLine().AppendLine($"The run began empty with zero warm-up. Every replication ended at eight hours. The app used imported seed {doc.Seed} for the single run and seeds {doc.Seed+1} through {doc.Seed+100} for the 100 independent replications. Each fresh worker used replication index zero and separate arrival and service streams. The Arena ensemble includes its published first run. There is no paired random-number assumption between engines. Selections count service starts, including unfinished service at cutoff.")
                .AppendLine().Append(Comparison.Tables(single,app,original,arena)).AppendLine()
                .AppendLine("## Source sensitivity").AppendLine()
                .AppendLine($"Changing the sole interarrival expression in the verified SIMAN model from `EXPO(1)` to `EXPO(2)` minutes produced a native interarrival mean of 120 seconds. With the same seed, replication index and eight-hour experiment, arrivals went from {single.In} to {altered.In}, departures from {single.Out} to {altered.Out}, and throughput from {single.Out/8.0:F3} to {altered.Out/8.0:F3} orders/h. The published importer translated the edited .mod with a byte-identical .exp sibling. The published worker also reproduced the changed counts. Only the temporary model copy was edited.")
                .AppendLine().AppendLine("## Evidence and reproduction").AppendLine()
                .AppendLine("The harness reads each replication's counts directly from both hash-verified SIMAN reports and checks all seven original counts and ensemble means against the student's summary. It checks mass balance in every app run and bounds service starts between departures and arrivals in both engines. This comparison covers one eight-hour model and aggregate counts. Event-by-event identity and other DOE models remain untested. [Published Arena reference](../../project/arena-set-tests.md) · [Student replication summary and raw evidence](../../project/using-resource-sets-arena.md)")
                .AppendLine().AppendLine($"Published application DLL SHA-256 `{Hash(Path.Combine(package,"LineSimulator.dll"))}`. Production engine DLL SHA-256 `{Hash(Path.Combine(package,"LineSimulator.Engine.dll"))}`.")
                .AppendLine().AppendLine("From the repository root in an interactive Windows session with the reference DOE and the original and ensemble SIMAN evidence directories available:").AppendLine()
                .AppendLine("```powershell").AppendLine("$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'")
                .AppendLine("dotnet publish src/LineSimulator.App -c Release -o tests/ArenaComparison/bin/published")
                .AppendLine("dotnet run -c Release --project tests/ArenaComparison").AppendLine("```");
            const string destination = "build-evidence/arena-import/comparison.md";
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination,report.ToString(),new UTF8Encoding(false));
            Console.WriteLine(report);
        }
        finally { temp.Delete(true); }
    }
}
