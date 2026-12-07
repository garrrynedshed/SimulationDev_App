using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private enum FloorTool { Area, Wall, Opening, Scale, Move }
    private readonly WrapPanel floorTools = new(), floorInspector = new();
    private readonly ComboBox floorItems = new() { Width = 135 };
    private readonly TextBox floorName = new() { Width = 120, MaxLength = 60, Text = "New area" };
    private readonly TextBox floorDistance = new() { Width = 65, Text = "10" };
    private readonly Slider floorOpacity = new() { Width = 82, Minimum = 0, Maximum = 100, Value = 100,
        SmallChange = 5, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 5, IsMoveToPointEnabled = true };
    private readonly TextBlock floorScale = Ui.Say("", 12, Ui.Muted), opacityLabel = Ui.Say("Reference opacity", 12);
    private Button floorUndo = null!, floorRedo = null!, editFloorItem = null!, removeFloorItem = null!, renameFloorItem = null!;
    private Button zoomFloorArea = null!;
    private FloorTool? floorTool;
    private AnimationPoint? floorFirst, floorPointer;
    private string? floorSelected, floorChanging;
    private double? floorDraftAspect;
    private bool updatingFloor, draggingOpacity;

    private Expander BuildFloorEditor()
    {
        NameControl(floorItems, "Floor plan objects");
        NameControl(floorName, "Floor area name");
        NameControl(floorDistance, "Reference distance meters");
        NameControl(floorOpacity, "Floor plan reference opacity percent");

        floorUndo = Button("Undo layout", () => ChangeLayoutHistory(false));
        floorRedo = Button("Redo layout", () => ChangeLayoutHistory(true));
        editFloorItem = Button("Redraw", ChangeSelectedFloorItem);
        renameFloorItem = Button("Rename area", RenameFloorArea);
        zoomFloorArea = Button("Zoom to selected area", () => PickChoice(areaZoom, floorSelected ?? ""));
        removeFloorItem = Button("Remove shape", RemoveSelectedFloorItem);
        Add(floorTools, Button("Blank plan", BlankFloorPlan), Button("Import reference…", () => ImportImage(true)),
            Button("Draw area", () => StartFloorTool(FloorTool.Area)), Button("Draw wall", () => StartFloorTool(FloorTool.Wall)),
            Button("Place opening", () => StartFloorTool(FloorTool.Opening)), Button("Calibrate scale", () => StartFloorTool(FloorTool.Scale)),
            Ui.Say("Distance (m)", 12), floorDistance, floorScale);
        Add(floorInspector, Ui.Say("Plan objects"), floorItems, zoomFloorArea, Ui.Say("Area name", 12), floorName, renameFloorItem,
            editFloorItem, removeFloorItem, floorUndo, floorRedo, opacityLabel, floorOpacity);
        BuildShapeTools();

        floorItems.SelectionChanged += (_, _) =>
        {
            if (updatingFloor) return;
            CancelFloorTool();
            floorSelected = (floorItems.SelectedItem as Choice)?.Id;
            if (scene.Areas.FirstOrDefault(a => a.Id == floorSelected) is {} area) floorName.Text = area.Name;
            RefreshFloorControls();
            Render();
        };
        floorOpacity.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => draggingOpacity = true));
        floorOpacity.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            draggingOpacity = false;
            if (e.Canceled) RefreshFloorControls();
            else SaveFloorOpacity();
        }));
        floorOpacity.ValueChanged += (_, _) =>
        {
            if (updatingFloor) return;
            if (draggingOpacity) canvas.ShowFloorOpacity(floorOpacity.Value/100);
            else SaveFloorOpacity();
        };

        canvas.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (floorTool == null) return;
            canvas.Focus();
            if (PlaceFloorPoint(e.GetPosition(canvas))) e.Handled = true;
        };
        canvas.PreviewMouseMove += (_, e) =>
        {
            if (floorTool == null) return;
            var pixel = e.GetPosition(canvas);
            SetToolCursor(pixel);
            floorPointer = FloorPointer(pixel);
            ShowToolCursor(true);
            canvas.DrawFloorDraft(floorFirst, floorPointer, floorTool == FloorTool.Area);
        };
        canvas.PreviewKeyDown += OnFloorKey;
        canvas.SizeChanged += (_, _) => canvas.DrawFloorDraft(floorFirst, floorPointer, floorTool == FloorTool.Area);
        return new Expander { Header = "Floor plan editor", IsExpanded = true,
            Content = new ScrollViewer { Content = Ui.Stack(floorTools, floorInspector), MaxHeight = 130,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
    }

    private void OnFloorKey(object sender, KeyEventArgs e)
    {
        if (!editing.IsEnabled) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            ChangeLayoutHistory(e.Key == Key.Y);
            e.Handled = true;
            return;
        }
        if (floorTool == null) return;
        switch (e.Key)
        {
            case Key.Escape: CancelFloorTool(); status.Text = "Drawing canceled."; break;
            case Key.Enter: PlaceFloorPoint(PixelCursor); break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                var bounds = canvas.PlanBounds;
                var point = PixelCursor;
                double dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
                double dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
                double increment = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .10 : .01;
                point = new(Math.Clamp(point.X + dx*bounds.Width*increment, bounds.Left, bounds.Right),
                    Math.Clamp(point.Y + dy*bounds.Height*increment, bounds.Top, bounds.Bottom));
                SetToolCursor(point);
                ShowToolCursor(true);
                floorPointer = FloorPointer(point);
                canvas.DrawFloorDraft(floorFirst, floorPointer, floorTool == FloorTool.Area);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void StartFloorTool(FloorTool tool, string? edit = null)
    {
        if (!editing.IsEnabled) return;
        toolbox.ReleaseTool();
        if (drawing) CancelPath();
        floorTool = tool;
        floorChanging = edit;
        floorDraftAspect = scene.PlanAspectRatio ?? canvas.DefaultPlanAspect;
        floorFirst = floorPointer = null;
        canvas.Focus();
        Render();
        ShowToolCursor(true);
        status.Text = tool switch
        {
            FloorTool.Area => "Enter an area name, then choose two opposite corners.",
            FloorTool.Wall => "Choose the start and end of the wall.",
            FloorTool.Opening => "Choose a position along an existing wall.",
            FloorTool.Move => "Choose the new position for the first endpoint. The shape keeps its dimensions.",
            _ => "Enter the known distance in meters, then choose two reference points."
        };
    }

    private void CancelFloorTool()
    {
        if (floorTool == null) return;
        ClearFloorTool();
        Render();
    }

    private void ClearFloorTool()
    {
        floorTool = null;
        floorFirst = floorPointer = null;
        floorChanging = null;
        floorDraftAspect = null;
        ShowToolCursor(false);
    }

    internal bool PlaceFloorPoint(Point pixel)
    {
        if (floorTool is not {} tool || !editing.IsEnabled) return false;
        if (!canvas.PlanBounds.Contains(pixel))
        { status.Text = "Choose a point inside the floor plan."; return true; }

        var point = FloorPointer(pixel);
        if (tool == FloorTool.Move) { MoveShapeTo(point); return true; }
        if (tool == FloorTool.Opening) return PlaceFloorOpening(pixel);
        if (floorFirst is not {} first)
        {
            floorFirst = point;
            canvas.DrawFloorDraft(point, null, tool == FloorTool.Area);
            status.Text = "Choose the second point.";
            return true;
        }
        Vector span = canvas.FloorPoint(first)-canvas.FloorPoint(point);
        if (span.Length < 3 || tool == FloorTool.Area && (Math.Abs(span.X) < 3 || Math.Abs(span.Y) < 3))
        { status.Text = "Choose a second point farther from the first."; return true; }

        double aspect = floorDraftAspect ?? canvas.DefaultPlanAspect;
        var next = scene with { PlanAspectRatio = aspect };
        string id = floorChanging ?? NewId();
        string message;
        switch (tool)
        {
            case FloorTool.Area:
                string name = floorName.Text.Trim();
                if (name.Length == 0) { status.Text = "Enter an area name before placing the second corner."; floorName.Focus(); return true; }
                next = next with { Areas = PutGeometry(next.Areas, new FloorArea(id, name, first, point), a => a.Id) };
                message = $"Area saved: {name}.";
                break;
            case FloorTool.Wall:
                next = next with { Walls = PutGeometry(next.Walls, new FloorWall(id, first, point), w => w.Id) };
                message = "Wall saved.";
                break;
            default:
                double widthFraction = Math.Sqrt(Math.Pow((point.X-first.X)/100, 2) + Math.Pow((point.Y-first.Y)/(100*aspect), 2));
                double width = double.TryParse(floorDistance.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var meters)
                    ? meters/widthFraction : 0;
                if (!double.IsFinite(width) || width <= 0)
                { status.Text = "Enter a positive reference distance in meters."; floorDistance.Focus(); return true; }
                next = next with { PlanWidthMeters = width };
                id = floorSelected ?? "";
                message = "Floor plan scale calibrated.";
                break;
        }
        FinishFloorChange(next, id, message);
        return true;
    }

    private bool PlaceFloorOpening(Point pixel)
    {
        FloorWall? nearest = null;
        double position = 0, reach = 14;
        foreach (var wall in scene.Walls)
        {
            Point a = canvas.FloorPoint(wall.Start), b = canvas.FloorPoint(wall.End);
            Vector span = b-a;
            double along = Vector.Multiply(pixel-a, span)/span.LengthSquared;
            if (along is <= 0 or >= 1) continue;
            double distance = (pixel-(a+span*along)).Length;
            if (distance >= reach) continue;
            (nearest, position, reach) = (wall, along, distance);
        }
        if (nearest == null) { status.Text = "Choose a point on the inside of a wall to place an opening."; return true; }

        string id = floorChanging ?? NewId();
        var point = SnapFloorPoint(canvas.ToolboxPosition(pixel,true),floorChanging,nearest.Id);
        double snapped = PositionOnWall(nearest,point);
        if (snapped is > 0 and < 1) position = snapped;
        else if (scene.SnapGrid || scene.SnapGeometry)
        { status.Text = "The snapped point is at a wall endpoint. Choose a position inside the wall."; return true; }
        var next = scene with { Openings = PutGeometry(scene.Openings, new FloorOpening(id, nearest.Id, position), o => o.Id) };
        FinishFloorChange(next, id, "Wall opening saved.");
        return true;
    }

    private static T[] PutGeometry<T>(T[] list, T item, Func<T, string> identity) =>
        list.Any(existing => identity(existing) == identity(item))
            ? [..list.Select(existing => identity(existing) == identity(item) ? item : existing)] : [..list, item];

    private void FinishFloorChange(AnimationLayout next, string id, string message)
    {
        ClearFloorTool();
        floorSelected = id;
        var before = workspace.Doc;
        Save(next);
        if (ReferenceEquals(before, workspace.Doc)) Render();
        status.Text = message;
    }

    private void ChangeSelectedFloorItem()
    {
        if (scene.Areas.FirstOrDefault(a => a.Id == floorSelected) is {} area)
        {
            floorName.Text = area.Name;
            StartFloorTool(FloorTool.Area, area.Id);
        }
        else if (scene.Walls.Any(w => w.Id == floorSelected)) StartFloorTool(FloorTool.Wall, floorSelected);
        else if (scene.Openings.Any(o => o.Id == floorSelected)) StartFloorTool(FloorTool.Opening, floorSelected);
    }

    private void RenameFloorArea()
    {
        if (scene.Areas.FirstOrDefault(a => a.Id == floorSelected) is not {} area) return;
        string name = floorName.Text.Trim();
        if (name.Length == 0) { status.Text = "Enter an area name."; return; }
        FinishFloorChange(scene with { Areas = PutGeometry(scene.Areas, area with { Name = name }, a => a.Id) }, area.Id, "Area renamed.");
    }

    private void RemoveSelectedFloorItem()
    {
        if (floorSelected is not {} id) return;
        FinishFloorChange(scene with { Areas = [..scene.Areas.Where(a => a.Id != id)], Walls = [..scene.Walls.Where(w => w.Id != id)],
            Openings = [..scene.Openings.Where(o => o.Id != id && o.WallId != id)] }, "", "Shape removed. Undo layout restores it.");
    }

    private void SaveFloorOpacity()
    {
        if (scene.FloorPlan != null) Save(scene with { FloorOpacity = floorOpacity.Value/100 });
    }

    private void BlankFloorPlan()
    {
        FinishFloorChange(scene with { FloorPlan = null, FloorOpacity = 1, PlanWidthMeters = null,
            Areas = [], Walls = [], Openings = [] }, "", "Blank floor plan. Placed model objects and paths are kept. Undo layout restores the drawing.");
    }

    private void ChangeLayoutHistory(bool redo)
    {
        if (redo ? !workspace.Editor.CanRedoAnimation : !workspace.Editor.CanUndoAnimation) return;
        CancelFloorTool();
        if (redo) workspace.Editor.Redo(); else workspace.Editor.Undo();
        status.Text = redo ? "Layout edit redone." : "Layout edit undone.";
    }

    private void RefreshFloorControls()
    {
        updatingFloor = true;
        var choices = scene.Areas.Select(a => new Choice(a.Id, "Area: " + a.Name))
            .Concat(scene.Walls.Select((w, i) => new Choice(w.Id, $"Wall {i+1}")))
            .Concat(scene.Openings.Select((o, i) => new Choice(o.Id, $"Opening {i+1}"))).ToArray();
        floorItems.ItemsSource = choices;
        PickChoice(floorItems, floorSelected ?? "");
        floorSelected = (floorItems.SelectedItem as Choice)?.Id;
        floorScale.Text = scene.PlanWidthMeters is {} width
            ? $"Plan width: {width:0.###} m" : "Scale not set";
        floorOpacity.IsEnabled = scene.FloorPlan != null;
        opacityLabel.IsEnabled = floorOpacity.IsEnabled;
        floorOpacity.Value = scene.FloorOpacity*100;
        canvas.ShowFloorOpacity(scene.FloorOpacity);
        floorUndo.IsEnabled = workspace.Editor.CanUndoAnimation;
        floorRedo.IsEnabled = workspace.Editor.CanRedoAnimation;
        removeFloorItem.IsEnabled = editFloorItem.IsEnabled = floorSelected != null;
        zoomFloorArea.IsEnabled = renameFloorItem.IsEnabled = scene.Areas.Any(a => a.Id == floorSelected);
        RefreshShapeFields();
        updatingFloor = false;
        if (alternativesPanel != null) RefreshAlternativesTools();
    }
}
