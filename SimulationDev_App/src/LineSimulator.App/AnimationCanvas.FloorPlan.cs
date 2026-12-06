using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Controls;

namespace LineSimulator.App;

internal sealed partial class AnimationCanvas
{
    private double? draftAspect;
    private string? planSelection;
    private Shape? floorDraft;
    private Image? floorReference;
    private static readonly Brush AreaFill = Ui.Brush("#466C9DCE");
    private static readonly Brush WallStroke = Ui.Brush("#344357");

    internal Rect PlanBounds
    {
        get
        {
            double width = Math.Max(1, ActualWidth), height = Math.Max(1, ActualHeight);
            if ((draftAspect ?? layout.PlanAspectRatio) is not {} aspect) return new(0, 0, width, height);
            double planWidth = Math.Min(width, height * aspect), planHeight = Math.Min(height, width / aspect);
            return new((width - planWidth) / 2, (height - planHeight) / 2, planWidth, planHeight);
        }
    }

    internal double DefaultPlanAspect => layout.FloorPlan is {} data
        ? ImageFor(data).PixelWidth / (double)ImageFor(data).PixelHeight : 16.0 / 9;

    internal void SetPlanEditing(double? aspect, string? selection)
    {
        draftAspect = aspect;
        planSelection = selection;
    }

    internal void ShowFloorOpacity(double opacity)
    {
        if (floorReference != null) floorReference.Opacity = opacity;
    }

    internal void DrawFloorDraft(AnimationPoint? start, AnimationPoint? end, bool rectangle)
    {
        if (floorDraft != null) Children.Remove(floorDraft);
        floorDraft = null;
        if (start == null) return;
        var a = FloorPoint(start);
        var b = end == null ? a : FloorPoint(end);
        if (end == null || (a-b).Length < 2)
        {
            floorDraft = new Ellipse { Width = 8, Height = 8, Fill = Ui.Action, IsHitTestVisible = false };
            SetLeft(floorDraft, a.X-4);
            SetTop(floorDraft, a.Y-4);
        }
        else if (rectangle)
        {
            floorDraft = new Rectangle { Width = Math.Abs(a.X-b.X), Height = Math.Abs(a.Y-b.Y),
                Fill = AreaFill, Stroke = Ui.Action, StrokeThickness = 2, StrokeDashArray = [3, 2], IsHitTestVisible = false };
            SetLeft(floorDraft, Math.Min(a.X,b.X));
            SetTop(floorDraft, Math.Min(a.Y,b.Y));
        }
        else floorDraft = new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y,
            Stroke = Ui.Action, StrokeThickness = 2, StrokeDashArray = [3, 2], IsHitTestVisible = false };
        Children.Add(floorDraft);
    }

    private void DrawFloorPlan()
    {
        floorDraft = null;
        floorReference = null;
        var bounds = PlanBounds;
        if (layout.FloorPlan is {} encoded)
        {
            var picture = new Image { Source = ImageFor(encoded), Stretch = Stretch.Fill, Opacity = layout.FloorOpacity,
                Width = bounds.Width, Height = bounds.Height, IsHitTestVisible = false };
            AutomationProperties.SetName(picture, "Floor plan reference");
            SetLeft(picture, bounds.Left);
            SetTop(picture, bounds.Top);
            Children.Add(picture);
            floorReference = picture;
        }
        foreach (var area in layout.Areas)
        {
            var a = FloorPoint(area.First);
            var b = FloorPoint(area.Second);
            double width = Math.Abs(a.X-b.X), height = Math.Abs(a.Y-b.Y);
            var text = Ui.Say(area.Name, 12, bold: true);
            text.Foreground = Ui.Ink;
            text.Background = Ui.White;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new(3);
            text.VerticalAlignment = VerticalAlignment.Top;
            text.HorizontalAlignment = HorizontalAlignment.Left;
            var box = new Border { Width = width, Height = height, Background = AreaFill, BorderBrush = Ui.Action,
                BorderThickness = new(area.Id == planSelection ? 3 : 1), Child = text, IsHitTestVisible = false };
            AutomationProperties.SetName(box, $"Floor area: {area.Name}");
            SetLeft(box, Math.Min(a.X,b.X)); SetTop(box, Math.Min(a.Y,b.Y));
            Children.Add(box);
        }
        foreach (var wall in layout.Walls) DrawWall(wall, bounds.Width);
    }

    private void DrawWall(FloorWall wall, double planWidth)
    {
        Point start = FloorPoint(wall.Start), end = FloorPoint(wall.End);
        Vector span = end-start;
        var openings = layout.Openings.Where(o => o.WallId == wall.Id).OrderBy(o => o.Position);
        double fraction = Math.Min(.13, planWidth*.014 / Math.Max(1, span.Length)), extent = 0;
        var brush = wall.Id == planSelection ? Ui.Action : WallStroke;
        foreach (var opening in openings)
        {
            double before = Math.Max(0, opening.Position-fraction), after = Math.Min(1, opening.Position+fraction);
            DrawSegment(start, span, extent, before, brush, 4);
            DrawSegment(start, span, before, after, opening.Id == planSelection ? Ui.Action : WallStroke, 2, true);
            extent = Math.Max(extent, after);
        }
        DrawSegment(start, span, extent, 1, brush, 4);
    }

    private void DrawSegment(Point start, Vector span, double from, double to, Brush brush, double width, bool dashed = false)
    {
        if (to <= from) return;
        Point a = start + span*from, b = start + span*to;
        var segment = new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = brush,
            StrokeThickness = width, IsHitTestVisible = false };
        if (dashed) segment.StrokeDashArray = [2, 2];
        Children.Add(segment);
    }
}
