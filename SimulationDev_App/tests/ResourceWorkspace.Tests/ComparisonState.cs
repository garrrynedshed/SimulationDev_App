using System.Windows;
using System.Windows.Controls;
using System.IO;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void ComparisonState(Workspace workspace, SimulationView view, Window window)
    {
        var dir = Directory.CreateTempSubdirectory("line-comparison-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "baseline.model");
            File.Copy(StudentExample.CurrentPath,path);
            workspace.Open(path);
            window.Show();
            void Finish(Task task)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(90)) { Pump(); Thread.Sleep(5); }
                Must(task.IsCompletedSuccessfully,"Scenario operation finished");
                Pump();
            }
            Finish(view.RunOrStopAsync());
            view.ShowDetails();
            var baseline = workspace.Finished;
            bool Has(string phrase) => Controls<TextBlock>(view).Any(t => t.Text.Contains(phrase));
            Finish(view.CompareScenarioAsync(StudentExample.EveningReliefPath));
            Must(Has("Scenario comparison"),"Initial comparison available");
            var missing = Path.Combine(dir.FullName, "missing.model");
            Finish(view.CompareScenarioAsync(missing));
            Must(Has("Could not compare missing.model") && Has("Scenario comparison") && baseline == workspace.Finished,
                "A failed replacement preserves both successful results");
            var pending = view.CompareScenarioAsync(StudentExample.EveningReliefPath);
            window.UpdateLayout();
            var stop = Controls<Button>(view).Single(b => Equals(b.Content,"Stop comparison"));
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Finish(pending);
            Must(Has("Comparison run stopped.") && Has("Scenario comparison"),"Cancellation preserves last comparison");
            var stale = view.CompareScenarioAsync(StudentExample.EveningReliefPath);
            workspace.Editor.SetValue("e1","count",new(1));
            Finish(stale);
            Must(!Has("Scenario comparison") && !workspace.ResultIsCurrent,"Editing baseline removes in-flight comparison");
            Console.WriteLine("PASS failed comparison replacement, cancel, baseline edit invalidation, and current-result isolation.");
        }
        finally { dir.Delete(true); }
    }
}
