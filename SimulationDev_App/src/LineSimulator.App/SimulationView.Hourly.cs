using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LineSimulator.Model;

namespace LineSimulator.App;

public sealed partial class SimulationView
{
    private sealed record HourRow(int Hour, double? Staffed, double? Busy, long Count, double? Wait, double? Utilization)
    {
        public string Interval => $"{Hour:00}:00–{(Hour + 1) % 24:00}:00";
    }

    private FrameworkElement BuildHourlyResults(Words words)
    {
        var result = words.Result;
        var resources = result.HourlyResources.ToLookup(row => row.Key);
        var waits = result.HourlyWaits.ToLookup(row => row.Key);
        var selectors = new Grid();
        selectors.ColumnDefinitions.Add(new());
        selectors.ColumnDefinitions.Add(new());
        ComboBox Selector(string label, IEnumerable<string> keys, int column)
        {
            var choices = keys.Select(key => new KeyValuePair<string, string>(key, words.Name(key))).ToArray();
            var selector = new ComboBox { ItemsSource = choices, DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedIndex = 0 };
            AutomationProperties.SetName(selector, label);
            if (choices.Length > 0)
            {
                var field = Ui.Stack(Ui.Say(label, 12, Ui.Muted), selector).With(new(0, 2, 8, 6));
                Grid.SetColumn(field, column);
                selectors.Children.Add(field);
            }
            return selector;
        }
        // Put shift-based resources first so that changes in coverage are visible when the chart opens.
        var resourceKeys = resources.OrderByDescending(group => group.Where(row => row.ObservedHours > 0)
            .Select(row => Math.Round(row.StaffedUnitHours / row.ObservedHours, 6)).Distinct().Skip(1).Any())
            .ThenBy(group => words.Name(group.Key), StringComparer.CurrentCultureIgnoreCase).Select(group => group.Key);
        var resource = Selector("Resource", resourceKeys, 0);
        var wait = Selector("Wait measurement", waits.Select(group => group.Key), resources.Count == 0 ? 0 : 1);
        var charts = new StackPanel();
        var numbers = new Expander { Header = "Hourly data", Margin = new(0, 5, 0, 0) };
        void Draw()
        {
            reportResource = resource.SelectedValue as string;
            reportWait = wait.SelectedValue as string;
            var staff = resources[resource.SelectedValue as string ?? ""].ToDictionary(row => row.Hour);
            var observations = waits[wait.SelectedValue as string ?? ""].ToDictionary(row => row.Hour);
            var rows = Enumerable.Range(0, 24).Select(hour =>
            {
                staff.TryGetValue(hour, out var s);
                observations.TryGetValue(hour, out var w);
                return new HourRow(hour, s?.ObservedHours > 0 ? s.StaffedUnitHours / s.ObservedHours : null,
                    s?.ObservedHours > 0 ? s.BusyUnitHours / s.ObservedHours : null, w?.Count ?? 0,
                    w?.Count > 0 ? w.TotalWaitSeconds / w.Count / 60 : null,
                    s == null ? null : ResourceUtilization.Percent(s.BusyUnitHours, s.StaffedUnitHours));
            }).ToArray();
            charts.Children.Clear();
            if (staff.Count > 0)
            {
                charts.Children.Add(HourPlot(rows, "Staffing by clock hour", "Average units · Dark bars show units in use. Light bars show scheduled units.",
                    row => row.Busy, row => $"Mean busy {Value(row.Busy)}, mean staffed {Value(row.Staffed)}", row => row.Staffed));
                var peak = rows.MaxBy(row => row.Busy);
                if (peak?.Busy is > 0)
                {
                    string interpretation = $"Peak use for {words.Name((string)resource.SelectedValue)} occurs at {PeakHours(rows, row => row.Busy, peak.Busy.Value)}, averaging {peak.Busy:0.##} busy units.";
                    if (peak.Wait.HasValue && rows.Count(row => row.Busy == peak.Busy) == 1)
                        interpretation += $" Arrivals in this hour averaged {peak.Wait:0.##} min of wait across {peak.Count:N0} observations.";
                    charts.Children.Add(Ui.Say(interpretation, 13));
                }
                else if (peak?.Busy == 0)
                    charts.Children.Add(Ui.Say("This resource was idle throughout the measured hours.", 13));
                charts.Children.Add(HourPlot(rows, "Hourly resource utilization", "Utilization (%) · Share of staffed unit-hours in use",
                    row => row.Utilization, row => row.Utilization is double percent ? $"Utilization {percent:F2}%" : "No staffed unit-hours",
                    minimumScale: 100));
            }
            if (observations.Count > 0)
            {
                charts.Children.Add(HourPlot(rows, "Wait by arrival hour", "Mean wait (min) · Completed waits grouped by arrival hour",
                    row => row.Wait, row => $"Mean wait {Value(row.Wait)} min, {row.Count} completed waits"));
                var peak = rows.MaxBy(row => row.Wait);
                string summary = peak?.Wait is > 0
                    ? $"The highest mean wait was {peak.Wait:0.##} min for arrivals during {PeakHours(rows, row => row.Wait, peak.Wait.Value)}."
                    : peak?.Wait == 0 ? "Every recorded wait was zero." : "No completed waits were recorded for this measurement.";
                charts.Children.Add(Ui.Say(summary, 13));
            }
            else if (waits.Count == 0)
                charts.Children.Add(Ui.Say("To chart waits, set the arrival time and wait duration on a Data collection element.", 13, Ui.Muted));
            var hourlyData = Table(["Model clock hour", "Mean staffed units", "Mean busy units", "Completed waits", "Mean wait (min)", "Utilization (%)"],
                rows.Select(row => (false, new[] { row.Interval, Value(row.Staffed), Value(row.Busy),
                    waits.Count > 0 ? row.Count.ToString("N0") : "—", Value(row.Wait), UtilizationDisplay.Percent(staff.GetValueOrDefault(row.Hour)) })));
            AutomationProperties.SetName(hourlyData, "Hourly data table");
            numbers.Content = Ui.Stack(Ui.Say("Staffing averages are weighted by measured time. Hourly utilization uses the selected resource's staffed unit-hours during that clock hour across all measured days and repeats. Each completed wait counts once in its arrival hour. A dash means no measurement.", 12, Ui.Muted), hourlyData);
        }
        Draw();
        resource.SelectionChanged += (_, _) => Draw();
        wait.SelectionChanged += (_, _) => Draw();
        return Ui.Stack(selectors, charts, numbers);
    }

    private static string Value(double? value) => value?.ToString("0.##") ?? "—";

    private static string PeakHours(IEnumerable<HourRow> rows, Func<HourRow, double?> select, double peak)
    {
        var tied = rows.Where(row => select(row) == peak).Select(row => row.Interval).ToArray();
        return tied.Length == 24 ? "every hour" : string.Join(", ", tied);
    }

    private static FrameworkElement HourPlot(HourRow[] rows, string title, string legend, Func<HourRow, double?> value,
        Func<HourRow,string> description, Func<HourRow, double?>? capacity = null, double minimumScale = 1)
    {
        var scale = Math.Max(minimumScale, Math.Ceiling(rows.Max(row => Math.Max(value(row) ?? 0, capacity?.Invoke(row) ?? 0))));
        const int height = 58;
        var plot = new Grid { Height = height };
        var ticks = new Grid();
        foreach (var row in rows)
        {
            plot.ColumnDefinitions.Add(new());
            ticks.ColumnDefinitions.Add(new());
        }
        foreach (var row in rows)
        {
            var observed = value(row);
            var staffed = capacity?.Invoke(row);
            var cell = new Grid { Background = Ui.Panel, ToolTip = $"{row.Interval} · {description(row)}" };
            Grid.SetColumn(cell, row.Hour);
            plot.Children.Add(cell);
            void Bar(double? amount, Brush color, Thickness margin)
            {
                if (amount.HasValue)
                    cell.Children.Add(new Border { Background = color, Height = Math.Max(1, height * amount.Value / scale),
                        Margin = margin, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false });
            }
            Bar(staffed, Ui.Brush("#aac7d7"), new(1, 0, 1, 0));
            Bar(observed, capacity == null ? Ui.Simulated : Ui.Action, capacity == null ? new(1, 0, 1, 0) : new(3, 0, 3, 0));
            if (row.Hour % 4 == 0 || row.Hour == 23)
            {
                var tick = Ui.Say($"{row.Hour:00}", 11, Ui.Muted);
                Grid.SetColumn(tick, row.Hour);
                ticks.Children.Add(tick);
            }
        }
        var axes = new Grid();
        axes.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        axes.ColumnDefinitions.Add(new());
        var limits = new Grid { Height = height, Margin = new(0, 0, 5, 0) };
        limits.Children.Add(Ui.Say(scale.ToString("0"), 11, Ui.Muted));
        var zero = Ui.Say("0", 11, Ui.Muted);
        zero.VerticalAlignment = VerticalAlignment.Bottom;
        limits.Children.Add(zero);
        axes.Children.Add(limits);
        var bars = Ui.Stack(plot, ticks);
        Grid.SetColumn(bars, 1);
        axes.Children.Add(bars);
        limits.VerticalAlignment = VerticalAlignment.Top;
        return Ui.Stack(Ui.Heading(title, 15), Ui.Say(legend, 12, Ui.Muted), axes).With(new(0, 8, 0, 2));
    }
}
