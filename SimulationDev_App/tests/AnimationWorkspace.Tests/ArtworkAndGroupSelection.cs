using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckArtworkAndGroupSelection(MainWindow window, Workspace ws, string temp, string evidence)
    {
        Directory.CreateDirectory(evidence);
        window.Width = 1550;
        window.Height = 1000;
        var sample = Path.Combine(AppContext.BaseDirectory, "Samples", "entity-path.model");
        Must(window.OpenFile(sample, () => true, _ => throw new Exception("Expected native model")), "Open example as working model");
        Click(window, "Animation");
        var animation = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(animation, "Animation workspace view").SelectedItem = "Detach";
        Pump();
        var detached = Application.Current.Windows.Cast<Window>().Single(w => w.Title == "Animation");
        var canvas = Controls<AnimationCanvas>(detached).Single();
        var toolbox = Controls<AnimationToolbox>(detached).Single();
        var artwork = Path.Combine(AnimationToolbox.LibraryPath, "Forklift.png");
        var assets = Directory.GetFiles(AnimationToolbox.LibraryPath, "*.png");
        Must(assets.Length == 14 && assets.All(path =>
        {
            var image = AnimationLayout.Decode(Convert.ToBase64String(File.ReadAllBytes(path)));
            return image.PixelHeight == 128 && image.PixelWidth == 128;
        }), "All 14 original-library images are packaged and decodable");
        Must(Button(toolbox, "Open artwork folder").IsEnabled, "Folder browse button");
        var tile = Named<Button>(toolbox, AnimationToolbox.LibraryName + ": Forklift");
        tile.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Must(animation.PlaceArmed(new(canvas.ActualWidth * .58, canvas.ActualHeight * .16)), "Place original library image through Objects");
        var layout = AnimationLayout.Read(ws.Doc.Animation);
        var savedImage = layout.Items.Single(item => item.Label == "Forklift");
        Must(savedImage.Image == Convert.ToBase64String(File.ReadAllBytes(artwork)) && savedImage.ElementId == null, "Library artwork is embedded and independent");
        Must(layout.Paths.Single().TravelId == "e3", "Library object leaves existing route binding intact");
        Console.WriteLine("PASS Native Objects library exposes and places 14 original PNGs; Forklift is embedded.");

        // Mixed compact anchor and regular object at an area-zoomed viewport.
        var source = layout.Items.Single(item => item.Id == "e1");
        ws.Editor.SetAnimation(layout.Put(source with { AnchorOnly = true }).Write(ws.Doc.Animation));
        Pump();
        canvas.FocusArea(new FloorArea("test-zoom", "Flow detail", new(0, 10), new(75, 82)));
        var original = AnimationLayout.Read(ws.Doc.Animation);
        FrameworkElement Glyph(string id) => Controls<FrameworkElement>(canvas).Single(item =>
            (item is Border or System.Windows.Shapes.Ellipse) && AutomationProperties.GetName(item) == ws.Doc.Find(id)!.DisplayName);
        Rect Bounds(string id)
        {
            var glyph = Glyph(id);
            return new(Canvas.GetLeft(glyph), Canvas.GetTop(glyph), glyph.Width, glyph.Height);
        }
        var a = Bounds("e1");
        var b = Bounds("e2");
        Rect pair = Rect.Union(a, b);
        var first = pair.TopLeft - new Vector(2, 2);
        var last = pair.BottomRight + new Vector(2, 2);
        canvas.BeginMarquee(last);
        canvas.MoveObjectPointer(first);
        Must(Controls<System.Windows.Shapes.Rectangle>(canvas).Any(rectangle => rectangle.StrokeDashArray.Count > 0), "Marquee visible while dragging");
        canvas.EndObjectPointer(first);
        Must(canvas.HasGroupSelection && Controls<TextBlock>(animation).Any(t => t.Text.Contains("2 objects selected")), "Reverse rectangle selects both scene objects");

        var grip = b.TopLeft + new Vector(12, 12);
        canvas.BeginItemDrag("e2", grip);
        canvas.MoveObjectPointer(grip + new Vector(-500, 15));
        var deltaA = Bounds("e1").TopLeft - a.TopLeft;
        var deltaB = Bounds("e2").TopLeft - b.TopLeft;
        Must((deltaA - deltaB).Length < .001 && deltaA.X < 0 && deltaA.Y > 0, "Preview preserves spacing at the floor boundary");
        canvas.EndObjectPointer(grip + new Vector(-500, 15));
        Pump();
        var moved = AnimationLayout.Read(ws.Doc.Animation);
        Must(moved.Items.Single(item => item.Id == "e1").Position.X == 0 &&
            moved.Items.Single(item => item.Id == "e2").Position != original.Items.Single(item => item.Id == "e2").Position &&
            moved.Items.Where(item => item.Id is not ("e1" or "e2")).Select(item => item.Position)
                .SequenceEqual(original.Items.Where(item => item.Id is not ("e1" or "e2")).Select(item => item.Position)),
            "Only selected items move and the first clamps at the floor boundary");
        Must(JsonSerializer.Serialize(moved.Paths) == JsonSerializer.Serialize(original.Paths), "Group motion keeps paths and Route bindings");
        ws.Editor.Undo();
        Must(AnimationLayout.Read(ws.Doc.Animation).Items.SequenceEqual(original.Items), "One Undo restores the entire group");
        ws.Editor.Redo();
        Pump();
        var beforeCancel = ws.Doc.Animation;
        void KeepsPositions(string operation)
        {
            var current = AnimationLayout.Read(ws.Doc.Animation);
            Must(current.Items.SequenceEqual(moved.Items), $"{operation} changed positions: " +
                string.Join(", ", current.Items.Select(item => $"{item.Id}={item.Position}")) +
                " expected " + string.Join(", ", moved.Items.Select(item => $"{item.Id}={item.Position}")));
        }
        var movedGrip = Bounds("e2").TopLeft + new Vector(14, 14);
        canvas.BeginItemDrag("e2", movedGrip);
        canvas.MoveObjectPointer(movedGrip + new Vector(25, 25));
        canvas.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(canvas), 0, Key.Escape)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Must(ws.Doc.Animation == beforeCancel, "Escape cancels the pending group drag");
        Capture(detached, Path.Combine(evidence, "animation-selection.png"));

        canvas.BeginMarquee(new(canvas.ActualWidth - 8, 1));
        canvas.EndObjectPointer(new(canvas.ActualWidth - 2, 12));
        Must(!canvas.HasGroupSelection && ((Border)Glyph("e2")).BorderThickness.Left == 1, "Empty rectangle clears the previous selection and highlight");
        var clickPoint = Bounds("e2").TopLeft + new Vector(10, 10);
        canvas.BeginItemDrag("e2", clickPoint);
        canvas.EndObjectPointer(clickPoint);
        Must(((Border)Glyph("e2")).BorderThickness.Left == 2, "Click selects a single object");
        KeepsPositions("Single click");
        canvas.BeginMarquee(new(canvas.ActualWidth - 8, 1));
        canvas.EndObjectPointer(new(canvas.ActualWidth - 2, 12));
        Must(((Border)Glyph("e2")).BorderThickness.Left == 1, "An empty rectangle also clears a prior single highlight");
        Click(animation, "Draw path");
        Must(!canvas.CanSelectGroup, "Path drawing takes precedence over selection");
        Click(animation, "Cancel path");
        Click(animation, "Draw area");
        Must(!canvas.CanSelectGroup, "Floor editing takes precedence over selection");
        canvas.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(canvas), 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Click(animation, "Step");
        var clock = Named<Slider>(animation, "Playback time (seconds)");
        Until(() => clock.Maximum > 0);
        double pausedTime = clock.Value;
        Click(animation, "Play");
        Until(() => clock.Value > pausedTime && !canvas.CanSelectGroup);
        Click(animation, "Pause");
        Until(() => canvas.CanSelectGroup);
        KeepsPositions("Playback");
        var path = Path.Combine(temp, "moved-artwork.model");
        ws.Save(path);
        window.New();
        Must(window.OpenFile(path, () => true, _ => throw new Exception("Expected native model")), "Reopen saved objects");
        var reopened = AnimationLayout.Read(ws.Doc.Animation);
        Must(reopened.Items.SequenceEqual(moved.Items) && reopened.Paths.Single().TravelId == "e3" &&
            reopened.Items.Single(item => item.Label == "Forklift").Image == savedImage.Image, "Positions, embedded art and Route bindings re-open");
        Console.WriteLine("PASS Detached Animation: reverse marquee, mixed-anchor group movement with shared boundary clamp, one-step undo/redo, Escape, tools and save/reopen.");
    }
}
