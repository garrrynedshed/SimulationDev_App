using System.Globalization;
using System.Windows;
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
    internal readonly TextBox Parameters = new();
    internal readonly Button Apply, SaveFit, ApplyFormula;
    internal readonly TextBlock Status = Ui.Say("", 13);
    private readonly TextBlock parameterLabel = Ui.Say("Parameters", 12), ranking = Ui.Say("", 13), tests = Ui.Say("", 12);
    private List<AnalysisFit> fits = [];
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
        plot.ToolTip = null;
        ranking.ToolTip = "Ranked by maximum empirical CDF distance (KS), then histogram total variation (TV), including tails. Smaller is closer. Descriptive scores use the fitting sample.";
        var row = new WrapPanel();
        void Add(UIElement caption, Control control, double width)
        {
            control.MinWidth = width;
            row.Children.Add(Ui.Stack(caption, control).With(new(0, 2, 10, 0)));
        }
        Add(Ui.Say("Fit family", 12), Families, 100);
        Add(parameterLabel, Parameters, 134);
        Add(Ui.Say("Recording unit", 12), Units, 70);
        Add(Ui.Say("Model target", 12), Targets, 170);
        Apply = Ui.Button("Apply", ApplySelected);
        Apply.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(Apply);
        SaveFit = Ui.Button("Save fit to model…", OpenSaveFit);
        SaveFit.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(SaveFit.With(new(6, 0, 0, 0)));
        Children.Add(row);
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
        Children.Add(Status);
        Units.ItemsSource = new[] { "s", "min", "h", "ms" };
        Families.SelectionChanged += (_, _) => { if (!resetting) SelectFamily(); };
        Parameters.TextChanged += (_, _) => { if (!resetting) PreviewEdit(); };
        Units.SelectionChanged += (_, _) => { if (!resetting) UpdateAction(); };
        Targets.SelectionChanged += (_, _) => { if (!resetting) UpdateAction(); };
        Formulas.SelectionChanged += (_, _) => { if (!resetting) UpdateAction(); };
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
            Families.ItemsSource = null;
            Formulas.ItemsSource = null;
            tests.Text = "";
            Parameters.Clear();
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
            Units.SelectedItem = known;
            if (reason != null) throw new FormatException(reason);
            if (known == null && !Units.IsEnabled) throw new FormatException($"‘{unit}’ is outside the supported time units.");
            fits = AnalysisFit.Rank(sorted);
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
        parameterLabel.Text = $"Parameters ({fit.ParameterNames})";
        Parameters.ToolTip = "Separate parameters with semicolons. Exponential uses the sample mean. Uniform uses the sample extrema. Triangular uses sample extrema and a mean-matched mode constrained to those bounds.";
        resetting = true;
        Parameters.Text = string.Join("; ", fit.Parameters.Select(v => v.ToString("R", CultureInfo.CurrentCulture)));
        resetting = false;
        PreviewEdit();
    }

    private void PreviewEdit()
    {
        if (Families.SelectedItem is not string family) return;
        try
        {
            var p = Parameters.Text.Split(';').Select(t =>
                double.TryParse(t.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value :
                throw new FormatException("Enter numbers separated by semicolons.")).ToArray();
            selected = AnalysisFit.Score(sorted, family, p);
            fits[fits.FindIndex(f => f.Family == family)] = selected;
            ranking.Text = "Descriptive fit (lower is closer)   ·   " + string.Join("     ", fits.OrderBy(f => f.KS).ThenBy(f => f.BinError)
                .Select((f, i) => $"{i+1}. {f.Family}  KS {f.KS:F3} / TV {f.BinError:F3}"));
        }
        catch (FormatException ex)
        {
            selected = null;
            ranking.Text = ex.Message;
        }
        plot.Fit = selected;
        plot.Fits = selected == null ? [] : fits;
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
        var preview = $"{fit.Family} ({fit.ParameterNames}) · {string.Join("; ", seconds.Select(value => value.ToString("G", CultureInfo.CurrentCulture)))} s\n{source.Describe()}";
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
