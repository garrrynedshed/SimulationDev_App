using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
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
        Check(panel.Parameters.Count == 1 && AutomationProperties.GetName(panel.Parameters[0]) == "Mean duration (s)" &&
            double.Parse(panel.Parameters[0].Text, CultureInfo.CurrentCulture) == arrivalFit.Parameters[0], "Exponential mean is labeled, measured in seconds, and prefilled");
        panel.Parameters[0].Text = "invalid";
        Check(!panel.Apply.IsEnabled && !panel.SaveFit.IsEnabled && panel.ParameterError.Text.Contains("Mean duration") &&
            ReferenceEquals(ws.Doc, original), "Invalid mean names the field and disables both actions");
        panel.Parameters[0].Text = "0";
        Check(panel.ParameterError.Text.Contains("greater than zero"), "Exponential mean must be positive");
        Click(panel.Restore);
        Check(panel.Apply.IsEnabled && !panel.Restore.IsEnabled &&
            double.Parse(panel.Parameters[0].Text, CultureInfo.CurrentCulture) == arrivalFit.Parameters[0], "Restore clears an invalid draft and returns to the estimate");
        panel.Parameters[0].Text = "55";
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
        Check(panel.Parameters.Select(AutomationProperties.GetName).SequenceEqual(["Minimum (s)", "Most likely (s)", "Maximum (s)"]),
            "Triangular shows three named parameter fields in order");
        panel.Parameters[1].Text = "1000";
        Check(!panel.Apply.IsEnabled && !panel.SaveFit.IsEnabled && panel.ParameterError.Text.Contains("between Minimum and Maximum"),
            "Triangular peak outside the endpoints is explained");
        panel.Families.SelectedItem = "Uniform";
        Check(panel.Parameters.Select(AutomationProperties.GetName).SequenceEqual(["Minimum (s)", "Maximum (s)"]),
            "Switching family removes the old field and shows Uniform estimates");
        panel.Parameters[0].Text = "40";
        panel.Parameters[1].Text = "30";
        Check(!panel.Apply.IsEnabled && panel.ParameterError.Text.Contains("Maximum must be greater than Minimum"), "Reversed support");
        panel.Parameters[0].Text = "30";
        panel.Parameters[1].Text = "40";
        panel.Families.SelectedItem = "Exponential";
        panel.Families.SelectedItem = "Uniform";
        Check(panel.Parameters[0].Text == "30" && panel.Parameters[1].Text == "40", "Valid edits persist when switching families within a recording");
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
        Check(panel.Parameters.Count == 1 && AutomationProperties.GetName(panel.Parameters[0]) == "Duration (min)",
            "Constant observations show a single fixed duration in recording minutes");
        ClickApply();
        Check(ws.Doc.Find("e3")!.Choice("work") == "120", "Minutes converted to seconds");
        SaveFit("Recorded minutes");
        var minutes = ws.Doc.Distributions.Single();
        Check(minutes.Seconds.Single() == 120, "Catalog stores minutes in seconds");
        window.Column.SelectedIndex = 4;
        Target("process");
        Check(panel.Units.IsEnabled && !panel.Apply.IsEnabled, "Unknown units need explicit assignment");
        panel.Units.SelectedItem = "ms";
        Check(panel.Apply.IsEnabled && AutomationProperties.GetName(panel.Parameters.Single()) == "Mean duration (ms)", "Explicit unit labels the mean duration");
        SaveFit("Recorded milliseconds");
        Check(ws.Doc.Distributions.Length == 2 && Math.Abs(ws.Doc.Distributions[1].Seconds.Single() - .0015) < 1e-15,
            "Independent millisecond fit in catalog");
        var view = new SimulationView(ws);
        view.Select("e1");
        Select(view.Properties.Input("arrivals"), "Saved distribution");
        Select(view.Properties.Input("distributionId"), "Recorded minutes");
        view.Select("e3");
        Select(view.Properties.Input("workVaries"), "Saved distribution");
        Select(view.Properties.Input("distributionId"), "Recorded milliseconds");
        Check(ws.Doc.Find("e1")!.Choice("distributionId") == minutes.Id && ws.Doc.Find("e3")!.Choice("distributionId") == ws.Doc.Distributions[1].Id,
            "Create and Process pick saved fits by ID");
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var catalog = Application.Current.Windows.OfType<Window>().Single(item => item.Title == "Saved distributions");
            Click(FindButton(catalog, "Delete"));
            Check(Descendants(catalog).OfType<TextBlock>().Any(text => text.Text.Contains("used by Demand")), "Referenced deletion reports the Create block");
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().Single(item => item.Title == "Rename distribution");
                Field(dialog, "Distribution name").Text = "Renamed minutes";
                Click(FindButton(dialog, "Rename"));
            });
            Click(FindButton(catalog, "Rename…"));
            Click(FindButton(catalog, "Close"));
        });
        Click(FindButton(window, "Saved distributions…"));
        Check(ws.Doc.Distributions[0].Name == "Renamed minutes" && ws.Doc.Find("e1")!.Choice("distributionId") == minutes.Id,
            "Renaming a referenced saved fit preserves its ID");
        var host = new Window { Content = view, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            host.Show();
            var tab = Descendants(view).OfType<TabItem>().Single(item => Equals(item.Header, "Saved Distributions"));
            tab.IsSelected = true;
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var savedList = Descendants(tab).OfType<ListBox>().Single();
            Check(savedList.Items.Cast<SavedDistribution>().Select(item => item.Name).SequenceEqual(["Renamed minutes", "Recorded milliseconds"]),
                "Saved Distributions tab displays the current catalog");
            Click(FindButton(tab, "Delete"));
            Check(Descendants(tab).OfType<TextBlock>().Any(text => text.Text.Contains("used by Demand")), "Tab preserves deletion protection");
            var catalogFile = Path.Combine(dir, "saved-distributions.model");
            ws.Save(catalogFile);
            ws.Open(catalogFile);
            Check(savedList.Items.Count == 2 && ws.Doc.Find("e1")!.Choice("distributionId") == minutes.Id,
                "Saved catalog and block assignment reappear on reopen");
            Console.WriteLine("Saved Distributions tab shows saved names, prevents deleting an assigned fit, and refreshes on model reopen.");
        }
        finally
        {
            host.Content = null;
            host.Close();
        }
        window.Column.SelectedIndex = 5;
        Check(!panel.Apply.IsEnabled && panel.Families.Items.IsEmpty, "Negative durations");
        window.Column.SelectedIndex = 6;
        Target("create");
        var beforeZero = ws.Doc;
        ClickApply();
        Check(ReferenceEquals(ws.Doc, beforeZero) && panel.Status.Text.Contains("microsecond"), "Zero Create rejected visibly");
        ws.New();
        Check(!panel.Apply.IsEnabled && panel.Targets.Items.IsEmpty, "Stale target after New");
        var sets = Descendants(view).OfType<ShiftSetsPanel>().Single();
        Click(FindButton(sets, "New shift set"));
        Field(sets, "Shift set name").Text = "Discard on New";
        ws.New();
        Check(Field(sets, "Shift set name").Text == "", "A new model clears a pending shift draft even with an empty catalog");
        Click(FindButton(sets, "New shift set"));
        Field(sets, "Shift set name").Text = "Clinical shifts";
        Field(sets, "Shift name").Text = "Day";
        Field(sets, "Start time").Text = "06:00";
        Field(sets, "End time").Text = "22:00";
        Click(FindButton(sets, "Add shift"));
        Field(sets, "Shift name", 1).Text = "Overnight";
        Field(sets, "Start time", 1).Text = "21:00";
        Field(sets, "End time", 1).Text = "06:00";
        Click(FindButton(sets, "Save shift set"));
        Check(ws.Doc.ShiftSets.Count == 0 && Descendants(sets).OfType<TextBlock>().Any(text => text.Text.Contains("overlap")) &&
            Field(sets, "Shift name", 1).Text == "Overnight", "Invalid shift rows stay editable with overlap feedback");
        Field(sets, "Start time", 1).Text = "22:00";
        Click(FindButton(sets, "Save shift set"));
        var shiftSet = ws.Doc.ShiftSets.Single();
        view.AddFromToolbox(ElementTypes.ShiftClock);
        string clockId = view.Selected!;
        Select(view.Properties.Input("shiftSet"), "Clinical shifts");
        view.AddFromToolbox(ElementTypes.Decide);
        string decisionId = view.Selected!;
        Select(view.Properties.Input("decideMode"), "Current shift");
        Select(view.Properties.Input("shiftMember"), "Overnight");
        Check(ws.Doc.Find(clockId)!.Choice("shiftSet") == shiftSet.Id && ws.Doc.Find(clockId)!.To.Length == 0 &&
            ws.Doc.Find(decisionId)!.Choice("shiftMember") == shiftSet.Members[1].Id, "Portless clock and shift Decide use model IDs");
        Select(view.Properties.Input("decideMode"), "Clock hour range");
        ((TextBox)view.Properties.Input("hourStart")!).Text = "22";
        ((TextBox)view.Properties.Input("hourEnd")!).Text = "6";
        Check(ws.Doc.Find(decisionId)!["hourStart"].Number == 22 && ws.Doc.Find(decisionId)!["hourEnd"].Number == 6, "Hour Decide wraps overnight");
        ws.New();
        Console.WriteLine("WPF catalog saves minute and millisecond fits, block pickers retain IDs, and Shift Sets preserve an invalid draft for correction.");
        Console.WriteLine("Family-specific fields, unit labels, parameter validation, restored estimates, and retained edits across family switches passed.");
        Console.WriteLine("WPF fit ranking, parameter edits, unit conversion, explicit Apply to both targets, errors, undo, save/reopen and worker sampling passed.");

        void SaveFit(string name)
        {
            Check(panel.SaveFit.IsEnabled, "Save to model needs valid parameters and units");
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().Single(item => item.Title == "Save fit to model");
                Field(dialog, "Distribution name").Text = name;
                Click(FindButton(dialog, "Save fit"));
            });
            Click(panel.SaveFit);
        }
    }

    private static void Select(Control? control, string label)
    {
        var picker = (ComboBox)control!;
        picker.SelectedItem = picker.Items.Cast<object>().Single(item => item.ToString() == label);
    }

    private static TextBox Field(DependencyObject parent, string label, int occurrence = 0) =>
        Descendants(parent).OfType<TextBox>().Where(box => AutomationProperties.GetName(box) == label).ElementAt(occurrence);

    private static Button FindButton(DependencyObject parent, string caption) =>
        Descendants(parent).OfType<Button>().Single(button => button.Content as string == caption);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent) => LogicalTreeHelper.GetChildren(parent)
        .OfType<DependencyObject>().SelectMany(child => new[] { child }.Concat(Descendants(child)));
}
