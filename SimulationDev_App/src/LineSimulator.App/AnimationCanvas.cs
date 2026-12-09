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
    private readonly Dictionary<string,TextBlock> timingBadges = [];
    private readonly Dictionary<string,Point> locations = [];
    private readonly Dictionary<string,AnimationMotionPath> routes = [];
    private readonly Dictionary<long,Image> sprites = [];
    private readonly ImageSource defaultPart;
    private readonly Dictionary<string, ImageSource> sourcePictures = [];
    private ImageSource fallbackPicture;
    private AnimationMotion? motion;
    private AnimationTiming? timing;
    private long playbackClock;
    private readonly Dictionary<string,FrameworkElement> glyphs = [];
    private AnimationLayout layout = new();
    private ModelDoc doc = new();
    private string? selected;
    private IReadOnlyList<AnimationPoint> draft = [];
    private AnimationFrame? frame;
    private Structure? structure;
    internal event Action<AnimationPoint>? Pick;
    internal event Action<string,AnimationPoint>? MoveItem;
    internal event Action<IReadOnlyDictionary<string,AnimationPoint>>? MoveItems;
    internal event Action<string>? SelectItem;
    internal event Action<int>? GroupSelectionChanged;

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
            if (CanSelectGroup) BeginMarquee(e.GetPosition(this));
            else Pick?.Invoke(PointerPosition(e.GetPosition(this)));
        };
        MouseMove += (_,e) =>
        {
            MoveObjectPointer(e.GetPosition(this));
        };
        MouseLeftButtonUp += (_,e) =>
        {
            EndObjectPointer(e.GetPosition(this));
        };
        LostMouseCapture += (_,_) => CancelObjectGesture();
    }

    // Coordinates locate the upper left corner, keeping a placed item completely on the canvas.
    private const int WidthOfItem = 112, HeightOfItem = 78, AnchorSize = 12;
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
        group.RemoveWhere(id => !scene.Items.Any(i => i.Id == id));
        var used = scene.Items.Select(i => i.Image).Append(scene.FloorPlan).Append(scene.DefaultEntityImage)
            .Concat(scene.SourceImages.Values).OfType<string>().ToHashSet();
        foreach (var obsolete in images.Keys.Where(k => !used.Contains(k)).ToArray()) images.Remove(obsolete);
        foreach (var data in used) ImageFor(data);
        fallbackPicture = scene.DefaultEntityImage is { } fallback ? ImageFor(fallback) : defaultPart;
        sourcePictures.Clear();
        if (scene.EdObjects is {} clinical)
        {
            BindPatientPicture(clinical.WalkInSourceId, "patient-walkin");
            BindPatientPicture(clinical.AmbulanceSourceId, "patient-ambulance");
        }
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
        timingBadges.Clear();
        locations.Clear();
        routes.Clear();
        sprites.Clear();
        clinicalMarkers.Clear();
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
            string name = element?.DisplayName ?? i.Label;
            if (i.AnchorOnly)
            {
                var center = FloorPoint(i.Position);
                var activity = Ui.Say("",11,Ui.Simulated,true);
                var tooltip = Ui.Stack(Ui.Say(name,12,bold:true), activity);
                var dot = new Ellipse { Width = AnchorSize, Height = AnchorSize, Fill = ObjectSelected(i.Id) ? Ui.Action : Ui.White,
                    Stroke = Ui.Action, StrokeThickness = 2, ToolTip = tooltip };
                if (i.ElementId != null)
                {
                    locations[i.ElementId] = center;
                    badges[i.ElementId] = activity;
                }
                if (element != null && AnimationTiming.Supports(element)) AddTiming(tooltip, element);
                Mount(i, dot, name, new(center.X-AnchorSize/2.0,center.Y-AnchorSize/2.0));
                continue;
            }
            UIElement icon;
            if (i.Image != null) icon = new Image { Source = ImageFor(i.Image),Stretch = Stretch.Uniform };
            else icon = new ShapePath { Data = assets["Shiftloom."+i.Symbol] as Geometry ?? (Geometry)assets["Shiftloom.Part"],
                Stroke = Ui.Brush("#275b4b"), StrokeThickness = 1.8, Stretch = Stretch.Uniform,
                StrokeLineJoin = PenLineJoin.Round, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round };
            var badge = Ui.Say("",11,Ui.Simulated,true);
            var title = Ui.Say(name,12,bold:true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            bool timed = element != null && AnimationTiming.Supports(element);
            var symbol = new Grid { Height = timed ? 20 : 26 };
            symbol.Children.Add(icon);
            var topLeft = CardOrigin(i);
            if (i.ElementId != null)
            {
                locations[i.ElementId] = ItemAnchor(i);
            }
            var content = Ui.Stack(symbol,title,badge);
            if (timed) AddTiming(content, element!);
            var box = new Border { Width = WidthOfItem,Height = HeightOfItem, Background = Ui.White,
                BorderBrush = ObjectSelected(i.Id) ? Ui.Action : Ui.Line,BorderThickness = new(ObjectSelected(i.Id) ? 2 : 1),
                Padding = new(4), CornerRadius = new(4), ToolTip = element?.DisplayName ?? i.Label,
                Child = content };
            if (i.ElementId != null) badges[i.ElementId] = badge;
            Mount(i,box,name,topLeft);
        }
        DrawBadges();
        DrawTiming();
        DrawClinicalObjects();
        DrawSprites();
        DrawLayoutStudy();
    }

    private void AddTiming(Panel parent, LineSimulator.Model.Element element)
    {
        var label = Ui.Say("", 11, Ui.Simulated, true);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(label, "AnimationTiming." + element.Id);
        label.ToolTip = element.Type == ElementTypes.Dispose ? "Simulation time between the last two exits."
            : "Time to the next recorded downstream transfer. No later event means none was captured in this preview.";
        parent.Children.Add(label);
        timingBadges[element.Id] = label;
    }

    private Point CardOrigin(AnimationItem item)
    {
        var bounds = PlanBounds;
        return new(bounds.Left + item.Position.X/100*TravelX, bounds.Top + item.Position.Y/100*TravelY);
    }

    internal Point ItemAnchor(AnimationItem item) => item.AnchorOnly
        ? FloorPoint(item.Position) : CardOrigin(item) + new Vector(WidthOfItem/2.0, 20);

    internal AnimationPoint AnchorTogglePosition(AnimationItem item)
    {
        var center = ItemAnchor(item);
        return item.AnchorOnly ? Position(center - new Vector(WidthOfItem/2.0, 20)) : ToolboxPosition(center, true);
    }

    private void Mount(AnimationItem item, FrameworkElement visual, string name, Point topLeft)
    {
        AutomationProperties.SetName(visual,name);
        glyphs[item.Id] = visual;
        SetLeft(visual,topLeft.X);
        SetTop(visual,topLeft.Y);
        visual.MouseLeftButtonDown += (_,e) =>
        {
            e.Handled = true;
            Focus();
            if (drawingPath) { Pick?.Invoke(PointerPosition(e.GetPosition(this))); return; }
            BeginItemDrag(item.Id, e.GetPosition(this));
        };
        Children.Add(visual);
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
        timing = trace == null ? null : new(trace);
        clinicalActivity = trace == null ? null : new(trace);
        ShowFrame(null,modelStructure);
    }

    internal void ShowFrame(AnimationFrame? next,Structure? modelStructure,long? playbackMicroseconds = null)
    {
        bool changed = !ReferenceEquals(frame,next) || !ReferenceEquals(structure,modelStructure);
        (frame,structure,playbackClock) = (next,modelStructure,playbackMicroseconds ?? next?.Microseconds ?? 0);
        if (changed) DrawBadges();
        DrawTiming();
        DrawClinicalObjects();
        DrawSprites();
    }

    private void DrawTiming()
    {
        foreach (var (id, badge) in timingBadges)
        {
            string label = "";
            if (doc.Find(id) is { Type: ElementTypes.Dispose })
            {
                var (count, interval) = frame != null && timing != null && structure?.KeyOf(id) is { } exit
                    ? timing.Departures(exit, playbackClock) : (0, (long?)null);
                badges[id].Text = $"{count} exited";
                label = interval is { } gap ? $"Gap {gap / 1e6:0.######} s" : "Gap —";
            }
            else if (frame != null && timing != null && structure?.KeyOf(id) is { } key && doc.Find(id) is { } element)
                label = timing.Label(element, key, playbackClock);
            if (badge.Text != label) badge.Text = label;
        }
    }

    private void DrawBadges()
    {
        foreach (var badge in badges.Values) { badge.Text = ""; badge.Background = Brushes.Transparent; }
        if (frame == null || structure == null) return;
        // An element built as several engine elements, such as an Enter, shows them together.
        foreach (var parts in frame.Nodes.GroupBy(node => structure.ByKey(node.Key)?.Id ?? ""))
        {
            if (!badges.TryGetValue(parts.Key,out var label)) continue;
            if (doc.Find(parts.Key)?.Type == ElementTypes.Create) continue;
            var node = parts.Skip(1).Any() ? parts.First() with { Inside = parts.Sum(p => p.Inside),
                Queued = parts.Any(p => p.Queued != null) ? parts.Sum(p => p.Queued ?? 0) : null } : parts.First();
            label.Text = node.State != null ? $"{node.State} · {node.Inside} inside"
                : node.Staffed != null ? $"{node.Busy} busy / {node.Staffed} staffed"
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
                {
                    long clock = Math.Min(playbackClock, motion.EndMicroseconds);
                    if (layout.EdObjects is {} ed && !SystemParameters.ClientAreaAnimation &&
                        (source.Id == ed.WalkInSourceId || source.Id == ed.AmbulanceSourceId) && clock < due)
                        clock = entry.Microseconds;
                    center = route.At(entry.Microseconds, due, clock);
                }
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
                    if (layout.EdObjects is {} clinical)
                    {
                        if (source.Id == clinical.WalkInSourceId) AutomationProperties.SetItemStatus(sprite, "Walk-in patient");
                        if (source.Id == clinical.AmbulanceSourceId) AutomationProperties.SetItemStatus(sprite, "Ambulance patient");
                    }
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
