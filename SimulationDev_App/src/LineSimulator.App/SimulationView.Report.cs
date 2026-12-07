using System.IO;
using System.Windows;
using System.Windows.Controls;
using LineSimulator.Model;
using Microsoft.Win32;

namespace LineSimulator.App;

public sealed partial class SimulationView
{
    private readonly TabItem reportTab = new() { Header = "Report analyzer", Padding = new(14, 4, 14, 5) };
    private string? reportResource, reportWait;

    private void RefreshReport()
    {
        if (!reportTab.IsSelected) return;
        var page = new StackPanel { Margin = new(16) };
        var export = Ui.Button("Export Word report…", () =>
        {
            var invalid = Path.GetInvalidFileNameChars();
            var stem = new string(workspace.Title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
            var chooser = new SaveFileDialog { Filter = "Word document (*.docx)|*.docx", DefaultExt = ".docx",
                AddExtension = true, FileName = stem + " report.docx", Title = "Export simulation report" };
            if (chooser.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                ExportReport(chooser.FileName);
                Say("Word report saved to " + chooser.FileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                MessageBox.Show(Window.GetWindow(this), ex.Message, "Could not export report", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }, "MainButton");
        export.IsEnabled = workspace.Doc.Elements.Count > 0 && workspace.State != RunState.Running && comparisonStop == null;
        var workbook = Ui.Button("Export Excel workbook…", () =>
        {
            var invalid = Path.GetInvalidFileNameChars();
            var stem = new string(workspace.Title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
            var chooser = new SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", DefaultExt = ".xlsx",
                AddExtension = true, FileName = stem + " results.xlsx", Title = "Export results workbook" };
            if (chooser.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                ExportWorkbook(chooser.FileName);
                Say("Excel workbook saved to " + chooser.FileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                MessageBox.Show(Window.GetWindow(this), ex.Message, "Could not export workbook", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        });
        workbook.IsEnabled = workspace.ResultIsCurrent && workspace.State != RunState.Running && comparisonStop == null;
        workbook.ToolTip = "The results of the current run, one sheet per kind of result, for calculating with.";
        page.Children.Add(Ui.Heading(workspace.Title, 20));
        var exports = Ui.Row(export, workbook.With(new(8, 0, 0, 0)));
        exports.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(exports.With(new(0, 8, 0, 12)));
        page.Children.Add(Ui.Heading("Report contents", 15));
        string results = workspace.ResultIsCurrent ? "Run results and graphs from Result details." :
            "Run the current model to include results and graphs.";
        page.Children.Add(Ui.Say($"Process flow from {workspace.Doc.Elements.Count} model elements. {results}"));
        if (workspace.ResultIsCurrent && comparisonRun != null)
            page.Children.Add(Ui.Say("Comparison scenario: " + comparisonName));
        page.Children.Add(Ui.Heading("Session activity", 15).With(new(0, 12, 0, 4)));
        foreach (var entry in workspace.ReportActivity)
            page.Children.Add(Ui.Say(entry).With(new(0, 0, 0, 4)));
        reportTab.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };
    }

    public void ExportReport(string path)
    {
        if (workspace.State == RunState.Running || comparisonStop != null)
            throw new InvalidOperationException("Wait for the simulation to finish before exporting.");
        if (workspace.Doc.Elements.Count == 0) throw new InvalidOperationException("Open or build a model to export its report.");
        var current = workspace.ResultIsCurrent ? new FinishedRun(workspace.Finished!.Result, workspace.Doc) : null;
        var comparison = current != null ? comparisonRun : null;
        var figures = current != null ? ReportGraphics.Build(current, comparison, reportResource, reportWait) : [];
        WordSimulationReport.Save(path, workspace.Title, workspace.Doc, workspace.ReportActivity, current,
            comparison, comparisonName, figures);
        workspace.RecordActivity("Exported a Microsoft Word report.");
        RefreshReport();
    }

    /// The current run's results, as an Excel workbook.
    public void ExportWorkbook(string path)
    {
        if (workspace.State == RunState.Running || comparisonStop != null)
            throw new InvalidOperationException("Wait for the simulation to finish before exporting.");
        if (!workspace.ResultIsCurrent) throw new InvalidOperationException("Run the current model to export its results.");
        ResultsWorkbook.Save(path, workspace.Doc, workspace.Finished!.Result);
        workspace.RecordActivity("Exported the results as an Excel workbook.");
        RefreshReport();
    }
}
