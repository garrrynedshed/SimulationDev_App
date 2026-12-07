using LineSimulator.Model;

namespace LineSimulator.App;

internal static class VisitDisplay
{
    internal static readonly string[] Headers = ["Measure", "Completed observations", "Mean (minutes)"];

    internal static IEnumerable<string[]> Rows(CompletedVisits v)
    {
        static string[] Row(string label, long count, double seconds) =>
            [label, count.ToString("N0"), count == 0 ? "—" : (seconds / count / 60).ToString("N2")];
        yield return Row("Cumulative waiting during the visit", v.Count, v.WaitSeconds);
        if (v.FirstContactCount > 0) yield return Row("Arrival to first contact", v.FirstContactCount, v.FirstContactSeconds);
        yield return Row("Total time in the system (length of stay)", v.Count, v.StaySeconds);
    }

    internal static string Description(Element? collector)
    {
        string explanation = collector?.Choice("visitWaitDescription").Trim() ?? "";
        return $"Observed at {collector?.DisplayName ?? "visit completion"}. " +
            (explanation.Length == 0 ? "Waiting uses the cumulative duration selected on the collection block." : explanation);
    }
}
