using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Draws the model and turns mouse and keyboard actions into Editor commands. PointerDown, PointerMove and PointerUp
/// hold all the mouse logic, so that tests can use them without a mouse.
public sealed partial class ModelCanvas : FrameworkElement
{
    public const double NodeHeight = 80;
    private const double PortRadius = 12, WireReach = 7, MinZoom = 0.2, MaxZoom = 2.5;
    private const double InletHalfSize = 5;
    private enum Gesture { None, Pan, SelectBlocks, Move, MoveGroup, MoveNote, Connect, Resize }

    private readonly Workspace workspace;
    private readonly SimulationView view;
    private Gesture gesture;
    private Point start, last;            // in the view
    private Vector grip;                  // from the element's corner to the mouse, in the model
    private Dictionary<string, (double X, double Y)>? groupOrigins;
    private string? groupGrip;
    private bool groupChanged;
    private bool moved;
    private Size resizeStart;
    private bool resized;
    private (string Id, int Exit) port;
    private (string Type, Point At)? dropping;
    private Vector offset = new(0, 0);

    public double Zoom { get; private set; } = 1;
    public event Action? ZoomChanged;

    public ModelCanvas(Workspace workspace, SimulationView view)
    {
        (this.workspace, this.view) = (workspace, view);
        (Focusable, AllowDrop, ClipToBounds) = (true, true, true);
        FocusVisualStyle = null; // drawn as part of the picture
        MouseLeftButtonDown += (_, e) => { Focus(); CaptureMouse(); PointerDown(e.GetPosition(this)); e.Handled = true; };
        MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { CaptureMouse(); PointerDown(e.GetPosition(this), MouseButton.Middle); e.Handled = true; } };
        MouseMove += (_, e) => PointerMove(e.GetPosition(this));
        MouseUp += (_, e) => { if (e.ChangedButton is MouseButton.Left or MouseButton.Middle) { PointerUp(e.GetPosition(this)); ReleaseMouseCapture(); } };
        LostMouseCapture += (_, _) => Cancel();
        MouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15, e.GetPosition(this));
            else { offset += Keyboard.Modifiers == ModifierKeys.Shift ? new Vector(e.Delta / 2.0, 0) : new(0, e.Delta / 2.0); InvalidateVisual(); }
            e.Handled = true;
        };
        DragOver += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            if (e.Data.GetData(DataFormats.StringFormat) is string type) ShowDrop(type, e.GetPosition(this));
        };
        DragLeave += (_, _) => { dropping = null; InvalidateVisual(); };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.StringFormat) is string type) DropTool(type, e.GetPosition(this)); };
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    private ModelDoc Doc => workspace.Doc;
    private bool Locked => workspace.State == RunState.Running;

    // ---------------------------------------------------------------- geometry, in model units of one pixel at 100%
    public static double WidthOf(Element e) => e.Layout.Width ?? (e.Type switch { ElementTypes.Create or ElementTypes.Dispose => 84, ElementTypes.Decide => 96, _ => 110 });
    private sealed record Caption(FormattedText Kind, FormattedText Name, FormattedText Summary, double Height);
    private static readonly ConditionalWeakTable<Element, Caption> captions = new();
    private static Caption Measure(Element e)
    {
        FormattedText Wrap(string value, int size, Brush color, FontFamily font, bool bold = false)
        {
            var text = Text(value, size, color, font, bold);
            text.MaxTextWidth = WidthOf(e) - 18;
            text.Trimming = TextTrimming.None;
            return text;
        }
        var kind = Wrap(e.Kind.Name, 12, Ui.Muted, Ui.Text);
        var name = Wrap(e.DisplayName, 16, Ui.Ink, Ui.Display, true);
        var summary = Wrap(Summary(e), 12, Ui.Ink, Ui.Text);
        double height = 10 + kind.Height + name.Height + summary.Height + (e.Type == ElementTypes.Station ? 22 : 4);
        return new(kind, name, summary, Math.Max(NodeHeight, Math.Ceiling(height)));
    }
    public static Rect BoxOf(Element e) => new(e.X, e.Y, WidthOf(e),
        e.Layout.AutoFit ? captions.GetValue(e, Measure).Height : e.Layout.Height ?? NodeHeight);
    public static Point PortOf(Element e, int exit)
    {
        var box = BoxOf(e);
        int exits = e.To.Length;
        // One or two exits keep their familiar places. More, as on an N-way Decide, are spread evenly.
        return new(box.Right, box.Top + box.Height * (exits < 2 ? .5 : exits == 2 ? exit == 0 ? .4 : .775 : (exit + 1.0) / (exits + 1)));
    }
    public static Point? InletOf(Element e)
    {
        if (!e.Kind.CanBeConnectedTo) return null;
        var box = BoxOf(e);
        return new(box.Left, box.Top + box.Height / 2);
    }
    private static Point InletEdge(Point inlet) => inlet - new Vector(InletHalfSize, 0);
    private static Rect Handle(Element e)
    {
        var box = BoxOf(e);
        return new(box.Right - 12, box.Bottom - 12, 12, 12);
    }
    private bool OnHandle(Point m) => !Locked && view.SelectedExit == null && Doc.Find(view.Selected) is { } e &&
        Handle(e).Contains(m) && ElementAt(m)?.Id == e.Id;
    private Point ToModel(Point p) => (Point)((p - new Point(0, 0) - offset) / Zoom);
    /// Where a point of the model is on the canvas now.
    public Point ToView(Point p) => (Point)((Vector)p * Zoom + offset);

    /// <param name="stub">How far it goes to the right before turning back.</param>
    private static Geometry Path(Point a, Point b, double stub, double? returnY = null)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(a, false, false);
            if (b.X >= a.X + 8)
            {
                double d = Math.Clamp((b.X - a.X) / 2, 14, 60);
                c.BezierTo(new(a.X + d, a.Y), new(b.X - d, b.Y), b, true, false);
            }
            else
            {
                // Going back: around the elements, between the rows or below them.
                double y = returnY ?? Math.Max(a.Y, b.Y) + NodeHeight + 10, r = 10, down = y > a.Y ? 1 : -1, on = b.Y > y ? 1 : -1;
                double x = a.X + stub + r;
                c.LineTo(new(x - r, a.Y), true, false);
                Corner(new(x, a.Y), new(x, a.Y + r * down));
                c.LineTo(new(x, y - r * down), true, false);
                Corner(new(x, y), new(x - r, y));
                c.LineTo(new(b.X - 8, y), true, false);
                Corner(new(b.X - 8 - r, y), new(b.X - 8 - r, y + r * on));
                c.LineTo(new(b.X - 8 - r, b.Y - r * on), true, false);
                Corner(new(b.X - 8 - r, b.Y), new(b.X - 8, b.Y));
                c.LineTo(b, true, false);
                void Corner(Point at, Point to) => c.QuadraticBezierTo(at, to, true, false);
            }
        }
        g.Freeze();
        return g;
    }
    private IEnumerable<(Element From, int Exit, Geometry Line, Point End)> Wires()
    {
        foreach (var e in Doc.Elements)
            for (int i = 0; i < e.To.Length; i++)
                if (Doc.Find(e.To[i]) is { } to)
                {
                    var source = BoxOf(e);
                    var target = BoxOf(to);
                    var end = InletOf(to) is { } inlet ? InletEdge(inlet) : new Point(target.Left - 3, target.Top + target.Height / 2);
                    double bottom = Math.Min(source.Bottom, target.Bottom), top = Math.Max(source.Top, target.Top);
                    double turn = top - bottom >= 24 ? (top + bottom) / 2 : Math.Max(source.Bottom, target.Bottom) + 24;
                    yield return (e, i, Path(PortOf(e, i) + new Vector(5, 0), end, StubOf(e), turn), end);
                }
    }
    private static double StubOf(Element e) => e.To.Length > 1 ? 18 : 4; // leaves space for the exit's name
    private Element? ElementAt(Point model) => Doc.Elements.FindLast(e => BoxOf(e).Contains(model));
    private Element? ConnectionTargetAt(Point model) => ElementAt(model) ?? Doc.Elements.FindLast(e =>
        InletOf(e) is { } inlet && (inlet - model).Length <= PortRadius);
    private (string Id, int Exit)? PortAt(Point model)
    {
        foreach (var e in Doc.Elements.Reverse())
            for (int i = 0; i < e.To.Length; i++)
                if ((PortOf(e, i) - model).Length <= PortRadius) return (e.Id, i);
        return null;
    }
    private (string Id, int Exit)? WireAt(Point model)
    {
        var pen = new Pen(Brushes.Black, 2 * WireReach);
        foreach (var w in Wires()) if (w.Line.StrokeContains(pen, model)) return (w.From.Id, w.Exit);
        return null;
    }

    // ---------------------------------------------------------------- mouse
    private void Begin(Gesture g, Point p) => (gesture, start, last, moved) = (g, p, p, false);

    public void PointerDown(Point p, MouseButton button = MouseButton.Left)
    {
        if (button == MouseButton.Middle) { Begin(Gesture.Pan, p); return; }
        var m = ToModel(p);
        if (placingNote && !Locked) { PlaceAt(m); return; }
        if (OnHandle(m))
        {
            resizeStart = BoxOf(Doc.Find(view.Selected)!).Size;
            resized = false;
            workspace.Editor.EndMerge();
            Begin(Gesture.Resize, p);
        }
        else if (!Locked && PortAt(m) is { } from) { port = from; Begin(Gesture.Connect, p); }
        else if (ElementAt(m) is { } e)
        {
            if (!Locked && view.IsInSelectedGroup(e.Id))
            {
                groupOrigins = Doc.Elements.Where(block => view.IsInSelectedGroup(block.Id)).ToDictionary(block => block.Id, block => (block.X, block.Y));
                groupGrip = e.Id;
                groupChanged = false;
                workspace.Editor.EndMerge();
                Begin(Gesture.MoveGroup, p);
                return;
            }
            view.Select(e.Id);
            grip = m - new Point(e.X, e.Y);
            if (!Locked) { workspace.Editor.EndMerge(); Begin(Gesture.Move, p); }
        }
        else if (WireAt(m) is { } wire) view.Select(wire.Id, wire.Exit);
        else if (NoteAt(m) is { } note)
        {
            view.SelectNote(note.Id);
            grip = m - new Point(note.X, note.Y);
            noteMoved = false;
            if (!Locked) Begin(Gesture.MoveNote, p);
        }
        else Begin(Gesture.SelectBlocks, p);
    }

    public void PointerMove(Point p)
    {
        if (gesture == Gesture.None)
        {
            var m = ToModel(p);
            Cursor = placingNote ? Cursors.Cross : OnHandle(m) ? Cursors.SizeNWSE : !Locked && PortAt(m) != null ? Cursors.Cross :
                ElementAt(m) != null || NoteAt(m) != null ? Cursors.SizeAll : WireAt(m) != null ? Cursors.Hand : Cursors.Arrow;
            return;
        }
        if (!moved && (p - start).Length < 4) return;
        moved = true;
        if (gesture == Gesture.Pan) offset += p - last;
        if (gesture == Gesture.Resize && Doc.Find(view.Selected) is { } element)
        {
            var delta = (p - start) / Zoom;
            var layout = new BlockLayout(false,
                Math.Clamp(Math.Round(resizeStart.Width + delta.X), BlockLayout.MinWidth, BlockLayout.MaxDimension),
                Math.Clamp(Math.Round(resizeStart.Height + delta.Y), BlockLayout.MinHeight, BlockLayout.MaxDimension));
            if (element.Layout != layout) { workspace.Editor.SetBlockLayout(element.Id, layout); resized = true; }
        }
        if (gesture == Gesture.Move && view.Selected is { } id) { var at = ToModel(p) - grip; workspace.Editor.Move(id, at.X, at.Y); }
        if (gesture == Gesture.MoveNote && Doc.FindNote(view.SelectedNote) is { } note)
        {
            var at = ToModel(p) - grip;
            noteMoved |= MoveNote(note, at);
        }
        if (gesture == Gesture.MoveGroup)
        {
            var delta = (p - start) / Zoom;
            groupChanged |= workspace.Editor.MoveGroup(groupOrigins!, delta.X, delta.Y);
        }
        last = p;
        InvalidateVisual();
    }

    public void PointerUp(Point p)
    {
        if ((gesture is Gesture.MoveGroup or Gesture.MoveNote or Gesture.Resize or Gesture.SelectBlocks) && p != last) PointerMove(p);
        var (was, dragged) = (gesture, moved);
        gesture = Gesture.None;
        if (was is Gesture.Move or Gesture.MoveGroup or Gesture.MoveNote or Gesture.Resize) workspace.Editor.EndMerge();
        if (was == Gesture.SelectBlocks)
        {
            var box = new Rect(ToModel(start), ToModel(p));
            view.SelectBlocks(dragged ? [.. Doc.Elements.Where(e => box.IntersectsWith(BoxOf(e))).Select(e => e.Id)] : []);
        }
        if (was == Gesture.MoveGroup)
        {
            if (!dragged) view.Select(groupGrip);
            groupOrigins = null;
            groupGrip = null;
        }
        if (was == Gesture.Connect)
        {
            if (!dragged) view.Select(port.Id, port.Exit);
            else if (ConnectionTargetAt(ToModel(p)) is { } to) view.Say(workspace.Editor.Connect(port.Id, port.Exit, to.Id));
            else view.Say("Let go on an inlet or block to connect to it.");
        }
        InvalidateVisual();
    }

    private void Cancel()
    {
        var (was, dragged) = (gesture, moved);
        gesture = Gesture.None;
        if (was == Gesture.Move && dragged || was == Gesture.Resize && resized || was == Gesture.MoveGroup && groupChanged ||
            was == Gesture.MoveNote && noteMoved)
            workspace.Editor.Undo();
        groupOrigins = null;
        groupGrip = null;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- dragging from the toolbox
    public void ShowDrop(string type, Point p)
    {
        dropping = Locked ? null : (type, p);
        InvalidateVisual();
    }
    public void DropTool(string type, Point p)
    {
        dropping = null;
        InvalidateVisual();
        if (Locked || !ElementTypes.All.Any(t => t.Key == type)) return;
        var m = ToModel(p);
        if (ElementTypes.Get(type).IsAttachment) { view.Attach(ElementAt(m)?.Id, type); return; }
        double x = m.X - 50, y = m.Y - NodeHeight / 2;
        view.Added(Editor.CanInsert(type) && ElementAt(m) == null && WireAt(m) is { } wire
            ? workspace.Editor.Insert(type, wire.Id, wire.Exit, x, y) : workspace.Editor.Add(type, x, y));
    }

    // ---------------------------------------------------------------- keyboard
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.Handled = KeyPressed(e.Key, Keyboard.Modifiers);
    }
    public bool KeyPressed(Key key, ModifierKeys modifiers)
    {
        var e = Doc.Find(view.Selected);
        var note = Doc.FindNote(view.SelectedNote);
        switch (key)
        {
            case Key.Escape when gesture != Gesture.None: Cancel(); return true;
            case Key.Escape when placingNote: StopPlacingNote(); return true;
            case Key.Enter when note != null && !Locked: view.Properties.FocusField("noteText"); return true;
            case Key.Delete: view.RemoveSelected(); return true;
            case Key.Tab:
                // Tab goes through the elements and notes, then on to the next control.
                int count = Doc.Elements.Count + Doc.Notes.Count;
                bool reverse = modifiers == ModifierKeys.Shift;
                int index = e != null ? Doc.Elements.IndexOf(e) : note != null ? Doc.Elements.Count + Doc.Notes.IndexOf(note) : reverse ? count : -1;
                int next = index + (reverse ? -1 : 1);
                if (next < 0 || next >= count) return false;
                if (next < Doc.Elements.Count) view.Select(Doc.Elements[next].Id);
                else
                {
                    var nextNote = Doc.Notes[next - Doc.Elements.Count];
                    view.SelectNote(nextNote.Id);
                    Reveal(NoteBox(nextNote));
                }
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when e != null && !Locked:
                workspace.Editor.Move(e.Id, e.X + (key == Key.Left ? -16 : key == Key.Right ? 16 : 0), e.Y + (key == Key.Up ? -16 : key == Key.Down ? 16 : 0));
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when note != null && !Locked:
                MoveNote(note, new(note.X + (key == Key.Left ? -16 : key == Key.Right ? 16 : 0), note.Y + (key == Key.Up ? -16 : key == Key.Down ? 16 : 0)));
                return true;
            default: return false;
        }
    }

    // ---------------------------------------------------------------- zoom
    public void ZoomBy(double factor, Point? around = null)
    {
        var p = around ?? new(ActualWidth / 2, ActualHeight / 2);
        var m = ToModel(p);
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        offset = (Vector)p - (Vector)m * Zoom;
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }
    /// Shows the whole model, at 100% at most.
    public void Fit(bool includeAllNotes = false)
    {
        (Zoom, offset) = (1, new(0, 0));
        var notes = includeAllNotes || Doc.Elements.Count == 0 ? Doc.Notes : Doc.Notes.Take(1);
        var bounds = Doc.Elements.Select(BoxOf).Concat(notes.Select(NoteBox)).ToArray();
        if (bounds.Length > 0 && ActualWidth > 0)
        {
            var all = bounds.Aggregate(Rect.Union);
            all = new(all.X - 24, all.Y - 36, all.Width + 48, all.Height + 110);
            Zoom = Math.Clamp(Math.Min(ActualWidth / all.Width, ActualHeight / all.Height), MinZoom, 1);
            offset = -(Vector)all.TopLeft * Zoom;
        }
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }
    /// Moves the view if the element is outside it.
    public void Reveal(string id)
    {
        if (Doc.Find(id) is { } e) Reveal(BoxOf(e));
    }
    private void Reveal(Rect bounds)
    {
        if (ActualWidth == 0) return;
        var box = new Rect(ToView(bounds.TopLeft), ToView(bounds.BottomRight));
        if (new Rect(RenderSize).Contains(box)) return;
        offset += new Vector(ActualWidth / 2, ActualHeight / 2) - ((Vector)box.TopLeft + (Vector)box.BottomRight) / 2;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- drawing
    private static readonly Pen WirePen = Pen(Ui.Wire, 2), SelectedWirePen = Pen(Ui.Action, 4), TemporaryPen = Pen(Ui.Action, 2, 2.5, 2), EdgePen = Pen(Ui.Control, 1),
        DashedPen = Pen(Ui.Control, 1, 4, 3), LimitPen = Pen(Ui.LimitEdge, 3), ErrorPen = Pen(Ui.Error, 3), SelectedPen = Pen(Ui.Action, 3), TargetPen = Pen(Ui.Action, 2), BarPen = Pen(Ui.Ink, 1), ChipPen = Pen(Ui.Line, 1);
    private static Pen Pen(Brush b, double width, params double[] dashes)
    {
        var p = new Pen(b, width) { DashStyle = dashes.Length == 0 ? DashStyles.Solid : new(dashes, 0) };
        p.Freeze();
        return p;
    }
    private static FormattedText Text(string text, double size, Brush color, FontFamily font, bool bold = false, double width = 0)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, color, 1);
        if (width > 0) (t.MaxTextWidth, t.MaxLineCount, t.Trimming) = (width, 1, TextTrimming.CharacterEllipsis);
        return t;
    }

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Ui.White, null, new(RenderSize));
        d.PushTransform(new MatrixTransform(Zoom, 0, 0, Zoom, offset.X, offset.Y));
        if (ActualWidth > 0) d.DrawRectangle(Ui.Dots, null, new(ToModel(new(0, 0)), ToModel(new(ActualWidth, ActualHeight))));
        DrawNotes(d);

        var words = workspace.ResultIsCurrent ? new Words(workspace.Finished!, workspace) : null;
        var unfinished = workspace.Problems.Select(p => p.Id).ToHashSet();
        var stuck = workspace.Failure?.Keys.Select(k => workspace.Structure.ByKey(k)?.Id).ToHashSet() ?? [];
        var limiting = words?.Result.Limiting.Select(k => workspace.Structure.ByKey(k)?.Id).ToHashSet() ?? [];
        var mouse = ToModel(last);
        bool connecting = gesture == Gesture.Connect && moved;
        var over = connecting ? ConnectionTargetAt(mouse) : dropping is { } t && ElementTypes.Get(t.Type).IsAttachment ? ElementAt(ToModel(t.At)) : null;
        var insertInto = dropping is { } n && Editor.CanInsert(n.Type) && ElementAt(ToModel(n.At)) == null ? WireAt(ToModel(n.At)) : null;

        foreach (var w in Wires())
        {
            bool marked = view.Selected == w.From.Id && view.SelectedExit == w.Exit || insertInto == (w.From.Id, w.Exit);
            d.DrawGeometry(null, marked ? SelectedWirePen : WirePen, w.Line);
            var tip = new StreamGeometry();
            using (var c = tip.Open()) { c.BeginFigure(w.End, true, true); c.PolyLineTo([w.End + new Vector(-9, -5), w.End + new Vector(-9, 5)], true, false); }
            d.DrawGeometry(marked ? Ui.Action : Ui.Wire, null, tip);
        }
        foreach (var e in Doc.Elements)
        {
            bool canTake = connecting && e.Id != port.Id && e.Kind.CanBeConnectedTo
                || dropping is { } drop && ElementTypes.Get(drop.Type).IsAttachment && e.Type == ElementTypes.Station;
            DrawElement(d, e, words, unfinished.Contains(e.Id), stuck.Contains(e.Id), limiting.Contains(e.Id), canTake, over == e, connecting);
        }
        if (connecting && Doc.Find(port.Id) is { } from)
        {
            var end = over != null && over.Id != from.Id && InletOf(over) is { } inlet ? InletEdge(inlet) : mouse;
            d.DrawGeometry(null, TemporaryPen, Path(PortOf(from, port.Exit), end, StubOf(from)));
        }
        if (dropping is { } ghost && !ElementTypes.Get(ghost.Type).IsAttachment)
        {
            var at = ToModel(ghost.At);
            d.PushOpacity(0.8);
            d.DrawRoundedRectangle(Ui.ActionSoft, TargetPen, new(at.X - 50, at.Y - NodeHeight / 2, 110, NodeHeight), 4, 4);
            d.DrawText(Text(ElementTypes.Get(ghost.Type).Name, 16, Ui.Ink, Ui.Display, true), new(at.X - 42, at.Y - 12));
            d.Pop();
        }
        d.Pop();
        if (gesture == Gesture.SelectBlocks && moved)
        {
            var selection = new Rect(start, last);
            d.PushOpacity(.35);
            d.DrawRectangle(Ui.ActionSoft, null, selection);
            d.Pop();
            d.DrawRectangle(null, TemporaryPen, selection);
        }
        if (IsKeyboardFocused) d.DrawRectangle(null, SelectedPen, new Rect(1.5, 1.5, Math.Max(0, ActualWidth - 3), Math.Max(0, ActualHeight - 3)));
    }

    /// The main value, in words.
    private static string Summary(Element e)
    {
        string Show(string key, string after) => e[key].Number is { } n ? $"{Value.ShowNumber(n, CultureInfo.CurrentCulture)} {after}" : "";
        return e.Type switch
        {
            ElementTypes.Create => e.Choice("arrivals") switch
            {
                ElementTypes.Always => CreateArrivals.Unlimited(e) ? "Unlimited" : $"{e.Choice(CreateArrivals.Max).Trim()} parts",
                CreateArrivals.Schedule => "By schedule",
                CreateArrivals.Formula => e["interval"].Show(CultureInfo.CurrentCulture) is { Length: > 0 and <= 16 } formula ? formula : "Formula",
                _ => Show("interval", e["interval"].Unit)
            },
            ElementTypes.Process => Show("work", e["work"].Unit + ProcessActions.Of(e) switch
            {
                ProcessActions.Delay => ", no resource",
                ProcessActions.SeizeDelay => ", keeps resource",
                ProcessActions.DelayRelease => ", gives back",
                _ => " per part"
            }),
            ElementTypes.Decide when e.Choice("decideMode") == "formula" => "Condition",
            ElementTypes.Decide when e.Choice("decideMode") == "ncondition" => $"{e.To.Length - 1} conditions",
            ElementTypes.Decide when e.Choice("decideMode") == "nchance" => $"{e.To.Length} ways",
            ElementTypes.Decide => Show("yes", "% Yes").Replace(" %", "%"),
            ElementTypes.Seize or ElementTypes.TrySeize or ElementTypes.Release => Show("units", "units"),
            ElementTypes.Dispose => e.Choice("countAs") switch { ElementTypes.Output => "Output", ElementTypes.Scrap => "Scrap", _ => "Not counted" },
            ElementTypes.Resource when !e["staffingSchedule"].IsBlank => "Daily shifts",
            ElementTypes.Resource => Show("count", "shared"),
            ElementTypes.Station => Show("cycle", e["cycle"].Unit + " per part"),
            ElementTypes.Travel => RouteBlock.Describe(e, CultureInfo.CurrentCulture),
            ElementTypes.Batch => Show("batchSize", e.Choice("batchType") == "permanent" ? "per batch, permanent" : "per batch"),
            ElementTypes.Separate => e.Choice("separateType") == "split" ? "Split batches" : e["copies"].IsBlank ? "1 copy" : "Copies",
            _ when AdvancedBlocks.Uses(e) => AdvancedBlocks.Summary(e),
            _ when TransferBlocks.Uses(e) => TransferBlocks.Summary(e),
            _ when TransporterBlocks.Uses(e) => TransporterBlocks.Summary(e),
            _ when ConveyorBlocks.Uses(e) => ConveyorBlocks.Summary(e),
            _ when EnterLeaveBlocks.Uses(e) => EnterLeaveBlocks.Summary(e),
            _ when VariableBlocks.Uses(e) => VariableBlocks.Summary(e),
            ElementTypes.Statistic => StatisticBlock.Summary(e),
            ElementTypes.Failure => FailureBlock.Summary(e),
            ElementTypes.StateSet => StateSetBlock.Summary(e),
            ElementTypes.Set => SetBlock.Summary(e),
            ElementTypes.ReadWrite => ReadWriteBlock.Summary(e),
            ElementTypes.Record => e.Choice("recordType") switch { "count" => "Count", "interval" => "Time interval", "between" => "Time between", _ => "Expression" },
            _ => Show("holds", "parts")
        };
    }

    private void DrawElement(DrawingContext d, Element e, Words? words, bool unfinished, bool stuck, bool limiting, bool canTake, bool over, bool connecting)
    {
        var box = BoxOf(e);
        double corner = e.Type is ElementTypes.Create or ElementTypes.Dispose ? 16 : 4;
        if (view.IsBlockSelected(e.Id)) d.DrawRoundedRectangle(null, SelectedPen, Rect.Inflate(box, 3, 3), corner + 3, corner + 3);
        if (canTake) d.DrawRoundedRectangle(null, over ? SelectedPen : TargetPen, Rect.Inflate(box, 5, 5), corner + 5, corner + 5);
        var fill = stuck ? Ui.ErrorSoft : limiting ? Ui.LimitSoft : canTake && over ? Ui.ActionSoft : e.Kind.IsShared ? Ui.Panel : Ui.White;
        var pen = stuck ? ErrorPen : limiting ? LimitPen : e.Type == ElementTypes.Buffer ? DashedPen : EdgePen;
        d.DrawRoundedRectangle(fill, pen, box, corner, corner);
        if (e.Kind.IsShared) d.DrawRoundedRectangle(null, EdgePen, Rect.Inflate(box, -3, -3), 2, 2);

        double x = box.X + 9, width = box.Width - 16;
        var caption = captions.GetValue(e, Measure);
        double textY = box.Y + 5;
        double reserved = e.Type == ElementTypes.Station ? 22 : 4;
        d.PushClip(new RectangleGeometry(new Rect(x, textY, box.Width - 18, box.Height - reserved - 5)));
        d.DrawText(caption.Kind, new(x, textY));
        textY += caption.Kind.Height + 1;
        d.DrawText(caption.Name, new(x, textY));
        d.DrawText(caption.Summary, new(x, textY + caption.Name.Height + 2));
        d.Pop();

        if (words != null && e.Type == ElementTypes.Station && words.Result.Stations.FirstOrDefault(s => s.Key == workspace.Structure.KeyOf(e.Id)) is { } time)
        {
            var bar = new Rect(x, box.Bottom - 18, width, 11);
            double left = bar.X;
            foreach (var (share, kind) in new[] { time.Working, time.Down, time.Changeover, time.Waiting, time.Blocked }.Zip(Ui.TimeKinds))
            {
                d.DrawRectangle(kind.Fill, null, new(left, bar.Y, share * bar.Width, bar.Height));
                left += share * bar.Width;
            }
            d.DrawRectangle(null, BarPen, bar);
        }

        if (InletOf(e) is { } inlet)
        {
            bool active = connecting && canTake && over;
            d.DrawRectangle(active ? Ui.ActionSoft : Ui.White, active ? TargetPen : WirePen,
                new(inlet.X - InletHalfSize, inlet.Y - InletHalfSize, 2 * InletHalfSize, 2 * InletHalfSize));
        }

        for (int i = 0; i < e.To.Length; i++)
        {
            var p = PortOf(e, i);
            d.DrawEllipse(e.To[i] != null ? Ui.Wire : Ui.White, WirePen, p, 5, 5);
            string label = e.ExitLabels.ElementAtOrDefault(i) ?? "";
            if (label != "") d.DrawText(Text(label, 12, Ui.Ink, Ui.Text), new(p.X + 8, e.To.Length > 2 ? p.Y - 8 : i == 0 ? p.Y - 20 : p.Y + 4));
        }

        string? flag = stuck ? "! Stuck" : unfinished ? "! To finish" : limiting ? words!.Result.IsClear ? "Limits output" : "May limit output" : null;
        if (!Locked && view.Selected == e.Id && view.SelectedExit == null)
        {
            var handle = Handle(e);
            d.DrawRectangle(Ui.White, EdgePen, Rect.Inflate(handle, -1, -1));
            d.DrawLine(SelectedWirePen, handle.BottomLeft + new Vector(3, -3), handle.TopRight + new Vector(-3, 3));
        }
        if (flag != null)
        {
            var text = Text(flag, 12, stuck || unfinished ? Ui.White : Ui.Ink, Ui.Text, true);
            d.DrawRoundedRectangle(stuck ? Ui.Error : unfinished ? Ui.Ink : Ui.Limit, null, new(box.X, box.Y - 25, text.Width + 14, 19), 3, 3);
            d.DrawText(text, new(box.X + 7, box.Y - 24));
        }
        double y = box.Bottom + 5;
        foreach (string chip in new[] { e.Breakdowns ? "Breakdowns" : "", e.Changeovers ? "Changeovers" : "" }.Where(c => c != ""))
        {
            var text = Text(chip, 12, Ui.Ink, Ui.Text);
            d.DrawRectangle(Ui.Panel, ChipPen, new(box.X + 8, y, text.Width + 14, 18));
            d.DrawRectangle(Ui.Control, null, new(box.X + 8, y, 3, 18));
            d.DrawText(text, new(box.X + 16, y + 1));
            y += 21;
        }
    }
}
