using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

public sealed partial class SimulationView
{
    private FinishedRun? comparisonBase, comparisonRun;
    private string comparisonName = "", comparisonMessage = "";
    private CancellationTokenSource? comparisonStop;

    private void ResetObsoleteComparison()
    {
        if (comparisonBase == workspace.Finished && workspace.ResultIsCurrent) return;
        comparisonStop?.Cancel();
        comparisonStop = null;
        comparisonBase = comparisonRun = null;
        comparisonMessage = "";
    }

    public async Task CompareScenarioAsync(string path)
    {
        if (!workspace.ResultIsCurrent) return;
        comparisonStop?.Cancel();
        using var stop = new CancellationTokenSource();
        comparisonStop = stop;
        comparisonBase = workspace.Finished;
        comparisonMessage = "Running " + Path.GetFileName(path) + "…";
        BuildDetails();
        try
        {
            var loaded = await workspace.CompareFileAsync(path, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            comparisonRun = loaded;
            comparisonName = string.Equals(Path.GetFullPath(path), StudentExample.EveningReliefPath, StringComparison.OrdinalIgnoreCase)
                ? StudentExample.EveningReliefTitle : Path.GetFileName(path);
            workspace.RecordActivity($"Compared the current run with {comparisonName}.");
            comparisonMessage = "";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (comparisonStop == stop) comparisonMessage = "Comparison run stopped.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ModelFileException or RunProblemException or ArgumentException)
        {
            if (comparisonStop == stop) comparisonMessage = $"Could not compare {Path.GetFileName(path)}. {ex.Message}";
        }
        finally
        {
            if (comparisonStop == stop)
            {
                comparisonStop = null;
                BuildDetails();
                RefreshReport();
            }
        }
    }

    private FrameworkElement ComparisonPanel()
    {
        var panel = new StackPanel();
        if (!workspace.ResultIsCurrent) return panel;
        var choose = Ui.Button("Compare scenario…", async () =>
        {
            var dialog = new OpenFileDialog { Title = "Choose a scenario to run and compare", Filter = "LineSimulator models (*.model)|*.model|All files (*.*)|*.*" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) await CompareScenarioAsync(dialog.FileName);
        });
        var actions = new WrapPanel { Margin = new(0, 7, 0, 4) };
        actions.Children.Add(choose);
        if (workspace.Title == StudentExample.CurrentTitle ||
            string.Equals(Path.GetFileName(workspace.FilePath), Path.GetFileName(StudentExample.CurrentPath), StringComparison.OrdinalIgnoreCase))
            actions.Children.Add(Ui.Button("Compare evening relief shifts", async () => await CompareScenarioAsync(StudentExample.EveningReliefPath)).With(new(6,0,0,0)));
        if (comparisonStop is {} stop)
            actions.Children.Add(Ui.Button("Stop comparison", stop.Cancel).With(new(6,0,0,0)));
        if (comparisonRun != null && comparisonStop == null)
            actions.Children.Add(Ui.Button("Close comparison", () => { comparisonRun = null; comparisonMessage = ""; BuildDetails(); }).With(new(6,0,0,0)));
        panel.Children.Add(actions);
        if (comparisonMessage != "") panel.Children.Add(Ui.Say(comparisonMessage));
        if (comparisonRun == null) return panel;

        panel.Children.Add(Ui.Heading("Scenario comparison", 17));
        var current = workspace.Finished!;
        panel.Children.Add(Table(["Run measure", "Current scenario", "Comparison scenario"], [
            (false, new[] { "Model", workspace.Title, comparisonName }),
            (false, new[] { "Output (completed units/h)", Value(current.Result.Output.Mean), Value(comparisonRun.Result.Output.Mean) }),
            (false, new[] { "Run settings", Settings(current.Doc), Settings(comparisonRun.Doc) })
        ]));
        var means = MeanComparisons(current.Result, new Structure(current.Doc), comparisonRun.Result, new Structure(comparisonRun.Doc));
        if (means.Count > 0)
        {
            var section = Ui.Stack(Ui.Say(means[0].Comparison.Paired
                ? "Paired t, repeat by repeat: both runs have as many repeats. Marked rows differ: the 95% interval leaves out 0."
                : "Welch's t: the runs have different numbers of repeats. Marked rows differ: the 95% interval leaves out 0.", 12, Ui.Muted).With(new(0, 4, 0, 4)));
            section.Children.Add(Table(["Response", "Current", "Comparison", "Difference, current less comparison (95%)", "p-value"],
                means.Select(m => (m.Comparison.Differs, new[] { m.Name, Value(m.Comparison.FirstMean), Value(m.Comparison.SecondMean),
                    $"{Value(m.Comparison.Difference)} [{Value(m.Comparison.Low)}, {Value(m.Comparison.High)}]",
                    m.Comparison.PValue < 0.001 ? "< 0.001" : m.Comparison.PValue.ToString("0.###") }))));
            panel.Children.Add(new Expander { Header = "Compare means", Content = section, IsExpanded = true, Margin = new(0, 8, 0, 0) });
        }
        var leftStructure = new Structure(current.Doc);
        var rightStructure = new Structure(comparisonRun.Doc);
        var waitOptions = Matched(current.Result.HourlyWaits.Select(x => x.Key), comparisonRun.Result.HourlyWaits.Select(x => x.Key), true);
        var resourceOptions = Matched(current.Result.HourlyResources.Select(x => x.Key), comparisonRun.Result.HourlyResources.Select(x => x.Key), false);
        if (waitOptions.Length > 0)
        {
            var host = new StackPanel();
            AddSelector(panel, "Comparison wait measurement", waitOptions, pair => ShowWaitComparison(host,
                current.Result.HourlyWaits.Where(x => x.Key == pair.Left), comparisonRun.Result.HourlyWaits.Where(x => x.Key == pair.Right)));
            panel.Children.Add(host);
        }
        else panel.Children.Add(Ui.Say("No matching hourly wait measurement was recorded in both runs."));
        if (resourceOptions.Length > 0)
        {
            var host = new StackPanel();
            var section = Ui.Stack();
            AddSelector(section, "Comparison resource", resourceOptions, pair => ShowResourceComparison(host,
                current.Result.HourlyResources.Where(x => x.Key == pair.Left), comparisonRun.Result.HourlyResources.Where(x => x.Key == pair.Right)));
            section.Children.Add(host);
            panel.Children.Add(new Expander { Header = "Hourly staffing comparison", Content = section });
        }
        return panel;

        ComparisonPair[] Matched(IEnumerable<string> left, IEnumerable<string> right, bool wait)
        {
            var byName = right.Distinct().Select(key => (key, element: rightStructure.ByKey(key)!))
                .GroupBy(x => x.element.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
            var matches = new List<ComparisonPair>();
            foreach (string key in left.Distinct())
            {
                var element = leftStructure.ByKey(key)!;
                if (byName.TryGetValue(element.Name.Trim(), out var other) &&
                    (!wait || Mapping(element) == Mapping(other.element)))
                    matches.Add(new(element.Name, key, other.key));
            }
            return matches.OrderByDescending(x => !wait && !string.IsNullOrWhiteSpace(leftStructure.ByKey(x.Left)!.Choice("staffingSchedule")))
                .ThenBy(x => x.Name).ToArray();
        }
    }

    private static (string Arrival, string Wait) Mapping(Element element)
    {
        var arrival = element.Choice("hourlyArrival").Trim();
        return arrival.Length == 0 ? ("Arrived","DoctorWait") : (arrival,element.Choice("hourlyWait").Trim());
    }

    private static string Settings(ModelDoc doc) => $"{doc.Settings["hours"].Number:g} h, {doc.Settings["warmup"].Number:g} h warm-up, {doc.Settings["repeats"].Number:g} repeats, seed {doc.Seed}";

    private sealed record ComparisonPair(string Name, string Left, string Right);

    /// Each response that both runs report by the same name, compared as Arena's Output Analyzer compares means.
    private static List<(string Name, MeanComparison Comparison)> MeanComparisons(RunResult current, Structure currentModel, RunResult other, Structure otherModel)
    {
        var list = new List<(string, MeanComparison)>();
        var others = other.Responses.GroupBy(r => RunResponses.Name(otherModel, r.Key)).ToDictionary(g => g.Key, g => g.First());
        foreach (var response in current.Responses)
        {
            string name = RunResponses.Name(currentModel, response.Key);
            if (!others.TryGetValue(name, out var match) || response.Repeats.Length < 2 || match.Repeats.Length < 2) continue;
            try { list.Add((name, OutputAnalyzer.CompareMeans(response.Repeats, match.Repeats, response.Repeats.Length == match.Repeats.Length))); }
            catch (FormatException) { }
        }
        return list;
    }

    private static void AddSelector(StackPanel panel, string name, ComparisonPair[] options, Action<ComparisonPair> selected)
    {
        var box = new ComboBox { ItemsSource = options, DisplayMemberPath = "Name", SelectedIndex = 0 };
        AutomationProperties.SetName(box, name);
        panel.Children.Add(Ui.Say(name, 12, Ui.Muted));
        panel.Children.Add(box);
        selected(options[0]);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComparisonPair pair) selected(pair); };
    }

    private sealed record WaitPair(int Hour, HourlyWait? Left, HourlyWait? Right)
    {
        public double? Change => Mean(Right) - Mean(Left);
    }
    private static double? Mean(HourlyWait? w) => w?.Count > 0 ? w.TotalWaitSeconds / (60 * w.Count) : null;
    private static string HourSpan(int first, int last) => $"{first:00}:00–{(last + 1) % 24:00}:00";

    private static void ShowWaitComparison(StackPanel panel, IEnumerable<HourlyWait> left, IEnumerable<HourlyWait> right)
    {
        var current = left.ToDictionary(x => x.Hour);
        var alternative = right.ToDictionary(x => x.Hour);
        var rows = Enumerable.Range(0, 24).Select(h => new WaitPair(h, current.GetValueOrDefault(h), alternative.GetValueOrDefault(h))).ToArray();
        panel.Children.Clear();
        var comparable = rows.Where(x => x.Change.HasValue).ToArray();
        string Periods(IEnumerable<WaitPair> items)
        {
            var spans = new List<string>();
            int first = -1, last = -2;
            foreach (var item in items)
            {
                if (item.Hour != last + 1)
                {
                    if (first >= 0) spans.Add(HourSpan(first, last));
                    first = item.Hour;
                }
                last = item.Hour;
            }
            if (first >= 0) spans.Add(HourSpan(first, last));
            return string.Join(", ", spans);
        }
        void Describe(bool shorter)
        {
            var hours = comparable.Where(x => shorter ? x.Change <= -0.005 : x.Change >= 0.005).ToArray();
            if (hours.Length == 0) return;
            var biggest = hours.MaxBy(x => Math.Abs(x.Change!.Value))!;
            string direction = shorter ? "shorter" : "longer";
            panel.Children.Add(Ui.Say($"Mean waits were {direction} for arrivals during {Periods(hours)}. The largest {(shorter ? "decrease" : "increase")} was {Math.Abs(biggest.Change!.Value):0.00} min at {HourSpan(biggest.Hour,biggest.Hour)}."));
        }
        Describe(true);
        Describe(false);
        if (comparable.Length == 0) panel.Children.Add(Ui.Say("No hour has completed waits in both scenarios."));
        else if (comparable.All(x => Math.Abs(x.Change!.Value) < 0.005)) panel.Children.Add(Ui.Say("Mean waits differ by less than 0.005 minutes in every comparable hour."));
        panel.Children.Add(Ui.Say("Completed waits are grouped by arrival hour. Change is comparison minus current. A dash marks an unobserved mean.",12,Ui.Muted));
        var table = Table(["Arrival hour","Current mean (min)","Comparison mean (min)","Change (min)","Current count","Comparison count"],
            rows.Select(x => (false,new[] { HourSpan(x.Hour,x.Hour), Value(Mean(x.Left)), Value(Mean(x.Right)),
                x.Change?.ToString("+0.00;-0.00;0.00") ?? "—", (x.Left?.Count ?? 0).ToString(), (x.Right?.Count ?? 0).ToString() })));
        AutomationProperties.SetName(table,"Hourly wait comparison");
        panel.Children.Add(table);
    }

    private static void ShowResourceComparison(StackPanel panel,IEnumerable<HourlyResource> left,IEnumerable<HourlyResource> right)
    {
        var current = left.ToDictionary(x => x.Hour);
        var alternative = right.ToDictionary(x => x.Hour);
        string Units(HourlyResource? x, bool staffed) => Value(x?.ObservedHours > 0 ? (staffed ? x.StaffedUnitHours : x.BusyUnitHours) / x.ObservedHours : null);
        var table = Table(["Clock hour","Current staffed units","Comparison staffed units","Current busy units","Comparison busy units","Current utilization (%)","Comparison utilization (%)"],
            Enumerable.Range(0,24).Select(h =>
            {
                var a = current.GetValueOrDefault(h);
                var b = alternative.GetValueOrDefault(h);
                return (false,new[] { HourSpan(h,h),Units(a,true),Units(b,true),Units(a,false),Units(b,false),
                    UtilizationDisplay.Percent(a),UtilizationDisplay.Percent(b) });
            }));
        AutomationProperties.SetName(table,"Hourly staffing comparison");
        panel.Children.Clear();
        panel.Children.Add(table);
    }
}
