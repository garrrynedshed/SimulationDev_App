using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void StudentWordReport(string reportPath, Workspace workspace)
    {
        var host = new MainWindow(workspace)
        {
            Width = 1400, Height = 850, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0
        };
        try
        {
            host.Show();
            host.OpenReplayExample();
            Pump();
            var view = host.Simulation;
            var tabs = Controls<TabControl>(view).Single();
            void SelectTab(string label)
            {
                tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(item => Equals(item.Header, label));
                Pump();
            }
            void Activate(string label) => Controls<Button>(view).Single(b => Equals(b.Content, label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            SelectTab("Resources");
            var inventory = Controls<DataGrid>(view).Single(g => AutomationProperties.GetName(g) == "Model resources");
            inventory.SelectedItem = inventory.Items.Cast<object>().Single(row => Cell(row, "Name") == "Doctors by shift");
            Pump();
            Activate("Animation");
            Pump();
            var zoom = Controls<ComboBox>(host).Single(box => AutomationProperties.GetName(box) == "Zoom to floor area");
            zoom.SelectedItem = zoom.Items.Cast<object>().Single(item => item.ToString() == "X-ray");
            Pump();
            var animationMode = Controls<ComboBox>(host).Single(box => AutomationProperties.GetName(box) == "Animation workspace view");
            animationMode.SelectedItem = "Close animation";
            Pump();
            Activate("Run simulation");
            Until(() => workspace.Finished != null && workspace.ResultIsCurrent, "Finished Year 5 baseline");
            SelectTab("Result details");
            Activate("Compare evening relief shifts");
            Until(() => Controls<Grid>(view).Any(g => AutomationProperties.GetName(g) == "Hourly wait comparison"),
                "Finished Year 5 evening relief comparison");
            SelectTab("Report analyzer");
            Must(Controls<Button>(view).Any(b => Equals(b.Content, "Export Word report…") && b.IsEnabled), "Word export available");
            view.ExportReport(reportPath);

            using var file = ZipFile.OpenRead(reportPath);
            using var stream = file.GetEntry("word/document.xml")!.Open();
            var body = XDocument.Load(stream);
            XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var text = string.Join(" ", body.Descendants(word + "t").Select(t => t.Value));
            foreach (string required in new[] { "Session activity", "Process flow", "Year 5 ED", "evening relief", "1512", "2026" })
                Must(text.Contains(required, StringComparison.OrdinalIgnoreCase) ||
                    text.Replace(",", "").Contains(required, StringComparison.OrdinalIgnoreCase), "Report includes " + required);
            foreach (string activity in new[] { "Viewed the Resources tab.", "Started the simulation.",
                "Completed the simulation with seed 2026.", "Viewed the Result details tab.",
                "Compared the current run with", "Viewed the Report analyzer tab." })
                Must(text.Contains(activity), "Report contains observed session activity: " + activity);
            Must(text.Contains("Zoomed to X-ray."), "Report contains the selected area");
            Must(!text.Contains("Stopped the simulation."), "Session excludes an action the student did not take");
            foreach (string step in new[] { "Walk-in", "Ambulance", "Blood test required?", "X-ray required?", "Leave ED" })
                Must(text.Contains(step, StringComparison.OrdinalIgnoreCase), "Process flow includes " + step);
            Must(body.Descendants(word + "tbl").Any(), "Native editable Word table");
            Must(body.Descendants(word + "drawing").Count() >= 2, "Embedded software graphs");
            Console.WriteLine($"PASS: student exported {reportPath} with {body.Descendants(word + "tbl").Count()} Word tables and {body.Descendants(word + "drawing").Count()} figures.");
        }
        finally { host.Close(); }
    }
}
