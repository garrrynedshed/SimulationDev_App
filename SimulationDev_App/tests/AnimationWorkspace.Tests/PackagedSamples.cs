using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckPackagedSamples(MainWindow window, Workspace ws, string temp, string baseline, string baselineWorker)
    {
        (string Menu, string File)[] samples =
        [
            ("Five-station production line", "five-station-line.model"),
            ("Batch and Separate", "batch-separate.model"),
            ("Entity path and blocking", "entity-path.model"),
            ("Arrival recording and analysis", "arrival-analysis.model"),
            ("Data Collection", "data-collection.model"),
            ("Distribution fitting", "distribution-fit.model"),
            (StudentExample.CurrentTitle, "ed-shifts-year-5.model"),
            (StudentExample.FittedTitle, "ed-shifts-year-5-fitted-ambulance.model"),
            (StudentExample.EveningReliefTitle, "ed-shifts-year-5-evening-relief.model")
        ];
        var fileMenu = Controls<Menu>(window).Single().Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_File"));
        var library = fileMenu.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_Samples"));
        var entries = library.Items.Cast<MenuItem>().ToArray();
        Must(entries.Length == samples.Length + 4 && entries.Any(item => Equals(item.Header, "Indexed formula sets")) && entries.Any(item => Equals(item.Header, "Variables and Formulas"))
            && Equals(entries[^1].Header, "Open sample guides folder"), "Sample menu and guide entry");
        string packaged = Path.Combine(AppContext.BaseDirectory, "Samples");
        string guides = Path.Combine(packaged, "Guides");
        Must(File.Exists(Path.Combine(guides, "README.md")) &&
            samples.All(sample => File.Exists(Path.Combine(guides, Path.GetFileNameWithoutExtension(sample.File) + ".md"))),
            "Every sample guide and the index are packaged");

        foreach (var (label, file) in samples)
        {
            var original = ModelFile.Open(Path.Combine(baseline, file));
            var installed = ModelFile.Open(Path.Combine(packaged, file));
            var before = ModelFile.Write(original with { Animation = null, Notes = [] });
            Must(ModelFile.Write(installed with { Animation = null, Notes = [] }) == before, $"{file}: sample simulation content changed");

            var open = entries.Single(item => Equals(item.Header, label));
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            Must(ws.FilePath == null && !ws.HasUnsavedWork && ModelFile.Write(ws.Doc) == ModelFile.Write(installed), $"{file}: menu did not open a clean sample");
            var layout = AnimationLayout.Read(ws.Doc.Animation);
            var linkedNames = layout.Items.Select(item => ws.Doc.Find(item.ElementId)?.DisplayName).OfType<string>().ToHashSet();
            Must(linkedNames.Count > 0, $"{file}: no linked objects");

            Click(window, "Animation");
            var animation = Controls<AnimationWorkspace>(window).Single();
            var canvas = Controls<AnimationCanvas>(animation).Single();
            var clock = Named<Slider>(animation, "Playback time (seconds)");
            Click(animation, "Step");
            Until(() => clock.Maximum > 0);
            Must(clock.Value > 0, $"{file}: Step did not advance");
            clock.Value = Math.Min(clock.Maximum, clock.Value * 2);
            Pump();
            var text = Controls<TextBlock>(animation).Select(t => t.Text).ToArray();
            Must(text.Contains($"Repeat 1 · {clock.Value:0.######} s") && text.Any(t => t.Contains("recorded playback") || t.Contains("preview limit reached")),
                $"{file}: playback clock and frame status");
            Must(Controls<FrameworkElement>(canvas).Any(item => linkedNames.Contains(AutomationProperties.GetName(item))),
                $"{file}: no linked scene object rendered during playback");
            double horizon = clock.Maximum;
            clock.Value = 0;
            Pump();
            Must(Controls<TextBlock>(animation).Any(t => t.Text == "Repeat 1 · 0 s"), $"{file}: rewind");
            Named<ComboBox>(animation, "Animation workspace view").SelectedItem = "Close animation";
            Pump();

            string beforeCsv = Directory.CreateDirectory(Path.Combine(temp, "before-" + file)).FullName;
            string afterCsv = Directory.CreateDirectory(Path.Combine(temp, "after-" + file)).FullName;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            async Task<RunResult> Run(WorkerClient worker, ModelDoc doc, string csv) =>
                await worker.RunAsync(doc, _ => { }, deadline.Token, csv);
            var results = Task.WhenAll(Run(new WorkerClient(baselineWorker), original, beforeCsv), Run(ws.Worker, installed, afterCsv));
            Until(() => results.IsCompleted);
            var runs = results.GetAwaiter().GetResult();
            Must(runs.All(r => r.CsvErrors.Count == 0) && JsonSerializer.Serialize(runs[0]) == JsonSerializer.Serialize(runs[1]),
                $"{file}: simulation results differ from the previous release");
            var oldFiles = Directory.GetFiles(beforeCsv, "*.csv").OrderBy(Path.GetFileName).ToArray();
            var newFiles = Directory.GetFiles(afterCsv, "*.csv").OrderBy(Path.GetFileName).ToArray();
            Must(oldFiles.Select(Path.GetFileName).SequenceEqual(newFiles.Select(Path.GetFileName)) &&
                oldFiles.Zip(newFiles).All(pair => File.ReadAllBytes(pair.First).SequenceEqual(File.ReadAllBytes(pair.Second))),
                $"{file}: recordings differ from the previous release");
            Console.WriteLine($"PASS {file}: {linkedNames.Count} linked objects, Step/seek/rewind through {horizon:G6} s, " +
                $"matched {runs[1].PartsOut} departures and {newFiles.Length} CSV recordings.");
        }

        string fitted = Path.Combine(packaged, "Fitted Create Arrivals");
        var fittedModel = ModelFile.Open(Path.Combine(fitted, "fitted-create-arrivals.model"));
        Must(File.Exists(Path.Combine(fitted, "arrival-gaps.csv")) && File.Exists(Path.Combine(fitted, "README.md")),
            "Fitted Create Arrivals fixture and guide are packaged");
        entries.Single(item => Equals(item.Header, "Fitted Create Arrivals")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        Must(ws.FilePath == null && !ws.HasUnsavedWork && ModelFile.Write(ws.Doc) == ModelFile.Write(fittedModel),
            "Fitted Create Arrivals menu opens the nested sample");
        using var fittedDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var fittedRun = ws.Worker.RunAsync(ws.Doc, _ => { }, fittedDeadline.Token, temp);
        Until(() => fittedRun.IsCompleted);
        var fittedResult = fittedRun.GetAwaiter().GetResult();
        Must(fittedResult.PartsIn == 107 && fittedResult.PartsOut == 107 && fittedResult.CsvErrors.Count == 0,
            "Fitted Create Arrivals worker run");
        Console.WriteLine("PASS fitted-create-arrivals.model: nested sample menu, packaged CSV and guide, 107 arrivals and departures.");
    }
}
