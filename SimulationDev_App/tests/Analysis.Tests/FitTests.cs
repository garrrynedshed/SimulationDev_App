using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static class FitTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static void Run(string dir, Workspace ws, AnalysisWindow window, string? screenshot)
    {
        var uniform = AnalysisFit.Score([0,1,2], "Uniform", [0,2]);
        Check(Math.Abs(uniform.KS - 1.0/3) < 1e-12 && Math.Abs(uniform.BinError - 1.0/6) < 1e-12, "Uniform KS and TV");
        Check(uniform.ExpectedCount(1, 1, 10) == 5, "Expected histogram count in a width-one bin");
        Check(AnalysisFit.Rank([3,3,3]).Single() is { Family: "Fixed", KS: 0, BinError: 0 }, "Constant point mass");
        Check(AnalysisFit.Score([0,0,1], "Uniform", [0,1]).KS == 2.0/3, "Ties in empirical CDF");
        Check(AnalysisFit.Score([0,1,2], "Triangular", [0,0,2]).KS is >= 0 and <= 1 &&
              AnalysisFit.Score([0,1,2], "Triangular", [0,2,2]).KS is >= 0 and <= 1, "Endpoint triangular modes");
        foreach (double[] invalid in new double[][] { [], [1], [-1,1], [1,double.PositiveInfinity] })
        {
            try { AnalysisFit.Rank(invalid); throw new Exception("Invalid fit sample accepted"); }
            catch (FormatException) { }
        }
        string model = Path.Combine(dir, "distribution-fit.model");
        File.Copy(Path.GetFullPath("samples/distribution-fit.model"), model);
        foreach (string file in new[] { "fit-service.csv", "fit-arrivals.csv" })
            File.Copy(Path.GetFullPath("app/Samples/" + file), Path.Combine(dir, file));
        ws.Open(model);
        window.RefreshOutputs();
        var panel = window.FitPanel;
        void Open(string file, int column, bool gaps)
        {
            window.Files.SelectedItem = window.Files.Items.Cast<AnalysisWindow.Output>().Single(o => Path.GetFileName(o.Path) == file);
            window.Column.SelectedIndex = column;
            window.Mode.SelectedIndex = gaps ? 1 : 0;
            window.Graph.SelectedIndex = (int)AnalysisView.DistributionFit;
        }
        void Target(string type) => panel.Targets.SelectedItem = panel.Targets.Items.Cast<AnalysisFitPanel.Target>().Single(t => t.Element.Type == type);
        void ClickApply()
        {
            Check(panel.Apply.IsEnabled, panel.Status.Text);
            panel.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        Open("fit-arrivals.csv", 1, true);
        Check(panel.Families.SelectedItem as string == "Exponential" && !panel.Apply.IsEnabled, "Arrival ranking and explicit target");
        var arrivals = AnalysisRecording.Read(Path.Combine(dir, "fit-arrivals.csv")).Values(1,null,true,false);
        Check(arrivals.Sorted.Length == 1426 && Math.Abs(arrivals.Mean - 60.4414) < .00005, "PM recorded gaps");
        var arrivalFit = AnalysisFit.Rank(arrivals.Sorted)[0];
        Console.WriteLine($"Arrival sample: n={arrivals.Sorted.Length}, {arrivalFit.Family} mean {arrivalFit.Parameters[0]:F4} s, KS {arrivalFit.KS:F4}, TV {arrivalFit.BinError:F4}.");
        var original = ws.Doc;
        Target("create");
        Check(panel.Status.Text.Contains("within-repeat differences") && panel.Status.Text.Contains("Time (s)") &&
            panel.Status.Text.Contains("Demand · Create interarrival"), "Arrival transformation, source and target preview");
        panel.Parameters.Text = "invalid";
        Check(!panel.Apply.IsEnabled && ReferenceEquals(ws.Doc, original), "Invalid edit applied");
        panel.Parameters.Text = "55";
        ClickApply();
        Check(ws.Doc.Find("e1")!.Choice("interval") == "EXPONENTIAL(55)" && ws.Doc.Find("e1")!.Choice("firstArrival") == original.Find("e1")!.Choice("firstArrival"),
            "Edited Create fit");
        ws.Editor.Undo();
        Check(ReferenceEquals(ws.Doc, original), "Create undo");

        Open("fit-service.csv", 3, false);
        Check(panel.Families.SelectedItem as string == "Triangular", "Service fit ranking");
        Target("process");
        Check(panel.Status.Text.Contains("Inspection service (s)") && panel.Status.Text.Contains("recorded work duration") &&
            panel.Status.Text.Contains("Inspect part · Process service") && !panel.Status.Text.Contains("Warning"), "Service meaning and target preview");
        var service = AnalysisRecording.Read(Path.Combine(dir, "fit-service.csv")).Values(3,null,false,false);
        var fit = AnalysisFit.Rank(service.Sorted)[0];
        Check(service.Sorted.Length == 1426 && service.Sorted[0] == 15.610936 && service.Sorted[^1] == 69.569724 && Math.Abs(service.Mean-40.4293) < .00005, "PM recorded service");
        Console.WriteLine($"Service sample: n={service.Sorted.Length}, {fit.Family} ({string.Join(", ",fit.Parameters.Select(p=>p.ToString("F4")))}) s, KS {fit.KS:F4}, TV {fit.BinError:F4}.");
        if (screenshot != null)
        {
            window.Width = 900;
            window.Height = 770;
            Program.SaveWindow(window, screenshot);
        }
        panel.Families.SelectedItem = "Uniform";
        panel.Parameters.Text = "40; 30";
        Check(!panel.Apply.IsEnabled, "Reversed support");
        panel.Parameters.Text = "30; 40";
        ClickApply();
        Check(ws.Doc.Find("e3")!.Choice("work") == "UNIFORM(30,40)" && ws.Doc.Find("e3")!.Choice("resource") == "e6", "Process fit");
        string saved = Path.Combine(dir,"fitted.model");
        ws.Save(saved);
        var reopened = ModelFile.Open(saved);
        Check(reopened.Find("e3")!.Choice("work") == "UNIFORM(30,40)", "Saved fit");
        string runDir = Directory.CreateDirectory(Path.Combine(dir, "fitted-output")).FullName;
        var run = ws.Worker.RunAsync(reopened, _ => {}, default, runDir).GetAwaiter().GetResult();
        var observed = AnalysisRecording.Read(Path.Combine(runDir, "fit-service.csv")).Values(3,null,false,false);
        Check(run.CsvErrors.Count == 0 && observed.Sorted.Length > 0 && observed.Sorted[0] >= 30 && observed.Sorted[^1] <= 40, "Worker applied service distribution");

        foreach (var (column, heading, warning) in new[] { (4, "Queue wait", "before service"), (5, "Time in line", "count waiting twice") })
        {
            window.Column.SelectedIndex = column;
            Target("process");
            Check(panel.Status.Text.Contains(heading) && panel.Status.Text.Contains("Process service") &&
                panel.Status.Text.Contains("Warning") && panel.Status.Text.Contains(warning), "Source meaning and wait/elapsed mismatch");
        }

        // A file opened directly lacks the collector metadata. Its recognized clock alias still needs differencing.
        window.OpenRecording(Path.Combine(dir, "fit-arrivals.csv"));
        window.Column.SelectedIndex = 3;
        window.Graph.SelectedIndex = (int)AnalysisView.DistributionFit;
        Check(panel.Families.Items.IsEmpty && !panel.Apply.IsEnabled, "Standalone Admission time alias");
        window.Mode.SelectedIndex = 1;
        Check(panel.Families.SelectedItem as string == "Exponential", "External alias after differencing");
        // Clear file selection by opening an external file before selecting the model output.
        Open("fit-arrivals.csv", 3, false);
        Check(panel.Families.Items.IsEmpty && !panel.Apply.IsEnabled, "Model-derived LineEntry timestamp");
        foreach (string alias in new[] { "LineEntry (s)", "TimeNow", "Event timestamp (min)", "Arrival time (h)" })
            Check(AnalysisFitSource.Classify(alias,null) == AnalysisMeasure.Timestamp, "Clock alias " + alias);
        Check(AnalysisFitSource.Classify("My custom admission (s)", "LineEntry") == AnalysisMeasure.Timestamp &&
            AnalysisFitSource.Classify("Delay 1 (s)", "WaitingTime") == AnalysisMeasure.QueueWait &&
            AnalysisFitSource.Classify("Delay 2 (s)", "ElapsedInLine") == AnalysisMeasure.Elapsed, "Custom headings retain recorder meaning");

        string minutesCsv = Path.Combine(dir, "service-minutes.csv");
        File.WriteAllLines(minutesCsv, new[] { "Repeat,Time (s),Service (min)" }.Concat(service.Points.Select((p,i) =>
            $"1,{i},{(p.Y / 60).ToString("R", CultureInfo.InvariantCulture)}")));
        window.OpenRecording(minutesCsv);
        window.Column.SelectedIndex = 2;
        window.Graph.SelectedIndex = (int)AnalysisView.DistributionFit;
        Target("process");
        ClickApply();
        var secondsExpression = ws.Doc.Find("e3")!.Choice("work");
        Check(secondsExpression.StartsWith("TRIANGULAR("), "Minutes sample retained triangular fit");
        var restored = secondsExpression["TRIANGULAR(".Length..^1].Split(',').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToList();
        Check(restored.Zip(fit.Parameters).All(pair => Math.Abs(pair.First-pair.Second) < 1e-10), "Fitted minutes converted to second parameters");
        var minutesFit = AnalysisFit.Rank(AnalysisRecording.Read(minutesCsv).Values(2,null,false,false).Sorted)[0];
        Check(Math.Abs(fit.KS - minutesFit.KS) < 1e-12, "Scale-invariant KS");
        string fixture = Path.Combine(dir, "fit-errors.csv");
        File.WriteAllText(fixture, "Repeat,Time (s),Part,Service (min),Unknown,Negative (s),Zero (s)\n1,0,1,2,1,-1,0\n1,1,2,2,2,1,0\n");
        window.OpenRecording(fixture);
        window.Graph.SelectedIndex = (int)AnalysisView.DistributionFit;
        Check(panel.Families.Items.IsEmpty && !panel.Apply.IsEnabled, "Absolute event clock used as duration");
        window.Column.SelectedIndex = 3;
        Target("process");
        ClickApply();
        Check(ws.Doc.Find("e3")!.Choice("work") == "120", "Minutes converted to seconds");
        window.Column.SelectedIndex = 4;
        Target("process");
        Check(panel.Units.IsEnabled && !panel.Apply.IsEnabled, "Unknown units need explicit assignment");
        panel.Units.SelectedItem = "ms";
        Check(panel.Apply.IsEnabled, "Explicit unit");
        window.Column.SelectedIndex = 5;
        Check(!panel.Apply.IsEnabled && panel.Families.Items.IsEmpty, "Negative durations");
        window.Column.SelectedIndex = 6;
        Target("create");
        var beforeZero = ws.Doc;
        ClickApply();
        Check(ReferenceEquals(ws.Doc, beforeZero) && panel.Status.Text.Contains("microsecond"), "Zero Create rejected visibly");
        ws.New();
        Check(!panel.Apply.IsEnabled && panel.Targets.Items.IsEmpty, "Stale target after New");
        Console.WriteLine("WPF fit ranking, parameter edits, unit conversion, explicit Apply to both targets, errors, undo, save/reopen and worker sampling passed.");
    }
}
