using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LineSimulator.Engine;
using LineSimulator.Model;
using Microsoft.Win32;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AnimationWorkspace.Tests")]

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace : UserControl, IDisposable
{
    private sealed record Choice(string Id,string Name) { public override string ToString() => Name; }
    private readonly Workspace workspace;
    private readonly AnimationCanvas canvas = new();
    private readonly ComboBox objects = new() { Width = 185 }, symbols = new() { Width = 105 }, speed = new() { Width = 68 };
    private readonly TextBox x = new() { Width = 42, Text = "50" }, y = new() { Width = 42, Text = "50" };
    private readonly TextBox label = new() { Width = 110 };
    private readonly TextBlock status = Ui.Say(""), clock = Ui.Say("",13,bold:true);
    private readonly Slider seek = new() { Width = 140,Minimum = 0,Maximum = 0,SmallChange = .1,LargeChange = 1,IsMoveToPointEnabled = true };
    private readonly WrapPanel editing = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private readonly Stopwatch elapsed = new();
    private readonly List<AnimationPoint> points = [];
    private readonly Button play, step, pause;
    private ModelDoc? observed;
    private AnimationLayout scene = new();
    private AnimationTrace? trace;
    private Structure? structure;
    private CancellationTokenSource? capture;
    private string? selected;
    private int index;
    private long startAt, playhead;
    private bool drawing, rebuild, readonlyLayout, disposed;

    internal AnimationWorkspace(Workspace workspace,Action<AnimationMode,Dock?> host,Action<Thumb,DragCompletedEventArgs> drop)
    {
        this.workspace = workspace;
        Background = Ui.Panel;
        var grip = new Thumb { Width = 22,Height = 24,Cursor = Cursors.SizeAll, ToolTip = "Drag Animation to an edge to dock, or outside to detach." };
        AutomationProperties.SetName(grip,"Drag animation workspace");
        grip.DragCompleted += (_,e) => drop(grip,e);
        var head = new WrapPanel { Background = Ui.Ink };
        var heading = Ui.Heading("Animation",17);
        heading.Foreground = Ui.White;
        head.Children.Add(grip);
        head.Children.Add(heading.With(new(7,4,8,3)));
        var views = new ComboBox { Width = 125, Margin = new(2), ItemsSource = new[] { "Workspace view","Animation only","Split right","Split left","Split below","Split above","Detach","Close animation" }, SelectedIndex = 0 };
        NameControl(views,"Animation workspace view");
        views.SelectionChanged += (_,_) =>
        {
            int i = views.SelectedIndex;
            if (i < 1) return;
            views.SelectedIndex = 0;
            if (i == 1) host(AnimationMode.Full,null);
            else if (i == 6) host(AnimationMode.Detached,null);
            else if (i == 7) host(AnimationMode.Simulation,null);
            else host(AnimationMode.Split,new[]{Dock.Right,Dock.Left,Dock.Bottom,Dock.Top}[i-2]);
        };
        head.Children.Add(views);
        InstallAreaZoom(head);

        NameControl(objects,"Animation objects and unplaced elements");
        objects.SelectionChanged += (_,_) =>
        {
            if (!rebuild && objects.SelectedItem is Choice c) Select(c.Id);
        };
        NameControl(symbols,"Artwork symbol");
        symbols.ItemsSource = new[] {"Station","Buffer","Part","Conveyor","Operator","Forklift"};
        symbols.SelectedIndex = 0;
        NameControl(x,"Horizontal position percent");
        NameControl(y,"Vertical position percent");
        NameControl(label,"Artwork label");
        Add(editing,Ui.Say("Object"),objects,Ui.Say("X %"),x,Ui.Say("Y %"),y,Button("Place / move",Place),Button("Toggle compact anchor",ToggleAnchor),
            Ui.Say("Symbol"),symbols,Ui.Say("Label"),label,Button("Add artwork",AddArtwork),Button("Add image…",() => ImportImage(false)),
            Button("Remove reference",() => Save(scene with { FloorPlan = null })),
            Button("Draw path",() => { CancelFloorTool(); drawing = true; points.Clear(); status.Text = "Click path vertices, or enter X and Y and choose Add point."; Render(); }),
            Button("Add point",() => { if (drawing && Coordinates() is {} p) AddPoint(p); }),
            Button("Finish path",FinishPath),Button("Cancel path",CancelPath),Button("Remove",Remove));

        play = Button("Play",() => _ = Start(true));
        step = Button("Step",() => _ = Start(false));
        pause = Button("Pause",Pause);
        NameControl(speed,"Playback speed");
        speed.ItemsSource = new[] { "1×","10×","60×","600×" }; speed.SelectedIndex = 0;
        speed.SelectionChanged += (_,_) => { if (timer.IsEnabled && trace != null) BeginClock(); };
        NameControl(seek,"Playback time (seconds)");
        seek.ValueChanged += (_,_) =>
        {
            if (rebuild || trace == null) return;
            long target = (long)Math.Round(seek.Value * 1e6);
            Pause(); DisplayTime(target);
        };
        var transport = new WrapPanel();
        Add(transport,play,pause,step,speed,seek,clock);
        var bottom = new StackPanel();
        bottom.Children.Add(BuildMotionTools());
        bottom.Children.Add(BuildLayoutStudyTools());
        bottom.Children.Add(BuildAlternativesTools());
        bottom.Children.Add(BuildInspectionChart());
        bottom.Children.Add(new Expander { Header = "Layout tools", IsExpanded = true, Content = new ScrollViewer
            { Content = editing, MaxHeight = 155, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } });
        bottom.Children.Add(transport);
        bottom.Children.Add(status.With(new(4,2,4,4)));
        var frame = new DockPanel();
        DockPanel.SetDock(head,Dock.Top); frame.Children.Add(head);
        DockPanel.SetDock(bottom,Dock.Bottom); frame.Children.Add(bottom);
        var floorEditor = BuildFloorEditor();
        DockPanel.SetDock(floorEditor,Dock.Top); frame.Children.Add(floorEditor);
        InstallToolbox(frame);
        var viewport = new Grid { ClipToBounds = true };
        viewport.Children.Add(canvas);
        frame.Children.Add(viewport); Content = frame;

        canvas.Pick += p => { SetPosition(p); if (drawing) AddPoint(p); };
        canvas.MoveItem += (id,p) => { Select(id); SetPosition(p); Place(); };
        canvas.MoveItems += positions => Save(scene with { Items = [.. scene.Items.Select(item =>
            positions.TryGetValue(item.Id, out var at) ? item with { Position = at } : item)] });
        canvas.GroupSelectionChanged += count =>
        {
            selected = null;
            rebuild = true;
            objects.SelectedIndex = -1;
            rebuild = false;
            status.Text = count > 1 ? $"{count} objects selected. Drag a selected object to move them together." : "";
        };
        canvas.SelectItem += Select;
        canvas.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (!canvas.CancelObjectGesture())
                {
                    canvas.ClearGroup();
                    CancelPath();
                }
                e.Handled = true;
                return;
            }
            if (!editing.IsEnabled) return;
            if (canvas.HasGroupSelection) return;
            if (e.Key == Key.Delete) { Remove(); e.Handled = true; }
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && Coordinates() is {} p)
            {
                SetPosition(new(Math.Clamp(p.X + (e.Key == Key.Right ? 1 : e.Key == Key.Left ? -1 : 0),0,100),
                    Math.Clamp(p.Y + (e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0),0,100)));
                Place(); e.Handled = true;
            }
        };
        timer.Tick += (_,_) => Tick();
        workspace.Changed += Refresh;
        Refresh();
    }

    private static Button Button(string text,Action action) => Ui.Button(text,action);
    private static void NameControl(DependencyObject control,string name) => AutomationProperties.SetName(control,name);
    private static void Add(Panel panel,params FrameworkElement[] children)
    {
        foreach (var child in children) { child.Margin = new(3,2,3,2); child.VerticalAlignment = VerticalAlignment.Center; panel.Children.Add(child); }
    }
    private static string NewId() => Guid.NewGuid().ToString("N");

    private void Refresh()
    {
        var doc = workspace.Doc;
        bool modelChanged = observed == null || observed.Elements != doc.Elements || observed.Settings != doc.Settings || observed.Seed != doc.Seed;
        bool sceneChanged = observed == null || observed.Animation != doc.Animation;
        observed = doc;
        if (modelChanged)
        {
            ResetTrace();
            canvas.ClearGroup();
            ClearFloorTool();
            drawing = false; points.Clear();
            status.Text = doc.Elements.Count == 0 ? "Add artwork here. Add model elements in Simulation to animate parts." :
                workspace.Problems.Count > 0 ? "Finish the model in Simulation to enable playback." : "Place model elements, then play repeat 1.";
        }
        if (sceneChanged)
        {
            var previousChart = scene.InspectionChart;
            try { scene = AnimationLayout.Read(doc.Animation); readonlyLayout = false; }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
            { scene = new(); readonlyLayout = true; status.Text = ex.Message; }
            if (!modelChanged && previousChart != scene.InspectionChart) ResetTrace();
        }
        RefreshStudyContext();
        if (modelChanged || sceneChanged)
        {
            var choices = doc.Elements.Select(e => new Choice(e.Id,e.DisplayName +
                (scene.Items.Any(i => i.ElementId == e.Id) ? "" : " (not placed)")))
                .Concat(scene.Items.Where(i => i.ElementId == null).Select(i => new Choice(i.Id,i.Label)))
                .Concat(scene.Paths.Select(p => new Choice(p.Id,p.Label + " (path)"))).ToArray();
            rebuild = true;
            objects.ItemsSource = choices;
            objects.SelectedItem = choices.FirstOrDefault(c => c.Id == selected) ?? choices.FirstOrDefault();
            selected = (objects.SelectedItem as Choice)?.Id;
            rebuild = false;
            RefreshMotionTools();
            RefreshFloorControls();
            RefreshInspectionChart();
            Render();
            RefreshAreaZoom();
        }
        RefreshEditingAvailability();
        RefreshToolbox(modelChanged || sceneChanged,modelChanged);
        bool canPlay = doc.Elements.Count != 0 && workspace.Problems.Count == 0;
        play.IsEnabled = step.IsEnabled = canPlay && capture == null;
        pause.IsEnabled = timer.IsEnabled || capture != null;
    }

    private void Select(string id)
    {
        canvas.ClearGroup();
        selected = id;
        rebuild = true;
        objects.SelectedItem = objects.Items.Cast<Choice>().FirstOrDefault(c => c.Id == id);
        rebuild = false;
        if (workspace.Doc.Find(id)?.Type == ElementTypes.Create) PickChoice(pictureSource,id);
        if (scene.Paths.Any(p => p.Id == id)) PickChoice(pathChoice,id);
        if (scene.Items.FirstOrDefault(i => i.Id == id) is {} item)
        {
            SetPosition(item.Position);
            symbols.SelectedItem = item.Symbol;
        }
        Render();
    }

    private void Render()
    {
        canvas.DrawingPath = drawing;
        canvas.CanSelectGroup = canvas.CanMove && !drawing && floorTool == null && toolbox.Active == null;
        canvas.SetPlanEditing(floorDraftAspect,floorSelected);
        try
        {
            canvas.SetScene(scene,workspace.Doc,selected,points);
            canvas.DrawFloorDraft(floorFirst, floorPointer, floorTool == FloorTool.Area);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or NotSupportedException or FileFormatException or ArgumentException)
        {
            readonlyLayout = true;
            canvas.SetScene(new(),workspace.Doc,null,[]);
            status.Text = "Cannot display embedded artwork. " + ex.Message;
        }
    }

    private AnimationPoint? Coordinates()
    {
        bool Read(string s,out double n) => double.TryParse(s,NumberStyles.Float,CultureInfo.CurrentCulture,out n) && n is >=0 and <=100;
        if (Read(x.Text,out double px) && Read(y.Text,out double py)) return new(px,py);
        status.Text = "Enter X and Y from 0 to 100 percent."; return null;
    }
    private void SetPosition(AnimationPoint p) { x.Text = p.X.ToString("0.##"); y.Text = p.Y.ToString("0.##"); }
    private void Save(AnimationLayout next)
    {
        if (editing.IsEnabled && !workspace.Editor.Locked && !readonlyLayout) workspace.Editor.SetAnimation(next.Write(workspace.Doc.Animation));
    }
    private void Place()
    {
        if (selected == null || Coordinates() is not {} p) return;
        var item = scene.Items.FirstOrDefault(i => i.Id == selected);
        if (item != null) { Save(scene.Put(item with { Position = p })); return; }
        if (workspace.Doc.Find(selected) is not {} e) return;
        string symbol = e.Type switch { ElementTypes.Buffer => "Buffer",ElementTypes.Resource => "Operator",
            ElementTypes.Create or ElementTypes.Dispose => "Part", _ => "Station" };
        Save(scene.Put(new(e.Id,e.DisplayName,symbol,p,e.Id)));
    }
    private void AddArtwork()
    {
        if (Coordinates() is not {} p) return;
        string symbol = symbols.SelectedItem as string ?? "Part";
        selected = NewId();
        Save(scene.Put(new(selected,label.Text.Trim() is {Length:>0} name ? name : symbol,symbol,p)));
    }
    private void ToggleAnchor()
    {
        if (scene.Items.FirstOrDefault(i => i.Id == selected && i.ElementId != null) is not {} item)
        { status.Text = "Place a model element before toggling its compact anchor."; return; }
        var position = canvas.AnchorTogglePosition(item);
        Save(scene.Put(item with { Position = position, AnchorOnly = !item.AnchorOnly }));
        SetPosition(position);
        status.Text = item.AnchorOnly ? "Full object card shown." : "Compact anchor shown at its path coordinate.";
    }

    private void ImportImage(bool floor)
    {
        var dialog = new OpenFileDialog { Filter = "Floor plans and artwork (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        ImportImageFile(dialog.FileName,floor);
    }

    internal void ImportImageFile(string fileName,bool floor)
    {
        try
        {
            string data = AnimationLayout.Embed(fileName);
            if (floor)
            {
                var image = AnimationLayout.Decode(data);
                double aspect = image.PixelWidth/(double)image.PixelHeight;
                CancelFloorTool();
                Save(scene with { FloorPlan = data, PlanAspectRatio = aspect,
                    PlanWidthMeters = scene.PlanAspectRatio is {} prior && Math.Abs(prior-aspect) < .001 ? scene.PlanWidthMeters : null });
                if (scene.FloorPlan == data) status.Text = "Floor plan reference embedded. Calibrate scale or start drawing.";
            }
            else if (Coordinates() is {} p)
            {
                selected = NewId();
                Save(scene.Put(new(selected,Path.GetFileNameWithoutExtension(fileName),"Part",p,Image:data)));
                status.Text = $"{Path.GetFileNameWithoutExtension(fileName)} embedded on the floor plan.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or FormatException)
        { status.Text = "Cannot open artwork. " + ex.Message; }
    }
    private void Remove()
    {
        if (canvas.HasGroupSelection) return;
        Save(scene with { Items = [.. scene.Items.Where(i => i.Id != selected)],Paths = [.. scene.Paths.Where(i => i.Id != selected)] });
    }
    private void AddPoint(AnimationPoint p) { points.Add(p); status.Text = $"Path has {points.Count} vertices."; Render(); }
    private void FinishPath()
    {
        if (!drawing) return;
        if (points.Distinct().Count() < 2) { status.Text = "Add two different vertices to finish a path."; return; }
        selected = NewId();
        var path = new AnimationPath(selected,label.Text.Trim() is { Length:>0 } n ? n : $"Path {scene.Paths.Length+1}",[..points]);
        drawing = false; points.Clear(); Save(scene with { Paths = [..scene.Paths,path] });
        PickChoice(pathChoice,path.Id);
        motionTools.IsExpanded = true;
        status.Text = "Path saved. Choose its Route block and select Bind path.";
    }
    private void CancelPath() { drawing = false; points.Clear(); Render(); status.Text = ""; }

    internal void Watch()
    {
        if (capture != null) return;
        if (workspace.Doc.Elements.Count == 0 || workspace.Problems.Count != 0)
        { status.Text = "Finish the model in Simulation before watching repeat 1."; return; }
        Pause();
        if (trace is {Frames.Length: > 0}) DisplayTime(0);
        _ = Start(true);
    }
    private async Task Start(bool autoplay)
    {
        Pause();
        if (trace == null)
        {
            var request = new CancellationTokenSource();
            capture = request; play.IsEnabled = step.IsEnabled = false; pause.IsEnabled = true;
            RefreshEditingAvailability();
            status.Text = "Recording repeat 1…";
            var doc = workspace.Doc;
            string directory = workspace.CsvDirectory;
            try
            {
                var inspection = AvailableInspectionChart();
                var recording = inspection == null && workspace.ResultIsCurrent ? workspace.Finished?.Result.AnimationTrace : null;
                recording ??= await Task.Run(() => AnimationPreview.Capture(doc,request.Token,directory,inspection));
                if (request.IsCancellationRequested || disposed) return;
                trace = recording;
                structure = new Structure(doc);
                canvas.SetPlayback(trace,structure);
                index = 0;
                if (trace.Frames.Length == 0) { status.Text = "The model exceeds the preview frame limit."; return; }
                seek.Maximum = EndTime / 1e6;
                DisplayTime(0);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { status.Text = "Preview stopped. " + ex.GetBaseException().Message; return; }
            finally
            {
                if (capture == request) capture = null;
                request.Dispose();
                if (!disposed) Refresh();
            }
        }
        if (trace.Frames.Length == 0) return;
        if (!autoplay) { DisplayTime(index+1 < trace.Frames.Length ? trace.Frames[index+1].Microseconds : EndTime); return; }
        if (playhead == EndTime) DisplayTime(0);
        BeginClock();
        timer.Start(); pause.IsEnabled = true;
        RefreshEditingAvailability();
    }
    private long EndTime => trace!.PlaybackEndMicroseconds ?? trace.Frames[^1].Microseconds;
    private void BeginClock() { startAt = playhead; elapsed.Restart(); }
    private void Tick()
    {
        if (trace == null) { Pause(); return; }
        int factor = speed.SelectedIndex switch { 0 => 1,1 => 10,3 => 600,_ => 60 };
        DisplayTime((long)Math.Min(EndTime,startAt + elapsed.Elapsed.TotalSeconds * factor * 1e6));
        if (playhead == EndTime) Pause();
    }
    private void DisplayTime(long time)
    {
        if (trace == null || trace.Frames.Length == 0) return;
        playhead = Math.Clamp(time,0,EndTime);
        while (index > 0 && trace.Frames[index].Microseconds > playhead) index--;
        while (index+1 < trace.Frames.Length && trace.Frames[index+1].Microseconds <= playhead) index++;
        var frame = trace.Frames[index];
        canvas.ShowFrame(frame,structure,playhead);
        DrawInspectionChart();
        rebuild = true; seek.Value = playhead / 1e6; rebuild = false;
        clock.Text = $"Repeat 1 · {playhead/1e6:0.######} s";
        status.Text = $"{frame.Created} created · {frame.Disposed} departed · frame {index+1} of {trace.Frames.Length}" +
            (trace.Truncated ? " · preview limit reached" : " · recorded playback");
    }
    private void Pause()
    {
        timer.Stop(); elapsed.Stop();
        capture?.Cancel();
        pause.IsEnabled = false;
        RefreshEditingAvailability();
    }

    private void RefreshEditingAvailability()
    {
        bool enabled = !workspace.Editor.Locked && !readonlyLayout && !timer.IsEnabled && capture == null;
        if (!enabled && floorTool != null) CancelFloorTool();
        editing.IsEnabled = motionTools.IsEnabled = floorTools.IsEnabled = floorInspector.IsEnabled = toolbox.IsEnabled = enabled;
        inspectionControls.IsEnabled = enabled;
        canvas.CanMove = enabled;
        canvas.CanSelectGroup = enabled && !drawing && floorTool == null && toolbox.Active == null;
        if (!enabled) canvas.CancelObjectGesture();
    }
    private void ResetTrace()
    {
        Pause(); trace = null; structure = null; clock.Text = ""; seek.Value = 0; seek.Maximum = 0;
        playhead = 0; index = 0; canvas.SetPlayback(null,null); canvas.ShowFrame(null,null);
        DrawInspectionChart();
    }
    public void Dispose()
    {
        studySearch?.Cancel();
        disposed = true; Pause(); workspace.Changed -= Refresh;
    }
}
