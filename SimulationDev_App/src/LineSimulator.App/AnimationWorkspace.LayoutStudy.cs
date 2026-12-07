using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private readonly TextBlock studyStatus = Ui.Say("Open a layout study, or use your named areas to start one.",12,Ui.Muted);
    private readonly TextBlock studyCosts = Ui.Say("",14,bold:true);
    private readonly TextBlock studyMoves = Ui.Say("",12,Ui.Muted);
    private readonly TextBox studyBudget = new() { Width = 68, Text = "100000", MaxLength = 7 };
    private readonly ListBox studyFlows = new() { MaxHeight = 85, Visibility = Visibility.Collapsed };
    private Button studyRun = null!, studyCancel = null!, studyEdit = null!, studyCurrent = null!, studyProposed = null!, studyHide = null!;
    private LayoutStudy? activeStudy;
    private LayoutStudySolver? activeSolver;
    private LayoutSearchResult? studyResult;
    private CancellationTokenSource? studySearch;
    private (string? Reference, double? Aspect, double? Width, string? Path) studyPlan;

    private Expander BuildLayoutStudyTools()
    {
        NameControl(studyBudget,"Layout study maximum search nodes");
        NameControl(studyFlows,"Major directed trip costs");
        NameControl(studyStatus,"Layout study status");
        NameControl(studyCosts,"Layout study scores");
        studyRun = Button("Compare layouts", () => _ = OptimizeLayout());
        studyCancel = Button("Cancel search", () => studySearch?.Cancel());
        studyEdit = Button("Edit inputs…", () => { if (activeStudy != null) EditStudy(activeStudy); });
        studyCurrent = Button("Show current",() => ShowStudyOverlay(false));
        studyProposed = Button("Show proposed",() => ShowStudyOverlay(true));
        studyHide = Button("Hide overlay",() => canvas.ShowLayoutStudy(null,false,null));
        var tools = new WrapPanel();
        Add(tools,Button("Open study…",OpenLayoutStudy),Button("New from areas…",StartStudyFromAreas),studyEdit,
            Ui.Say("Search nodes",12),studyBudget,studyRun,studyCancel,studyCurrent,studyProposed,studyHide);
        UpdateStudyControls();
        var details = Ui.Stack(tools,studyStatus.With(new(4,2,4,2)),studyCosts.With(new(4,2,4,2)),studyMoves.With(new(4,2,4,2)),
            studyFlows.With(new(4,2,4,4)));
        return new Expander { Header = "Layout study", Content = new ScrollViewer { MaxHeight = 235, Content = details,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
    }

    private (string?, double?, double?, string?) StudyPlanContext() =>
        (scene.FloorPlan,scene.PlanAspectRatio,scene.PlanWidthMeters,workspace.FilePath);

    private void RefreshStudyContext()
    {
        if (activeSolver == null || StudyPlanContext() == studyPlan) return;
        studySearch?.Cancel();
        activeSolver = null;
        studyResult = null;
        canvas.ShowLayoutStudy(null,false,null);
        studyCosts.Text = studyMoves.Text = "";
        studyFlows.Visibility = Visibility.Collapsed;
        studyStatus.Text = "The drawing or model file changed. Preview your study inputs again to refresh this comparison.";
        UpdateStudyControls();
        RefreshAlternativesTools();
    }

    private LayoutStudySolver StudySolver(LayoutStudy input)
    {
        double? aspect = scene.PlanAspectRatio ?? (scene.FloorPlan == null ? null : canvas.DefaultPlanAspect);
        return new(input,LayoutMetric.Resolve(input,(decimal?)aspect,(decimal?)scene.PlanWidthMeters));
    }

    private void OpenLayoutStudy()
    {
        var dialog = new OpenFileDialog { Title = "Open layout study", Filter = "Layout studies and alternatives|*.layout-study.json;*.layout-alternatives.json|JSON (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (!CanReplaceAlternatives()) return;
        try { LoadLayoutStudy(dialog.FileName); }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or OverflowException)
        { studyStatus.Text = ex.Message; }
    }

    internal void LoadLayoutStudy(string path)
    {
        if (new FileInfo(path).Length > LayoutStudy.MaxFileBytes) throw new FormatException("A layout study must be 1 MiB or smaller.");
        var document = LayoutAlternatives.Read(File.ReadAllText(path));
        SetAlternativeDocument(document,path,path.EndsWith(".layout-alternatives.json",StringComparison.OrdinalIgnoreCase) ? path : null,false);
    }

    private void SetStudy(LayoutStudy input)
    {
        SetAlternativeDocument(LayoutAlternatives.Start(input),null,null,false);
    }

    private void StartStudyFromAreas()
    {
        if (scene.Areas.Length == 0)
        { studyStatus.Text = "Draw named areas in the Floor plan editor first, then start a study from them."; return; }
        if (scene.Areas.Length > 40)
        { studyStatus.Text = "A starter supports up to 40 named areas. Open a study file to choose a smaller set."; return; }
        if (!CanReplaceAlternatives()) return;

        LayoutSlot[] slots = [..scene.Areas.Select((area,i) => new LayoutSlot($"slot-{i+1}",area.Name,
            (decimal)Math.Min(area.First.X,area.Second.X),(decimal)Math.Min(area.First.Y,area.Second.Y),
            (decimal)Math.Abs(area.First.X-area.Second.X),(decimal)Math.Abs(area.First.Y-area.Second.Y)))];
        LayoutDepartment[] rooms = [..slots.Select((slot,i) => new LayoutDepartment($"department-{i+1}",slot.Name,slot.Id,
            MinWidth:slot.Width,MinHeight:slot.Height,MinArea:slot.Width*slot.Height/100))];
        double? aspect = scene.PlanAspectRatio ?? (scene.FloorPlan == null ? null : canvas.DefaultPlanAspect);
        decimal? width = (decimal?)scene.PlanWidthMeters;
        decimal? height = width.HasValue && aspect.HasValue ? width/(decimal)aspect.Value : null;
        EditStudy(new(1,$"{workspace.Title} layout",slots,rooms,[],width,height,(decimal?)aspect));
    }

    private void EditStudy(LayoutStudy input)
    {
        var text = new TextBox { Text = input.Write(), AcceptsReturn = true, AcceptsTab = true,
            FontFamily = new("Consolas"), FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
        NameControl(text,"Layout study JSON inputs");
        var guidance = Ui.Say("Use the slot and department IDs in the flow entries. Coordinates are plan percentages. " +
            "Each slot is an approved rectangle; fixed departments stay in their current slots.",12,Ui.Muted).With(new(0,0,0,8));
        var message = Ui.Say("",12,Ui.Error);
        var window = new Window { Title = "Layout study inputs", Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 770, Height = 585, MinWidth = 440, MinHeight = 300, Background = Ui.Panel };
        void Preview(bool save)
        {
            try
            {
                var parsed = LayoutStudy.Read(text.Text);
                if (save)
                {
                    _ = StudySolver(parsed);
                    var dialog = new SaveFileDialog { Title = "Save layout study", Filter = "Layout study (*.layout-study.json)|*.layout-study.json",
                        DefaultExt = ".layout-study.json", AddExtension = true };
                    if (dialog.ShowDialog(window) != true) return;
                    File.WriteAllText(dialog.FileName,parsed.Write());
                }
                SetStudy(parsed);
                window.DialogResult = true;
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or OverflowException)
            { message.Text = ex.Message; }
        }
        var actions = new WrapPanel();
        Add(actions,Button("Preview current",() => Preview(false)),Button("Save study…",() => Preview(true)),
            Button("Cancel",() => window.Close()));
        var footer = Ui.Stack(message,actions);
        var panel = new DockPanel { Margin = new(12) };
        DockPanel.SetDock(guidance,Dock.Top); panel.Children.Add(guidance);
        DockPanel.SetDock(footer,Dock.Bottom); panel.Children.Add(footer);
        panel.Children.Add(text);
        window.Content = panel;
        window.ShowDialog();
    }

    private async Task OptimizeLayout()
    {
        if (activeSolver is not {} solver || !solver.HasTrips || studySearch != null || ActiveOptionScore == null) return;
        if (!int.TryParse(studyBudget.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int maxNodes) || maxNodes is < 1 or > 1_000_000)
        { studyStatus.Text = "Enter a search limit from 1 to 1,000,000 nodes."; return; }
        using var search = new CancellationTokenSource();
        studySearch = search;
        studyStatus.Text = "Comparing approved assignments…";
        UpdateStudyControls();
        RefreshAlternativesTools();
        try
        {
            var searchInput = alternatives?.Active is {} option ? alternatives.SearchStudy(option) : null;
            var result = await Task.Run(() => (searchInput == null ? solver : new LayoutStudySolver(searchInput,solver.Metric))
                .Optimize(maxNodes,search.Token));
            if (search.IsCancellationRequested || !ReferenceEquals(activeSolver,solver) || disposed) return;
            studyResult = result;
            decimal improvement = Reduction(solver.Current,result.Proposed);
            studyCosts.Text = $"{(alternatives?.Active == null ? "Current" : "Baseline")} {FormatCost(solver.Current.Cost)}  →  Proposed {FormatCost(result.Proposed.Cost)} {solver.Metric.CostUnit}" +
                $"  ·  Reduction {improvement:0.##}%";
            studyStatus.Text = result.ProvedOptimal
                ? $"Best assignment proved within the approved slots · {result.Explored:N0} search nodes · {solver.Metric.Source}."
                : $"Search limit reached · {result.Explored:N0} search nodes · Best feasible assignment found; optimality remains unproved · {solver.Metric.Source}.";
            studyMoves.Text = DescribeMoves(solver.Current,result.Proposed);
            if (studyMoves.Text.Length == 0) studyMoves.Text = "The current assignment was retained.";
            ShowStudyFlows(solver.Metric,solver.Describe(solver.Current,result.Proposed),true);
            ShowStudyOverlay(true);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(activeSolver,solver) && !disposed)
                studyStatus.Text = "Layout search canceled. The last comparison is still available.";
        }
        catch (FormatException ex) { if (!disposed) studyStatus.Text = ex.Message; }
        finally
        {
            if (studySearch == search) studySearch = null;
            if (!disposed) { UpdateStudyControls(); RefreshAlternativesTools(); }
        }
    }

    private static string FormatCost(decimal amount) => amount.ToString("#,0.##",CultureInfo.CurrentCulture);

    private void ShowStudyFlows(LayoutMetric metric,IReadOnlyList<LayoutFlowComparison> flows,bool both)
    {
        studyFlows.ItemsSource = flows.Take(8).Select(flow => $"{flow.From} → {flow.To} · {flow.Trips:N0} trips · " +
            (both ? $"{FormatCost(flow.CurrentCost)} → {FormatCost(flow.ProposedCost)} {metric.CostUnit}"
                : $"{FormatCost(flow.CurrentCost)} {metric.CostUnit}")).ToArray();
        studyFlows.Visibility = flows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowStudyOverlay(bool proposed)
    {
        if (activeSolver is not {} solver) return;
        var score = proposed ? studyResult?.Proposed : ActiveOptionScore;
        if (score == null) { canvas.ShowLayoutStudy(null,false,null); return; }
        bool compare = proposed || alternatives?.Active != null;
        canvas.ShowLayoutStudy(score,compare,(double)(solver.Metric.Width/solver.Metric.Height),
            compare && baselineOutline.IsChecked == true ? solver.Current : null,
            proposed ? "Proposed" : alternatives?.Active?.Name);
    }

    private void UpdateStudyControls()
    {
        studyRun.IsEnabled = activeSolver?.HasTrips == true && ActiveOptionScore != null && alternatives?.Active?.Archived != true && studySearch == null;
        studyCancel.IsEnabled = studySearch != null;
        studyEdit.IsEnabled = activeStudy != null && alternatives?.Alternatives.Length == 0;
        studyCurrent.IsEnabled = studyHide.IsEnabled = activeSolver != null;
        studyProposed.IsEnabled = studyResult != null;
    }
}
