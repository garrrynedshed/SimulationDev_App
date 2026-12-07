using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckFloorPlan(MainWindow window, Workspace ws, string folder, string model, string reference)
    {
        string input = Path.Combine(folder, "ed-triage.model");
        File.Copy(model, input);
        Must(window.OpenFile(input, () => true, _ => throw new Exception("Native ED model sent to preview")), "Open ED model");
        Pump();
        if (!Controls<AnimationWorkspace>(window).Any()) Click(window, "Animation");
        var view = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(view, "Animation workspace view").SelectedItem = "Animation only";
        Pump();
        var canvas = Named<AnimationCanvas>(view, "Animation floor plan");
        string signature = ws.Structure.Signature;
        var baseline = ws.RunAsync();
        Until(() => baseline.IsCompleted);
        baseline.GetAwaiter().GetResult();
        var originalResult = ws.Finished?.Result ?? throw new Exception("ED baseline has no result.");

        view.ImportImageFile(reference, true);
        Pump();
        var decoded = AnimationLayout.Decode(AnimationLayout.Read(ws.Doc.Animation).FloorPlan!);
        Must(decoded.PixelWidth > 500 && decoded.PixelHeight > 250, "Missing ED layout image");
        void Pick(double x, double y)
        {
            Point pixel = canvas.FloorPoint(new(x, y));
            Must(view.PlaceFloorPoint(pixel), "Drawing mode rejected the point.");
            Pump();
        }

        Click(view, "Draw area");
        Named<TextBox>(view, "Floor area name").Text = "Walk-in triage";
        Pick(17, 10);
        Pick(26, 36);
        Click(view, "Draw wall");
        Pick(17, 10);
        Pick(17, 36);
        Click(view, "Place opening");
        Pick(17, 22);

        var layout = AnimationLayout.Read(ws.Doc.Animation);
        var wall = layout.Walls.Single();
        Must(layout.Areas.Single().Name == "Walk-in triage" && layout.Openings.Single().WallId == wall.Id,
            "ED artwork has incorrect areas, walls or openings.");
        Click(view, "Undo layout");
        Must(AnimationLayout.Read(ws.Doc.Animation).Openings.Length == 0, "Undo did not remove the opening.");
        Click(view, "Redo layout");
        Must(AnimationLayout.Read(ws.Doc.Animation).Openings.Length == 1, "Redo did not restore the opening.");
        var shapes = Named<ComboBox>(view, "Floor plan objects");
        shapes.SelectedItem = shapes.Items.Cast<object>().Single(i => i.ToString() == "Wall 1");
        Click(view, "Remove shape");
        layout = AnimationLayout.Read(ws.Doc.Animation);
        Must(layout.Walls.Length == 0 && layout.Openings.Length == 0, "Removing a wall left an orphaned opening.");
        Click(view, "Undo layout");
        layout = AnimationLayout.Read(ws.Doc.Animation);
        Must(layout.Walls.Length == 1 && layout.Openings.Length == 1, "Undo did not restore both wall and opening.");

        Click(view, "Calibrate scale");
        Named<TextBox>(view, "Reference distance meters").Text = "10";
        Pick(20, 40);
        Pick(30, 40);
        Named<Slider>(view, "Floor plan reference opacity percent").Value = 70;
        Pump();
        var choices = Named<ComboBox>(view, "Animation objects and unplaced elements");
        var triage = ws.Doc.Elements.Single(e => e.DisplayName == "Walk-in triage");
        choices.SelectedItem = choices.Items.Cast<object>().Single(c => c.ToString() == triage.DisplayName + " (not placed)");
        Named<TextBox>(view, "Horizontal position percent").Text = "21";
        Named<TextBox>(view, "Vertical position percent").Text = "24";
        Click(view, "Place / move");
        var fullCard = AnimationLayout.Read(ws.Doc.Animation).Items.Single(i => i.ElementId == triage.Id);
        Point positionBefore = canvas.ItemAnchor(fullCard);
        Click(view, "Toggle compact anchor");
        var compact = AnimationLayout.Read(ws.Doc.Animation).Items.Single(i => i.ElementId == triage.Id);
        Must(compact.AnchorOnly && (canvas.FloorPoint(compact.Position)-positionBefore).Length < 1e-9,
            "Compact anchor changed the placed trace coordinate.");
        Click(view, "Blank plan");
        var blank = AnimationLayout.Read(ws.Doc.Animation);
        Must(blank.FloorPlan == null && blank.Areas.Length == 0 && blank.Walls.Length == 0 &&
            blank.Openings.Length == 0 && blank.PlanWidthMeters == null && blank.Items.Any(i => i.ElementId == triage.Id),
            "Blank plan erased a linked model object or retained old geometry.");
        Click(view, "Undo layout");
        string edited = Path.Combine(folder, "ed-triage-layout.model");
        ws.Save(edited);
        Must(ws.ResultIsCurrent && ws.Structure.Signature == signature, "ED drawings invalidated the baseline result.");
        Must(window.OpenFile(edited, () => true, _ => throw new Exception("ED layout sent to preview")), "Reopen ED layout");
        Pump();
        var saved = AnimationLayout.Read(ws.Doc.Animation);
        Must(saved.FloorPlan == layout.FloorPlan && saved.FloorOpacity == .7 &&
            Math.Abs(saved.PlanWidthMeters.GetValueOrDefault() - 100) < 1e-8 && saved.PlanAspectRatio is > 1 &&
            saved.Areas.Single().Name == "Walk-in triage" && saved.Walls.Single().Id == wall.Id &&
            saved.Openings.Single().WallId == wall.Id && saved.Items.Any(i => i.ElementId == triage.Id && i.AnchorOnly),
            "Reopened ED layout lost its geometry, scale, reference or placement.");

        var final = ws.RunAsync();
        Until(() => final.IsCompleted);
        final.GetAwaiter().GetResult();
        var result = ws.Finished?.Result ?? throw new Exception("Edited ED model has no result.");
        Must(result.Signature == originalResult.Signature && result.PartsIn == originalResult.PartsIn &&
            result.PartsOut == originalResult.PartsOut && result.PartsInside == originalResult.PartsInside,
            "ED simulation counts changed after floor plan editing.");
        Console.WriteLine($"ED native editor: embedded reference; named area, wall and opening; layout undo/redo; scale, opacity and triage binding reopened. " +
            $"Before/after counts match: {result.PartsIn} in, {result.PartsOut} out, {result.PartsInside} inside.");
    }
}
