using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Analysis.Tests")]

namespace LineSimulator.App;

internal sealed class AnalysisWindow : Window
{
    internal sealed record Output(string Name, string Path, bool Arrival, string[] SourceColumns)
    {
        public override string ToString() => $"{Name}  ·  {Path}";
    }
    private readonly Workspace workspace;
    internal readonly ComboBox Files = new(), Column = new(), Graph = new(), Repeat = new(), Mode = new();
    internal readonly CheckBox Arrival = new() { Content = "Each row records an admitted arrival at Create" };
    private readonly TextBlock source = Ui.Say("Open a recording or select an existing collection output.");
    internal readonly TextBlock Summary = Ui.Say("");
    private readonly AnalysisPlot plot = new();
    internal readonly AnalysisFitPanel FitPanel;
    private readonly ListView frequencies = new();
    private readonly TextBlock note = Ui.Say("", 13, Ui.Muted);
    private AnalysisRecording? data;
    private Output? origin;
    private bool updating;

    internal AnalysisWindow(Workspace workspace)
    {
        this.workspace = workspace;
        FitPanel = new AnalysisFitPanel(workspace, plot);
        workspace.Changed += FitPanel.WorkspaceChanged;
        Closed += (_, _) => workspace.Changed -= FitPanel.WorkspaceChanged;
        Title = "Recording analysis";
        Width = 960; Height = 670; MinWidth = 640; MinHeight = 510;
        FontFamily = Ui.Text;
        Background = Ui.Panel;
        var layout = new DockPanel { Margin = new Thickness(18) };
        var controls = new StackPanel();
        var scroll = new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SizeChanged += (_, _) => scroll.MaxHeight = Math.Max(200, ActualHeight - 260);
        DockPanel.SetDock(scroll, Dock.Top);
        layout.Children.Add(scroll);
        var fileRow = new DockPanel();
        var browse = Ui.Button("Open CSV…", () =>
        {
            var dialog = new OpenFileDialog { Filter = "Simulator recordings (*.csv)|*.csv|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) == true) OpenRecording(dialog.FileName);
        });
        DockPanel.SetDock(browse, Dock.Left);
        fileRow.Children.Add(browse);
        var catalog = Ui.Button("Saved distributions…", () => DistributionCatalog.Open(this, workspace));
        DockPanel.SetDock(catalog, Dock.Right);
        fileRow.Children.Add(catalog.With(new(8, 0, 0, 0)));
        Files.Margin = new Thickness(12, 0, 0, 0);
        Files.ToolTip = "Existing CSV outputs configured in the current model";
        Files.DropDownOpened += (_, _) => RefreshOutputs();
        Files.SelectionChanged += (_, _) => { if (Files.SelectedItem is Output output) OpenRecording(output.Path, output); };
        fileRow.Children.Add(Files);
        controls.Children.Add(Ui.Say("Recording file or current-model output", 13));
        controls.Children.Add(fileRow);
        controls.Children.Add(source.With(new(0, 7, 0, 8)));
        var choices = new WrapPanel();
        void Choice(string label, ComboBox picker, double width)
        {
            picker.MinWidth = width;
            choices.Children.Add(Ui.Stack(Ui.Say(label, 12), picker).With(new(0, 0, 12, 7)));
        }
        Choice("Column / timestamp", Column, 145);
        Choice("Observations", Mode, 140);
        Choice("Graph", Graph, 145);
        Choice("Repeat", Repeat, 135);
        controls.Children.Add(choices);
        controls.Children.Add(Arrival);
        controls.Children.Add(Summary.With(new(0, 8, 0, 2)));
        controls.Children.Add(note.With(new(0, 0, 0, 8)));
        controls.Children.Add(FitPanel);
        var grid = new Grid();
        grid.Children.Add(plot);
        grid.Children.Add(frequencies);
        var table = new GridView();
        foreach (var (label, field) in new[] { ("Category", "Category"), ("Count", "Count"), ("Share", "Share"), ("Relative to largest", "Bar") })
            table.Columns.Add(new GridViewColumn { Header = label, DisplayMemberBinding = new System.Windows.Data.Binding(field) });
        frequencies.View = table;
        frequencies.Visibility = Visibility.Collapsed;
        layout.Children.Add(grid);
        Content = layout;

        Mode.ItemsSource = new[] { "Column values", "Timestamp gaps" };
        Graph.ItemsSource = new[] { "Histogram", "Empirical CDF", "Time series", "Category frequency", "Distribution fit" };
        Mode.SelectedIndex = Graph.SelectedIndex = 0;
        Column.SelectionChanged += (_, _) => { if (!updating) ChooseColumn(); };
        foreach (var picker in new[] { Mode, Graph, Repeat }) picker.SelectionChanged += (_, _) => Render();
        Arrival.Click += (_, _) => Render();
        RefreshOutputs();
    }

    internal void RefreshOutputs()
    {
        var files = new List<Output>();
        string dir = workspace.CsvDirectory;
        foreach (var block in workspace.Doc.Elements.Where(e => e.Type == "collection"))
        {
            string file = block.Choice("csvFile").Trim();
            try
            {
                string path = Path.GetFullPath(file, dir);
                if (!File.Exists(path) || !Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)) continue;
                var inputs = workspace.Doc.Elements.Where(e => e.To.Contains(block.Id)).ToList();
                var columns = block.Choice("columns").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string[] names = ["Repeat", "TimeNow", "Part", .. columns.Select(c => c.Split('|')[0].Trim())];
                files.Add(new(block.DisplayName, path, inputs.Count > 0 && inputs.All(e => e.Type == "create"), names));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { }
        }
        Files.ItemsSource = files;
        Files.ToolTip = files.Count == 0 ? "No existing collection outputs for the current model." : "Choose a collection output";
    }

    internal void OpenRecording(string path, Output? output = null)
    {
        updating = true;
        try
        {
            data = null;
            FitPanel.Reset();
            plot.Values = null;
            plot.InvalidateVisual();
            frequencies.ItemsSource = null;
            frequencies.Visibility = Visibility.Collapsed;
            Column.ItemsSource = Repeat.ItemsSource = null;
            note.Text = "";
            source.Text = output == null ? path : $"{output.Name}   ·   {path}";
            if (output == null) Files.SelectedIndex = -1;
            origin = output;
            Arrival.IsChecked = output?.Arrival == true;
            Arrival.IsEnabled = output == null;
            data = AnalysisRecording.Read(path);
            Column.ItemsSource = data.Headers;
            Column.SelectedIndex = 1;
            Repeat.ItemsSource = new[] { "All (pooled)" }.Concat(data.Rows.Select(r => r.Repeat).Distinct().Order().Select(r => r.ToString())).ToArray();
            Repeat.SelectedIndex = 0;
            Mode.SelectedIndex = Graph.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        { Summary.Text = $"Could not analyze recording. {ex.Message}"; }
        finally { updating = false; }
        Render();
    }

    private void ChooseColumn()
    {
        if (data == null || Column.SelectedIndex < 0) return;
        bool anyText = data.Rows.Any(r => !string.IsNullOrWhiteSpace(r.Cells[Column.SelectedIndex]) &&
            data.Number(r.Cells[Column.SelectedIndex]) == null);
        if (anyText) Graph.SelectedIndex = (int)AnalysisView.CategoryFrequency;
        else if (Graph.SelectedIndex == (int)AnalysisView.CategoryFrequency) Graph.SelectedIndex = 0;
        Render();
    }

    private void Render()
    {
        if (updating || data == null || Column.SelectedIndex < 0) return;
        int c = Column.SelectedIndex;
        var view = (AnalysisView)Graph.SelectedIndex;
        bool series = view == AnalysisView.TimeSeries, categories = view == AnalysisView.CategoryFrequency;
        if (series && Repeat.SelectedIndex == 0 && Repeat.Items.Count > 1) { Repeat.SelectedIndex = 1; return; }
        int? repeat = Repeat.SelectedIndex > 0 ? int.Parse((string)Repeat.SelectedItem) : null;
        bool gaps = Mode.SelectedIndex == 1 && !categories;
        Mode.IsEnabled = !categories;
        Arrival.Visibility = gaps ? Visibility.Visible : Visibility.Collapsed;
        string heading = data.Headers[c];
        var meaning = AnalysisFitSource.Classify(heading, origin?.SourceColumns.ElementAtOrDefault(c));
        bool admitted = Arrival.IsChecked == true && (origin == null || meaning == AnalysisMeasure.Timestamp);
        string gapLabel = admitted ? "Admitted interarrival gaps" : c == 1 ? "Passage gaps" : "Selected timestamp gaps";
        string metric = gaps ? gapLabel + $" · {heading}" : heading;
        string scope = repeat.HasValue ? $"Repeat {repeat}" : "Pooled observations across repeats";
        string unit = heading.EndsWith(')') && heading.LastIndexOf('(') is var k && k >= 0 ? heading[(k + 1)..^1] : "unit unspecified";
        note.Text = gaps ? "Differences use adjacent records within each repeat. Each repeat starts at its first recorded event and ends at its last. Missing timestamps break the sequence." +
            (admitted ? " Blocking can delay admission relative to source demand." : "") :
            "Each recorded passage has equal weight.";
        FitPanel.Reset();
        plot.Values = null;
        frequencies.Visibility = categories ? Visibility.Visible : Visibility.Collapsed;
        plot.Visibility = categories ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            if (categories)
            {
                var rows = data.Rows.Where(r => !repeat.HasValue || r.Repeat == repeat).Select(r => r.Cells[c]).ToArray();
                var groups = rows.Where(s => !string.IsNullOrWhiteSpace(s)).GroupBy(s => s).Select(g => (Category: g.Key, Count: g.Count()))
                    .OrderByDescending(g => g.Count).ThenBy(g => g.Category, StringComparer.Ordinal).ToList();
                int n = groups.Sum(g => g.Count);
                frequencies.ItemsSource = groups.Select(g => new { g.Category, g.Count, Share = $"{(double)g.Count/n:P1}",
                    Bar = new string('■', (int)Math.Ceiling(24.0*g.Count/groups[0].Count)) }).ToList();
                Summary.Text = $"{scope}   ·   {heading}   ·   n = {n}   ·   Missing = {rows.Length - n}";
                return;
            }
            var values = data.Values(c, repeat, gaps, series);
            int count = values.Sorted.Length;
            Summary.Text = $"{scope}   ·   {metric}   ·   n = {count} {(gaps ? "completed gaps" : "passages")}   ·   Missing / invalid rows = {values.Missing}";
            if (view == AnalysisView.DistributionFit)
            {
                string? reason = c == 0 || c == 2 && heading.Equals("Part", StringComparison.OrdinalIgnoreCase)
                    ? "Choose a duration column or timestamp gaps." : !gaps && meaning == AnalysisMeasure.Timestamp
                    ? "Choose Timestamp gaps to fit event times." : null;
                var sourceFit = new AnalysisFitSource(metric, gaps, scope, meaning);
                FitPanel.ShowFits(values.Sorted, unit, reason, sourceFit);
            }
            if (count == 0) { Summary.Text += "   ·   No usable observations"; return; }
            Summary.Text += $"\nMean {values.Mean:G6}   ·   Median {values.Median:G6}   ·   p95 {values.P95:G6}   ({unit})";
            Summary.ToolTip = "Median averages the middle pair. p95 is the smallest observation with cumulative frequency at least 95%.";
            plot.Values = values;
            plot.View = view;
            plot.XLabel = series ? "Simulation time (s)" : metric;
            plot.YLabel = series ? metric : view is AnalysisView.Histogram or AnalysisView.DistributionFit ? "Observations (count)" : "Empirical cumulative probability";
        }
        catch (InvalidDataException ex) { Summary.Text = ex.Message; }
        finally { plot.InvalidateVisual(); }
    }
}
