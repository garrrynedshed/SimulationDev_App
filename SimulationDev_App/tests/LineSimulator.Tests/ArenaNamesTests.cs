using LineSimulator.Model;

namespace LineSimulator.Tests;

/// People who know Arena find its names for the elements and fields: the properties panel shows them with each field,
/// and elements that Arena does not have say how Arena models them.
internal static class ArenaNamesTests
{
    /// Arena's modules that the application has under the same name and with the same meaning. Arena's Station, a place
    /// that parts are routed to, is not the application's Station, a machine.
    private static readonly HashSet<string> ArenaModules = ["Create", "Process", "Seize", "Release", "Decide", "Assign", "Record", "Batch",
        "Separate", "Dispose", "Resource", "Hold", "Signal", "Search", "Remove", "Match", "Pickup", "Dropoff", "Statistic", "Failure", "ReadWrite",
        "Route", "PickStation", "Sequence", "Transporter", "Request", "Transport", "Free", "Conveyor", "Access", "Convey", "Exit",
        "Start", "Stop", "Store", "Unstore", "Adjust Variable", "StateSet", "Set"];

    internal static void Run()
    {
        Check.Title("Arena's names for elements and fields");
        var notes = ElementTypes.All.Where(t => ArenaModules.Contains(t.Name) == (t.Arena != null)).Select(t => t.Name).ToList();
        Check.That("Each element Arena does not have says how Arena models it; Arena's own modules need no note", notes.Count == 0,
            string.Join(", ", notes));
        Check.That("The Station says that Arena's Station module is something else",
            ElementTypes.Get(ElementTypes.Station).Arena?.Contains("Arena's Station module is different") == true);

        string? Arena(string type, string key) => ElementTypes.Get(type).Fields.FirstOrDefault(f => f.Key == key)?.Arena;
        string? Setting(string key) => ElementTypes.SettingsFields.FirstOrDefault(f => f.Key == key)?.Arena;
        (string Field, string? Actual, string Expected)[] names =
        [
            ("Create, parts per arrival", Arena(ElementTypes.Create, CreateArrivals.PerArrival), "Entities per Arrival"),
            ("Create, most arrivals", Arena(ElementTypes.Create, CreateArrivals.Max), "Max Arrivals"),
            ("Create, first arrival", Arena(ElementTypes.Create, "firstArrival"), "First Creation"),
            ("Process, units requested", Arena(ElementTypes.Process, "units"), "Quantity"),
            ("Decide, parts that go to Yes", Arena(ElementTypes.Decide, "yes"), "Percent True (0-100)"),
            ("Resource, how many", Arena(ElementTypes.Resource, "count"), "Capacity"),
            ("Separate, copies", Arena(ElementTypes.Separate, "copies"), "# of Duplicates"),
            ("Travel, travel time", Arena(ElementTypes.Travel, "travelTime"), "Route Time of a Route"),
            ("Run settings, repeats", Setting("repeats"), "Number of Replications, in Run Setup"),
            ("Run settings, warm-up", Setting("warmup"), "Warm-up Period, in Run Setup"),
            ("Run settings, simulated time, which Arena counts with the warm-up", Setting("hours"),
                "Replication Length less the Warm-up Period, in Run Setup: Arena counts the warm-up in the replication"),
            ("Run settings, stop condition", Setting(ElementTypes.StopWhen), "Terminating Condition, in Run Setup"),
        ];
        var wrong = names.Where(n => n.Actual != n.Expected).Select(n => $"{n.Field}: {n.Actual ?? "none"}").ToList();
        Check.That("Fields carry Arena's names: Max Arrivals, Percent True, Capacity, Number of Replications and others", wrong.Count == 0,
            string.Join("; ", wrong));
        var blank = ElementTypes.All.SelectMany(t => t.Fields.Select(f => (t.Name, f))).Concat(ElementTypes.SettingsFields.Select(f => ("Run settings", f)))
            .Where(x => x.f.Arena is { } a && (a.Trim().Length == 0 || a != a.Trim())).Select(x => $"{x.Item1}: {x.f.Key}").ToList();
        Check.That("No Arena name is blank or has stray spaces", blank.Count == 0, string.Join(", ", blank));
    }
}
