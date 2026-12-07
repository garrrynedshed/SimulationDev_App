using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private sealed record ChartHour(int Hour, long CompletedWaits, double TotalWaitSeconds,
        double DoctorsStaffed, double DoctorsBusy, double GeneralNursesStaffed, double GeneralNursesBusy);
    private sealed record Cohort(long CompletedWaits, double MeanWaitMinutes);
    private sealed record ShiftStudy(string Model, string ArrivalFingerprint, ChartHour[] Hours, Cohort Evening,
        Cohort OtherHours, Cohort AllHours, string[] ChartInterpretations);

    private static void CompareEveningShifts(string baseline, string alternative, string evidence,
        Workspace workspace, SimulationView view, Window window)
    {
        var current = ReadChart(baseline);
        var relief = ReadChart(alternative);
        Must(current.ArrivalFingerprint == relief.ArrivalFingerprint, "Identical replayed arrivals and clinical attributes");
        Must(current.Hours.Zip(relief.Hours).All(p => p.First.CompletedWaits == p.Second.CompletedWaits),
            "Same completed first-doctor waits in every arrival hour");
        Must(Math.Abs(current.Hours.Sum(h => h.DoctorsStaffed) - relief.Hours.Sum(h => h.DoctorsStaffed)) < 1e-6,
            "Equal daily doctor-hours");
        Must(current.Hours.Zip(relief.Hours).All(p => Math.Abs(p.First.GeneralNursesStaffed - p.Second.GeneralNursesStaffed) < 1e-8),
            "Same scheduled general nursing coverage");
        Must(current.Evening.CompletedWaits == 978 && relief.Evening.MeanWaitMinutes < current.Evening.MeanWaitMinutes,
            "The alternative reduces the mean wait for the paired evening cohort");
        File.WriteAllText(evidence, JsonSerializer.Serialize(new
        {
            EveningDefinition = "Arrival clock hour from 17:00 inclusive to 20:00 exclusive.",
            Measure = "Minutes from arrival to first doctor contact, pooled by patient across the entire run.",
            Run = "One repeat at seed 2026. Two replays of the 28-day demand file followed by seven days to finish care.",
            Current = current, Alternative = relief
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS Native ED charts, current vs relief, evening {current.Evening.MeanWaitMinutes:F4} vs {relief.Evening.MeanWaitMinutes:F4} minutes ({relief.Evening.CompletedWaits} waits).");

        ShiftStudy ReadChart(string path)
        {
            var directory = Directory.CreateTempSubdirectory("LineSimulator-ED-Shift-");
            try
            {
                var copy = Path.Combine(directory.FullName, Path.GetFileName(path));
                File.Copy(path, copy);
                workspace.Open(copy);
                window.Show();
                var run = view.RunOrStopAsync();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (!run.IsCompleted && timer.Elapsed < TimeSpan.FromMinutes(2)) { Pump(); Thread.Sleep(10); }
                Must(run.IsCompletedSuccessfully && workspace.ResultIsCurrent, "Run completed for " + Path.GetFileName(path));
                view.ShowDetails();
                Pump();
                var finished = workspace.Finished!.Result;
                var selector = Controls<ComboBox>(view).Single(c => AutomationProperties.GetName(c) == "Resource");
                var waitSelector = Controls<ComboBox>(view).Single(c => AutomationProperties.GetName(c) == "Wait measurement");
                var attendance = workspace.Structure.KeyOf("e77");
                waitSelector.SelectedValue = attendance;
                selector.SelectedValue = workspace.Structure.KeyOf("e1");
                var expander = Controls<Expander>(view).Single(e => Equals(e.Header, "Hourly data"));
                expander.IsExpanded = true;
                Pump();
                var waits = finished.HourlyWaits.Where(w => w.Key == attendance).ToDictionary(w => w.Hour);
                var doctor = ReadResource("e1");
                var doctorSummary = Controls<TextBlock>(view).Single(t => t.IsVisible && t.Text.StartsWith("Peak use for Doctors")).Text;
                var nurse = ReadResource("e2");
                var hours = Enumerable.Range(0, 24).Select(h => new ChartHour(h, waits[h].Count, waits[h].TotalWaitSeconds,
                    doctor[h].Staffed, doctor[h].Busy, nurse[h].Staffed, nurse[h].Busy)).ToArray();

                var patients = Directory.GetFiles(directory.FullName, "*-attended.csv").Single();
                var observations = File.ReadLines(patients).Skip(1).Select(line => line.Split(','))
                    .GroupBy(fields => (int)(double.Parse(fields[3], CultureInfo.InvariantCulture) / 3600) % 24)
                    .ToDictionary(g => g.Key, g => g.Select(fields => double.Parse(fields[^1], CultureInfo.InvariantCulture)).ToArray());
                foreach (var h in hours)
                    Must(observations[h.Hour].Length == h.CompletedWaits &&
                        Math.Abs(observations[h.Hour].Sum() - h.TotalWaitSeconds) < .01, "Hourly chart agrees with individual patient records");
                var arrivals = Directory.GetFiles(directory.FullName, "*arrival.csv")
                    .SelectMany(file => File.ReadLines(file).Skip(1).Select(line => line.Split(',')))
                    .Select(fields => string.Join(",", fields.Where((_, index) => index != 2))).Order(StringComparer.Ordinal);
                var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", arrivals))));
                var sentences = Controls<TextBlock>(view).Where(t => t.IsVisible &&
                    (t.Text.StartsWith("Peak use") || t.Text.StartsWith("The highest mean wait"))).Select(t => t.Text).Prepend(doctorSummary).ToArray();
                Must(sentences.Length >= 3, "Doctor, nurse and wait interpretations available");
                return new ShiftStudy(Path.GetFileName(path), fingerprint, hours, Pool(hours.Where(h => h.Hour is >= 17 and < 20)),
                    Pool(hours.Where(h => h.Hour is < 17 or >= 20)), Pool(hours), sentences);

                (double Staffed, double Busy)[] ReadResource(string id)
                {
                    var key = workspace.Structure.KeyOf(id);
                    selector.SelectedValue = key;
                    Pump();
                    var grid = Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == "Hourly data table");
                    var cells = grid.Children.Cast<Border>().ToDictionary(b => (Grid.GetRow(b), Grid.GetColumn(b)),
                        b => ((TextBlock)b.Child).Text);
                    double Value(int h, int col) => double.Parse(cells[(h + 1, col)], CultureInfo.CurrentCulture);
                    var resource = finished.HourlyResources.Where(r => r.Key == key).OrderBy(r => r.Hour).ToArray();
                    Must(resource.Length == 24 && grid.RowDefinitions.Count == 25, "Chart contains every clock hour");
                    return resource.Select(r =>
                    {
                        var h = r.Hour;
                        var staffed = r.StaffedUnitHours / r.ObservedHours;
                        var busy = r.BusyUnitHours / r.ObservedHours;
                        var wait = waits[h];
                        Must(Math.Abs(Value(h, 1) - staffed) <= .005001 && Math.Abs(Value(h, 2) - busy) <= .005001 &&
                            Value(h, 3) == wait.Count && Math.Abs(Value(h, 4) - wait.TotalWaitSeconds / wait.Count / 60) <= .005001,
                            $"Displayed staffing, observed waits and mean agree with full-precision simulation for {id}, hour {h}");
                        return (staffed, busy);
                    }).ToArray();
                }
            }
            finally { directory.Delete(recursive: true); }
        }
        static Cohort Pool(IEnumerable<ChartHour> selected)
        {
            var hours = selected.ToArray();
            var count = hours.Sum(h => h.CompletedWaits);
            return new Cohort(count, hours.Sum(h => h.TotalWaitSeconds) / count / 60);
        }
    }
}
