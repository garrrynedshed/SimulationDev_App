using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckModelNotesAndTiming(MainWindow window, Workspace ws, string temp, string evidence)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(evidence);
        window.Width = 1550;
        window.Height = 1000;
        window.New();
        var canvas = window.Simulation.Canvas;
        Click(window, "Add note");
        var start = canvas.ToView(new(60, 60));
        canvas.PointerDown(start);
        canvas.PointerUp(start);
        Pump();
        var note = ws.Doc.Notes.Single();
        var editor = (TextBox)window.Simulation.Properties.Input("noteText")!;
        editor.Text = "Problem statement\nSet an example input to 5 seconds.";
        Pump();
        Must(ws.Doc.FindNote(note.Id)!.Text == editor.Text, "Native note edit");
        var from = canvas.ToView(new(70, 70));
        var to = canvas.ToView(new(150, 110));
        canvas.PointerDown(from);
        canvas.PointerMove(to);
        canvas.PointerUp(to);
        var moved = ws.Doc.FindNote(note.Id)!;
        Must(moved.X == 140 && moved.Y == 100, "Native note drag");
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Must(ws.Doc.FindNote(note.Id)?.X == 60, "One undo restores note position");
        window.Shortcut(Key.Y, ModifierKeys.Control);
        string file = Path.Combine(temp, "authored-note.model");
        ws.Save(file);
        window.New();
        Must(window.OpenFile(file, () => true, _ => throw new Exception("Expected native model")) && ws.Doc.Notes.Single() == moved, "Saved note reopens");
        var selected = canvas.ToView(new(moved.X + 10, moved.Y + 10));
        canvas.PointerDown(selected);
        canvas.PointerUp(selected);
        canvas.KeyPressed(Key.Delete, ModifierKeys.None);
        Must(ws.Doc.Notes.Count == 0, "Native Delete clears the selected note");
        window.Shortcut(Key.Z, ModifierKeys.Control);
        Must(ws.Doc.Notes.Single() == moved && ws.Doc.Animation == null, "Undo restores note without touching animation");
        Console.WriteLine("PASS native note placement, multiline editing, drag, undo/redo, Remove, Save and File Open");

        var fileMenu = Controls<Menu>(window).Single().Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_File"));
        var samples = fileMenu.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "_Samples"));
        var paths = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Samples"), "*.model")
            .Where(path => Path.GetFileName(path) != "variables-formulas.model").ToArray();
        foreach (string path in paths)
        {
            var doc = ModelFile.Open(path);
            var boxes = doc.Notes.Select(ModelCanvas.NoteBox).ToArray();
            Must(boxes.Length == doc.Elements.Count + 1, $"{path}: goal and every block note");
            for (int i = 0; i < boxes.Length; i++)
            {
                Must(!doc.Elements.Any(e => ModelCanvas.BoxOf(e).IntersectsWith(boxes[i])), $"{path}: note {doc.Notes[i].Id} overlaps a block");
                Must(!boxes.Skip(i + 1).Any(boxes[i].IntersectsWith), $"{path}: note {doc.Notes[i].Id} overlaps another note");
            }
        }
        Console.WriteLine($"PASS {paths.Length} sample note sets have goal/input coverage and no note overlaps with blocks or other notes");

        (AnimationWorkspace Animation, Slider Clock) Open(string menu, string screenshot)
        {
            var item = samples.Items.Cast<MenuItem>().Single(i => Equals(i.Header, menu));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            canvas.Fit(includeAllNotes: true);
            Capture(window, Path.Combine(evidence, screenshot + "-notes.png"));
            Click(window, "Animation");
            var animation = Controls<AnimationWorkspace>(window).Single();
            Named<ComboBox>(animation, "Animation workspace view").SelectedItem = "Animation only";
            Click(animation, "Step");
            var slider = Named<Slider>(animation, "Playback time (seconds)");
            Until(() => slider.Maximum > 0);
            return (animation, slider);
        }
        void Close(AnimationWorkspace animation)
        {
            Named<ComboBox>(animation, "Animation workspace view").SelectedItem = "Close animation";
            Pump();
        }
        void Seek(Slider clock, double value)
        {
            clock.Value = value;
            Pump();
        }
        void Label(AnimationWorkspace animation, string id, string expected)
        {
            var actual = Controls<TextBlock>(animation).Single(t => AutomationProperties.GetAutomationId(t) == "AnimationTiming." + id).Text;
            Must(actual == expected, $"{id}: expected '{expected}', got '{actual}'");
        }
        void Count(AnimationWorkspace animation, string id, string expected)
        {
            var block = Named<Border>(animation, ws.Doc.Find(id)!.DisplayName);
            Must(Controls<TextBlock>(block).Any(t => t.Text == expected), $"Expected '{expected}' for {id}");
        }
        void NoSourceCount(AnimationWorkspace animation, string id)
        {
            var source = Named<Border>(animation, ws.Doc.Find(id)!.DisplayName);
            Must(!Controls<TextBlock>(source).Any(t => t.Text.Contains("inside", StringComparison.OrdinalIgnoreCase)), "Create displayed occupancy");
        }

        var (arrival, time) = Open("Arrival recording and analysis", "arrival");
        Seek(time, 20);
        Label(arrival, "e1", "Next release 8.92 s");
        NoSourceCount(arrival, "e1");
        Label(arrival, "e3", "Next exit 53.92 s");
        Count(arrival, "e3", "0 inside · 0 queued");
        Seek(time, 28.918354);
        Count(arrival, "e3", "1 inside · 0 queued");
        Label(arrival, "e3", "Next exit 45 s");
        Seek(time, 73.918354);
        Count(arrival, "e3", "0 inside · 0 queued");
        Label(arrival, "e3", "Next exit 186.88 s");
        Seek(time, 223);
        Count(arrival, "e3", "2 inside · 1 queued");
        Label(arrival, "e3", "Next exit 37.8 s");
        Capture(window, Path.Combine(evidence, "arrival-playback.png"));
        Seek(time, 20);
        Label(arrival, "e1", "Next release 8.92 s");
        Console.WriteLine("PASS Arrival: first release 28.918354 s, first exit 73.918354 s, at 223 s two inside/one queued and next exit 37.8 s away. Rewind restored initial countdown.");
        Close(arrival);

        var (batch, batchTime) = Open("Batch and Separate", "batch");
        Seek(batchTime, 59.5);
        Label(batch, "e1", "Next release 0.5 s");
        NoSourceCount(batch, "e1");
        Label(batch, "e2", "Next exit 60.5 s");
        Count(batch, "e2", "1 inside");
        Seek(batchTime, 120);
        Count(batch, "e2", "0 inside");
        Count(batch, "e3", "1 inside");
        Label(batch, "e3", "Next exit 120 s");
        Seek(batchTime, 239.75);
        Label(batch, "e3", "Next exit 0.25 s");
        Label(batch, "e4", "Next exit 0.25 s");
        Capture(window, Path.Combine(evidence, "batch-playback.png"));
        Seek(batchTime, 240);
        Count(batch, "e3", "0 inside");
        Label(batch, "e4", "Next exit 180 s");
        Seek(batchTime, 300);
        Label(batch, "e1", "No later release");
        Count(batch, "e3", "1 inside");
        Seek(batchTime, 420);
        Label(batch, "e4", "No later exit");
        Seek(batchTime, 59.5);
        Count(batch, "e2", "1 inside");
        Label(batch, "e1", "Next release 0.5 s");
        Console.WriteLine("PASS Batch: group formed at 120 s, actual exits at 240/420 s, tied Split transfers skipped together at 240 s, end and rewind display accurate.");
        Close(batch);

        var (line, _) = Open("Five-station production line", "five-station");
        Label(line, "e1", "Always available");
        NoSourceCount(line, "e1");
        Console.WriteLine("PASS random, formula and unlimited Create hide occupancy, preserving the next release or Always available");
        Close(line);
    }

    private static void Capture(Window window, string path)
    {
        Pump();
        var view = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}
