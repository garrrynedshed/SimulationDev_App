using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var workspace = new Workspace(App.WorkerPath);
        var view = new SimulationView(workspace);
        var window = new Window
        {
            Content = view, Width = 1250, Height = 800, ShowInTaskbar = false,
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0
        };
        try
        {
            if (args is ["--student-utilization", var caseDirectoryPath])
            {
                StudentUtilization(caseDirectoryPath, workspace, view, window);
                return;
            }
            if (args is ["--report-state"])
            {
                ReportState(workspace, view);
                return;
            }
            if (args is ["--student-report", var reportPath])
            {
                StudentWordReport(reportPath, workspace);
                return;
            }
            if (args is ["--comparison-state"])
            {
                ComparisonState(workspace, view, window);
                return;
            }
            if (args is ["--student-comparison", var caseDirectory])
            {
                StudentComparisonAcceptance(caseDirectory, workspace);
                return;
            }
            if (args is ["--hourly-compare", var baseline, var alternative, var evidence])
            {
                CompareEveningShifts(baseline, alternative, evidence, workspace, view, window);
                return;
            }
            if (args is ["--hourly", var path])
            {
                HourlyAcceptance(path, workspace, view, window);
                return;
            }
            workspace.Open(args.Single());
            window.Show();
            Pump();
            var tabs = Controls<TabControl>(view).Single();
            var items = tabs.Items.Cast<TabItem>().ToArray();
            Must(items.Select(i => i.Header?.ToString()).SequenceEqual(new[] { "Model", "Spreadsheet", "Resources", "Sets", "Saved Distributions", "Variables and Formulas", "Result details", "Report analyzer" }), "Model tab order");
            var resourcesTab = items.Single(tab => Equals(tab.Header, "Resources"));
            tabs.SelectedItem = resourcesTab;
            Pump();

            var table = Controls<DataGrid>(view).Single(g => AutomationProperties.GetName(g) == "Model resources");
            Must(table.Items.Count == workspace.Doc.Elements.Count(e => e.Type == ElementTypes.Resource), "Resource inventory count");
            var doctors = table.Items.Cast<object>().Single(row => Cell(row, "Name") == "Doctors by shift");
            Must(Cell(doctors, "Capacity") == "0" && Cell(doctors, "Shifts") == "07:00-15:00 6\n15:00-23:00 7\n23:00-07:00 4", "Doctor baseline and roster");
            var nurses = table.Items.Cast<object>().Single(row => Cell(row, "Name") == "General nurses by shift");
            Must(Cell(nurses, "Capacity") == "2" && Cell(nurses, "Shifts") == "07:00-19:00 1\n09:00-21:00 1\n11:00-23:00 2\n15:00-03:00 2", "Nurse baseline and roster");
            var beds = table.Items.Cast<object>().Single(row => Cell(row, "Name") == "ED beds (16)");
            Must(Cell(beds, "Shifts") == "No shifts configured", "Unscheduled resource label");
            table.SelectedItem = nurses;
            Pump();
            Must(view.Selected == "e2", "Selected resource shared with canvas");
            var inspector = Controls<PropertiesPanel>(view).Single();
            Must(inspector.Input("name") is TextBox { Text: "General nurses by shift" }, "Selected resource inspector");
            var count = (TextBox)inspector.Input("count")!;
            count.Text = "3";
            Pump();
            Must(Cell(table.SelectedItem, "Capacity") == "3", "Capacity editing refreshes the selected row");
            workspace.Editor.Undo();
            Pump();
            Must(Cell(table.SelectedItem, "Capacity") == "2", "Undo from resource editing refreshes the table");

            view.ShowDetails();
            Must(Equals(((TabItem)tabs.SelectedItem).Header, "Result details"), "Result details shortcut");
            tabs.SelectedItem = items[0];
            Must(view.Selected == "e2", "Switching workspaces preserves selection");
            tabs.SelectedItem = resourcesTab;
            Pump();
            Must(Cell(table.SelectedItem, "Id") == "e2", "Resource row selection preserved");

            var add = Controls<Button>(view).Single(b => Equals(b.Content, "Add resource"));
            var run = workspace.RunAsync();
            Must(workspace.Editor.Locked && !add.IsEnabled, "Running simulation disables Add resource");
            Must(inspector.Input("count") is TextBox { IsEnabled: false }, "Running simulation disables resource editing");
            workspace.StopRun();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!run.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                Pump();
                Thread.Sleep(5);
            }
            Must(run.IsCompletedSuccessfully && !workspace.Editor.Locked && add.IsEnabled, "Stopping restores resource editing");

            workspace.New();
            tabs.SelectedItem = resourcesTab;
            Pump();
            Must(Controls<TextBlock>(view).Any(t => t.IsVisible && t.Text.StartsWith("No resources in this model")), "Empty resources guidance");
            Must(add.IsEnabled, "Add resource available");
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Must(tabs.SelectedItem == resourcesTab && table.Items.Count == 1 && Cell(table.SelectedItem, "Id") == view.Selected, "Add selects the new resource in the Resources tab");
            Console.WriteLine("PASS Resources tab order, Year 5 ED inventory and rosters, edit and undo, selection, Result details, run locks, empty state, and Add resource.");
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }

    private static string? Cell(object row, string property) => row.GetType().GetProperty(property)?.GetValue(row)?.ToString();
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Must(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static IEnumerable<T> Controls<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T control) yield return control;
            foreach (var descendant in Controls<T>(child)) yield return descendant;
        }
    }
}
