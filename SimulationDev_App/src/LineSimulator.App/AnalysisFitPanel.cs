using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed class AnalysisFitPanel : StackPanel
{
    internal sealed record Target(Element Element)
    {
        public override string ToString() => Element.DisplayName + (Element.Type switch { "create" => " · Create interarrival", "station" => " · Station cycle", _ => " · Process service" });
    }
    /// A formula from the Input Analyzer, given the factor from the recording's unit to seconds.
    internal sealed record FormulaChoice(string Shown, Func<double, string> Formula)
    {
        public override string ToString() => Shown;
    }
    private readonly Workspace workspace;
    private readonly AnalysisPlot plot;
    internal readonly ComboBox Families = new(), Targets = new(), Units = new(), Formulas = new();
    internal readonly List<TextBox> Parameters = [];
    internal readonly Button Apply, SaveFit, Restore, ApplyFormula;
    internal readonly TextBlock Status = Ui.Say("", 13);
    internal readonly TextBlock ParameterError = Ui.Say("", 13, Ui.Error);
    private readonly TextBlock unitLabel = Ui.Say("Recording unit", 12), estimateHelp = Ui.Say("", 12, Ui.Muted), ranking = Ui.Say("", 13), tests = Ui.Say("", 12);
    private readonly WrapPanel fields = new();
    private readonly StackPanel fitInputs = new();
    private readonly List<TextBlock> fieldLabels = [];
    private List<AnalysisFit> fits = [];
    private AnalysisFit[] estimates = [];
    private double[] sorted = [];
    private AnalysisFit? selected;
    private AnalysisFitSource? sourceFit;
    private ModelDoc? targetDoc;
    private bool resetting;

    internal AnalysisFitPanel(Workspace workspace, AnalysisPlot plot)
    {
        this.workspace = workspace;
        this.plot = plot;
        Margin = new Thickness(0, 3, 0, 6);
        Visibility = Visibility.Collapsed;
        Children.Add(ranking);
        Children.Add(fitInputs);
        plot.ToolTip = null;
        ranking.ToolTip = "Ranked by maximum empirical CDF distance (KS), then histogram total variation (TV), including tails. Smaller is closer. Descriptive scores use the fitting sample.";
        var sourceRow = new WrapPanel();
        AddControl(sourceRow, Ui.Say("Distribution", 12), Families, 132);
        AddControl(sourceRow, unitLabel, Units, 96);
        fitInputs.Children.Add(sourceRow);
        fitInputs.Children.Add(estimateHelp.With(new(0, 6, 0, 0)));
        fitInputs.Children.Add(fields);
        fitInputs.Children.Add(ParameterError);
        Restore = Ui.Button("Restore fitted values", RestoreEstimate).With(new(0, 4, 0, 0));
        Restore.HorizontalAlignment = HorizontalAlignment.Left;
        Restore.ToolTip = "Replace this distribution's edits with its original estimated values.";
        fitInputs.Children.Add(Restore);
        var actions = new WrapPanel();
        AddControl(actions, Ui.Say("Target block (required to apply)", 12), Targets, 212);
        Apply = Ui.Button("Apply to block", ApplySelected, "MainButton");
        Apply.VerticalAlignment = VerticalAlignment.Bottom;
        Apply.ToolTip = "Copy these values to the selected block's timing settings.";
        actions.Children.Add(Apply);
        SaveFit = Ui.Button("Save fit to model…", OpenSaveFit);
        SaveFit.VerticalAlignment = VerticalAlignment.Bottom;
        SaveFit.ToolTip = "Create a named entry in Saved Distributions for reuse.";
        actions.Children.Add(SaveFit.With(new(6, 0, 0, 0)));
        fitInputs.Children.Add(actions.With(new(0, 5, 0, 0)));
        fitInputs.Children.Add(Status.With(new(0, 4, 0, 0)));
        AutomationProperties.SetName(Families, "Distribution");
        AutomationProperties.SetName(Units, "Recording unit");
        AutomationProperties.SetName(Targets, "Target block");
        tests.Margin = new Thickness(0, 6, 0, 0);
        tests.TextWrapping = TextWrapping.Wrap;
        tests.ToolTip = "Arena's Input Analyzer: each family fitted by maximum likelihood where it has a usual form, ranked by square error " +
            "over the histogram's intervals. A p-value below 0.05 says the sample did not come from the fit. The parameters come from the " +
            "same sample, so the p-values are on the high side.";
        Children.Add(tests);
        var formulaRow = new WrapPanel();
        Formulas.MinWidth = 260;
        Formulas.MaxWidth = 520;
        formulaRow.Children.Add(Ui.Stack(Ui.Say("Formula for the model target (seconds)", 12), Formulas).With(new(0, 2, 10, 0)));
        ApplyFormula = Ui.Button("Apply formula", ApplyFormulaSelected);
        ApplyFormula.VerticalAlignment = VerticalAlignment.Bottom;
        formulaRow.Children.Add(ApplyFormula);
        Children.Add(formulaRow);
        Units.ItemsSource = new[] { "s", "min", "h", "ms" };
        Families.SelectionChanged += (_, _) => { if (!resetting) SelectFamily(); };
        Units.SelectionChanged += (_, _) =>
        {
            if (resetting) return;
            UpdateFieldLabels();
            UpdateAction();
        };
        Targets.SelectionChanged += (_, _) => { if (!resetting) UpdateAction(); };
        Formulas.SelectionChanged += (_, _) => { if (!resetting) UpdateAction(); };
    }

    private static void AddControl(Panel row, TextBlock caption, Control control, double width)
    {
        control.MinWidth = width;
        row.Children.Add(Ui.Stack(caption, control).With(new(0, 2, 10, 0)));
    }

    internal void WorkspaceChanged()
    {
        if (!IsVisible) return;
        if (!ReferenceEquals(workspace.Doc, targetDoc))
        {
            var before = (Targets.SelectedItem as Target)?.Element;
            targetDoc = workspace.Doc;
            var targets = targetDoc.Elements.Where(e => e.Type is "create" or "process" or "station").Select(e => new Target(e)).ToList();
            Targets.ItemsSource = targets;
            Targets.SelectedItem = targets.Find(t => ReferenceEquals(t.Element, before));
        }
        UpdateAction();
    }

    internal void Reset()
    {
        Visibility = Visibility.Collapsed;
        plot.ToolTip = null;
        plot.Fits = [];
        plot.Fit = selected = null;
        sorted = [];
        Formulas.ItemsSource = null;
        tests.Text = "";
    }

    internal void ShowFits(double[] sample, string unit, string? reason, AnalysisFitSource source)
    {
        Visibility = Visibility.Visible;
        sourceFit = source;
        plot.ToolTip = "Bars count observations. Each curve shows the expected count in an interval one histogram bin wide, centered at the horizontal coordinate. The selected fit has a solid line.";
        sorted = sample;
        resetting = true;
        try
        {
            selected = plot.Fit = null;
            plot.Fits = [];
            fits = [];
            estimates = [];
            Families.ItemsSource = null;
            Formulas.ItemsSource = null;
            tests.Text = "";
            fields.Children.Clear();
            fieldLabels.Clear();
            Parameters.Clear();
            ParameterError.Text = "";
            Targets.SelectedIndex = -1;
            string? known = unit.Trim().ToLowerInvariant() switch
            {
                "s" or "sec" or "seconds" or "second" => "s",
                "min" or "minutes" or "minute" => "min",
                "h" or "hr" or "hours" or "hour" => "h",
                "ms" or "milliseconds" or "millisecond" => "ms",
                _ => null
            };
            Units.IsEnabled = unit == "unit unspecified";
            unitLabel.Text = Units.IsEnabled ? "Recording unit (required)" : "Recording unit (from CSV)";
            Units.SelectedItem = known;
            if (reason != null) throw new FormatException(reason);
            if (known == null && !Units.IsEnabled) throw new FormatException($"‘{unit}’ is outside the supported time units.");
            fits = AnalysisFit.Rank(sorted);
            estimates = [.. fits];
            Families.ItemsSource = fits.Select(f => f.Family).ToList();
            Families.SelectedIndex = 0;
            ShowInputFits();
        }
        catch (FormatException ex)
        {
            ranking.Text = ex.Message;
            Apply.IsEnabled = false;
            SaveFit.IsEnabled = false;
            ApplyFormula.IsEnabled = false;
            Status.Text = "";
        }
        finally { resetting = false; }
        fitInputs.Visibility = fits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (fits.Count > 0)
        {
            WorkspaceChanged();
            SelectFamily();
        }
    }

    /// Arena's Input Analyzer beside the descriptive ranking: every family it can fit, best first, with its tests, and
    /// the formulas that apply one to the model target.
    private void ShowInputFits()
    {
        try
        {
            var inputFits = InputAnalyzer.FitAll(sorted);
            string P(FitTest? test) => test == null ? "n/a" : test.PValue < 0.005 ? "< 0.005" : test.PValue.ToString("F3", CultureInfo.CurrentCulture);
            tests.Text = "Input Analyzer, best first (square error; chi-square and Kolmogorov-Smirnov p-values)\n" + string.Join("\n",
                inputFits.Select((f, i) => $"{i + 1}. {f.Expression}   square error {f.SquareError.ToString("G3", CultureInfo.CurrentCulture)}" +
                    $"   chi-square p {P(f.ChiSquare)}   K-S p {P(f.KolmogorovSmirnov)}"));
            var choices = inputFits.Select(f => new FormulaChoice($"{f.Family} · {f.Expression}", f.Scaled)).ToList();
            choices.Add(new("Empirical, from the histogram", factor => InputAnalyzer.Empirical(sorted, factor: factor)));
            Formulas.ItemsSource = choices;
            Formulas.SelectedIndex = 0;
        }
        catch (FormatException ex)
        {
            tests.Text = "Input Analyzer: " + ex.Message;
            Formulas.ItemsSource = null;
        }
    }

    private void SelectFamily()
    {
        var fit = fits.FirstOrDefault(f => f.Family == Families.SelectedItem as string);
        if (fit == null) return;
        fields.Children.Clear();
        fieldLabels.Clear();
        Parameters.Clear();
        estimateHelp.Text = "Estimated from the recording. Edit only if needed." +
            (fit.Family == "Triangular" ? " Most likely is the peak between the minimum and maximum." : "");
        for (int i = 0; i < fit.Parameters.Length; i++)
        {
            var label = Ui.Say("", 12);
            var box = new TextBox { Text = FormatParameter(fit.Parameters[i]), Padding = new(4, 2, 4, 2) };
            box.TextChanged += (_, _) => { if (!resetting) PreviewEdit(); };
            fieldLabels.Add(label);
            Parameters.Add(box);
            AddControl(fields, label, box, 130);
        }
        UpdateFieldLabels();
        PreviewEdit();
    }

    private static string FormatParameter(double value) => value.ToString("R", CultureInfo.CurrentCulture);

    private void UpdateFieldLabels()
    {
        if (fits.FirstOrDefault(f => f.Family == Families.SelectedItem as string) is not { } fit) return;
        string suffix = Units.SelectedItem is string unit ? $" ({unit})" : "";
        var names = fit.ParameterNames;
        for (int i = 0; i < Parameters.Count; i++)
        {
            fieldLabels[i].Text = names[i] + suffix;
            AutomationProperties.SetName(Parameters[i], fieldLabels[i].Text);
        }
    }

    private void RestoreEstimate()
    {
        if (estimates.FirstOrDefault(f => f.Family == Families.SelectedItem as string) is not { } fit) return;
        resetting = true;
        for (int i = 0; i < Parameters.Count; i++) Parameters[i].Text = FormatParameter(fit.Parameters[i]);
        resetting = false;
        PreviewEdit();
    }

    private void PreviewEdit()
    {
        int index = fits.FindIndex(f => f.Family == Families.SelectedItem as string);
        if (index < 0) return;
        var estimate = estimates[index];
        var names = estimate.ParameterNames;
        try
        {
            var p = new double[Parameters.Count];
            for (int i = 0; i < p.Length; i++)
            {
                var text = Parameters[i].Text;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out p[i]) || !double.IsFinite(p[i]) || p[i] < 0)
                    throw new FormatException($"Enter a finite, nonnegative number for {names[i]}.");
            }
            fits[index] = selected = AnalysisFit.Score(sorted, estimate.Family, p);
            ParameterError.Text = "";
        }
        catch (FormatException ex)
        {
            selected = null;
            ParameterError.Text = ex.Message;
        }
        ParameterError.Visibility = selected == null ? Visibility.Visible : Visibility.Collapsed;
        Restore.IsEnabled = selected == null || !selected.Parameters.SequenceEqual(estimate.Parameters);
        ranking.Text = (selected == null ? "Fit comparison using last valid values (lower is closer)   ·   " : "Fit comparison (lower is closer)   ·   ") +
            string.Join("     ", fits.OrderBy(f => f.KS).ThenBy(f => f.BinError)
            .Select((f, i) => $"{i+1}. {f.Family}{(f.Parameters.SequenceEqual(estimates.First(e => e.Family == f.Family).Parameters) ? "" : " (edited)")}  KS {f.KS:F3} / TV {f.BinError:F3}"));
        plot.Fit = selected;
        plot.Fits = fits;
        plot.InvalidateVisual();
        UpdateAction();
    }

    private void UpdateAction()
    {
        var target = Targets.SelectedItem as Target;
        Apply.IsEnabled = selected != null && target != null && Units.SelectedItem != null &&
            !workspace.Editor.Locked && ReferenceEquals(target.Element, workspace.Doc.Find(target.Element.Id));
        SaveFit.IsEnabled = selected != null && Units.SelectedItem != null && !workspace.Editor.Locked;
        ApplyFormula.IsEnabled = Formulas.SelectedItem is FormulaChoice && target != null && Units.SelectedItem != null &&
            !workspace.Editor.Locked && ReferenceEquals(target.Element, workspace.Doc.Find(target.Element.Id));
        if (selected == null) Status.Text = "";
        else if (workspace.Editor.Locked) Status.Text = "Wait for the run to finish before applying.";
        else if (Units.SelectedItem == null) Status.Text = "Choose the time unit used in the recording.";
        else if (target == null) Status.Text = "Save this fit for reuse, or choose a Create, Process or Station to apply it once.";
        else Status.Text = $"{sourceFit!.Describe()} → {target}. {sourceFit.Warning(target.Element.Type)}";
    }

    private void ApplySelected()
    {
        if (selected == null || Targets.SelectedItem is not Target target || Units.SelectedItem is not string unit) return;
        if (!ReferenceEquals(target.Element, workspace.Doc.Find(target.Element.Id)))
        {
            WorkspaceChanged();
            Status.Text = "The target changed. Select the current model element.";
            return;
        }
        var error = workspace.Editor.ApplyFit(target.Element.Id, selected.Family, Seconds(selected, unit));
        Status.Text = error ?? $"Applied {selected.Family}: {sourceFit!.Describe()} → {target}. {sourceFit.Warning(target.Element.Type)} Use Edit → Undo to revert.";
    }

    private void ApplyFormulaSelected()
    {
        if (Formulas.SelectedItem is not FormulaChoice choice || Targets.SelectedItem is not Target target || Units.SelectedItem is not string unit) return;
        if (!ReferenceEquals(target.Element, workspace.Doc.Find(target.Element.Id)))
        {
            WorkspaceChanged();
            Status.Text = "The target changed. Select the current model element.";
            return;
        }
        string formula = choice.Formula(Factor(unit));
        var error = workspace.Editor.ApplyFormula(target.Element.Id, formula);
        Status.Text = error ?? $"Applied {formula} seconds: {sourceFit!.Describe()} → {target}. {sourceFit.Warning(target.Element.Type)} Use Edit → Undo to revert.";
    }

    private void OpenSaveFit()
    {
        if (selected is not { } fit || sourceFit is not { } source || Units.SelectedItem is not string unit) return;
        var measure = (source.Gaps, source.Meaning) switch
        {
            (false, AnalysisMeasure.QueueWait) => DistributionMeasurement.QueueWait,
            (false, AnalysisMeasure.Elapsed) => DistributionMeasurement.Elapsed,
            _ => DistributionMeasurement.Other
        };
        var seconds = Seconds(fit, unit);
        long loadRevision = workspace.Editor.LoadRevision;
        string parameters = string.Join(" · ", fit.ParameterNames.Zip(seconds, (label, value) => $"{label} {value:G} s"));
        var preview = $"{fit.Family} · {parameters}\n{source.Describe()}";
        DistributionCatalog.EditName(this, "Save fit to model", "Save fit", "", preview, name =>
        {
            if (workspace.Editor.LoadRevision != loadRevision) return "The model changed. Reopen Save fit to model to use the current model.";
            var error = workspace.Editor.SaveDistribution(name, fit.Family, seconds, new(source.Describe(), measure), out _);
            if (error == null) Status.Text = $"Saved {name.Trim()}. Choose it in Create, Process or Station Properties.";
            return error;
        });
    }

    private static double Factor(string unit) => unit switch { "min" => 60, "h" => 3600, "ms" => .001, _ => 1 };

    private static double[] Seconds(AnalysisFit fit, string unit)
    {
        double factor = Factor(unit);
        return fit.Parameters.Select(parameter => parameter * factor).ToArray();
    }
}
