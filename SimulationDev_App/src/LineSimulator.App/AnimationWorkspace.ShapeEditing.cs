using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    internal const double FloorGridInterval = 2;
    private readonly CheckBox gridSnap = new() { Content = "Grid snap (2%)" }, geometrySnap = new() { Content = "Geometry snap" };
    private readonly TextBox px1 = new() { Width = 51 }, py1 = new() { Width = 51 },
        px2 = new() { Width = 51 }, py2 = new() { Width = 51 };
    private readonly TextBlock shapePoint2X = Ui.Say("X2 %",12), shapePoint2Y = Ui.Say("Y2 %",12);
    private Button applyShapePoints = null!, moveShape = null!;

    private void BuildShapeTools()
    {
        NameControl(px1,"Shape X1 percent"); NameControl(py1,"Shape Y1 percent");
        NameControl(px2,"Shape X2 percent"); NameControl(py2,"Shape Y2 percent");
        applyShapePoints = Button("Apply coordinates",ApplyShapePoints);
        moveShape = Button("Move shape",() =>
        {
            if (floorSelected is not {} id) return;
            StartFloorTool(FloorTool.Move,id);
        });
        Add(floorTools,gridSnap,geometrySnap);
        Add(floorInspector,Ui.Say("X1 %",12),px1,Ui.Say("Y1 %",12),py1,shapePoint2X,px2,shapePoint2Y,py2,applyShapePoints,moveShape);
        gridSnap.Click += (_,_) => SaveSnapSettings();
        geometrySnap.Click += (_,_) => SaveSnapSettings();
    }

    private void SaveSnapSettings()
    {
        bool grid = gridSnap.IsChecked == true, geometry = geometrySnap.IsChecked == true;
        Save(scene with { SnapGrid = grid, SnapGeometry = geometry });
        status.Text = grid && geometry ? "Snap to nearby geometry, then the 2% grid." :
            grid ? "Snap to the 2% grid." : geometry ? "Snap to nearby vertices and walls." : "Snapping is off.";
    }

    private void RefreshShapeFields()
    {
        gridSnap.IsChecked = scene.SnapGrid;
        geometrySnap.IsChecked = scene.SnapGeometry;
        var area = scene.Areas.FirstOrDefault(a=>a.Id==floorSelected);
        var wall = scene.Walls.FirstOrDefault(w=>w.Id==floorSelected);
        var opening = scene.Openings.FirstOrDefault(o=>o.Id==floorSelected);
        var host = opening == null ? null : scene.Walls.FirstOrDefault(w=>w.Id==opening.WallId);
        AnimationPoint? first = area?.First ?? wall?.Start;
        AnimationPoint? second = area?.Second ?? wall?.End;
        if (opening != null && host != null)
            first = new(host.Start.X+(host.End.X-host.Start.X)*opening.Position,host.Start.Y+(host.End.Y-host.Start.Y)*opening.Position);
        (px1.Text,py1.Text) = (DisplayCoordinate(first?.X),DisplayCoordinate(first?.Y));
        (px2.Text,py2.Text) = (DisplayCoordinate(second?.X),DisplayCoordinate(second?.Y));
        px2.Visibility = py2.Visibility = shapePoint2X.Visibility = shapePoint2Y.Visibility =
            second != null ? Visibility.Visible : Visibility.Collapsed;
        px1.IsEnabled = py1.IsEnabled = applyShapePoints.IsEnabled = moveShape.IsEnabled = first != null;
    }

    private static string DisplayCoordinate(double? coordinate) => coordinate?.ToString("0.######",CultureInfo.CurrentCulture) ?? "";

    private AnimationPoint FloorPointer(Point pixel)
    {
        var point = canvas.ToolboxPosition(pixel,true);
        string? host = scene.Openings.FirstOrDefault(o=>o.Id==floorChanging)?.WallId;
        return floorTool is FloorTool.Scale or FloorTool.Opening ? point : SnapFloorPoint(point,floorChanging,host);
    }

    private AnimationPoint SnapFloorPoint(AnimationPoint point,string? excluded = null,string? excludedWall = null)
    {
        if (scene.SnapGeometry)
        {
            Point pixel = canvas.FloorPoint(point);
            double reach = 9;
            AnimationPoint? nearest = null;
            var walls = scene.Walls.Where(w=>w.Id!=excluded).ToArray();
            var vertices = scene.Areas.Where(a=>a.Id!=excluded).SelectMany(a=>new[]
                {a.First,a.Second,new(a.First.X,a.Second.Y),new(a.Second.X,a.First.Y)})
                .Concat(walls.SelectMany(w=>new[]{w.Start,w.End}));
            foreach (var vertex in vertices)
            {
                double distance = (canvas.FloorPoint(vertex)-pixel).Length;
                if (distance >= reach) continue;
                (nearest,reach) = (vertex,distance);
            }
            if (nearest != null) return nearest;
            foreach (var wall in walls.Where(w=>w.Id!=excludedWall))
            {
                double position = PositionOnWall(wall,point);
                if (position is < 0 or > 1) continue;
                var projected = new AnimationPoint(wall.Start.X+(wall.End.X-wall.Start.X)*position,
                    wall.Start.Y+(wall.End.Y-wall.Start.Y)*position);
                double distance = (canvas.FloorPoint(projected)-pixel).Length;
                if (distance >= reach) continue;
                (nearest,reach) = (projected,distance);
            }
            if (nearest != null) return nearest;
        }
        if (!scene.SnapGrid) return point;
        static double Round(double value) => Math.Clamp(Math.Round(value/FloorGridInterval,MidpointRounding.AwayFromZero)*FloorGridInterval,0,100);
        return new(Round(point.X),Round(point.Y));
    }

    private double PositionOnWall(FloorWall wall,AnimationPoint point)
    {
        Point start = canvas.FloorPoint(wall.Start), end = canvas.FloorPoint(wall.End);
        Vector span = end-start;
        return Vector.Multiply(canvas.FloorPoint(point)-start,span)/span.LengthSquared;
    }

    private void ApplyShapePoints()
    {
        if (floorSelected is not {} id) return;
        bool Read(TextBox box,out double number) => double.TryParse(box.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out number) &&
            number is >=0 and <=100;
        if (!Read(px1,out double x1) || !Read(py1,out double y1))
        { status.Text = "Enter first-point coordinates from 0 to 100%."; return; }
        if (scene.Openings.FirstOrDefault(o=>o.Id==id) is {} opening)
        {
            var host = scene.Walls.Single(w=>w.Id==opening.WallId);
            var projected = SnapFloorPoint(new(x1,y1),id,host.Id);
            MoveOpening(opening,host,projected);
            return;
        }
        if (!Read(px2,out double x2) || !Read(py2,out double y2))
        { status.Text = "Enter second-point coordinates from 0 to 100%."; return; }
        ApplyShapeEndpoints(id,SnapFloorPoint(new(x1,y1),id),SnapFloorPoint(new(x2,y2),id));
    }

    private void MoveShapeTo(AnimationPoint first)
    {
        if (floorChanging is not {} id) return;
        if (scene.Openings.FirstOrDefault(o=>o.Id==id) is {} opening)
        {
            MoveOpening(opening,scene.Walls.Single(w=>w.Id==opening.WallId),first);
            return;
        }
        var area = scene.Areas.FirstOrDefault(a=>a.Id==id);
        var wall = scene.Walls.FirstOrDefault(w=>w.Id==id);
        var oldFirst = area?.First ?? wall?.Start;
        var oldSecond = area?.Second ?? wall?.End;
        if (oldFirst == null || oldSecond == null) return;
        ApplyShapeEndpoints(id,first,new(first.X+oldSecond.X-oldFirst.X,first.Y+oldSecond.Y-oldFirst.Y));
    }

    private void MoveOpening(FloorOpening opening,FloorWall host,AnimationPoint point)
    {
        double position = PositionOnWall(host,point);
        if (position is not (>0 and <1)) { status.Text = "Choose an opening position inside its host wall."; return; }
        FinishFloorChange(scene with { Openings = PutGeometry(scene.Openings,opening with { Position = position },o=>o.Id) },
            opening.Id,"Opening moved along its host wall.");
    }

    private void ApplyShapeEndpoints(string id,AnimationPoint first,AnimationPoint second)
    {
        if (second.X is <0 or >100 || second.Y is <0 or >100)
        { status.Text = "The moved shape must fit inside the floor plan."; return; }
        var area = scene.Areas.FirstOrDefault(a=>a.Id==id);
        var wall = scene.Walls.FirstOrDefault(w=>w.Id==id);
        if (first == second || area != null && (first.X == second.X || first.Y == second.Y))
        { status.Text = "Choose two distinct points that give the shape positive dimensions."; return; }
        if (area != null)
            FinishFloorChange(scene with { Areas = PutGeometry(scene.Areas,area with { First = first, Second = second },a=>a.Id) },
                id,$"Area updated at {DisplayCoordinate(first.X)}%, {DisplayCoordinate(first.Y)}%.");
        else if (wall != null)
            FinishFloorChange(scene with { Walls = PutGeometry(scene.Walls,wall with { Start = first, End = second },w=>w.Id) },
                id,$"Wall updated at {DisplayCoordinate(first.X)}%, {DisplayCoordinate(first.Y)}%. Openings kept their wall positions.");
    }
}
