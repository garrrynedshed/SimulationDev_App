using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// The real window, placed off screen. Dragging goes through the canvas's pointer methods, values through the real text boxes.
internal sealed class WindowTests
{
    private readonly Workspace workspace = new(App.App.WorkerPath);
    private readonly MainWindow window;
    private readonly string? pictures;
    private SimulationView View => window.Simulation;

    public static void Run(string? pictures)
    {
        var app = new App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        new WindowTests(pictures).RunAll();
    }

    private WindowTests(string? pictures)
    {
        this.pictures = pictures;
        window = new(workspace) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        Pump();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }
    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
        Pump();
    }

    private void Picture(string name)
    {
        Pump();
        if (pictures == null) return;
        Directory.CreateDirectory(pictures);
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)(content.ActualWidth * 1.25), (int)(content.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var d = background.RenderOpen()) d.DrawRectangle(window.Background, null, new(content.RenderSize));
        image.Render(background);
        image.Render(content);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var file = File.Create(Path.Combine(pictures, name + ".png"));
        png.Save(file);
    }

    /// Every text visible in the window, in order.
    private List<string> Texts()
    {
        Pump();
        var list = new List<string>();
        void Walk(DependencyObject o)
        {
            if (o is UIElement { IsVisible: false }) return;
            if (o is TextBlock t) list.Add(new TextRange(t.ContentStart, t.ContentEnd).Text);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i));
        }
        Walk(window);
        return list;
    }
    private bool Shows(string text) => Texts().Any(t => t.Contains(text));
    private void ExpectText(string what, params string[] texts)
    {
        var all = Texts();
        var missing = texts.Where(t => !all.Any(x => x.Contains(t))).ToList();
        Check.That(what, missing.Count == 0, missing.Count == 0 ? string.Join(" | ", texts) : $"not shown: {string.Join(" | ", missing)}");
    }

    // ---------------------------------------------------------------- what a user does
    private void Type(string field, string text)
    {
        Pump();
        ((TextBox)View.Properties.Input(field)!).Text = text;
    }
    private void Choose(string field, string label)
    {
        Pump();
        var combo = (ComboBox)View.Properties.Input(field)!;
        combo.SelectedItem = combo.Items.Cast<object>().Single(i => i.ToString() == label);
    }
    private string Drop(string type, double x, double y, string name)
    {
        View.Canvas.DropTool(type, View.Canvas.ToView(new(x + 50, y + 40)));
        Type("name", name);
        return View.Selected!;
    }
    private Element Named(string name) => workspace.Doc.Elements.Single(e => e.Name == name);
    private void Drag(Point from, Point to)
    {
        View.Canvas.PointerDown(View.Canvas.ToView(from));
        View.Canvas.PointerMove(View.Canvas.ToView(from + (to - from) / 2));
        View.Canvas.PointerMove(View.Canvas.ToView(to));
        View.Canvas.PointerUp(View.Canvas.ToView(to));
    }
    private static Point Middle(Element e) => new(e.X + ModelCanvas.WidthOf(e) / 2, e.Y + 40);
    private void Connect(string from, string to, int exit = 0) => Drag(ModelCanvas.PortOf(Named(from), exit), Middle(Named(to)));

    private void RouteByDistance()
    {
        Check.Title("Window: Route by distance");
        string file = Path.Combine(Path.GetTempPath(), $"LineSimulator route test {Environment.ProcessId}.model");
        window.AskToSave = () => SaveChoice.DontSave;
        string[] Labels(string field) => [.. ((ComboBox)View.Properties.Input(field)!).Items.Cast<object>().Select(i => i.ToString()!)];
        string Chosen(string field) => ((ComboBox)View.Properties.Input(field)!).SelectedItem.ToString()!;
        string Typed(string field) => ((TextBox)View.Properties.Input(field)!).Text;
        try
        {
            string before = ModelFile.Write(workspace.Doc);
            string id = Drop("travel", 60, 260, "To paint");
            ExpectText("The toolbox and properties say Route", "Route", "Move between stations by", "Time", "per trip");
            Check.That("Travel is no longer shown", !Texts().Any(t => t.Contains("travel", StringComparison.OrdinalIgnoreCase)));
            Check.That("A new Route starts with a blank time, and no speed", Typed("travelTime") == "" && View.Properties.Input("distance") == null && View.Properties.Input("speed") == null);
            Type("travelTime", "12");
            Choose("moveBy", "Distance");
            Pump();
            Check.That("Distance shows blank Distance and Speed instead of Time", View.Properties.Input("travelTime") == null && Typed("distance") == "" && Typed("speed") == "");
            Check.That("Distance units", Labels("distance unit").SequenceEqual(["m", "km", "ft", "yd", "mi"]));
            Check.That("Speed units in a dropdown", Labels("speed unit").SequenceEqual(["m/s", "m/min", "km/h", "ft/s", "ft/min", "mph"]));
            ExpectText("The message names the Route and the field", "To paint: Enter \"distance\" in m.");
            Type("distance", "100");
            Choose("distance unit", "ft");
            Choose("speed unit", "ft/min");
            Type("speed", "100");
            ExpectText("The calculated time", "Takes 60 s per trip");
            Type("speed", "200");
            ExpectText("It follows the typing", "Takes 30 s per trip");
            Picture("route-distance");
            Type("speed", "0");
            ExpectText("Zero is refused", "Enter a number above 0.");
            Check.That("No calculated time for a wrong value", !Shows("Takes "));
            Type("speed", "200");
            Choose("moveBy", "Time");
            Pump();
            Check.Same("Switching back keeps the time", "12", Typed("travelTime"));
            Choose("moveBy", "Distance");
            Pump();
            ModelFile.Save(workspace.Doc, file);
            workspace.Open(file);
            View.Select(id);
            Pump();
            Check.That("Saved and reopened with the same values", Chosen("moveBy") == "Distance" && Typed("distance") == "100" && Chosen("distance unit") == "ft"
                && Typed("speed") == "200" && Chosen("speed unit") == "ft/min" && Shows("Takes 30 s per trip"));
            Choose("moveBy", "Time");
            Pump();
            Check.Same("The time survives too", "12", Typed("travelTime"));
            File.WriteAllText(file, before);
            workspace.Open(file);
            workspace.Editor.Move(Named("Weld").Id, Named("Weld").X + 1, Named("Weld").Y); // unsaved work for the next checks
        }
        finally { File.Delete(file); }
    }

    private void RunAll()
    {
        Check.Title("Window: empty and unfinished models");
        ExpectText("Empty model", "Build your model to find out", "Empty model", "Nothing selected");
        Picture("1-empty");

        string weld = Drop("station", 200, 60, "Weld");
        Type("cycle", "abc");
        Drop("create", 60, 60, "Parts in");
        Drop("dispose", 380, 60, "Finished");
        Connect("Parts in", "Weld");
        View.Select(weld);
        ExpectText("Problems are listed with the element and what to do", "2 items to finish", "Finished: Connect an element to it.", "Weld: \"cycle time\": enter a number above 0.", "Enter a number above 0.", "Go to Weld");
        Picture("3-problem");
        Type("cycle", "50");
        Connect("Weld", "Finished");
        ExpectText("Ready", "Run the simulation to find out", "Ready to run");

        Check.Title("Window: mouse and keyboard editing");
        var canvas = View.Canvas;
        Drag(Middle(Named("Weld")), Middle(Named("Weld")) + new Vector(40, 120));
        Check.Same("Drag moves an element", (240.0, 180.0), (Named("Weld").X, Named("Weld").Y));
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Check.Same("Ctrl+Z moves it back in one step", (200.0, 60.0), (Named("Weld").X, Named("Weld").Y));
        window.Shortcut(Key.Y, ModifierKeys.Control);
        Check.Same("Ctrl+Y moves it again", (240.0, 180.0), (Named("Weld").X, Named("Weld").Y));
        window.Shortcut(Key.Z, ModifierKeys.Control);
        canvas.DropTool("buffer", canvas.ToView(ModelCanvas.PortOf(Named("Weld"), 0) + new Vector(35, 0)));
        Check.That("Dropping on a connection inserts the element", Named("Weld").To[0] == Named("Buffer 1").Id && Named("Buffer 1").To[0] == Named("Finished").Id);
        canvas.KeyPressed(Key.Delete, ModifierKeys.None);
        Check.Same("Delete removes it and its connections", (3, (string?)null), (workspace.Doc.Elements.Count, Named("Weld").To[0]));
        window.Shortcut(Key.Z, ModifierKeys.Control);
        window.Shortcut(Key.Z, ModifierKeys.Control);
        canvas.DropTool("breakdown", canvas.ToView(Middle(Named("Weld"))));
        Check.That("Breakdown dropped on a station", Named("Weld").Breakdowns);
        canvas.DropTool("changeover", canvas.ToView(Middle(Named("Finished"))));
        ExpectText("Changeover dropped elsewhere is refused with a reason", "Select a station first, or drag Changeover onto one.");
        window.Shortcut(Key.Z, ModifierKeys.Control);
        canvas.Fit();
        var weldAt = canvas.ToView(Middle(Named("Weld")));
        double zoomBefore = canvas.Zoom;
        canvas.ZoomBy(1.5, weldAt);
        Check.That("Zoom keeps the point under the mouse in place", Math.Abs(canvas.Zoom / zoomBefore - 1.5) < 1e-9 && (canvas.ToView(Middle(Named("Weld"))) - weldAt).Length < 1e-6);
        Connect("Weld", "Parts in"); // refused
        Connect("Parts in", "Finished");
        Check.That("Connecting works when zoomed, and replaces the old connection", Named("Parts in").To[0] == Named("Finished").Id && Named("Weld").To[0] == Named("Finished").Id);
        window.Shortcut(Key.Z, ModifierKeys.Control);
        canvas.Fit();
        canvas.ZoomBy(1.25, canvas.ToView(new(60, 60)));
        var corner = canvas.ToView(new(0, 0));
        canvas.PointerDown(new(400, 280), MouseButton.Middle); canvas.PointerMove(new(450, 300)); canvas.PointerUp(new(450, 300));
        Check.That("Dragging with the middle button pans", (canvas.ToView(new(0, 0)) - corner - new Vector(50, 20)).Length < 1e-6);
        corner = canvas.ToView(new(0, 0));
        Drag(new(320, 165), new(48, 48));
        Check.Same("Reverse selection drag keeps the viewport fixed", corner, canvas.ToView(new(0, 0)));
        ExpectText("Properties shows the selection count", "2 blocks selected");
        Drag(Middle(Named("Weld")), Middle(Named("Weld")) + new Vector(37, 46));
        Check.Same("Selection moves both enclosed blocks and leaves the other in place",
            (new Point(97, 106), new Point(237, 106), new Point(380, 60)),
            (Position("Parts in"), Position("Weld"), Position("Finished")));
        Check.That("Group drag preserves connections", Named("Parts in").To[0] == Named("Weld").Id && Named("Weld").To[0] == Named("Finished").Id);
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Check.Same("One undo restores both positions", (new Point(60, 60), new Point(200, 60)), (Position("Parts in"), Position("Weld")));
        window.Shortcut(Key.Y, ModifierKeys.Control);
        Check.Same("One redo reapplies both positions", (new Point(97, 106), new Point(237, 106)), (Position("Parts in"), Position("Weld")));
        var groupMember = canvas.ToView(Middle(Named("Weld")));
        canvas.PointerDown(groupMember);
        canvas.PointerMove(groupMember + new Vector(24, 40));
        canvas.KeyPressed(Key.Escape, ModifierKeys.None);
        Check.Same("Escape cancels the move for the entire selection", (new Point(97, 106), new Point(237, 106)), (Position("Parts in"), Position("Weld")));
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Drag(Middle(Named("Weld")), Middle(Named("Weld")));
        Check.Same("Clicking a member focuses that block alone", weld, View.Selected);
        Drag(Middle(Named("Weld")), Middle(Named("Weld")) + new Vector(20, 30));
        Check.Same("After focusing a member, only that block moves", (new Point(60, 60), new Point(220, 90)), (Position("Parts in"), Position("Weld")));
        window.Shortcut(Key.Z, ModifierKeys.Control);
        canvas.Fit();

        Point Position(string name) => new(Named(name).X, Named(name).Y);

        Check.Title("Window: release label");
        var release = FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location);
        foreach (string file in new[] { "LineSimulator.exe", "LineSimulator.dll", "LineSimulator.Model.dll", "LineSimulator.Engine.dll", "LineSimulator.Worker.exe", "LineSimulator.Worker.dll" })
        {
            var version = FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, file));
            string? label = release.ProductVersion;
            Check.That($"The title ends with the release label in {file}", !string.IsNullOrWhiteSpace(label) && version.ProductVersion == label && version.FileVersion == release.FileVersion && window.Title.EndsWith(" " + label), $"{window.Title} | {version.ProductVersion} | {version.FileVersion}");
        }

        RouteByDistance();

        Check.Title("Window: unsaved work");
        window.AskToSave = () => SaveChoice.Cancel;
        window.New();
        Check.Same("Cancel keeps the model", 3, workspace.Doc.Elements.Count);
        window.Close();
        Check.That("Cancel keeps the window open", window.IsVisible && window.Title.StartsWith('*'), window.Title);
        window.AskToSave = () => SaveChoice.DontSave;

        Check.Title("Line A built by dragging, connecting and typing, in another order than the sample");
        window.OpenSample();
        Picture("2-sample");
        var sample = Experiment.Run(workspace.Doc);
        window.New();
        double[][] line = [[45, 60, 3, 50, 100], [52, 120, 2.4, 100, 100], [48, 40, 6, 40, 320], [50, 90, 4.5, 100, 100], [46, 60, 3, 50, 100]];
        string Show(double n) => n.ToString(CultureInfo.CurrentCulture);
        Drop("dispose", 620, 240, "Out");
        for (int i = 4; i >= 0; i--)
        {
            var s = line[i];
            double x = 20 + 160 * i;
            Drop("station", x, 60, $"Machine {i + 1}");
            Type("cycle", Show(s[0]));
            canvas.DropTool("breakdown", canvas.ToView(Middle(Named($"Machine {i + 1}"))));
            Type("breakdownEvery", Show(s[1]));
            Type("repair", Show(s[2])); // minutes here, seconds in the sample
            canvas.DropTool("changeover", canvas.ToView(Middle(Named($"Machine {i + 1}"))));
            Type("changeoverEvery", Show(s[3]));
            Type("changeover", Show(s[4]));
            Choose("changeover unit", "s");
            if (i < 4)
            {
                Drop("buffer", x, 240, $"Rack {i + 1}");
                Type("holds", "200");
                Connect($"Machine {i + 1}", $"Rack {i + 1}");
                Connect($"Rack {i + 1}", $"Machine {i + 2}");
            }
        }
        Connect("Machine 5", "Out");
        Drop("create", 20, 400, "In");
        Choose("to0", "Machine 1");
        View.ShowSettings();
        Type("hours", "2000"); Type("warmup", "200"); Type("repeats", "30");
        Check.That("No problems left", workspace.Problems.Count == 0, string.Join(" | ", workspace.Problems.Select(p => $"{p.Name}: {p.Faults[0].Fix}")));
        var run = View.RunOrStopAsync();
        ExpectText("Running", "Simulating the model", "Stop run");
        Wait(run);
        Check.That("Result from the window is identical to the sample file's", workspace.Finished != null && ModelTests.Json(workspace.Finished.Result) == ModelTests.Json(sample));
        ExpectText("The limiting station is named", "Machine 3 limits output");

        Check.Title("Window: results on screen match what the engine returned");
        window.OpenSample();
        Wait(View.RunOrStopAsync());
        var r = sample; // run in this program, not read from the window
        string F(double x) => x.ToString("0.0", CultureInfo.CurrentCulture) is "-0.0" or "-0,0" ? F(0) : x.ToString("0.0", CultureInfo.CurrentCulture);
        string G(double x) => Math.Round(x, 1, MidpointRounding.AwayFromZero) switch { > 0 => "+" + F(x), _ => F(x) };
        string R(Estimate e) => $"{F(e.Low)} to {F(e.High)}";
        ExpectText("Answer", "S3 limits output", $"{F(r.Output.Mean)} good parts/h", $"Likely average: {R(r.Output)}", $"{G(r.Improvements[0].Gain.Mean)} good parts/h", $"Likely gain: {R(r.Improvements[0].Gain)}", "Results match the model");
        Picture("4-result");
        View.ShowDetails();
        string all = string.Join("|", Texts());
        for (int i = 0; i < 5; i++)
        {
            var s = r.Stations[i];
            string row = string.Join("|", [$"S{i + 1}{(i == 2 ? " (limits output)" : "")}", .. new[] { s.Working, s.Down, s.Changeover, s.Waiting, s.Blocked }.Select(x => F(100 * x)), ""]);
            int at = all.IndexOf(row, StringComparison.Ordinal);
            string rest = at < 0 ? "" : all[(at + row.Length)..].Split('|')[0];
            Check.That($"Row for S{i + 1}", rest.EndsWith($"{F(r.Candidates[i].Gain.Mean)} ({R(r.Candidates[i].Gain)})"), row + rest);
        }
        foreach (var (i, text) in r.Improvements.Zip(["48 s to 43.2 s", "320 s to 160 s", "360 s to 180 s"]))
        {
            string row = $"{text.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator)}|{G(i.Gain.Mean)}|{R(i.Gain)}|{F(i.Output.Mean)}|{R(i.Output)}";
            Check.That($"Row for {i.Kind}", all.Contains(row), row);
        }
        Picture("5-result-details");

        Check.Title("Window: out of date, and back");
        View.Select("e6");
        Type("cycle", "47");
        ExpectText("A changed value", "Results are out of date", "Before the change: S3 limits output", "Out of date.");
        Type("cycle", "48");
        View.Canvas.KeyPressed(Key.Right, ModifierKeys.None);
        Type("name", "Press");
        ExpectText("Value put back, element moved and renamed", "Press limits output", "Results match the model");

        Check.Title("Window: answers other than one station");
        void Answer(string what, Func<ModelTests.Builder, string[]> flow, double hours, params string[] texts)
        {
            var b = new ModelTests.Builder();
            b.Line(flow(b));
            workspace.Editor.Load(b.Doc(hours, hours / 10, 10));
            Check.That("Can run", workspace.Problems.Count == 0, string.Join(" | ", workspace.Problems.Select(p => $"{p.Name}: {p.Faults[0].Fix}")));
            Wait(View.RunOrStopAsync());
            View.ShowDetails();
            ExpectText(what, texts);
        }
        string In(ModelTests.Builder b, double minutes) => b.Add("create", "In", ("arrivals", "random", ""), ("interval", minutes, "min"));
        string Work(ModelTests.Builder b, string name, string people, double minutes) => b.Add("process", name, ("resource", people, ""), ("work", minutes, "min"));
        string People(ModelTests.Builder b) => b.Add("resource", "People", ("count", 1, ""));
        Answer("One process", b => [In(b, 1), Work(b, "Pack", People(b), 2), b.Add("dispose", "Out")], 500, "Pack limits output", "People used about 100% of peak capacity on average.", "from 10% shorter Pack work", "2 min to 1.8 min", "Pack: wait before work starts, min");
        Answer("Shared people", b => { string p = People(b); return [In(b, 1), Work(b, "Sort", p, 1), Work(b, "Pack", p, 2), b.Add("dispose", "Out")]; }, 500, "People limits output", "from 10% shorter People work", "All of them");
        Answer("Arrivals", b => [In(b, 5), b.Station("Cut", 60), b.Add("dispose", "Out")], 500, "Arrivals limit output", "from 10% less time between arrivals");
        Answer("Two equal random stations", b => [b.Add("create", "In"), b.Add("station", "Cut", ("cycle", 60, "s"), ("cycleVaries", "random", "")), b.Buffer("Rack", 3), b.Add("station", "Drill", ("cycle", 60, "s"), ("cycleVaries", "random", "")), b.Add("dispose", "Out")], 80,
            "Not clear what limits output", "Too close to tell apart:", "(may limit output)");
        Answer("Two equal fixed stations", b => [b.Add("create", "In"), b.Station("Cut", 60), b.Buffer("Rack", 3), b.Station("Drill", 60), b.Add("dispose", "Out")], 80, "Not clear what limits output", "No single 10% change");
        Answer("Run too short", b => [b.Add("create", "In"), b.Add("station", "Cure", ("cycle", 50, "h")), b.Add("dispose", "Out")], 10, "No finished parts in the measured time");

        Check.Title("Window: a failed run and a stopped run");
        window.New();
        Drop("create", 20, 60, "Parts in");
        Drop("station", 160, 60, "Weld"); Type("cycle", "50");
        Drop("decide", 340, 60, "Weld OK?"); Type("yes", "96");
        Drop("dispose", 520, 60, "Finished");
        Connect("Parts in", "Weld"); Connect("Weld", "Weld OK?"); Connect("Weld OK?", "Finished"); Connect("Weld OK?", "Weld", 1);
        Wait(View.RunOrStopAsync());
        ExpectText("Deadlock", "! Parts are stuck at Weld", "Add a Buffer on the connection from Weld back to Weld", "Go to Weld");
        Picture("6-deadlock");
        window.OpenSample();
        View.ShowSettings();
        Type("hours", "100000");
        var longRun = View.RunOrStopAsync();
        while (workspace.Progress is not { Done: > 0 } && !longRun.IsCompleted) { Thread.Sleep(10); Pump(); }
        Picture("7-running");
        View.RunOrStop();
        Wait(longRun);
        ExpectText("Stopped", "Run stopped", "Nothing from this run was kept.");
        Check.That("The model can be edited again", !workspace.Editor.Locked && View.Properties.Input("hours")!.IsEnabled);
        workspace.Editor.Load(AssignModels.Build(false));
        View.Canvas.Fit();
        View.Select(Named("Assign 1").Id);
        Picture("assign-properties");
        Type("lines","Serial = Count\nWeight = Wieght + 1");
        ExpectText("Formula error identifies line and name","line 2","Wieght");
        Picture("assign-error");
        var orders = ResourceSetTests.SourceModel(out var members,out _,out _);
        workspace.Editor.Load(orders.Doc(8,0,1));
        Wait(View.RunOrStopAsync());
        View.ShowDetails();
        ExpectText("One repeat through the worker and result details", "unavailable (one repeat)",
            "Only the original model was run.", "One repeat. A confidence interval requires at least two independent repeats.");
        foreach (string member in members) ExpectText("Named seizures displayed", member+": seizures per repeat");
        Picture("resource-set-results");
        BatchMaximumWait();
        window.Close();
    }

    private void BatchMaximumWait()
    {
        Check.Title("Window: Batch maximum wait");
        var folder = Directory.CreateTempSubdirectory("line-batch-");
        try
        {
            string sample = Path.Combine(AppContext.BaseDirectory, "Samples", "batch-separate.model");
            string file = Path.Combine(folder.FullName, "timed-batch.model");
            File.Copy(sample, file);
            workspace.Open(file);
            const string field = ElementTypes.BatchMaximumWait;
            View.Select("e2");
            var baseline = workspace.Structure.Signature;
            Check.That("Earlier Batch files show a blank optional wait and stay runnable", workspace.Problems.Count == 0 &&
                ((TextBox)View.Properties.Input(field)!).Text == "" && !ModelFile.Write(workspace.Doc).Contains(field));
            Type(field, "0");
            Check.That("Zero is rejected", workspace.Problems.Any(problem => problem.Faults.Any(f => f.Field == field && !f.Missing)));
            Type(field, "1.5".Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator));
            Choose(field + " unit", "min");
            Picture("maximum-wait-properties");
            workspace.Save(file);
            workspace.Open(file);
            View.Select("e2");
            Check.That("Maximum wait and its unit survive save and reopen",
                workspace.Doc.Find("e2")![field] == new Value(1.5, "", "min") && workspace.Structure.Signature != baseline);
            Wait(View.RunOrStopAsync());
            Check.That("Worker reports release counts for the timed sample", workspace.Finished!.Result.Measures
                .Single(m => m.Kind == MeasureKind.BatchesReleasedByMaximumWait).Value.Mean == 3 &&
                workspace.Finished.Result.Measures.Single(m => m.Kind == MeasureKind.BatchesReleasedBySize).Value.Mean == 0);
            var times = File.ReadLines(Path.Combine(folder.FullName, "out.csv")).Skip(1).Select(line => line.Split(',')[1]);
            Check.That("Worker CSV shows two restored parts at each of 210, 330 and 450 s", times.SequenceEqual(["210", "210", "330", "330", "450", "450"]));
            View.ShowDetails();
            ExpectText("Result details shows each release cause", "Batch 3: batches released by size per repeat", "Batch 3: batches released by maximum wait per repeat");
            Picture("maximum-wait-results");
            Type(field, "");
            Check.That("Clearing Maximum wait restores the original simulation signature", workspace.Structure.Signature == baseline);
        }
        finally { folder.Delete(true); }
    }
}
