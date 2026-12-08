using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Build, check, run and read results. Self-contained: it needs only a workspace, and any window can host it.
public sealed partial class SimulationView : UserControl
{
    private readonly Workspace workspace;
    private readonly PropertiesPanel properties;
    private readonly Border answer = new() { Padding = new(14, 9, 14, 9), MinHeight = 116, BorderBrush = Ui.Line, BorderThickness = new(0, 0, 0, 1) };
    private readonly ScrollViewer details = new() { Background = Ui.White, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TabControl tabs = new() { BorderThickness = new(0, 1, 0, 0), Padding = new(0), Background = Ui.White };
    private readonly TabItem resourcesTab, detailsTab, definitionsTab;
    private readonly DefinitionsPanel definitions;
    private readonly ShiftSetsPanel shiftSets;
    private readonly SpreadsheetPanel spreadsheet;
    private readonly Button undo, redo, remove, settings, run, addNote;
    private readonly StackPanel toolbox = new() { Margin = new(6) };
    private readonly HashSet<string> selectedBlocks = [];
    private readonly TextBlock elements = Ui.Say("", 12), state = Ui.Say("", 12), setup = Ui.Say("", 12), zoom = Ui.Say("100%"), said = Ui.Say("", 14, Ui.White);
    private readonly Border saidBox, start, legend;
    private (RunState, FinishedRun?, bool) lastShown;

    public ModelCanvas Canvas { get; }
    public PropertiesPanel Properties => properties;
    /// An element Id, Editor.SettingsId or null.
    public string? Selected { get; private set; }
    /// Set when one of the selected element's connections is selected.
    public int? SelectedExit { get; private set; }
    internal string? SelectedNote { get; private set; }
    public event Action? SelectionChanged;
    public event Action? AnimationRequested;
    public event Action? WatchRequested;

    public SimulationView(Workspace workspace) : this(workspace, null) { }

    internal SimulationView(Workspace workspace, Panel? toolbarHost)
    {
        this.workspace = workspace;
        Canvas = new(workspace, this);
        properties = new(workspace, this);

        undo = Ui.Button("Undo", workspace.Editor.Undo);
        redo = Ui.Button("Redo", workspace.Editor.Redo);
        remove = Ui.Button("Remove", RemoveSelected);
        addNote = Ui.Button("Add note", () =>
        {
            tabs.SelectedIndex = 0;
            Canvas.PlaceNote();
        });
        settings = Ui.Button("Run settings", ShowSettings);
        run = Ui.Button("Run simulation", RunOrStop, "MainButton");
        var modelActions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new[] { undo, redo, remove, addNote }) modelActions.Children.Add(b.With(new(0, 0, 8, 0)));
        modelActions.Children.Add(Ui.Button("Animation", () => AnimationRequested?.Invoke()));
        var watch = Ui.Button("Run & watch", () => WatchRequested?.Invoke());
        watch.ToolTip = "Start a bounded playback of repeat 1. Run simulation calculates all results independently.";
        modelActions.Children.Add(watch);
        var runActions = Ui.Row(settings.With(new(8, 0, 0, 0)), run.With(new(8, 0, 0, 0)));
        runActions.VerticalAlignment = VerticalAlignment.Center;
        var tools = new Grid { Margin = new(12, 7, 12, 7) };
        tools.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(runActions, 1);
        tools.Children.Add(modelActions);
        tools.Children.Add(runActions);

        BuildToolbox();

        saidBox = new() { Background = Ui.Ink, CornerRadius = new(4), Padding = new(12, 5, 12, 6), Margin = new(10), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = said, IsHitTestVisible = false };
        start = new()
        {
            BorderBrush = Ui.Control, BorderThickness = new(2), CornerRadius = new(6), Background = Ui.White, Padding = new(28, 22, 28, 24), MaxWidth = 430, Margin = new(24, 60, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Child = Ui.Stack(Ui.Heading("Empty model", 18), Ui.Say("Drag Create here to start. You can also select an element in the toolbox and press Enter. Open File → Samples for working examples and their guides."))
        };
        legend = new() { Background = Ui.White, Padding = new(6, 2, 6, 3), Margin = new(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Child = Ui.Row([.. Ui.TimeKinds.Select(k => Key(k, 12))]) };
        var model = new Grid { ClipToBounds = true };
        foreach (UIElement c in new UIElement[] { Canvas, start, legend, saidBox }) model.Children.Add(c);
        tabs.Items.Add(new TabItem { Header = "Model", Content = model, Padding = new(14, 4, 14, 5) });
        spreadsheet = new(workspace);
        spreadsheet.RowSelected += id => Select(id);
        tabs.Items.Add(new TabItem { Header = "Spreadsheet", Content = spreadsheet, Padding = new(14, 4, 14, 5) });
        resourcesTab = new() { Header = "Resources", Content = BuildResources(), Padding = new(14, 4, 14, 5) };
        detailsTab = new() { Header = "Result details", Content = details, Padding = new(14, 4, 14, 5) };
        tabs.Items.Add(resourcesTab);
        shiftSets = new(workspace);
        tabs.Items.Add(new TabItem { Header = "Sets", Content = shiftSets, Padding = new(14, 4, 14, 5) });
        tabs.Items.Add(new TabItem { Header = "Saved Distributions", Content = DistributionCatalog.Build(workspace), Padding = new(14, 4, 14, 5) });
        definitions = new(workspace, AddElement);
        definitionsTab = new() { Header = "Variables and Formulas", Content = definitions, Padding = new(14, 4, 14, 5) };
        tabs.Items.Add(definitionsTab);
        tabs.Items.Add(detailsTab);
        tabs.Items.Add(reportTab);
        zoom.Width = 46;
        (zoom.TextAlignment, zoom.VerticalAlignment) = (TextAlignment.Center, VerticalAlignment.Center);
        var zoomOut = Ui.Button("−", () => Canvas.ZoomBy(1 / 1.25));
        var zoomIn = Ui.Button("+", () => Canvas.ZoomBy(1.25));
        System.Windows.Automation.AutomationProperties.SetName(zoomOut, "Zoom out");
        System.Windows.Automation.AutomationProperties.SetName(zoomIn, "Zoom in");
        var zooming = Ui.Row(zoomOut, zoom, zoomIn, Ui.Button("Show all", () => Canvas.Fit(includeAllNotes: true)).With(new(8, 0, 0, 0)));
        foreach (var b in zooming.Children.OfType<Button>()) b.Padding = new(9, 0, 9, 2);
        (zooming.HorizontalAlignment, zooming.VerticalAlignment, zooming.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new(0, 2, 8, 0));
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != tabs) return;
            if (tabs.SelectedItem is TabItem tab)
                workspace.RecordActivity($"Viewed the {tab.Header} tab.");
            RefreshReport();
            zooming.Visibility = tabs.SelectedIndex == 0 ? Visibility.Visible : Visibility.Hidden;
            RefreshResources();
        };
        Canvas.ZoomChanged += () => zoom.Text = $"{100 * Canvas.Zoom:0}%";

        var below = new Grid { Margin = new(0, 4, 0, 0) };
        below.Children.Add(tabs);
        below.Children.Add(zooming);
        var centre = new DockPanel();
        DockPanel.SetDock(answer, Dock.Top);
        centre.Children.Add(answer);
        centre.Children.Add(below);

        var work = new Grid();
        foreach (var w in new GridLength[] { new(218), new(5), new(1, GridUnitType.Star), new(5), new(286) }) work.ColumnDefinitions.Add(new() { Width = w });
        UIElement[] columns = [new Border { Background = Ui.White, BorderBrush = Ui.Line, BorderThickness = new(0, 1, 1, 0), Child = toolbox }, centre,
            new Border { BorderBrush = Ui.Line, BorderThickness = new(1, 1, 0, 0), Child = properties }];
        for (int i = 0; i < 3; i++) { Grid.SetColumn(columns[i], i * 2); work.Children.Add(columns[i]); }

        work.ColumnDefinitions[0].MinWidth = 95;
        work.ColumnDefinitions[2].MinWidth = 100;
        work.ColumnDefinitions[4].MinWidth = 110;
        foreach (int column in new[] { 1, 3 })
        {
            var divider = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, Background = Ui.Line,
                ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                ToolTip = column == 1 ? "Resize toolbox" : "Resize properties" };
            Grid.SetColumn(divider, column);
            work.Children.Add(divider);
        }

        var status = Ui.Row(elements, state.With(new(24, 0, 24, 0)), setup);
        status.Margin = new(12, 3, 12, 4);
        var frame = new DockPanel();
        if (toolbarHost == null)
        {
            DockPanel.SetDock(tools, Dock.Top);
            frame.Children.Add(tools);
        }
        else toolbarHost.Children.Add(tools);
        DockPanel.SetDock(status, Dock.Bottom);
        frame.Children.Add(status);
        frame.Children.Add(work);
        Content = frame;

        Say(null);
        workspace.Changed += Refresh;
        Refresh();
    }

    private static StackPanel Key((string Name, Brush Fill) kind, double size) => Ui.Row(
        new Border { Width = 16, Height = 11, BorderBrush = Ui.Ink, BorderThickness = new(1), Background = kind.Fill, Margin = new(6, 1, 5, 0), VerticalAlignment = VerticalAlignment.Center }, Ui.Say(kind.Name, size));

    // ---------------------------------------------------------------- toolbox
    private void BuildToolbox()
    {
        foreach (var group in ElementTypes.All.GroupBy(t => t.Group))
        {
            toolbox.Children.Add(Ui.Heading(group.Key, 14).With(new(4, 9, 4, 3)));
            var grid = new WrapPanel();
            toolbox.Children.Add(grid);
            foreach (var t in group)
            {
                var icon = new Path { Data = Geometry.Parse(t.Icon), Width = 20, Height = 20, Stroke = Ui.Ink, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                var tool = Ui.Button("", () => AddFromToolbox(t.Key), "ToolButton");
                tool.Content = Ui.Row(icon, Ui.Say(t.Name, 13).With(new(4, 0, 0, 0)));
                tool.Width = grid.Children.Count % 2 == 0 ? 101 : 103;
                if (t.Key == "collection") tool.Width = 204;
                tool.ToolTip = new TextBlock { Text = t.Arena is { } arena ? $"{t.Description}\nIn Arena: {arena}" : t.Description,
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
                System.Windows.Automation.AutomationProperties.SetName(tool, t.Name);
                Point down = default;
                tool.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
                tool.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - down).Length < 5) return;
                    tabs.SelectedIndex = 0;
                    tool.ReleaseMouseCapture(); // dragging, so no click
                    DragDrop.DoDragDrop(tool, t.Key, DragDropEffects.Copy);
                };
                grid.Children.Add(tool);
            }
        }
    }

    /// Adds next to the selected element, where there is space.
    public void AddFromToolbox(string type) => Added(AddElement(type));

    private string? AddElement(string type)
    {
        if (ElementTypes.Get(type).IsAttachment) { Attach(Selected, type); return null; }
        var all = workspace.Doc.Elements;
        var s = workspace.Doc.Find(Selected);
        var (x, y) = s == null ? (24, 70) : (s.X + ModelCanvas.WidthOf(s) + 30, s.Y);
        if (type == ElementTypes.ShiftClock && all.Count > 0)
        {
            x = all.Min(e => e.X);
            y = (int)Math.Ceiling(all.Max(e => e.Y + ModelCanvas.BoxOf(e).Height)) + 54;
        }
        else while (all.Any(e => Math.Abs(e.X - x) < 124 && Math.Abs(e.Y - y) < 130)) { y += 140; if (y > 400) { y = 70; x += 150; } }
        return workspace.Editor.Add(type, x, y);
    }
    internal void Added(string? id)
    {
        if (id == null) return;
        tabs.SelectedIndex = 0;
        Say(null);
        Select(id);
    }
    public void Attach(string? id, string type)
    {
        Say(workspace.Editor.Attach(id, type));
        if (workspace.Doc.Find(id) is not { Type: ElementTypes.Station }) return;
        Select(id);
        properties.FocusField(type == ElementTypes.Breakdown ? "breakdownEvery" : "changeoverEvery");
    }

    // ---------------------------------------------------------------- selection
    public void Select(string? id, int? exit = null)
    {
        selectedBlocks.Clear();
        ApplySelection(id, exit);
    }
    private void ApplySelection(string? id, int? exit)
    {
        workspace.Editor.EndMerge();
        SelectedNote = null;
        (Selected, SelectedExit) = (id, exit);
        if (id != null) Canvas.Reveal(id);
        Refresh();
        if (exit != null) properties.Input($"to{exit}")?.BringIntoView();
        SelectionChanged?.Invoke();
    }
    internal void SelectNote(string id)
    {
        workspace.Editor.EndMerge();
        selectedBlocks.Clear();
        (Selected, SelectedExit, SelectedNote) = (null, null, id);
        Refresh();
        SelectionChanged?.Invoke();
    }
    internal int SelectedGroupCount => selectedBlocks.Count;
    internal bool IsBlockSelected(string id) => selectedBlocks.Contains(id) || Selected == id && SelectedExit == null;
    internal bool IsInSelectedGroup(string id) => selectedBlocks.Contains(id);
    internal void SelectBlocks(string[] ids)
    {
        selectedBlocks.Clear();
        if (ids.Length > 1) selectedBlocks.UnionWith(ids);
        ApplySelection(ids.Length == 1 ? ids[0] : null, null);
    }
    public bool CanRemove => workspace.Doc.Find(Selected) != null || workspace.Doc.FindNote(SelectedNote) != null;
    public void RemoveSelected()
    {
        if (!CanRemove || workspace.State == RunState.Running) return;
        if (SelectedNote is { } note)
        {
            Select(null);
            workspace.Editor.RemoveModelNote(note);
            return;
        }
        var (id, exit) = (Selected!, SelectedExit);
        if (exit is { } e) { Select(id); workspace.Editor.Connect(id, e, null); }
        else { Select(null); workspace.Editor.Remove(id); }
    }
    public void ShowSettings()
    {
        Select(Editor.SettingsId);
        properties.FocusField("hours");
    }
    internal void ShowDefinitions(string type)
    {
        tabs.SelectedItem = definitionsTab;
        UpdateLayout();
        definitions.FocusType(type);
    }
    /// A short message on the canvas, until the next action.
    internal void Say(string? text)
    {
        said.Text = text ?? "";
        saidBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
    internal void Opened()
    {
        tabs.SelectedIndex = 0;
        Canvas.StopPlacingNote();
        Say(null);
        Select(null);
        UpdateLayout();
        Canvas.Fit();
    }
    public void ShowDetails() => tabs.SelectedItem = detailsTab;

    // ---------------------------------------------------------------- run
    public async void RunOrStop() => await RunOrStopAsync();
    public async Task RunOrStopAsync()
    {
        if (workspace.State == RunState.Running) { workspace.StopRun(); return; }
        Say(null);
        if (workspace.Doc.Elements.Count == 0) { Say("The model is empty. Add a Create to start."); return; }
        if (workspace.Problems.Count > 0) { GoTo(workspace.Problems[0]); return; }
        await workspace.RunAsync();
        if (workspace.Failure?.Keys.Select(workspace.Structure.ByKey).FirstOrDefault() is { } stuck) Select(stuck.Id);
        if (workspace.State != RunState.Idle || workspace.Finished is not { } done) return;
        tabs.SelectedIndex = 0;
        if (done.Result.IsClear && workspace.Structure.ByKey(done.Result.Limiting[0]) is { } limit) Select(limit.Id);
        if (done.Result.CsvErrors.Count > 0) Say(string.Join("\n", done.Result.CsvErrors.Values));
    }
    private void GoTo(Problem p)
    {
        if (p.Id == null) return;
        tabs.SelectedIndex = 0;
        Select(p.Id);
        properties.FocusField(p.Faults[0].Field);
    }

    // ---------------------------------------------------------------- showing
    private void Refresh()
    {
        bool running = workspace.State == RunState.Running;
        if (workspace.Doc.FindNote(SelectedNote) == null) SelectedNote = null;
        if (selectedBlocks.Any(id => workspace.Doc.Find(id) == null)) selectedBlocks.Clear();
        if (Selected != Editor.SettingsId && workspace.Doc.Find(Selected) is not { } e) (Selected, SelectedExit) = (null, null);
        else if (SelectedExit is { } x && workspace.Doc.Find(Selected)?.To[x] == null) SelectedExit = null;
        undo.IsEnabled = !running && workspace.Editor.CanUndo;
        redo.IsEnabled = !running && workspace.Editor.CanRedo;
        remove.IsEnabled = !running && CanRemove;
        settings.IsEnabled = toolbox.IsEnabled = addNote.IsEnabled = !running;
        RefreshResources();
        shiftSets.Refresh();
        spreadsheet.Refresh();
        definitions.Refresh();
        run.Content = running ? "Stop run" : "Run simulation";
        start.Visibility = workspace.Doc.Elements.Count == 0 && workspace.Doc.Notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        legend.Visibility = workspace.ResultIsCurrent && workspace.Finished!.Result.Stations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        properties.Refresh();
        Canvas.InvalidateVisual();
        ShowAnswer();
        // The details only change with the run, not with every keystroke, except that names may change.
        var shown = (workspace.State, workspace.Finished, workspace.ResultIsCurrent);
        if (shown != lastShown || details.Content == null || workspace.ResultIsCurrent) BuildDetails();
        lastShown = shown;
        RefreshReport();

        string Setting(string key) => workspace.Doc.Settings[key].Show(CultureInfo.CurrentCulture) is { Length: > 0 } s ? s : "?";
        elements.Text = Count(workspace.Doc.Elements.Count, "element");
        state.Text = running ? "Running" : workspace.Doc.Elements.Count == 0 ? "Empty model" : workspace.State == RunState.Failed ? $"! {workspace.Failure!.Title}"
            : workspace.Problems.Count > 0 ? $"! {Count(workspace.Problems.Count, "item")} to finish" : workspace.ResultIsCurrent ? "Results match the model" : workspace.Finished != null ? "Results out of date" : "Ready to run";
        string repeatLabel = workspace.Doc.Settings["repeats"].Number == 1 ? "repeat" : "repeats";
        string stop = workspace.Doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Model.Value.Blank).Text.Trim();
        setup.Text = $"Run settings: {Setting("repeats")} {repeatLabel}, {Setting("hours")} h each, after {Setting("warmup")} h warm-up"
            + (stop == "" ? "" : $", or until {(stop.Length <= 40 ? stop : stop[..40] + "...")}");
    }
    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    private void ShowAnswer()
    {
        var problems = workspace.Problems;
        answer.Background = Ui.White;
        UIElement Plain(string question, string heading, params UIElement[] rest) => Ui.Stack([Ui.Say(question, color: Ui.Muted), Ui.Heading(heading, 23).With(new(0, 1, 0, 3)), .. rest]);
        const string limits = "What limits output?";

        if (workspace.State == RunState.Running)
        {
            var p = workspace.Progress;
            var bar = new ProgressBar { Width = 440, Height = 14, Maximum = p?.Total ?? 1, Value = p?.Done ?? 0, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Ui.Action, Margin = new(0, 4, 0, 6) };
            answer.Child = Plain(limits, "Simulating the model", bar, Ui.Say(p == null ? "Starting." :
                $"Step {p.Step} of 2, {(p.Step == 1 ? "finding what limits output" : "testing improvements")}: run {p.Done} of {p.Total}. The model is locked until the run ends."));
        }
        else if (workspace.State == RunState.Failed)
        {
            answer.Background = Ui.ErrorSoft;
            var f = workspace.Failure!;
            var row = new DockPanel();
            if (f.Keys.Count > 0 && workspace.Structure.ByKey(f.Keys[0]) is { } first)
            {
                var go = Ui.Button($"Go to {first.DisplayName}", () => { tabs.SelectedIndex = 0; Select(first.Id); }).With(new(12, 0, 0, 0));
                (go.VerticalAlignment, go.Padding) = (VerticalAlignment.Top, new(10, 1, 10, 2));
                DockPanel.SetDock(go, Dock.Right);
                row.Children.Add(go);
            }
            row.Children.Add(Ui.Say(f.Text + (f.Keys.Count > 0 ? " No results were kept from this run." : "")));
            answer.Child = Plain("Run stopped", "! " + f.Title, row);
        }
        else if (workspace.Doc.Elements.Count == 0)
            answer.Child = Plain(limits, "Build your model to find out", Ui.Say("Drag elements from the toolbox to the canvas. Start with Create, where parts enter."));
        else if (problems.Count > 0)
        {
            answer.Child = Plain("Not ready to run", $"{Count(problems.Count, "item")} to finish", [.. problems.Take(2).Select((p, i) =>
            {
                var text = Ui.Say("");
                text.Inlines.Add(new System.Windows.Documents.Run(p.Name + ": ") { FontWeight = FontWeights.SemiBold });
                text.Inlines.Add(p.Faults[0].Fix);
                (text.VerticalAlignment, text.MaxWidth) = (VerticalAlignment.Center, 560);
                var row = Ui.Row(text).With(new(0, 2, 0, 0));
                if (p.Id != null)
                {
                    var go = Ui.Button($"Go to {p.Name}", () => GoTo(p)).With(new(12, 0, 0, 0));
                    go.Padding = new(10, 1, 10, 2);
                    row.Children.Add(go);
                }
                if (i == 1 && problems.Count > 2) row.Children.Add(Ui.Say($"and {problems.Count - 2} more").With(new(12, 2, 0, 0)));
                return (UIElement)row;
            })]);
        }
        else if (workspace.State == RunState.Stopped)
            answer.Child = Plain(limits, "Run stopped", Ui.Say("Nothing from this run was kept." + (workspace.Finished != null ? " The earlier results are still in \"Result details\"." : "")));
        else if (workspace.ResultIsCurrent)
        {
            answer.Background = Ui.SimulatedSoft;
            answer.Child = Facts(new(workspace.Finished!, workspace));
        }
        else if (workspace.Finished != null)
        {
            answer.Background = Ui.LimitSoft;
            var w = new Words(workspace.Finished, workspace);
            var before = Ui.Row(Ui.Say($"Before the change: {w.Headline}, at {w.Figure(w.Result.Output.Mean)} good parts/h ({w.Range(w.Result.Output)})"), Ui.SimulatedTag());
            answer.Child = Plain(limits, "Results are out of date", Ui.Say("The model has changed since the last run. Run it again for a new answer."), before);
        }
        else answer.Child = Plain(limits, "Run the simulation to find out", Ui.Say("The model is complete and ready to run."));
    }

    private static Grid Facts(Words w)
    {
        var grid = new Grid();
        void Add(double width, UIElement title, string figure, string unit, string text)
        {
            var big = Ui.Heading(figure, 23).With(new(0, 1, 0, 3));
            if (unit != "") big.Inlines.Add(new System.Windows.Documents.Run(" " + unit) { FontSize = 14, FontWeight = FontWeights.Normal });
            int n = grid.ColumnDefinitions.Count;
            var cell = new Border { BorderBrush = Ui.Brush("#c9c3e2"), BorderThickness = new(n == 0 ? 0 : 1, 0, 0, 0), Padding = new(n == 0 ? 0 : 16, 0, 12, 0), Child = Ui.Stack(title, big, Ui.Say(text)) };
            grid.ColumnDefinitions.Add(new() { Width = new(width, GridUnitType.Star) });
            Grid.SetColumn(cell, n);
            grid.Children.Add(cell);
        }
        StackPanel Title(string text) => Ui.Row(Ui.Say(text, color: Ui.Muted), Ui.SimulatedTag());
        Add(1.15, Ui.Say("What limits output?", color: Ui.Muted), w.Headline, "", w.Because);
        Add(0.95, Title("Output"), w.Figure(w.Result.Output.Mean), "good parts/h", $"Likely average: {w.Range(w.Result.Output)}");
        if (w.Result.Improvements.Count > 0)
        {
            var gain = w.Result.Improvements[0].Gain;
            Add(1.35, Title("Best gain tested"), w.Gain(gain.Mean), $"good parts/h ({w.GainPercent(gain)})", $"Likely gain: {w.Range(gain)}, from {w.BestChanges}");
        }
        return grid;
    }

    private void BuildDetails()
    {
        ResetObsoleteComparison();
        if (workspace.State == RunState.Running || workspace.Finished == null)
        {
            details.Content = Ui.Say(workspace.State == RunState.Running ? "Results appear here when the run ends." : "No results yet. Run the simulation to see them here.").With(new(14, 10, 14, 10));
            return;
        }
        var w = new Words(workspace.Finished, workspace);
        var r = w.Result;
        var page = new StackPanel { Margin = new(14, 4, 14, 20) };
        details.Content = page;
        foreach (var error in r.CsvErrors.Values) page.Children.Add(Ui.Say(error));
        void Section(string title, string text, bool simulated = true)
        {
            page.Children.Add((simulated ? Ui.Row(Ui.Heading(title), Ui.SimulatedTag()) : Ui.Row(Ui.Heading(title))).With(new(0, 12, 0, 2)));
            if (text != "") page.Children.Add(Ui.Say(text).With(new(0, 0, 0, 6)));
        }
        if (!workspace.ResultIsCurrent)
            page.Children.Add(new Border { Background = Ui.LimitSoft, BorderBrush = Ui.LimitEdge, BorderThickness = new(1), CornerRadius = new(4), Padding = new(10, 6, 10, 6), Margin = new(0, 8, 0, 0), Child = Ui.Say("Out of date. These results are from before the model was changed.", bold: true) });

        page.Children.Add(ComparisonPanel());
        void AddVisits(FinishedRun scenario, string scenarioName)
        {
            if (scenario.Result.Visits.Length == 0) return;
            var structure = new Structure(scenario.Doc);
            Section("Patient waiting time in the system", scenarioName);
            foreach (var visit in scenario.Result.Visits)
            {
                page.Children.Add(Ui.Say(VisitDisplay.Description(structure.ByKey(visit.Key))));
                page.Children.Add(Table(VisitDisplay.Headers, VisitDisplay.Rows(visit).Select(row => (false, row))));
            }
        }
        AddVisits(workspace.Finished, workspace.Title);
        if (comparisonRun != null) AddVisits(comparisonRun, comparisonName);
        if (r.HourlyResources.Length > 0)
        {
            Section("Resource utilization summary", UtilizationDisplay.Definition);
            var summary = Table(UtilizationDisplay.SummaryHeaders, UtilizationDisplay.SummaryRows(r, w.Name)
                .Select(row => (false, row)));
            System.Windows.Automation.AutomationProperties.SetName(summary, "Resource utilization summary");
            page.Children.Add(summary);
        }
        if (r.HourlyResources.Length > 0 || r.HourlyWaits.Length > 0)
        {
            Section("Hourly staffing and waits", "");
            page.Children.Add(BuildHourlyResults(w));
        }

        if (r.Improvements.Count > 0)
        {
            Section($"What would improving {w.Limiting} gain?", (r.Improvements.Count(i => i.TiesWithBest) > 1 ? $"These gain about the same: {w.BestChanges}. " : "")
                + "Each change was tested on its own. They may not cost the same, so compare each gain with what it would take.");
            bool several = r.Limiting.Count > 1;
            page.Children.Add(Table([several ? "Change" : $"Change at {w.Limiting}", "From, to", "Gain\ngood parts/h", "Likely gain\ngood parts/h", "New output\ngood parts/h", "Likely average\ngood parts/h"],
                r.Improvements.Select(i => (false, new[] { several ? $"{w.Name(i.Key)}: {w.What(i)}" : w.What(i), w.FromTo(i), w.Gain(i.Gain.Mean), w.Range(i.Gain), w.Figure(i.Output.Mean), w.Range(i.Output) }))));
        }
        string GainOf(string key) => r.Candidates.FirstOrDefault(c => c.Key == key) is { } c ? $"{w.Gain(c.Gain.Mean)} ({w.Range(c.Gain)})" : "";
        string Marked(string key) => w.Name(key) + (!r.Limiting.Contains(key) ? "" : r.IsClear ? " (limits output)" : " (may limit output)");
        Section(r.IsClear ? $"Why {w.Limiting}?" : "What was compared?", w.Why);
        if (r.Stations.Count > 0)
            page.Children.Add(Table(["Station", .. Ui.TimeKinds.Select(k => k.Name + "\n% of time"), "Gain if 10% faster\ngood parts/h"], r.Stations.Select(s => (r.Limiting.Contains(s.Key),
                new[] { Marked(s.Key), Words.Percent(s.Working), Words.Percent(s.Down), Words.Percent(s.Changeover), Words.Percent(s.Waiting), Words.Percent(s.Blocked), GainOf(s.Key) }))));
        var others = r.Candidates.Where(c => c.Kind != LimitKind.Station).ToList();
        if (others.Count > 0)
            page.Children.Add(Table(["People, tools and arrivals", "Gain if 10% faster\ngood parts/h"], others.Select(c => (r.Limiting.Contains(c.Key), new[] { Marked(c.Key), GainOf(c.Key) }))).With(new(0, 8, 0, 0)));
        if (r.Measures.Count > 0)
        {
            Section("Other results", "");
            page.Children.Add(Table(["Measure", "Average", "Likely average"], r.Measures.Select(m => { var d = w.Describe(m); return (false, new[] { d.What, d.Average, d.Range }); })));
        }
        if (r.Statistics.Count > 0)
        {
            Section("Recorded statistics", "What the Record and Statistic elements collected after the warm-up. A counter shows its count per repeat; a tally, the average of the values recorded in each repeat; "
                + "a time-persistent statistic, the average of its value over the time measured; an output, its value at the end of each repeat.");
            page.Children.Add(Table(["Statistic", "Average", "Likely average", "Minimum", "Maximum", "Observations"], r.Statistics.Select(s => (false, w.Describe(s)))));
        }
        if (r.Frequencies.Count > 0)
        {
            Section("Frequencies", "The share of the time after the warm-up that each frequency statistic spent at each of its values, and how many times it came to each "
                + "and stayed for some time. For the state of a resource, each value is named by the state.");
            page.Children.Add(Table(["Statistic", "Value", "Share of the time (%)", "Likely share (%)", "Stays per repeat", "Average stay"],
                r.Frequencies.SelectMany(f => f.Values.Select(v => (false, w.Describe(f, v))))));
        }
        if (r.Entities.Count > 0)
        {
            Section("Parts in the model", Words.EntityDefinition);
            page.Children.Add(Table(Words.EntityCountHeaders, r.Entities.Select(e => (false, Words.DescribeCounts(e)))));
            page.Children.Add(Table(Words.EntityTimeHeaders, r.Entities.Select(e => (false, Words.DescribeTimes(e)))).With(new(0, 8, 0, 0)));
        }
        Section("How sure is this?", w.HowSure, false);
    }

    private static Grid Table(string[] heads, IEnumerable<(bool Marked, string[] Cells)> rows)
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int i = 0; i < heads.Length; i++) grid.ColumnDefinitions.Add(new() { Width = i == 0 ? new(1.6, GridUnitType.Star) : new(1, GridUnitType.Star) });
        void Row(string[] cells, bool head, bool marked)
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int i = 0; i < cells.Length; i++)
            {
                var text = Ui.Say(cells[i], head ? 12 : 14, head ? Ui.Muted : Ui.Ink, head || i == 0);
                (text.TextAlignment, text.VerticalAlignment) = (i == 0 ? TextAlignment.Left : TextAlignment.Right, VerticalAlignment.Bottom);
                System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
                var cell = new Border { BorderBrush = Ui.Brush("#d9e0e3"), BorderThickness = new(0, 0, 0, 1), Background = marked ? Ui.LimitSoft : Ui.White, Padding = new(8, 4, 8, 4), Child = text };
                Grid.SetRow(cell, grid.RowDefinitions.Count - 1);
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }
        Row(heads, true, false);
        foreach (var (marked, cells) in rows) Row(cells, false, marked);
        return grid;
    }
}
