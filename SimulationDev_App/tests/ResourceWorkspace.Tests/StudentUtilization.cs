using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void StudentUtilization(string caseDirectory, Workspace workspace, SimulationView view, Window window)
    {
        var study = Path.Combine(caseDirectory, "evening-shift-comparison");
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(study, "hourly-results.json")));
        var evidence = new List<object>();
        var patientEvidence = new List<object>();
        foreach (var scenario in new[] { "Current", "Alternative" })
        {
            var data = reference.RootElement.GetProperty(scenario);
            var hours = data.GetProperty("Hours").Deserialize<ChartHour[]>()!;
            var model = data.GetProperty("Model").GetString()!;
            var directory = Directory.CreateTempSubdirectory("student-utilization-");
            try
            {
                string copy = Path.Combine(directory.FullName, model);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", model), copy);
                workspace.Open(copy);
                Must(workspace.Problems.Count == 0, "ED utilization collectors validate");
                window.Show();
                var run = view.RunOrStopAsync();
                Until(() => run.IsCompleted, "Year 5 run completed");
                run.GetAwaiter().GetResult();
                Must(workspace.ResultIsCurrent && workspace.Finished!.Result.CsvErrors.Count == 0, "Complete result and recording");
                view.ShowDetails();
                Pump();
                var observations = File.ReadAllLines(Directory.GetFiles(directory.FullName, "*-outcomes.csv").Single());
                Must(observations.Length == 4913, "All 4,912 patient outcomes recorded");
                var columns = observations[0].Split(',');
                int Index(string key) => Array.IndexOf(columns, key);
                var visit = workspace.Finished!.Result.Visits.Single(v => v.Key == workspace.Structure.KeyOf("e96"));
                double totalWait = 0, stay = 0, contact = 0, queues = 0, residual = 0;
                foreach (string raw in observations.Skip(1))
                {
                    var row = raw.Split(',');
                    double Num(string key) => double.Parse(row[Index(key)], CultureInfo.InvariantCulture);
                    bool Recorded(string key) => row[Index(key)].Length > 0;
                    double queue = Num("EDQueueWait");
                    double remaining = 0;
                    if (Num("Acuity") > 2)
                    {
                        // Both return routes end at internal waiting. An X-ray patient travels 45 s
                        // after scan completion. Others travel 35 s after their draw or first exam.
                        double arrival = Recorded("ScanEnd") ? Num("ScanEnd") + 45 :
                            (Recorded("BloodEnd") ? Num("BloodEnd") : Num("LabReady")) + 35;
                        Must(Math.Abs(arrival - Num("ResultWaitStart")) < .00001, "Patient arrived at the diagnostic wait");
                        remaining = Math.Max(0, Num("LabReady") - arrival);
                    }
                    Must(queue >= 0 && Math.Abs(Num("EDSystemWait") - queue - remaining) < .00001, "Nonoverlapping patient waits");
                    double elapsed = Num("Time (s)") - Num("Arrived");
                    Must(Math.Abs(elapsed - Num("LOS")) < .00001 && elapsed >= queue + remaining - .00001, "Arrival-to-exit duration");
                    queues += queue;
                    residual += remaining;
                    totalWait += queue + remaining;
                    stay += elapsed;
                    contact += Num("DoctorFirst") - Num("Arrived");
                }
                int count = observations.Length - 1;
                Must(visit.Count == count && visit.FirstContactCount == count && Math.Abs(visit.WaitSeconds - totalWait) < .01 &&
                    Math.Abs(visit.StaySeconds - stay) < .01 && Math.Abs(visit.FirstContactSeconds - contact) < .01,
                    "Report visit totals agree with patient records");
                double Minutes(double seconds) => seconds / (60 * count);
                patientEvidence.Add(new { Scenario = scenario, CompletedVisits = count, MeanDoorToDoctorMinutes = Minutes(contact),
                    MeanTotalWaitMinutes = Minutes(totalWait), MeanQueueMinutes = Minutes(queues),
                    MeanResidualLabMinutes = Minutes(residual), MeanArrivalToExitMinutes = Minutes(stay) });
                var last = observations[^1].Split(',');
                double duration = double.Parse(last[1], CultureInfo.InvariantCulture) / 3600;
                var selector = Controls<ComboBox>(view).Single(c => AutomationProperties.GetName(c) == "Resource");
                var expander = Controls<Expander>(view).Single(e => Equals(e.Header, "Hourly data"));
                expander.IsExpanded = true;
                Pump();
                Grid GridNamed(string name) => Controls<Grid>(view).Single(g => AutomationProperties.GetName(g) == name);
                static Dictionary<(int, int), string> Cells(Grid grid) => grid.Children.OfType<Border>()
                    .ToDictionary(b => (Grid.GetRow(b), Grid.GetColumn(b)), b => ((TextBlock)b.Child).Text);
                var summary = Cells(GridNamed("Resource utilization summary"));
                foreach (var role in new[] { "Doctors", "General nurses" })
                {
                    bool doctor = role == "Doctors";
                    string key = workspace.Structure.KeyOf(doctor ? "e1" : "e2");
                    string name = role + " by shift";
                    double Staff(ChartHour h) => doctor ? h.DoctorsStaffed : h.GeneralNursesStaffed;
                    double Busy(ChartHour h) => doctor ? h.DoctorsBusy : h.GeneralNursesBusy;
                    double overall = 100 * hours.Sum(Busy) / hours.Sum(Staff);
                    int resourceRow = summary.Single(c => c.Key.Item2 == 0 && c.Value == name).Key.Item1;
                    static double Display(string text) => double.Parse(text.TrimEnd('%'), CultureInfo.CurrentCulture);
                    Must(Math.Abs(Display(summary[(resourceRow, 3)]) - overall) < .00501, "Summary equals ratio of staff-hours: " + name);
                    selector.SelectedValue = key;
                    Pump();
                    var hourly = Cells(GridNamed("Hourly data table"));
                    foreach (var h in hours)
                        Must(Math.Abs(Display(hourly[(h.Hour + 1, 5)]) - 100 * Busy(h) / Staff(h)) < .00501, $"{name} display, {h.Hour}:00");

                    // Full-run busy time is already complete at the final discharge. Truncate the
                    // independent scheduled exposure to this exact collection time for each ratio.
                    var values = new List<object>();
                    foreach (int? hour in new int?[] { null, 18 })
                    {
                        string heading = role + (hour == null ? " utilization to date (%)" : " 18h utilization to date (%)");
                        int column = Array.IndexOf(columns, heading);
                        Must(column >= 0, "Utilization heading: " + heading);
                        double actual = double.Parse(last[column], CultureInfo.InvariantCulture);
                        var selected = hours.Where(h => hour == null || h.Hour == hour).ToArray();
                        double staffed = selected.Sum(h => Staff(h) * (Math.Floor(duration / 24) + Math.Clamp(duration % 24 - h.Hour, 0, 1)));
                        double expected = 100 * selected.Sum(Busy) * 63 / staffed;
                        Must(Math.Abs(actual - expected) < .000001, $"Function {heading}: {actual} vs {expected}");
                        if (hour != null)
                            Must(observations.Skip(1).Where(line => double.Parse(line.Split(',')[1], CultureInfo.InvariantCulture) < 18 * 3600)
                                .All(line => line.Split(',')[column].Length == 0), "Hour with no exposure exports a blank");
                        values.Add(new { Column = heading, LastPatientPercent = actual, IndependentExpected = expected });
                    }
                    var peak = hours.MaxBy(h => Busy(h) / Staff(h))!;
                    evidence.Add(new { Scenario = scenario, Resource = name, SummaryPercent = overall, PeakHour = peak.Hour,
                        PeakPercent = 100 * Busy(peak) / Staff(peak), VerifiedHourlyRows = hours.Length,
                        PatientRows = observations.Length - 1, LastPatientSimulatedHours = duration, CollectionColumns = values });
                }
            }
            finally { directory.Delete(true); }
        }
        File.WriteAllText(Path.Combine(study, "student-utilization-check.json"), JsonSerializer.Serialize(new { Resources = evidence, CompletedVisits = patientEvidence }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("PASS: 4 summary ratios, 96 hourly percentages and 8 final patient collection fields across both modeled rosters.");
    }
}
