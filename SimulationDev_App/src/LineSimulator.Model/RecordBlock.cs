namespace LineSimulator.Model;

/// Arena's Record module. Several Record elements may add to one counter or one tally by giving the same name.
public static class RecordBlock
{
    public const string Count = "count", Interval = "interval", Between = "between", Expression = "expression";

    public sealed record Statistic(string Name, bool IsCounter);

    public static string NameOf(Element e) => e.Choice("statistic").Trim() is { Length: > 0 } name ? name : e.DisplayName;

    public static IEnumerable<Statistic> Statistics(ModelDoc doc) => doc.Elements.Where(e => e.Type == ElementTypes.Record)
        .Select(e => new Statistic(NameOf(e), e.Choice("recordType") == Count));

    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        string name = NameOf(e);
        bool counter = e.Choice("recordType") == Count;
        if (Statistics(doc).Any(s => s.IsCounter != counter && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            faults.Add(new("statistic", $"'{name}' is already a {(counter ? "tally" : "counter")} elsewhere. Give this {(counter ? "counter" : "tally")} its own name.", false));
        string? field = e.Choice("recordType") switch { Expression => "expression", Interval => "since", _ => null };
        if (field != null && e[field].IsBlank)
            faults.Add(new(field, field == "since" ? "Enter the value that holds the start time, such as Entity.CreateTime." : "Enter the formula to record.", true));
        foreach (string key in new[] { "value", "expression", "since" })
        {
            if (!e.ShownFields.Any(f => f.Key == key) || e[key].IsBlank) continue;
            try { formulas?.Numeric(e, e.Id, key); }
            catch (FormatException ex) { faults.Add(new(key, ex.Message, false)); }
        }
    }
}
