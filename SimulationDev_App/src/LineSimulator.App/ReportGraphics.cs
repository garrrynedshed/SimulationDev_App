using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed record ReportFigure(string Title, string Description, byte[] Png, int Width, int Height);

internal static class ReportGraphics
{
    private const int Width = 680;
    private static readonly Brush Ink = Brushes.Black;
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(79, 93, 102));
    private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(210, 215, 220));
    private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(11, 90, 134));
    private static readonly Brush Light = new SolidColorBrush(Color.FromRgb(181, 206, 219));
    private static readonly Brush Purple = new SolidColorBrush(Color.FromRgb(75, 63, 143));

    internal static IReadOnlyList<ReportFigure> Build(FinishedRun current, FinishedRun? comparison = null,
        string? resourceKey = null, string? waitKey = null)
    {
        var figures = new List<ReportFigure>();
        var structure = new Structure(current.Doc);
        var other = comparison == null ? null : new Structure(comparison.Doc);
        var result = current.Result;
        var resources = result.HourlyResources.GroupBy(row => row.Key)
            .OrderByDescending(group => group.Where(row => row.ObservedHours > 0)
                .Select(row => Math.Round(row.StaffedUnitHours / row.ObservedHours, 6)).Distinct().Skip(1).Any())
            .ThenBy(group => structure.ByKey(group.Key)?.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        var staffing = resources.FirstOrDefault(group => group.Key == resourceKey) ?? resources.FirstOrDefault();
        if (staffing != null && structure.ByKey(staffing.Key) is {} resource)
        {
            var matched = comparison == null ? null : OtherKey(resource, comparison.Result.HourlyResources.Select(r => r.Key), false);
            var second = comparison?.Result.HourlyResources.Where(r => r.Key == matched).ToArray() ?? [];
            double sharedScale = staffing.Concat(second).Where(row => row.ObservedHours > 0)
                .Select(row => Math.Max(row.StaffedUnitHours, row.BusyUnitHours) / row.ObservedHours).DefaultIfEmpty().Max();
            figures.Add(Staffing(resource.DisplayName, staffing, comparison == null ? "" : "Current scenario. ", sharedScale));
            if (second.Length > 0)
                figures.Add(Staffing(resource.DisplayName, second, "Comparison scenario. ", sharedScale));
            figures.Add(Hourly($"Hourly resource utilization — {resource.DisplayName}",
                "Each bar shows busy unit-hours as a percentage of staffed unit-hours for that clock hour. A gap marks zero staffed unit-hours.",
                "Utilization (%)", UtilizationByHour(staffing), second.Length > 0 ? UtilizationByHour(second) : null,
                second.Length > 0 ? "Current" : "Utilization", "Comparison", false, 100));
        }
        var waits = result.HourlyWaits.GroupBy(row => row.Key).ToList();
        var wait = waits.FirstOrDefault(group => group.Key == waitKey) ?? waits.FirstOrDefault();
        foreach (var measurementWait in waits.Where(g => g == wait || result.Visits.Any(v => v.Key == g.Key)))
        {
            if (structure.ByKey(measurementWait.Key) is not {} measurement) continue;
            var left = WaitValues(measurementWait);
            var caption = $"{measurementWait.Sum(r => r.Count):N0} completed waits in the current run, grouped by arrival hour. Empty hours have no recorded waits.";
            double?[]? right = null;
            if (comparison != null && OtherKey(measurement, comparison.Result.HourlyWaits.Select(r => r.Key), true) is {} matched)
            {
                var series = comparison.Result.HourlyWaits.Where(r => r.Key == matched).ToArray();
                right = WaitValues(series);
                caption += $" The comparison includes {series.Sum(r => r.Count):N0} completed waits.";
            }
            string title = measurement.Choice("completedVisit") == "yes"
                ? $"Cumulative patient wait by arrival hour — {measurement.DisplayName}"
                : $"Wait by arrival hour — {measurement.DisplayName}";
            figures.Add(Hourly(title, caption, "Mean wait (minutes)",
                left, right, right == null ? "Mean wait" : "Current", "Comparison", false));
        }
        if (figures.Count == 0)
        {
            var stations = result.Stations.OrderByDescending(row => row.Working).Take(8).ToList();
            if (stations.Count > 0)
                figures.Add(Ranked("Station working time", $"Share of measured time spent working. Showing {stations.Count} of {result.Stations.Count} stations in descending order.",
                    stations.Select(row => (structure.ByKey(row.Key)?.DisplayName ?? row.Key, row.Working * 100)).ToArray(), true));
            else
                figures.Add(Ranked("Entities across the run", "Counts across baseline repeats, including warm-up.",
                    [("Entered", result.PartsIn), ("Exited", result.PartsOut), ("Inside at end", result.PartsInside),
                        .. result.PartsEnded + result.PartsInBatches > 0 ? new (string, double)[] { ("Ended in batches", result.PartsEnded), ("Held in batches", result.PartsInBatches) } : []], false));
        }
        return figures;

        string? OtherKey(Element left, IEnumerable<string> keys, bool matchWait)
        {
            var found = keys.Distinct().Where(k => other?.ByKey(k) is {} right &&
                string.Equals(left.Name.Trim(), right.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (!matchWait || WaitMapping(left) == WaitMapping(right))).Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }
    }

    private static (string, string) WaitMapping(Element element)
    {
        string arrival = element.Choice("hourlyArrival").Trim();
        return arrival.Length == 0 ? ("Arrived", "DoctorWait") : (arrival, element.Choice("hourlyWait").Trim());
    }

    private static double?[] WaitValues(IEnumerable<HourlyWait> observations)
    {
        var hours = new double?[24];
        foreach (var row in observations)
            if (row.Count > 0) hours[row.Hour] = row.TotalWaitSeconds / row.Count / 60;
        return hours;
    }

    private static double?[] UtilizationByHour(IEnumerable<HourlyResource> observations)
    {
        var values = new double?[24];
        foreach (var row in observations)
            values[row.Hour] = ResourceUtilization.Percent(row.BusyUnitHours, row.StaffedUnitHours);
        return values;
    }

    private static ReportFigure Staffing(string name, IEnumerable<HourlyResource> observations, string scenario, double sharedScale)
    {
        var busy = new double?[24];
        var staffed = new double?[24];
        foreach (var row in observations.Where(row => row.ObservedHours > 0))
        {
            busy[row.Hour] = row.BusyUnitHours / row.ObservedHours;
            staffed[row.Hour] = row.StaffedUnitHours / row.ObservedHours;
        }
        string title = scenario.Length == 0 ? $"Hourly staffing — {name}" : $"{scenario.TrimEnd(' ', '.')} staffing — {name}";
        return Hourly(title, "The outer bar shows scheduled units. The narrower bar shows units in use. Each average is weighted by observed time.",
            "Average units", busy, staffed, "In use", "Scheduled", true, sharedScale);
    }

    private static ReportFigure Hourly(string title, string caption, string unit, double?[] left, double?[]? right,
        string firstLabel, string secondLabel, bool overlay, double sharedScale = 0)
    {
        const int height = 205, x = 50, top = 35, bottom = 158;
        double step = (Width - x - 8) / 24.0;
        double maximum = Math.Max(1, Math.Ceiling(Math.Max(sharedScale, left.Concat(right ?? []).Max(v => v ?? 0))));
        return Render(title, caption, height, dc =>
        {
            Label(dc, unit, 2, 0, 14);
            var first = overlay ? Blue : Purple;
            Key(dc, firstLabel, Width - 211, first, false);
            if (right != null) Key(dc, secondLabel, Width - 111, Light, true);
            for (int tick = 0; tick <= 2; tick++)
            {
                double y = bottom - tick * (bottom - top) / 2.0;
                dc.DrawLine(new Pen(Rule, 1), new Point(x, y), new Point(Width - 8, y));
                Label(dc, (maximum * tick / 2).ToString("0.##"), 0, y - 8, 13, x - 6, TextAlignment.Right);
            }
            for (int hour = 0; hour < 24; hour++)
            {
                double start = x + step * hour + 2, available = step - 4;
                void Bar(double? amount, double offset, double width, Brush fill, bool outline)
                {
                    if (!amount.HasValue) return;
                    double h = Math.Max(1, amount.Value / maximum * (bottom - top));
                    dc.DrawRectangle(fill, outline ? new Pen(Muted, 0.7) : null,
                        new Rect(start + offset, bottom - h, width, h));
                }
                if (overlay)
                {
                    Bar(right![hour], 0, available, Light, true);
                    Bar(left[hour], available * .24, available * .52, first, false);
                }
                else if (right != null)
                {
                    Bar(left[hour], 0, available * .46, first, false);
                    Bar(right[hour], available * .54, available * .46, Light, true);
                }
                else Bar(left[hour], 0, available, first, false);
                if (hour % 3 == 0 || hour == 23)
                    Label(dc, $"{hour:00}", start - 2, bottom + 3, 13);
            }
            Label(dc, "Model clock hour", x, bottom + 22, 13);
        });
    }

    private static ReportFigure Ranked(string title, string caption, (string Name, double Value)[] entries, bool percent)
    {
        double maximum = percent ? 100 : Math.Max(1, entries.Max(e => e.Value));
        return Render(title, caption, 12 + 30 * entries.Length, dc =>
        {
            for (int i = 0; i < entries.Length; i++)
            {
                double y = 6 + 30 * i;
                var entry = entries[i];
                Label(dc, entry.Name, 0, y, 14, 235);
                dc.DrawRectangle(Light, null, new Rect(245, y + 4, 320, 12));
                dc.DrawRectangle(Blue, null, new Rect(245, y + 4, entry.Value / maximum * 320, 12));
                Label(dc, percent ? $"{entry.Value:0.#}%" : $"{entry.Value:N0}", 575, y, 14);
            }
        });
    }

    private static void Key(DrawingContext dc, string label, double x, Brush fill, bool outline)
    {
        dc.DrawRectangle(fill, outline ? new Pen(Muted, .7) : null, new Rect(x, 6, 12, 9));
        Label(dc, label, x + 16, 0, 13);
    }

    private static void Label(DrawingContext dc, string text, double x, double y, double size,
        double width = 0, TextAlignment align = TextAlignment.Left)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
            size, Ink, 1) { TextAlignment = align };
        if (width > 0)
        {
            formatted.MaxTextWidth = width;
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(formatted, new Point(x, y));
    }

    private static ReportFigure Render(string title, string description, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, Width, height));
            draw(dc);
        }
        var bitmap = new RenderTargetBitmap(Width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var buffer = new MemoryStream();
        png.Save(buffer);
        return new(title, description, buffer.ToArray(), bitmap.PixelWidth, bitmap.PixelHeight);
    }
}
