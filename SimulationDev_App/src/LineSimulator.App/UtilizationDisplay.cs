using LineSimulator.Model;

namespace LineSimulator.App;

internal static class UtilizationDisplay
{
    internal const string Definition = "Utilization is busy unit-hours divided by staffed unit-hours, expressed as a percentage. The totals combine measured time across repeats after warm-up. A dash means there were no staffed unit-hours.";
    internal static readonly string[] SummaryHeaders = ["Resource", "Busy unit-hours", "Staffed unit-hours", "Utilization (%)"];

    internal static string Percent(HourlyResource? row) => row == null ? "—" :
        ResourceUtilization.Percent(row.BusyUnitHours, row.StaffedUnitHours)?.ToString("F2") ?? "—";

    internal static IEnumerable<string[]> SummaryRows(RunResult result, Func<string, string> name) =>
        ResourceUtilization.Summarize(result.HourlyResources).OrderBy(row => name(row.Key), StringComparer.CurrentCultureIgnoreCase)
            .Select(row => new[] { name(row.Key), row.BusyUnitHours.ToString("N2"), row.StaffedUnitHours.ToString("N2"), Percent(row) });
}
