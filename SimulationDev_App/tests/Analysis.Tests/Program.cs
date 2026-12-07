using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.App;
using LineSimulator.Model;

internal static class Program
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    [STAThread]
    private static void Main(string[] args)
    {
        string? capture = args switch
        {
            [] => null,
            ["--capture-histogram" or "--capture-fit", var file] => Path.GetFullPath(file),
            _ => throw new ArgumentException("Usage: Analysis.Tests [--capture-histogram FILE.png | --capture-fit FILE.png]")
        };
        var app = new LineSimulator.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var temp = Directory.CreateTempSubdirectory("analysis-");
        try { Test(temp.FullName, args.FirstOrDefault() == "--capture-histogram" ? capture : null,
            args.FirstOrDefault() == "--capture-fit" ? capture : null); }
        finally { temp.Delete(true); }
    }

    private static void Test(string dir, string? capture, string? fitCapture)
    {
        string path = Path.Combine(dir, "six-events.csv");
        File.WriteAllText(path, "Repeat,Time (s),Part,Observed (s),Class\n" +
            "1,0,1,0,A\n2,1,1,1,B\n1,2,2,2,\"A, large\"\n1,2,3,2,A\n2,5,2,5,B\n1,5,4,5,A\n");
        var data = AnalysisRecording.Read(path);
        var gaps = data.Values(3, null, true, false);
        Check(gaps.Points.Select(p => p.Y).SequenceEqual([2,0,4,3]), "Within-repeat differences in record order");
        Check(gaps.Mean == 2.25 && gaps.Median == 2.5 && gaps.P95 == 4 &&
            gaps.Sorted.Count(x => x <= 2) == 2 && gaps.Histogram().SequenceEqual([1,3]), "Gap statistics, CDF and bins");
        Console.WriteLine("Six events: gaps 2, 0, 3 and 4 s by repeat. Mean 2.25, median 2.5, p95 4, F(2) = 0.5.");
        string regional = Path.Combine(dir, "regional.csv");
        File.WriteAllText(regional, "Repeat;Time (s);Label\n1;0,5;\"a;b\"\n1;;\"line\n2\"\n1;4,0;A\n1;5,5;\"c\"\"d\"\n2;6;X\n");
        var reg = AnalysisRecording.Read(regional);
        var separated = reg.Values(1, null, true, false);
        Check(separated.Sorted.SequenceEqual([1.5]) && separated.Missing == 1 &&
            reg.Rows[1].Cells[2].Contains('\n') && reg.Rows[3].Cells[2] == "c\"d" &&
            reg.Values(1, 2, true, false).Sorted.Length == 0, "Regional decimals, quoting, missing break and singleton repeat");
        string bad = Path.Combine(dir, "bad.csv");
        foreach (string body in new[] { "", "Repeat,Time (s)\n1,2,extra\n", "Repeat,Time (s)\nx,2\n", "Repeat,Time (s)\n1,\"unfinished\n" })
        {
            File.WriteAllText(bad, body);
            try { AnalysisRecording.Read(bad); throw new Exception("Invalid CSV accepted"); }
            catch (InvalidDataException) { }
        }
        File.WriteAllText(bad, "Repeat,Time (s)\n1,2\n1,1\n");
        try { AnalysisRecording.Read(bad).Values(1, null, true, false); throw new Exception("Negative interval accepted"); }
        catch (InvalidDataException) { }
        using (var tooLarge = File.Create(bad)) tooLarge.SetLength(8 * 1024 * 1024 + 1);
        try { AnalysisRecording.Read(bad); throw new Exception("Oversize input accepted"); }
        catch (InvalidDataException) { }
        var ws = new Workspace(LineSimulator.App.App.WorkerPath);
        var main = new MainWindow(ws) { ShowInTaskbar = false, Left = -20000, WindowStartupLocation = WindowStartupLocation.Manual };
        main.Show();
        var menu = ((DockPanel)main.Content).Children.OfType<Menu>().Single();
        var entry = ((MenuItem)menu.Items.Cast<MenuItem>().Single(m => m.Header.ToString() == "_Analysis").Items[0]);
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var window = Application.Current.Windows.OfType<AnalysisWindow>().Single();
        Check(main.IsEnabled && window.IsVisible, "Analysis must be modeless");
        window.OpenRecording(path);
        window.Column.SelectedIndex = 3;
        window.Mode.SelectedIndex = 1;
        window.Arrival.IsChecked = true;
        window.Graph.SelectedIndex = 1;
        Check(window.Summary.Text.Contains("Admitted interarrival gaps") && window.Summary.Text.Contains("Mean 2.25"), "Window gap view");
        Draw(window);
        window.Graph.SelectedIndex = 2;
        Check(window.Repeat.SelectedIndex == 1 && window.Summary.Text.Contains("n = 3"), "Series shows one repeat");
        window.Repeat.SelectedIndex = 2;
        Check(window.Summary.Text.Contains("n = 1"), "Second repeat");
        Draw(window);
        window.Column.SelectedIndex = 4;
        window.Repeat.SelectedIndex = 0;
        Check(window.Graph.SelectedIndex == 3 && window.Summary.Text.Contains("n = 6"), "Categorical frequency view");
        Draw(window);
        window.OpenRecording(bad);
        Check(window.Summary.Text.Contains("8 MiB") && window.Column.Items.Count == 0, "Window clears stale result on error");
        File.WriteAllText(bad, "Repeat,Time (s),Part\n");
        window.OpenRecording(bad);
        Check(window.Summary.Text.Contains("No usable observations"), "Empty recording");

        // Keep the published sample and any existing CSVs intact by running a copy.
        string samples = Path.GetFullPath("app/Samples");
        string sample = Path.Combine(dir, "data-collection.model");
        File.Copy(Path.Combine(samples, "data-collection.model"), sample);
        ws.Open(sample);
        Run(ws, dir);
        window.RefreshOutputs();
        Check(window.Files.Items.Count == 2, "Two sample outputs");
        var completed = window.Files.Items.Cast<AnalysisWindow.Output>().Single(f => f.Path.EndsWith("finished-parts.csv"));
        window.Files.SelectedItem = completed;
        window.Mode.SelectedIndex = 1;
        Check(window.Summary.Text.Contains("Passage gaps") && window.Summary.Text.Contains("Mean 50"), "Downstream passage labeling");
        var finished = AnalysisRecording.Read(completed.Path);
        Check(finished.Values(1, 1, false, false).Sorted.SequenceEqual([80,130,180,230,280,330,380,430]) &&
            finished.Values(8,1,false,false).Sorted.SequenceEqual([80,100,120,140,150,150,150,150]), "432 s cutoff, completed parts");
        var s1 = AnalysisRecording.Read(Path.Combine(dir,"s1-departures.csv"));
        Check(s1.Rows.Count == 10 && s1.Values(1,1,true,false).Sorted.SequenceEqual([30,30,40,50,50,50,50,50,50]), "432 s cutoff, S1 passages");
        Console.WriteLine("Published collection sample: at 432 s, S1 has 10 passages; 8 completions, last at 430 s.");

        sample = Path.Combine(dir, "arrival-analysis.model");
        File.Copy(Path.Combine(samples, "arrival-analysis.model"), sample);
        ws.Open(sample);
        var result = Run(ws, dir);
        window.RefreshOutputs();
        var arrivals = window.Files.Items.Cast<AnalysisWindow.Output>().Single(f => f.Arrival);
        window.Files.SelectedItem = arrivals;
        window.Mode.SelectedIndex = 1;
        var admissions = AnalysisRecording.Read(arrivals.Path);
        var exits = AnalysisRecording.Read(Path.Combine(dir, "completed-inspections.csv"));

        Check(window.Summary.Text.Contains("Admitted interarrival") && admissions.Rows.Count == result.PartsIn &&
            exits.Rows.Count == result.PartsOut && result.PartsInside == result.PartsIn-result.PartsOut, "Admission and completion accounting");
        Check(admissions.Values(1,null,true,false).Sorted.Length == admissions.Rows.Count-3 &&
            admissions.Rows.Select(r => r.Repeat).Distinct().Count() == 3, "Three independently recorded repeats");
        Check(exits.Rows.All(r => Math.Abs(exits.Number(r.Cells[4])!.Value - exits.Number(r.Cells[3])!.Value - 45) < .00001),
            "Queue wait plus service equals time in line");
        window.Column.SelectedIndex = 3;
        Check(window.Summary.Text.Contains("Admitted interarrival") && window.Summary.Text.Contains($"n = {admissions.Rows.Count - 3}"), "Selected admission timestamp");
        Check(window.Graph.SelectedItem as string == "Histogram", "Arrival histogram selected");
        if (capture != null)
        {
            window.Width = 690;
            window.Height = 720;
            window.UpdateLayout();
            SaveWindow(window, capture);
        }
        Draw(window);
        // The recording window is (warm-up, cutoff]. A time-zero demand still counts in the engine.
        ws.Editor.SetValue("e1", "firstArrival", Value.Choice("zero"));
        var atZero = Run(ws, dir);
        int afterStart = AnalysisRecording.Read(arrivals.Path).Rows.Count;
        Check(atZero.PartsIn == afterStart + 3, "Exactly the three time-zero events precede recording");
        ws.Editor.Undo();
        FitTests.Run(dir, ws, window, fitCapture);
        window.Close();
        Check(main.IsEnabled && ws.FilePath == null, "Closing analysis preserves the new model");
        main.Close();
        Console.WriteLine($"Arrival sample: {result.PartsIn} admissions, {result.PartsOut} completions, {result.PartsInside} inside across three repeats.");
        Console.WriteLine("WPF menu, modeless window, model outputs, all four graphs, errors and limits passed.");
    }

    private static RunResult Run(Workspace ws, string dir)
    {
        var result = ws.Worker.RunAsync(ws.Doc, _ => { }, default, dir).GetAwaiter().GetResult();
        Check(result.CsvErrors.Count == 0, string.Join(", ", result.CsvErrors.Values));
        return result;
    }

    internal static void SaveWindow(Window window, string capture)
    {
        window.UpdateLayout();
        var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(client.ActualWidth * 2),
            (int)Math.Ceiling(client.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(client);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(capture)!);
        using var output = File.Create(capture);
        encoder.Save(output);
        Console.WriteLine($"Captured Analysis window ({bitmap.PixelWidth} × {bitmap.PixelHeight}) to {capture}");
    }

    private static void Draw(Window window)
    {
        window.UpdateLayout();
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render((Visual)window.Content);
    }
}
