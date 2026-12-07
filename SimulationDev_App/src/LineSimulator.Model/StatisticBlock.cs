using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Statistic module: a statistic on a formula, collected without being connected. Its name is the element's.
public static class StatisticBlock
{
    public const string Kind = "statisticType", OverTime = "time", AtEnd = "output", Formula = "statisticFormula";

    internal static readonly ElementType Type = new(ElementTypes.Statistic, "Statistic", "Control",
        "Collects a statistic on a formula: its average over time, or its value at the end of each repeat. It is not connected.",
        "M3 17h14M3 3v14M6 13l3-4 3 2 4-6")
    {
        IsShared = true, HasEntry = false,
        Fields = [
            new(Kind, "Collect", FieldKind.Choice) { Options = [
                new(OverTime, "Its average over time", "Arena's time-persistent statistic, with its smallest and largest values, such as NQ(Paint) + NQ(Dry). DAVG reads the average so far."),
                new(AtEnd, "Its value at the end of each repeat", "Arena's output statistic, such as NC(Done) / (TNOW / 3600).")] },
            new(Formula, "Formula", FieldKind.Script)]
    };

    public static string NameOf(Element e) => e.Name.Trim();
    public static bool OverTimeNamed(ModelDoc doc, string name) => doc.Elements.Any(e => e.Type == ElementTypes.Statistic && e.Choice(Kind) == OverTime
        && NameOf(e).Equals(name, StringComparison.OrdinalIgnoreCase));

    public static string Summary(Element e) => e.Choice(Kind) == AtEnd ? "At the end" : "Over time";

    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        if (e[Formula].IsBlank) faults.Add(new(Formula, "Enter the formula, such as NQ(Paint) + NQ(Dry).", true));
        else
            try { formulas?.Numeric(e, e.Id, Formula); }
            catch (FormatException ex) { faults.Add(new(Formula, ex.Message, false)); }
        if (NameOf(e) != "" && RecordBlock.Statistics(doc).Any(s => s.Name.Equals(NameOf(e), StringComparison.OrdinalIgnoreCase)))
            faults.Add(new("name", "A Record collects a statistic with this name. Give this one its own.", false));
    }

    /// Makes the statistic part of the simulation.
    internal static void Build(Simulation sim, Element e, string key, ModelFormulas formulas)
    {
        var value = formulas.Numeric(e, key, Formula);
        var none = new Part();
        if (e.Choice(Kind) == AtEnd) sim.Statistics.DefineOutput(NameOf(e), () => value(none));
        else sim.Statistics.DefineLevel(NameOf(e), () => value(none));
    }
}
