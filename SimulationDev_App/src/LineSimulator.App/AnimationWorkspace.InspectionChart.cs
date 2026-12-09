using System.Windows;
using System.Windows.Controls;
using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private readonly WrapPanel inspectionControls = new();
    private readonly ComboBox inspectionSource = new() { Width = 155, ToolTip = "Process or Station that completes the inspection" };
    private readonly ComboBox inspectionFormula = new() { Width = 135 };
    private readonly TextBlock inspectionStatus = Ui.Say("");
    private readonly AnalysisPlot inspectionPlot = new() { Height = 155, View = AnalysisView.TimeSeries, XLabel = "Completion time (s)" };
    private readonly Expander inspectionExpander = new() { Header = "Inspection chart" };
    private string[] inspectionFormulas = [];
    private AnimationTrace? plottedTrace;
    private List<Point> inspectionPoints = [];
    private int[] inspectionPrefix = [];
    private int plottedCount = -1;

    private Expander BuildInspectionChart()
    {
        NameControl(inspectionSource, "Inspection source");
        NameControl(inspectionFormula, "Inspection formula");
        NameControl(inspectionPlot, "Completed inspections plot");
        Add(inspectionControls, Ui.Say("Source"), inspectionSource, Ui.Say("Formula"), inspectionFormula,
            Button("Apply chart", ApplyInspectionChart), Button("Remove chart", () => Save(scene with { InspectionChart = null })));
        inspectionExpander.Content = Ui.Stack(inspectionControls, inspectionStatus.With(new(4,2,4,4)), inspectionPlot);
        inspectionExpander.Expanded += (_, _) => DrawInspectionChart(force: true);
        return inspectionExpander;
    }

    private void ApplyInspectionChart()
    {
        if (inspectionSource.SelectedItem is not Choice source || inspectionFormula.SelectedItem is not string formula)
        {
            inspectionStatus.Text = "Choose a Process or Station and a saved numeric model formula.";
            return;
        }
        Save(scene with { InspectionChart = new(source.Id, formula) });
        RefreshInspectionChart();
    }

    private InspectionChartBinding? AvailableInspectionChart() => scene.InspectionChart is { } binding &&
        InspectionChartBinding.Supports(workspace.Doc.Find(binding.ElementId)) &&
        inspectionFormulas.Contains(binding.Formula, StringComparer.OrdinalIgnoreCase) ? binding : null;

    private void RefreshInspectionChart()
    {
        var sources = workspace.Doc.Elements.Where(InspectionChartBinding.Supports)
            .Select(e => new Choice(e.Id,e.DisplayName)).ToArray();
        inspectionSource.ItemsSource = sources;
        inspectionSource.SelectedItem = sources.FirstOrDefault(e => e.Id == scene.InspectionChart?.ElementId);
        try { inspectionFormulas = InspectionChartBinding.Formulas(workspace.Doc); }
        catch (FormatException) { inspectionFormulas = []; }
        inspectionFormula.ItemsSource = inspectionFormulas;
        inspectionFormula.SelectedItem = inspectionFormulas.FirstOrDefault(name =>
            name.Equals(scene.InspectionChart?.Formula, StringComparison.OrdinalIgnoreCase));
        DrawInspectionChart(force: true);
    }

    private void DrawInspectionChart(bool force = false)
    {
        if (!inspectionExpander.IsExpanded) return;
        if (!ReferenceEquals(trace, plottedTrace))
        {
            plottedTrace = trace;
            plottedCount = -1;
            inspectionPoints = [];
            inspectionPrefix = new int[trace?.Frames.Length ?? 0];
            for (int i = 0; i < inspectionPrefix.Length; i++)
            {
                var frame = trace!.Frames[i];
                if (frame.InspectionValues is { } observations)
                    foreach (double value in observations)
                        inspectionPoints.Add(new(frame.Microseconds / 1e6, value));
                inspectionPrefix[i] = inspectionPoints.Count;
            }
        }
        var binding = AvailableInspectionChart();
        int count = binding != null && index < inspectionPrefix.Length ? inspectionPrefix[index] : 0;
        if (!force && count == plottedCount) return;
        plottedCount = count;
        var points = new AnalysisValues();
        points.Points.AddRange(inspectionPoints.Take(count));
        points.Finish();
        inspectionPlot.YLabel = binding?.Formula ?? "";
        inspectionPlot.Values = points;
        inspectionPlot.Visibility = points.Points.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        inspectionPlot.InvalidateVisual();
        inspectionStatus.Text = binding == null
            ? scene.InspectionChart is { } saved ? $"The source or formula '{saved.Formula}' is unavailable. Update the chart binding."
                : "Choose a source and formula to plot completions."
            : points.Points.Count > 0 ? $"{points.Points.Count} completed inspections" : "No completed inspections at this playback time.";
    }
}
