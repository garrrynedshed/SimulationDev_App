using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static IEnumerable<T> Controls<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int j = 0; j < VisualTreeHelper.GetChildrenCount(parent); j++)
        {
            var child = VisualTreeHelper.GetChild(parent,j);
            if (child is T typed) yield return typed;
            foreach (var nested in Controls<T>(child)) yield return nested;
        }
    }
    private static T Named<T>(DependencyObject parent,string name) where T : DependencyObject =>
        Controls<T>(parent).Single(c => AutomationProperties.GetName(c) == name);
    private static Button Button(DependencyObject parent,string text) =>
        Controls<Button>(parent).Single(b => Equals(b.Content,text));
    private static void Click(DependencyObject parent,string text)
    {
        var button = Button(parent,text);
        Must(button.IsEnabled,text + " disabled");
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Pump();
    }
    private static void Must(bool condition,string message) { if (!condition) throw new Exception(message); }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { },DispatcherPriority.ApplicationIdle);
    private static void Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(30)) { Pump(); Thread.Sleep(5); }
        Must(done(),"Timed out waiting for the window or simulation worker.");
    }

    [STAThread]
    public static void Main(string[] args)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var ws = new Workspace(App.WorkerPath);
        var window = new MainWindow(ws) { ShowInTaskbar = false, ShowActivated = false, Left = -20000, Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual, AskToSave = () => SaveChoice.DontSave };
        var temp = Directory.CreateTempSubdirectory("animation-ui-");
        try
        {
            window.Show(); Pump();
            if (args is ["--inspection-chart"])
            {
                CheckInspectionChart(window, ws, temp.FullName);
                return;
            }
            if (args is ["--student-area-zoom", var current, var relief])
            {
                CheckAreaZoom(window, ws, current);
                CheckAreaZoom(window, ws, relief);
                return;
            }
            if (args is ["--student-ed-objects", var model, var evidence])
            {
                CheckStudentEdObjects(window, ws, temp.FullName, model, evidence);
                return;
            }
            if (args is ["--packaged-samples", var baseline, var baselineWorker])
            {
                CheckPackagedSamples(window, ws, temp.FullName, baseline, baselineWorker);
                return;
            }
            if (args is ["--model-notes", var evidenceFolder])
            {
                CheckModelNotesAndTiming(window, ws, temp.FullName, evidenceFolder);
                return;
            }
            if (args is ["--model-definitions", var definitionsEvidence])
            {
                CheckModelDefinitions(window, ws, temp.FullName, definitionsEvidence);
                return;
            }
            if (args is ["--animation-object-library", var animationEvidence])
            {
                CheckArtworkAndGroupSelection(window, ws, temp.FullName, animationEvidence);
                return;
            }
            window.New();
            Click(window,"Animation");
            var animation = Controls<AnimationWorkspace>(window).Single();
            var divider = Named<GridSplitter>(window,"Resize simulation and animation");
            Must(divider.ResizeDirection == GridResizeDirection.Columns && divider.Focusable,"Missing accessible right divider");
            Must(!Button(animation,"Play").IsEnabled,"Empty model allowed playback");
            Named<TextBox>(animation,"Artwork label").Text = "Incoming stock";
            Click(animation,"Add artwork");
            Click(animation,"Draw path");
            Click(animation,"Add point");
            Named<TextBox>(animation,"Horizontal position percent").Text = "70";
            Click(animation,"Add point");
            Click(animation,"Finish path");

            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8)));
            string image = Path.Combine(temp.FullName,"floor.png");
            using (var file = File.Create(image)) png.Save(file);
            animation.ImportImageFile(image,true);
            animation.ImportImageFile(image,false);
            File.Delete(image);
            string saved = Path.Combine(temp.FullName,"fresh.model");
            ws.Save(saved);
            var layout = AnimationLayout.Read(ModelFile.Open(saved).Animation);
            Must(layout.Items.Length == 2 && layout.Paths.Single().Points.Length == 2 && layout.FloorPlan != null,"Blank-model artwork round trip");
            Must(AnimationLayout.Decode(layout.FloorPlan!).PixelWidth == 2,"Missing embedded floor plan");
            Console.WriteLine("File New: right split, editable artwork, two-vertex path, embedded image and floor plan survived save/load.");

            string legacySample = Path.Combine(temp.FullName, "legacy-five-station.model");
            ModelFile.Save(ModelFile.OpenSample() with { Animation = null }, legacySample);
            ws.Open(legacySample); Pump();
            Must(ws.Doc.Animation == null && !ws.HasUnsavedWork && Controls<AnimationWorkspace>(window).Single() == animation,
                "Old sample with no layout was changed on open");
            var combo = Named<ComboBox>(animation,"Animation objects and unplaced elements");
            Must(combo.Items.Count == ws.Doc.Elements.Count && combo.Items[0].ToString()!.Contains("not placed"),"Existing sample unplaced list");
            var press = ws.Doc.Elements.First(e => e.Type == ElementTypes.Station);
            var buffer = ws.Doc.Elements.First(e => e.Type == ElementTypes.Buffer);
            foreach (var e in new[] { press,buffer })
            {
                combo.SelectedItem = combo.Items.Cast<object>().Single(c => c.ToString() == e.DisplayName+" (not placed)");
                Click(animation,"Place / move");
            }
            var reference = AnimationPreview.Capture(ws.Doc);
            Click(animation,"Step");
            var slider = Named<Slider>(animation,"Playback time (seconds)");
            Until(() => slider.Maximum == reference.PlaybackEndMicroseconds / 1e6);
            for (int i = 0; i < 10; i++)
            {
                int frameIndex = i*(reference.Frames.Length-1)/9;
                var snapshot = reference.Frames[frameIndex];
                slider.Value = snapshot.Microseconds / 1e6;
                var machine = snapshot.Nodes.Single(n => n.Key == ws.Structure.KeyOf(press.Id));
                var rack = snapshot.Nodes.Single(n => n.Key == ws.Structure.KeyOf(buffer.Id));
                var texts = Controls<TextBlock>(animation).Select(t => t.Text).ToHashSet();
                Must(texts.Contains($"Repeat 1 · {snapshot.Microseconds/1e6:0.######} s") &&
                    texts.Contains($"{machine.State} · {machine.Inside} inside") && texts.Contains($"{rack.Inside} inside"),
                    $"Recorded time, machine state or buffer occupancy differs at frame {frameIndex}.");
            }
            Console.WriteLine("Five-station sample: 10 paused clocks, machine states and buffer occupancies matched the first-repeat trace.");
            window.New();
            Must(ws.Doc.Animation == null && !Button(animation,"Play").IsEnabled,"File New inherited sample layout or playback");
            Must(window.OpenFile(saved,() => true,_ => throw new Exception("Native file sent to preview")),"Open saved scene");
            Pump();
            var ed = ws.Editor;
            string source = ed.Add("create",0,0)!, station = ed.Add("station",150,0)!, sink = ed.Add("dispose",300,0)!;
            ed.Connect(source,0,station); ed.Connect(station,0,sink);
            ed.SetValue(station,"cycle",new(5,"","s"));
            ed.SetValue(Editor.SettingsId,"hours",new(.01)); ed.SetValue(Editor.SettingsId,"warmup",new(0)); ed.SetValue(Editor.SettingsId,"repeats",new(2));
            string before = new Structure(ws.Doc).Signature;
            combo.SelectedItem = combo.Items.Cast<object>().Single(i => i.ToString()!.StartsWith("Station 1 (not placed)"));
            Click(animation,"Place / move");
            Must(AnimationLayout.Read(ed.Doc.Animation).Items.Any(i => i.ElementId == station),"Station not placed");
            Must(before == new Structure(ws.Doc).Signature,"Layout changed the model signature");

            Named<ComboBox>(animation,"Playback speed").SelectedIndex = 0;
            Click(animation,"Step");
            Until(() => Controls<TextBlock>(animation).Any(t => t.Text == "Repeat 1 · 5 s"));
            Must(Controls<TextBlock>(animation).Any(t => t.Text.Contains("1 departed")),"Five-second snapshot");
            Must(Controls<TextBlock>(animation).Any(t => t.Text.Contains("Working") && t.Text.Contains("1 inside")),"Station occupancy");
            Named<ComboBox>(animation,"Playback speed").SelectedIndex = 1;
            Click(animation,"Play");
            Until(() => slider.Value > 5);
            Click(animation,"Pause");
            slider.Value = 5;
            Console.WriteLine("Existing-file authoring and first-repeat preview: at 5 s one part departed and one was working in the placed station.");
            Named<ComboBox>(animation,"Animation workspace view").SelectedItem = "Detach";
            Pump();
            var separate = app.Windows.Cast<Window>().Single(w => w.Title == "Animation");
            Must(Controls<AnimationWorkspace>(separate).Single() == animation &&
                Controls<TextBlock>(animation).Any(t => t.Text == "Repeat 1 · 5 s"),"Detached playback lost position");
            var run = ws.RunAsync();
            Must(ws.State == RunState.Running,"Worker failed to start");
            separate.Close(); Pump();
            Until(() => run.IsCompleted); run.GetAwaiter().GetResult();
            Must(ws.ResultIsCurrent && ws.Finished!.Result.PartsOut == 14,"Closing animation interfered with results");
            var menu = Controls<Menu>(window).Single();
            var view = menu.Items.Cast<MenuItem>().Single(i => Equals(i.Header,"_View"));
            var openAnimation = view.Items.Cast<MenuItem>().Single(i => Equals(i.Header,"_Animation workspace"));
            openAnimation.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
            animation = Controls<AnimationWorkspace>(window).Single();
            Click(animation,"Add artwork");
            Must(ws.ResultIsCurrent,"Editing artwork invalidated finished results");
            ws.Save(saved);
            Must(AnimationLayout.Read(ModelFile.Open(saved).Animation).Items.Any(i => i.ElementId == station),"Linked item lost on save");
            ed.Remove(station);
            Must(!AnimationLayout.Read(ws.Doc.Animation).Items.Any(i => i.ElementId == station),"Removed model element kept its placement");
            ed.Undo();
            Must(AnimationLayout.Read(ws.Doc.Animation).Items.Any(i => i.ElementId == station),"Undo failed to restore placement");
            Console.WriteLine("Detached window retained the frame; closing it during a results run gave 14 departures across 2 repeats. View menu reopened Animation; layout edits preserved current results.");
            Named<ComboBox>(animation,"Animation workspace view").SelectedItem = "Close animation";
            CheckEntityPath(window,ws,temp.FullName,args.Contains("--demo"));
            if (args.Length == 3 && args[0] == "--floor-plan")
                CheckFloorPlan(window,ws,temp.FullName,args[1],args[2]);
            if (args.Length == 3 && args[0] == "--layout-study")
                CheckLayoutStudy(window,ws,args[1],args[2]);
            if (args.Length == 3 && args[0] == "--native-alternatives")
                CheckNativeAlternatives(window,ws,temp.FullName,args[1],args[2]);
        }
        finally { window.Close(); temp.Delete(true); }
    }
}
