using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LineSimulator.Engine;
using LineSimulator.Model;
using ShapePath = System.Windows.Shapes.Path;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AnimationMotion.Tests")]

namespace LineSimulator.App;

internal sealed partial class AnimationCanvas : Canvas
{
    private readonly ResourceDictionary assets = new() { Source = new Uri("/LineSimulator;component/AnimationAssets.xaml",UriKind.Relative) };
    private readonly Dictionary<string,BitmapSource> images = [];
    private readonly Dictionary<string,TextBlock> badges = [];
    private readonly Dictionary<string,Point> locations = [];
    private readonly Dictionary<string,AnimationMotionPath> routes = [];
    private readonly Dictionary<long,Image> sprites = [];
    private readonly ImageSource defaultPart;
    private readonly Dictionary<string, ImageSource> sourcePictures = [];
    private ImageSource fallbackPicture;
    private AnimationMotion? motion;
    private long playbackClock;
    private readonly Dictionary<string,FrameworkElement> glyphs = [];
    private string? dragging;
    private Point down, origin;
    private AnimationLayout layout = new();
    private ModelDoc doc = new();
    private string? selected;
    private IReadOnlyList<AnimationPoint> draft = [];
    private AnimationFrame? frame;
    private Structure? structure;
    internal event Action<AnimationPoint>? Pick;
    internal event Action<string,AnimationPoint>? MoveItem;
    internal event Action<string>? SelectItem;

    internal AnimationCanvas()
    {
        defaultPart = new DrawingImage(new GeometryDrawing(Ui.SimulatedSoft, new Pen(Ui.Simulated, 1.5),
            (Geometry)assets["Shiftloom.Part"]));
        defaultPart.Freeze();
        fallbackPicture = defaultPart;
        ClipToBounds = true;
        Focusable = true;
        Background = Ui.Dots;
        MinHeight = 100;
        AutomationProperties.SetName(this,"Animation floor plan");
        SizeChanged += (_,_) => Draw();
        MouseLeftButtonDown += (_,e) =>
        {
            if (e.Handled) return;
            Focus();
            Pick?.Invoke(PointerPosition(e.GetPosition(this)));
        };
        MouseMove += (_,e) =>
        {
            if (dragging == null || !glyphs.TryGetValue(dragging,out var item)) return;
            Point mouse = e.GetPosition(this);
            var bounds = PlanBounds;
            SetLeft(item,Math.Clamp(origin.X + mouse.X-down.X,bounds.Left,bounds.Left+TravelX));
            SetTop(item,Math.Clamp(origin.Y + mouse.Y-down.Y,bounds.Top,bounds.Top+TravelY));
        };
        MouseLeftButtonUp += (_,e) =>
        {
            if (dragging is not { } id || !glyphs.TryGetValue(id,out var visual)) return;
            dragging = null;
            ReleaseMouseCapture();
            if ((e.GetPosition(this)-down).Length >= 2)
                MoveItem?.Invoke(id,Position(new Point(GetLeft(visual),GetTop(visual))));
        };
        LostMouseCapture += (_,_) => dragging = null;
    }

    // Coordinates locate the upper left corner, keeping a placed item completely on the canvas.
    private const int WidthOfItem = 112, HeightOfItem = 78;
    private double TravelX => Math.Max(1,PlanBounds.Width-WidthOfItem);
    private double TravelY => Math.Max(1,PlanBounds.Height-HeightOfItem);
    private AnimationPoint Position(Point p)
    {
        var bounds = PlanBounds;
        return new(Math.Round(Math.Clamp((p.X-bounds.Left)/TravelX*100,0,100),2),
            Math.Round(Math.Clamp((p.Y-bounds.Top)/TravelY*100,0,100),2));
    }
    private AnimationPoint PointerPosition(Point p) => ToolboxPosition(p,drawingPath);
    internal AnimationPoint ToolboxPosition(Point p, bool pathVertex)
    {
        if (!pathVertex) return Position(p);
        var bounds = PlanBounds;
        return new(Math.Clamp(100*(p.X-bounds.Left)/bounds.Width,0,100),Math.Clamp(100*(p.Y-bounds.Top)/bounds.Height,0,100));
    }
    internal void SetScene(AnimationLayout scene,ModelDoc model,string? selection,IReadOnlyList<AnimationPoint> drawing)
    {
        (layout,doc,selected,draft) = (scene,model,selection,drawing);
        var used = scene.Items.Select(i => i.Image).Append(scene.FloorPlan).Append(scene.DefaultEntityImage)
            .Concat(scene.SourceImages.Values).OfType<string>().ToHashSet();
        foreach (var obsolete in images.Keys.Where(k => !used.Contains(k)).ToArray()) images.Remove(obsolete);
        foreach (var data in used) ImageFor(data);
        fallbackPicture = scene.DefaultEntityImage is { } fallback ? ImageFor(fallback) : defaultPart;
        sourcePictures.Clear();
        foreach (var (source, data) in scene.SourceImages) sourcePictures[source] = ImageFor(data);
        Draw();
    }
    private BitmapSource ImageFor(string data) => images.TryGetValue(data,out var image) ? image : images[data] = AnimationLayout.Decode(data);

    private void Draw()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        Children.Clear();
        glyphs.Clear();
        badges.Clear();
        locations.Clear();
        routes.Clear();
        sprites.Clear();
        DrawFloorPlan();
        foreach (var path in layout.Paths)
        {
            Line(path.Points,path.Id == selected ? Ui.Action : Ui.Wire);
            if (path.TravelId != null) routes[path.TravelId] = new(path.Points.Select(FloorPoint));
        }
        Line(draft,Ui.Simulated);
        foreach (var i in layout.Items)
        {
            var element = doc.Find(i.ElementId);
            if (i.ElementId != null && element == null) continue;
            UIElement icon;
            if (i.Image != null) icon = new Image { Source = ImageFor(i.Image),Stretch = Stretch.Uniform };
            else icon = new ShapePath { Data = assets["Shiftloom."+i.Symbol] as Geometry ?? (Geometry)assets["Shiftloom.Part"],
                Stroke = Ui.Brush("#275b4b"), StrokeThickness = 1.8, Stretch = Stretch.Uniform,
                StrokeLineJoin = PenLineJoin.Round, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round };
            var badge = Ui.Say("",11,Ui.Simulated,true);
            var title = Ui.Say(element?.DisplayName ?? i.Label,12,bold:true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            var symbol = new Grid { Height = 26 };
            symbol.Children.Add(icon);
            var bounds = PlanBounds;
            double left = bounds.Left+i.Position.X / 100 * TravelX, top = bounds.Top+i.Position.Y / 100 * TravelY;
            if (i.ElementId != null)
            {
                locations[i.ElementId] = new(left + WidthOfItem / 2.0, top + 20);
            }
            var box = new Border { Width = WidthOfItem,Height = HeightOfItem, Background = Ui.White,
                BorderBrush = i.Id == selected ? Ui.Action : Ui.Line,BorderThickness = new(i.Id == selected ? 2 : 1),
                Padding = new(4), CornerRadius = new(4), ToolTip = element?.DisplayName ?? i.Label,
                Child = Ui.Stack(symbol,title,badge) };
            AutomationProperties.SetName(box,element?.DisplayName ?? i.Label);
            glyphs[i.Id] = box;
            if (i.ElementId != null) badges[i.ElementId] = badge;
            SetLeft(box,left);
            SetTop(box,top);
            box.MouseLeftButtonDown += (_,e) =>
            {
                e.Handled = true;
                Focus();
                if (drawingPath) { Pick?.Invoke(PointerPosition(e.GetPosition(this))); return; }
                SelectItem?.Invoke(i.Id);
                if (!CanMove) return;
                dragging = i.Id;
                down = e.GetPosition(this);
                origin = new Point(left,top);
                CaptureMouse();
            };
            Children.Add(box);
        }
        DrawBadges();
        DrawSprites();
    }

    internal bool CanMove { get; set; }
    private bool drawingPath;
    internal bool DrawingPath { set => drawingPath = value; }
    internal Point FloorPoint(AnimationPoint p)
    {
        var bounds = PlanBounds;
        return new(bounds.Left+p.X/100*bounds.Width,bounds.Top+p.Y/100*bounds.Height);
    }
    private void Line(IReadOnlyList<AnimationPoint> points,Brush stroke)
    {
        if (points.Count == 0) return;
        var line = new Polyline { Stroke = stroke,StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,IsHitTestVisible = false };
        foreach (var p in points) line.Points.Add(FloorPoint(p));
        Children.Add(line);
        if (points.Count == 1)
        {
            var dot = new Ellipse { Width=6, Height=6, Fill=stroke, IsHitTestVisible=false };
            SetLeft(dot,line.Points[0].X-3); SetTop(dot,line.Points[0].Y-3); Children.Add(dot);
        }
    }

    internal void SetPlayback(AnimationTrace? trace, Structure? modelStructure)
    {
        motion = trace == null ? null : new(trace);
        ShowFrame(null,modelStructure);
    }

    internal void ShowFrame(AnimationFrame? next,Structure? modelStructure,long? playbackMicroseconds = null)
    {
        bool changed = !ReferenceEquals(frame,next) || !ReferenceEquals(structure,modelStructure);
        (frame,structure,playbackClock) = (next,modelStructure,playbackMicroseconds ?? next?.Microseconds ?? 0);
        if (changed) DrawBadges();
        DrawSprites();
    }

    private void DrawBadges()
    {
        foreach (var badge in badges.Values) { badge.Text = ""; badge.Background = Brushes.Transparent; }
        if (frame == null || structure == null) return;
        foreach (var node in frame.Nodes)
        {
            if (structure.ByKey(node.Key) is not { } e || !badges.TryGetValue(e.Id,out var label)) continue;
            label.Text = node.State != null ? $"{node.State} · {node.Inside} inside"
                : node.Busy != null ? $"{node.Busy} busy"
                : node.Queued != null ? $"{node.Inside} inside · {node.Queued} queued"
                : $"{node.Inside} inside";
            label.Background = node.Inside > 0 || node.Busy > 0 ? Ui.SimulatedSoft : Brushes.Transparent;
        }
    }

    private void DrawSprites()
    {
        var visible = new HashSet<long>();
        var positions = new List<(long Id, LineSimulator.Model.Element Source, Point Center)>();
        if (frame != null && structure != null && motion != null)
        {
            foreach (var (id, entry) in motion.Seek(frame))
            {
                if (structure.ByKey(entry.CreateKey) is not { } source || structure.ByKey(entry.Key) is not { } node) continue;
                Point center;
                if (entry.TransitEndMicroseconds is long due && routes.TryGetValue(node.Id, out var route))
                    center = route.At(entry.Microseconds, due, Math.Min(playbackClock, motion.EndMicroseconds));
                else if (!locations.TryGetValue(node.Id, out center)) continue;
                positions.Add((id, source, center));
                visible.Add(id);
            }
        }
        foreach (long id in sprites.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            Children.Remove(sprites[id]);
            sprites.Remove(id);
        }
        // Entities at exactly the same point share a centered group of individual pictures.
        foreach (var group in positions.GroupBy(p => p.Center))
        {
            int count = group.Count(), columns = (int)Math.Ceiling(Math.Sqrt(count));
            int rows = (count + columns - 1) / columns;
            double size = Math.Min(22, Math.Min(80.0 / columns, 48.0 / rows));
            int i = 0;
            foreach (var (id, source, center) in group.OrderBy(p => p.Id))
            {
                if (!sprites.TryGetValue(id, out var sprite))
                {
                    sprite = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
                    string identity = id.ToString(CultureInfo.InvariantCulture);
                    AutomationProperties.SetAutomationId(sprite, "EntitySprite." + identity);
                    AutomationProperties.SetName(sprite, $"Entity {identity} from {source.DisplayName}");
                    sprites.Add(id, sprite);
                    Children.Add(sprite);
                }
                sprite.Source = sourcePictures.GetValueOrDefault(source.Id, fallbackPicture);
                sprite.Width = sprite.Height = size;
                int row = i / columns, rowCount = Math.Min(columns, count - row * columns);
                SetLeft(sprite, center.X + (i % columns - rowCount / 2.0) * size);
                SetTop(sprite, center.Y + (row - rows / 2.0) * size);
                i++;
            }
        }
    }
}
