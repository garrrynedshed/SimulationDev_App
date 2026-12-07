using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void StudentComparisonAcceptance(string caseDirectory, Workspace workspace)
    {
        var studyDirectory = Path.Combine(caseDirectory, "evening-shift-comparison");
        var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(studyDirectory, "hourly-results.json")));
        var current = expected.RootElement.GetProperty("Current").GetProperty("Hours").Deserialize<ChartHour[]>()!;
        var relief = expected.RootElement.GetProperty("Alternative").GetProperty("Hours").Deserialize<ChartHour[]>()!;
        var samples = Path.Combine(AppContext.BaseDirectory, "Samples");
        var inputs = new[] {
            Path.Combine(caseDirectory, "annual-shifts", "ed-shifts-year-5.model"),
            Path.Combine(studyDirectory, "ed-shifts-year-5-evening-relief.model")
        };
        var fileHashes = inputs.ToDictionary(path => Path.GetFileName(path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        void CheckPackagedModels() {
            foreach (var item in fileHashes)
                Must(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(samples, item.Key)))) == item.Value,
                    "Packaged study matches the case source: " + item.Key);
        }
        CheckPackagedModels();
        var csvBefore = Directory.GetFiles(samples, "*.csv", SearchOption.AllDirectories);
        var main = new MainWindow(workspace) {
            Width = 1400, Height = 850, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false
        };
        string? exampleOutput = null;
        try
        {
            main.Show();
            Pump();
            var view = main.Simulation;
            var file = Controls<Menu>(main).Single().Items.Cast<MenuItem>().Single(i => Equals(i.Header, "_File"));
            var example = file.Items.Cast<MenuItem>().Single(i => i.Header.ToString()!.Contains(StudentExample.CurrentTitle));
            example.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            exampleOutput = workspace.CsvDirectory;
            var currentTitle = workspace.Title;
            Must(currentTitle == StudentExample.CurrentTitle && workspace.Doc.Find("e77")?.Name == "First doctor contact recorded" && !workspace.HasUnsavedWork,
                "File example opens the current ED shifts");
            var run = Controls<Button>(view).Single(b => Equals(b.Content, "Run simulation"));
            run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => workspace.Finished != null && workspace.ResultIsCurrent, "Current bundled model finishes");
            var tabs = Controls<TabControl>(view).Single();
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, "Result details"));
            Pump();
            var compare = Controls<Button>(view).Single(b => Equals(b.Content, "Compare evening relief shifts"));
            var originalResult = workspace.Finished;
            compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => Controls<Grid>(view).Any(g => AutomationProperties.GetName(g) == "Hourly wait comparison"), "Comparison displays the wait table");
            Must(ReferenceEquals(workspace.Finished, originalResult) && workspace.Title == currentTitle, "Both scenarios appear within the current model");
            var grid = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Hourly wait comparison");
            var cells = GridCells(grid);
            Must(grid.RowDefinitions.Count == 25, "24 arrival-hour comparisons");
            for (int h = 0; h < 24; h++)
            {
                var a = current[h];
                var b = relief[h];
                double currentMean = a.TotalWaitSeconds / a.CompletedWaits / 60;
                double reliefMean = b.TotalWaitSeconds / b.CompletedWaits / 60;
                Must(Math.Abs(Number(h, 1) - currentMean) < .00501 && Math.Abs(Number(h, 2) - reliefMean) < .00501 &&
                    Math.Abs(Number(h, 3) - (reliefMean - currentMean)) < .00501 &&
                    Number(h, 4) == a.CompletedWaits && Number(h, 5) == b.CompletedWaits, "Two patient means, change and denominators at hour " + h);
            }
            CheckStaffing(view, workspace, current, relief);
            var text = Controls<TextBlock>(view).Where(t => t.IsVisible).Select(t => t.Text).ToArray();
            Must(text.Contains(StudentExample.CurrentTitle) && text.Contains(StudentExample.EveningReliefTitle),
                "Both packaged study labels are displayed in the scenario table");
            var summaries = text.Where(t => t.Contains("shorter", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("longer", StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var direction in new[] { "shorter", "longer" })
            {
                var summary = summaries.Single(t => t.Contains(direction, StringComparison.OrdinalIgnoreCase));
                var parts = summary.Split(". The largest ");
                var hours = new HashSet<int>();
                foreach (Match match in Regex.Matches(parts[0], @"(\d\d):00[–-](\d\d):00"))
                {
                    int first = int.Parse(match.Groups[1].Value), end = int.Parse(match.Groups[2].Value);
                    for (int h = first; h < (end == 0 ? 24 : end); h++) hours.Add(h);
                }
                double Delta(int h) => relief[h].TotalWaitSeconds / (60 * relief[h].CompletedWaits)
                    - current[h].TotalWaitSeconds / (60 * current[h].CompletedWaits);
                var changed = Enumerable.Range(0,24).Where(h => direction == "shorter" ? Delta(h) <= -.005 : Delta(h) >= .005).ToArray();
                Must(hours.SetEquals(changed), "Narrative matches all " + direction + " hours");
                var biggest = changed.MaxBy(h => Math.Abs(Delta(h)));
                Must(parts.Length == 2 && parts[1].Contains($"{Math.Abs(Delta(biggest)):0.00} min at {biggest:00}:00"),
                    "Narrative matches the magnitude and hour of the largest change");
            }
            CheckPackagedModels();
            Must(csvBefore.SequenceEqual(Directory.GetFiles(samples, "*.csv", SearchOption.AllDirectories)), "Packaged directory clean after comparison");
            var evidence = new {
                MenuItem = example.Header.ToString()!.Replace("_", ""),
                Button = compare.Content,
                Models = fileHashes,
                BuildFilesSha256 = new[] { "LineSimulator.exe", "LineSimulator.dll", "LineSimulator.Model.dll", "LineSimulator.Engine.dll",
                    "LineSimulator.Worker.exe", "LineSimulator.Worker.dll" }.ToDictionary(name => name,
                    name => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,name))))),
                TableHeaders = Enumerable.Range(0, 6).Select(c => cells[(0,c)]).ToArray(),
                DisplayedWaitRows = Enumerable.Range(1, 24).Select(r => Enumerable.Range(0, 6).Select(c => cells[(r,c)]).ToArray()).ToArray(),
                Interpretations = summaries,
                Checked = "Both packaged models match the ED case files. The native Result details table agrees with individual-patient evidence at all 24 arrival hours. Doctor and general nurse staffing were checked against both run records."
            };
            File.WriteAllText(Path.Combine(studyDirectory, "student-comparison-check.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("PASS student example, actual Run and comparison buttons, 24 paired waits and counts, both staffing tables, and both directions of change.");
            double Number(int hour, int col) => double.Parse(cells[(hour + 1, col)].Replace('−', '-'), CultureInfo.CurrentCulture);
        }
        finally
        {
            main.Close();
            expected.Dispose();
            if (exampleOutput != null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(exampleOutput)), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(exampleOutput).StartsWith("LineSimulator-example-", StringComparison.Ordinal)
                && Directory.Exists(exampleOutput)) Directory.Delete(exampleOutput, recursive: true);
        }
    }

    private static Dictionary<(int, int), string> GridCells(Grid grid) => grid.Children.Cast<Border>()
        .ToDictionary(b => (Grid.GetRow(b), Grid.GetColumn(b)), b => ((TextBlock)b.Child).Text);

    private static void Until(Func<bool> ready, string message)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && timer.Elapsed < TimeSpan.FromMinutes(2)) { Pump(); Thread.Sleep(10); }
        Must(ready(), message);
    }

    private static void CheckStaffing(SimulationView view, Workspace workspace, ChartHour[] current, ChartHour[] relief)
    {
        var expander = Controls<Expander>(view).Single(e => Equals(e.Header, "Hourly staffing comparison"));
        expander.IsExpanded = true;
        Pump();
        var selector = Controls<ComboBox>(view).Single(c => AutomationProperties.GetName(c) == "Comparison resource");
        foreach (var id in new[] { "e1", "e2" })
        {
            selector.SelectedItem = selector.Items.Cast<object>().Single(row => Cell(row, "Name") == workspace.Doc.Find(id)!.Name);
            Pump();
            var grid = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Hourly staffing comparison");
            Must(grid.RowDefinitions.Count == 25, "24 hourly staffing comparisons");
            var cells = GridCells(grid);
            for (int col = 1; col < grid.ColumnDefinitions.Count; col++)
            {
                string header = cells[(0,col)];
                bool comparison = header.Contains("Comparison", StringComparison.OrdinalIgnoreCase);
                bool staffed = header.Contains("staffed", StringComparison.OrdinalIgnoreCase);
                bool busy = header.Contains("busy", StringComparison.OrdinalIgnoreCase);
                if (!staffed && !busy) continue;
                for (int h = 0; h < 24; h++)
                {
                    var r = comparison ? relief[h] : current[h];
                    var expected = id == "e1" ? staffed ? r.DoctorsStaffed : r.DoctorsBusy : staffed ? r.GeneralNursesStaffed : r.GeneralNursesBusy;
                    Must(Math.Abs(double.Parse(cells[(h+1,col)], CultureInfo.CurrentCulture) - expected) < .00501,
                        $"{header} at {h:00}:00 for {id}");
                }
            }
        }
    }
}
