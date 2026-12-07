using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Security.Cryptography;
using LineSimulator.App;
using LineSimulator.Model;

internal static class Program
{
    private static void Run(MainWindow window)
    {
        Task task = window.Simulation.RunOrStopAsync();
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    [STAThread]
    private static void Main(string[] args)
    {
        var app = new LineSimulator.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string fixture = args.Length == 1 ? args[0] : Path.Combine(Environment.GetEnvironmentVariable("PUBLIC")!,
            @"Documents\Rockwell Software\Arena\Smarts\Resources\Using Resource Sets.doe");
        var temp = Directory.CreateTempSubdirectory("doe-import-");
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }
        static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        try
        {
            const string expectedHash = "B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB";
            Check(Hash(fixture) == expectedHash, "Test requires the verified Using Resource Sets fixture.");
            string source = Path.Combine(temp.FullName, "renamed.DOE");
            File.Copy(fixture, source);
            var workspace = new Workspace(LineSimulator.App.App.WorkerPath);
            workspace.OpenSample();
            workspace.Editor.Rename(workspace.Doc.Elements[0].Id, "Unsaved edit");
            var window = new MainWindow(workspace);
            var previous = workspace.Doc;
            bool Open(string path, Func<bool> mayClose, Action<string>? preview = null) =>
                window.OpenFile(path, mayClose, preview ?? (s => throw new InvalidDataException(s)));
            foreach (var choice in new[] { SaveChoice.Cancel, SaveChoice.Save })
            {
                Check(!Open(source, () => workspace.MayClose(() => choice, () => false)), "Canceled replacement");
                Check(workspace.HasUnsavedWork && ReferenceEquals(previous, workspace.Doc), "Lost unsaved edit");
            }
            // Keep the expected filename, size, compound directory and set data; change only one byte.
            string modified = Path.Combine(temp.FullName, "Using Resource Sets.doe");
            File.Copy(source, modified);
            using (var stream = File.Open(modified, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.Position = stream.Length - 1;
                int last = stream.ReadByte();
                stream.Position--;
                stream.WriteByte((byte)(last ^ 1));
            }
            string unsupported = Path.Combine(temp.FullName, "unsupported.doe");
            File.WriteAllText(unsupported, "unknown content");
            foreach (var path in new[] { modified, unsupported })
            {
                string? preview = null;
                Check(!Open(path, () => throw new Exception("Preview prompted to discard edits"), s => preview = s), "Preview replaced model");
                Check(preview?.Contains("No runnable model imported.") == true && ReferenceEquals(previous, workspace.Doc), "Preview lost edits");
            }
            Console.WriteLine("Cancel, canceled save, modified fixture and unsupported file preserve unsaved work.");

            string previousFile = Path.Combine(temp.FullName, "previous.model");
            Check(Open(source, () => workspace.MayClose(() => SaveChoice.Save, () =>
            {
                MainWindow.SaveNative(workspace, previousFile);
                return true;
            })), "Import refused");
            Check(ModelFile.Write(ModelFile.Open(previousFile)) == ModelFile.Write(previous), "Save before import lost edits");
            Check(workspace.HasUnsavedWork && workspace.FilePath == null, "Imported document needs fresh Save As");
            var model = workspace.Doc;
            var create = model.Elements.Single(e => e.Type == "create");
            var process = model.Find(create.To.Single())!;
            var dispose = model.Find(process.To.Single())!;
            Check(process.Type == "process" && dispose.Type == "dispose" && dispose.Choice("countAs") == "output", "Flow");
            Check(create.Choice("firstArrival") == "zero" && create.Choice("arrivals") == "random" && create.Seconds("interval") == 60, "Arrival inputs");
            Check(process.Choice("resourceMode") == "cyclic" && process.Choice("workVaries") == "formula" &&
                process["work"] == new Value(null, "TRIANGULAR(30,60,90)", "s"), "Process inputs");
            var members = process.Choice("resourceMembers").Split('\n').Select(id => model.Find(id)!).ToArray();
            Check(members.Select(e => e.Name).SequenceEqual(["Jane", "Sam", "Pete", "Mary", "Joe"]) &&
                members.All(e => e.Type == "resource" && e.Number("count") == 1), "Ordered members and capacities");
            Check(model.Setting("hours") == 8 && model.Setting("warmup") == 0 && model.Setting("repeats") == 1, "Experiment settings");
            Check(workspace.Problems.Count == 0, string.Join("\n", workspace.Problems));
            try
            {
                MainWindow.SaveNative(workspace, source);
                throw new InvalidDataException("Save accepted DOE path");
            }
            catch (IOException) { }
            string native = Path.Combine(temp.FullName, "orders.model");
            Run(window);
            var result = workspace.Finished?.Result ?? throw new Exception(workspace.Failure?.ToString() ?? "Worker returned no result");
            Check(result.PartsOut > 0 && result.PartsIn == result.PartsOut + result.PartsInside, "Entity conservation");
            MainWindow.SaveNative(workspace, native);
            Check(!workspace.HasUnsavedWork && workspace.FilePath == native, "Native save");
            Check(Open(native, () => true) && ModelFile.Write(workspace.Doc) == ModelFile.Write(model), "Native reopen");
            Run(window);
            var rerun = workspace.Finished?.Result ?? throw new Exception("Reopened worker run failed");
            Check(rerun.Signature == result.Signature && rerun.PartsIn == result.PartsIn && rerun.PartsOut == result.PartsOut, "Reopened model changed results");
            Check(Hash(source) == expectedHash && Hash(fixture) == expectedHash, "Source hash changed");
            Console.WriteLine($"Eight-hour worker run: {result.PartsIn} in, {result.PartsOut} out, {result.PartsInside} inside, {result.Output.Mean} orders/h.");
            var counts = members.Select(e => result.Measures.Single(m => m.Kind == MeasureKind.ResourceSeizures &&
                m.Key == workspace.Structure.KeyOf(e.Id)).Value.Mean).ToArray();
            Check(counts.All(n => n > 0) && counts.Sum() >= result.PartsOut && counts.Sum() <= result.PartsIn, "Member seizure accounting");
            Console.WriteLine(string.Join(", ", members.Select((e, i) => $"{e.Name} {counts[i]}")));
            Console.WriteLine("Fresh native save, reopen and repeat verified; both DOE hashes unchanged.");
            Check(Open(fixture, () => true) && workspace.FilePath == null &&
                ModelFile.Write(workspace.Doc) == ModelFile.Write(model), "Installed DOE did not resolve its cached export");
            Console.WriteLine("Opening the installed DOE found the verified export automatically.");
            workspace.Editor.SetValue(Editor.SettingsId, "repeats", new(32));
            Run(window);
            var repeated = workspace.Finished?.Result ?? throw new Exception("Replicated run failed");
            Check(repeated.PartsIn == repeated.PartsOut + repeated.PartsInside && repeated.Output.HasInterval, "Replicated run accounting");
            Console.WriteLine($"32 replications: {repeated.Output.Mean:F3} orders/h, 95% CI [{repeated.Output.Low:F3}, {repeated.Output.High:F3}].");
        }
        finally { temp.Delete(true); }
    }
}
