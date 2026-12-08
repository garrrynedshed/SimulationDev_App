using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace LineSimulator.App;

internal sealed partial class AnimationCanvas
{
    private readonly HashSet<string> group = [];
    private Dictionary<string, Point>? dragOrigins;
    private string? dragging;
    private Point pointerStart;
    private Rectangle? marquee;
    internal bool CanSelectGroup { get; set; }
    internal bool HasGroupSelection => group.Count > 1;

    private bool ObjectSelected(string id) => group.Count > 0 ? group.Contains(id) : id == selected;

    internal void ClearGroup()
    {
        if (group.Count == 0) return;
        group.Clear();
        selected = null;
        GroupSelectionChanged?.Invoke(0);
        Draw();
    }

    internal void BeginMarquee(Point point)
    {
        if (!CanSelectGroup) return;
        pointerStart = point;
        marquee = new Rectangle { Stroke = Ui.Action, StrokeThickness = 2, StrokeDashArray = [3, 2],
            Fill = Ui.Brush("#28549CC9"), IsHitTestVisible = false };
        Children.Add(marquee);
        SetZIndex(marquee, 100);
        MoveObjectPointer(point);
        CaptureMouse();
    }

    internal void BeginItemDrag(string id, Point point)
    {
        if (!group.Contains(id)) SelectItem?.Invoke(id);
        if (!CanMove || !glyphs.ContainsKey(id)) return;
        pointerStart = point;
        dragging = id;
        dragOrigins = (group.Contains(id) ? group : [id]).Where(glyphs.ContainsKey)
            .ToDictionary(key => key, key => new Point(GetLeft(glyphs[key]), GetTop(glyphs[key])));
        CaptureMouse();
    }

    internal void MoveObjectPointer(Point point)
    {
        if (marquee != null)
        {
            var bounds = new Rect(pointerStart, point);
            (marquee.Width, marquee.Height) = (bounds.Width, bounds.Height);
            SetLeft(marquee, bounds.Left);
            SetTop(marquee, bounds.Top);
            return;
        }
        if (dragOrigins == null || !CanMove) return;
        var offset = point - pointerStart;
        var boundsForPlan = PlanBounds;
        double minX = double.NegativeInfinity, maxX = double.PositiveInfinity;
        double minY = double.NegativeInfinity, maxY = double.PositiveInfinity;
        foreach (var (id, origin) in dragOrigins)
        {
            bool compact = layout.Items.First(i => i.Id == id).AnchorOnly;
            double inset = compact ? AnchorSize / 2.0 : 0;
            minX = Math.Max(minX, boundsForPlan.Left - inset - origin.X);
            maxX = Math.Min(maxX, boundsForPlan.Left + (compact ? boundsForPlan.Width : TravelX) - inset - origin.X);
            minY = Math.Max(minY, boundsForPlan.Top - inset - origin.Y);
            maxY = Math.Min(maxY, boundsForPlan.Top + (compact ? boundsForPlan.Height : TravelY) - inset - origin.Y);
        }
        offset = new(Math.Clamp(offset.X, Math.Min(0, minX), Math.Max(0, maxX)),
            Math.Clamp(offset.Y, Math.Min(0, minY), Math.Max(0, maxY)));
        foreach (var (id, origin) in dragOrigins)
        {
            if (!glyphs.TryGetValue(id, out var glyph)) continue;
            SetLeft(glyph, origin.X + offset.X);
            SetTop(glyph, origin.Y + offset.Y);
        }
    }

    internal void EndObjectPointer(Point point)
    {
        if (marquee is { } rectangle)
        {
            marquee = null;
            Children.Remove(rectangle);
            ReleaseMouseCapture();
            if (!CanSelectGroup) return;
            bool dragged = (point - pointerStart).Length >= 4;
            var bounds = new Rect(pointerStart, point);
            var items = dragged ? glyphs.Where(pair => bounds.IntersectsWith(new Rect(
                GetLeft(pair.Value), GetTop(pair.Value), pair.Value.Width, pair.Value.Height))).Select(pair => pair.Key).ToArray() : [];
            group.Clear();
            selected = null;
            if (items.Length > 1) group.UnionWith(items);
            GroupSelectionChanged?.Invoke(group.Count);
            if (items.Length == 1) SelectItem?.Invoke(items[0]);
            if (!dragged) Pick?.Invoke(PointerPosition(point));
            Draw();
            return;
        }
        if (dragging is not { } id || dragOrigins == null) return;
        MoveObjectPointer(point);
        var origins = dragOrigins;
        (dragging, dragOrigins) = (null, null);
        ReleaseMouseCapture();
        if (!CanMove || (point - pointerStart).Length < 2)
        {
            if (group.Contains(id)) SelectItem?.Invoke(id);
            Draw();
            return;
        }
        var positions = new Dictionary<string, AnimationPoint>();
        foreach (var (key, origin) in origins)
        {
            if (!glyphs.TryGetValue(key, out var visual)) continue;
            double inset = layout.Items.First(i => i.Id == key).AnchorOnly ? AnchorSize / 2.0 : 0;
            var current = new Point(GetLeft(visual), GetTop(visual));
            if (current != origin) positions[key] = ToolboxPosition(current + new Vector(inset, inset), inset > 0);
        }
        if (positions.Count == 0) return;
        if (origins.Count > 1) MoveItems?.Invoke(positions);
        else MoveItem?.Invoke(id, positions[id]);
    }

    internal bool CancelObjectGesture()
    {
        if (marquee == null && dragOrigins == null) return false;
        (marquee, dragging, dragOrigins) = (null, null, null);
        ReleaseMouseCapture();
        Draw();
        return true;
    }
}
