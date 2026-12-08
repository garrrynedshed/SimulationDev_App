using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

/// Arena's Process Analyzer: scenarios of the current model, each with its own values of the chosen controls, run with
/// the same random numbers, and each scenario's responses, with the best marked.
internal sealed class ScenarioWindow : Window
{
    private sealed record ResponseChoice(string Key, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly Workspace workspace;
    private readonly IReadOnlyList<ControlChoice> choices;
    private readonly WrapPanel boxes = new();
    private readonly DataGrid grid = new()
    {
        AutoGenerateColumns = true, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
        MinHeight = 120, MaxHeight = 260, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended
    };
    private readonly ComboBox responses = new() { MinWidth = 320 };
    private readonly CheckBox higher = new() { Content = "Higher is better", VerticalAlignment = VerticalAlignment.Bottom, Margin = new(12, 0, 12, 4) };
    private readonly TextBox tolerance = new() { Text = "0", MinWidth = 80 };
    private readonly TextBlock status = Ui.Say("", 13);
    private readonly StackPanel results = new();
    private readonly Dictionary<string, string> headers = [];
    private readonly Button run, stopButton, copy;
    private DataTable table = new();
    private List<ControlChoice> chosen = [];
    private IReadOnlyList<ScenarioRun> runs = [];
    private Structure? ranModel;
    private CancellationTokenSource? stop;
    private bool loading;

    internal ScenarioWindow(Workspace workspace)
    {
        this.workspace = workspace;
        Title = "Scenarios (Process Analyzer)";
        Width = 1000; Height = 760; MinWidth = 720; MinHeight = 540;
        FontFamily = Ui.Text;
        Background = Ui.Panel;
        choices = ProcessAnalyzer.Controls(workspace.Doc);

        var page = new StackPanel { Margin = new Thickness(18) };
        page.Children.Add(Ui.Heading("Scenarios"));
        page.Children.Add(Wrapped(Ui.Say("Each scenario runs the current model with its own values of the controls. Every scenario uses the run " +
            "settings' repeats and seed, so each repeat draws the same random numbers in every scenario, and the scenarios can be compared " +
            "repeat by repeat.", 13, Ui.Muted)).With(new(0, 2, 0, 10)));

        page.Children.Add(Ui.Say("Controls", 13, Ui.Ink, true));
        foreach (var choice in choices)
        {
            var box = new CheckBox
            {
                Content = $"{choice.Label} (now {Show(choice.Value)})", Tag = choice, Margin = new(0, 2, 18, 2),
                IsChecked = choice.Control.Field == "count" && workspace.Doc.Find(choice.Control.ElementId)?.Type == ElementTypes.Resource
            };
            box.Checked += (_, _) => ControlsChanged();
            box.Unchecked += (_, _) => ControlsChanged();
            boxes.Children.Add(box);
        }
        if (choices.Count == 0) page.Children.Add(Ui.Say("The model has no numbers to vary yet, such as a resource's count.", 13, Ui.Muted));
        page.Children.Add(new ScrollViewer { Content = boxes, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 2, 0, 10) });

        page.Children.Add(Ui.Say("Scenarios", 13, Ui.Ink, true));
        grid.AutoGeneratingColumn += (_, e) => e.Column.Header = headers.GetValueOrDefault(e.PropertyName, e.PropertyName);
        page.Children.Add(grid.With(new(0, 2, 0, 6)));
        var actions = new WrapPanel();
        actions.Children.Add(Ui.Button("Add scenario", AddScenario));
        actions.Children.Add(Ui.Button("Remove selected", RemoveSelected).With(new(6, 0, 0, 0)));
        actions.Children.Add(Ui.Button("Open…", OpenSet).With(new(18, 0, 0, 0)));
        actions.Children.Add(Ui.Button("Save…", SaveSet).With(new(6, 0, 0, 0)));
        run = Ui.Button("Run scenarios", async () => await RunScenarios());
        stopButton = Ui.Button("Stop", () => stop?.Cancel());
        stopButton.IsEnabled = false;
        actions.Children.Add(run.With(new(18, 0, 0, 0)));
        actions.Children.Add(stopButton.With(new(6, 0, 0, 0)));
        page.Children.Add(actions);
        page.Children.Add(status.With(new(0, 6, 0, 10)));

        page.Children.Add(Ui.Say("Responses", 13, Ui.Ink, true));
        var pick = new WrapPanel();
        pick.Children.Add(Ui.Stack(Ui.Say("Response", 12), responses));
        pick.Children.Add(higher);
        pick.Children.Add(Ui.Stack(Ui.Say("Tolerance, in the response's units", 12), tolerance));
        copy = Ui.Button("Copy all responses", CopyAll);
        copy.IsEnabled = false;
        copy.VerticalAlignment = VerticalAlignment.Bottom;
        pick.Children.Add(copy.With(new(12, 0, 0, 0)));
        page.Children.Add(pick);
        page.Children.Add(Wrapped(Ui.Say("The best scenario has the best mean. A scenario is marked with it unless a paired comparison shows it worse " +
            "by more than the tolerance, with the comparisons together at 95% confidence.", 12, Ui.Muted)).With(new(0, 4, 0, 6)));
        page.Children.Add(results);
        responses.SelectionChanged += (_, _) => ShowResults();
        higher.Checked += (_, _) => ShowResults();
        higher.Unchecked += (_, _) => ShowResults();
        tolerance.TextChanged += (_, _) => ShowResults();

        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        chosen = Checked();
        Rebuild([], [new Scenario("Base", [])]);
        Closed += (_, _) => stop?.Cancel();
    }

    private static TextBlock Wrapped(TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        return text;
    }

    private static string Show(double value) => value.ToString("0.####", CultureInfo.CurrentCulture);

    private string ResponseName(string response) => ranModel == null ? response : RunResponses.Name(ranModel, response);

    private List<ControlChoice> Checked() => [.. boxes.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (ControlChoice)b.Tag)];

    private void ControlsChanged()
    {
        if (loading) return;
        var before = chosen.Select(c => c.Control).ToList();
        var scenarios = Rows();
        chosen = Checked();
        Rebuild(before, scenarios);
    }

    // The scenarios as the grid holds them. A value the grid has not got is the model's.
    private List<Scenario> Rows()
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        return [.. table.Rows.Cast<DataRow>().Select(row => new Scenario(row["name"] as string ?? "",
            [.. chosen.Select((c, i) => row[$"c{i}"] is double v ? v : c.Value)]))];
    }

    // The grid, with a column for each chosen control. A scenario keeps its value for a control it had.
    private void Rebuild(IReadOnlyList<ScenarioControl> controls, IReadOnlyList<Scenario> scenarios)
    {
        table = new DataTable();
        headers.Clear();
        table.Columns.Add("name", typeof(string));
        headers["name"] = "Scenario";
        for (int i = 0; i < chosen.Count; i++)
        {
            table.Columns.Add($"c{i}", typeof(double));
            headers[$"c{i}"] = chosen[i].Label;
        }
        foreach (var scenario in scenarios)
        {
            var row = table.NewRow();
            row["name"] = scenario.Name;
            for (int i = 0; i < chosen.Count; i++)
            {
                int at = controls.ToList().IndexOf(chosen[i].Control);
                row[$"c{i}"] = at >= 0 && at < scenario.Values.Count ? scenario.Values[at] : chosen[i].Value;
            }
            table.Rows.Add(row);
        }
        grid.ItemsSource = table.DefaultView;
    }

    private void AddScenario()
    {
        var row = table.NewRow();
        row["name"] = $"Scenario {table.Rows.Count + 1}";
        for (int i = 0; i < chosen.Count; i++) row[$"c{i}"] = chosen[i].Value;
        table.Rows.Add(row);
    }

    private void RemoveSelected()
    {
        foreach (var row in grid.SelectedItems.OfType<DataRowView>().Select(view => view.Row).ToList()) table.Rows.Remove(row);
    }

    // The scenarios to run or save: each named, with a number for each control.
    private ScenarioSet? Read(out string problem)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        var scenarios = new List<Scenario>();
        foreach (DataRow row in table.Rows)
        {
            string name = (row["name"] as string ?? "").Trim();
            if (name == "")
            {
                problem = "Give each scenario a name.";
                return null;
            }
            var values = new double[chosen.Count];
            for (int i = 0; i < chosen.Count; i++)
            {
                if (row[$"c{i}"] is not double value)
                {
                    problem = $"{name}: enter a number for {chosen[i].Label}.";
                    return null;
                }
                values[i] = value;
            }
            scenarios.Add(new(name, values));
        }
        problem = scenarios.Count == 0 ? "Add a scenario." : "";
        return scenarios.Count == 0 ? null : new([.. chosen.Select(c => c.Control)], scenarios);
    }

    private async Task RunScenarios()
    {
        if (Read(out string problem) is not { } set)
        {
            status.Text = problem;
            return;
        }
        if (workspace.Problems.Count > 0)
        {
            status.Text = "The model has problems. Fix them before running scenarios.";
            return;
        }
        using var source = stop = new CancellationTokenSource();
        (run.IsEnabled, stopButton.IsEnabled, copy.IsEnabled) = (false, true, false);
        var doc = workspace.Doc;
        try
        {
            runs = await ProcessAnalyzer.RunAsync(doc, set, workspace.RunScenarioAsync,
                done => status.Text = done < set.Scenarios.Count ? $"Running scenario {done + 1} of {set.Scenarios.Count}…" : "", source.Token);
            ranModel = new Structure(doc);
            int failed = runs.Count(r => r.Problem != null);
            status.Text = failed == 0 ? $"Ran {runs.Count} scenarios." : $"Ran {runs.Count - failed} of {runs.Count} scenarios. The problems of the others are below.";
            ShowResponses();
        }
        catch (OperationCanceledException) { status.Text = "Stopped."; }
        catch (RunProblemException ex) { status.Text = ex.Message; }
        finally
        {
            stop = null;
            (run.IsEnabled, stopButton.IsEnabled, copy.IsEnabled) = (true, false, runs.Any(r => r.Result != null));
        }
    }

    private void ShowResponses()
    {
        string? before = (responses.SelectedItem as ResponseChoice)?.Key;
        var list = runs.FirstOrDefault(r => r.Result != null)?.Result!.Responses.Select(r => new ResponseChoice(r.Key, ResponseName(r.Key))).ToList() ?? [];
        responses.ItemsSource = list;
        responses.SelectedItem = list.Find(r => r.Key == before) ?? list.FirstOrDefault();
        ShowResults();
    }

    private void ShowResults()
    {
        results.Children.Clear();
        if (responses.SelectedItem is not ResponseChoice response) return;
        if (!double.TryParse(tolerance.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double within) || !(within >= 0))
        {
            results.Children.Add(Ui.Say("Enter a tolerance of 0 or more.", 13));
            return;
        }
        var best = ProcessAnalyzer.Best(runs, response.Key, higher.IsChecked == true, within).ToHashSet();
        var rows = runs.Select((r, i) => r.Response(response.Key) is { } values && Estimate.Of(values) is var e
            ? new[] { r.Scenario.Name, Show(e.Mean), e.HasInterval ? Show((e.High - e.Low) / 2) : "", Show(values.Min()), Show(values.Max()), best.Contains(i) ? "Best" : "" }
            : [r.Scenario.Name, r.Problem ?? "Not observed in every repeat.", "", "", "", ""]).ToList();
        results.Children.Add(Table(["Scenario", "Average", "Half width (95%)", "Lowest repeat", "Highest repeat", "Among the best"], rows));
    }

    private static Grid Table(string[] heads, IReadOnlyList<string[]> rows)
    {
        var table = new Grid();
        for (int i = 0; i < heads.Length; i++) table.ColumnDefinitions.Add(new() { Width = i == 0 ? new(1.6, GridUnitType.Star) : new(1, GridUnitType.Star) });
        foreach (var (cells, index) in rows.Prepend(heads).Select((cells, index) => (cells, index)))
        {
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int i = 0; i < cells.Length; i++)
            {
                var text = Wrapped(Ui.Say(cells[i], index == 0 ? 12 : 13, index == 0 ? Ui.Muted : Ui.Ink, index == 0 || i == 0));
                var cell = new Border { BorderBrush = Ui.Line, BorderThickness = new(0, 0, 0, 1), Background = Ui.White, Padding = new(8, 4, 8, 4), Child = text };
                Grid.SetRow(cell, index);
                Grid.SetColumn(cell, i);
                table.Children.Add(cell);
            }
        }
        return table;
    }

    // Every scenario's control values and responses, tab separated, for a spreadsheet.
    private void CopyAll()
    {
        var keys = runs.FirstOrDefault(r => r.Result != null)?.Result!.Responses ?? [];
        var text = new StringBuilder();
        text.AppendLine(string.Join('\t', new[] { "Scenario" }.Concat(chosen.Select(c => c.Label)).Concat(keys.Select(k => ResponseName(k.Key)))));
        foreach (var r in runs)
            text.AppendLine(string.Join('\t', new[] { r.Scenario.Name }.Concat(r.Scenario.Values.Select(Show))
                .Concat(keys.Select(k => r.Response(k.Key) is { } values ? Show(values.Average()) : ""))));
        Clipboard.SetText(text.ToString());
        status.Text = "Copied every scenario's responses. Paste them into a spreadsheet.";
    }

    private void SaveSet()
    {
        if (Read(out string problem) is not { } set)
        {
            status.Text = problem;
            return;
        }
        var dialog = new SaveFileDialog { Title = "Save scenarios", Filter = "Scenarios (*.scenarios)|*.scenarios|All files (*.*)|*.*", DefaultExt = ".scenarios" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, ProcessAnalyzer.Save(set));
            status.Text = $"Saved {set.Scenarios.Count} scenarios.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status.Text = $"Could not save the scenarios. {ex.Message}"; }
    }

    private void OpenSet()
    {
        var dialog = new OpenFileDialog { Title = "Open scenarios", Filter = "Scenarios (*.scenarios)|*.scenarios|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        ScenarioSet set;
        try { set = ProcessAnalyzer.Load(File.ReadAllText(dialog.FileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            status.Text = $"Could not open the scenarios. {ex.Message}";
            return;
        }
        loading = true;
        foreach (var box in boxes.Children.OfType<CheckBox>()) box.IsChecked = set.Controls.Contains(((ControlChoice)box.Tag).Control);
        loading = false;
        chosen = Checked();
        Rebuild(set.Controls, set.Scenarios);
        int missing = set.Controls.Count(c => !chosen.Any(choice => choice.Control == c));
        status.Text = $"Opened {set.Scenarios.Count} scenarios." + (missing == 0 ? "" : $" {missing} of their controls are not in this model, and were left out.");
    }
}
