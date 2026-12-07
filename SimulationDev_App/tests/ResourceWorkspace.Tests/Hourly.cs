using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void HourlyAcceptance(string path, Workspace workspace, SimulationView view, Window window)
    {
        var directory = Directory.CreateTempSubdirectory("LineSimulator-Hourly-");
        try
        {
            var copy = Path.Combine(directory.FullName, Path.GetFileName(path));
            File.Copy(path, copy);
            workspace.Open(copy);
            window.Show();
            void RunAndShow()
            {
                var run = view.RunOrStopAsync();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!run.IsCompleted && clock.Elapsed < TimeSpan.FromMinutes(2))
                {
                    Pump();
                    Thread.Sleep(10);
                }
                Must(run.IsCompletedSuccessfully && workspace.Finished != null, "Worker run completed");
                view.ShowDetails();
                Pump();
            }
            RunAndShow();
            var selectors = Controls<ComboBox>(view).ToArray();
            var resource = selectors.Single(c => AutomationProperties.GetName(c) == "Resource");
            var wait = selectors.Single(c => AutomationProperties.GetName(c) == "Wait measurement");
            var key = workspace.Structure.KeyOf("e77");
            Must(Equals(wait.SelectedValue, key), "First-doctor attendance selected for waits");
            resource.SelectedValue = workspace.Structure.KeyOf("e1");
            Pump();
            bool HasText(string phrase) => Controls<TextBlock>(view).Any(t => t.IsVisible && t.Text.Contains(phrase, StringComparison.Ordinal));
            Must(HasText("Staffing by clock hour") && HasText("Wait by arrival hour"), "Both hourly chart panels visible");
            Must(HasText("Peak use for Doctors by shift occurs at 18:00") && HasText("328 observations"), "Doctor peak and cohort interpreted");

            var data = Controls<Expander>(view).Single(e => Equals(e.Header, "Hourly data"));
            data.IsExpanded = true;
            Pump();
            var grid = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Hourly data table");
            string Datum(int row, int column) => ((TextBlock)grid.Children.Cast<Border>()
                .Single(cell => Grid.GetRow(cell) == row && Grid.GetColumn(cell) == column).Child).Text;
            Must(grid.RowDefinitions.Count == 25 && Datum(0, 4) == "Mean wait (min)", "24 hourly rows and a wait-time unit");
            double Number(int row, int column) => double.Parse(Datum(row, column), CultureInfo.CurrentCulture);
            Must(Number(19, 1) == 7 && Number(19, 2) == 3.77 && Number(19, 3) == 328 && Math.Abs(Number(19, 4) - 15.4) < .1,
                "18:00 staffing, busy units, arrivals, and wait agree with independent observed Year 5 results");
            Must(Datum(0,5) == "Utilization (%)" && Math.Abs(Number(19,5) - 53.90) < .03, "Doctor utilization uses seven staffed units at 18:00");
            var summary = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Resource utilization summary");
            Must(summary.RowDefinitions.Count == workspace.Doc.Elements.Count(e => e.Type == ElementTypes.Resource) + 1,
                "Summary includes each resource");
            resource.SelectedValue = workspace.Structure.KeyOf("e2");
            Pump();
            Must(HasText("Peak use for General nurses by shift occurs at 17:00"), "Switching resources recalculates the peak interpretation");
            Console.WriteLine("PASS Result details shows 24 hours of simulated staffing and waits; doctor peak 18:00, 7 staffed, 3.77 busy, 328 arrivals, mean wait 15.4 min; general nurses peak 17:00.");

            var factory = ModelFile.Open(Path.Combine(AppContext.BaseDirectory, "Samples", "data-collection.model"));
            var finish = factory.Elements.Single(e => e.Name == "Finished parts");
            factory = factory with
            {
                Settings = factory.Settings.SetItem("scheduleClockStart", Value.Choice("18:30"))
                    .SetItem("declarations", Value.Choice(factory.Settings["declarations"].Text + "\nvariable NoQueue number = 0")),
                Elements = factory.Elements.Replace(finish, finish with { Values = finish.Values
                    .SetItem("hourlyArrival", Value.Choice("EnterTime")).SetItem("hourlyWait", Value.Choice("NoQueue")) })
            };
            var factoryFile = Path.Combine(directory.FullName, "factory.model");
            ModelFile.Save(factory, factoryFile);
            workspace.Open(factoryFile);
            RunAndShow();
            Must(HasText("Every recorded wait was zero.") && !HasText("Staffing by clock hour"), "Wait chart without resources");
            Controls<Expander>(view).Single(e => Equals(e.Header, "Hourly data")).IsExpanded = true;
            Pump();
            grid = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Hourly data table");
            Must(Datum(18, 4) == "—" && Number(18, 3) == 0 && Number(19, 4) == 0 && Number(19, 3) > 0,
                "Distinguish no observations and measured zero with a non-midnight model clock");
            Console.WriteLine("PASS Production-line chart uses configured attributes, distinguishes missing and observed zero waits, and respects the model clock.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
