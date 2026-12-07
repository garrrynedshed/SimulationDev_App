using System.Text.RegularExpressions;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Statistic module: a statistic on a formula, collected without being connected. Its name is the element's.
public static class StatisticBlock
{
    public const string Kind = "statisticType", OverTime = "time", AtEnd = "output", Frequency = "frequency", Formula = "statisticFormula";

    internal static readonly ElementType Type = new(ElementTypes.Statistic, "Statistic", "Control",
        "Collects a statistic on a formula: its average over time, its value at the end of each repeat, or the share of the time at each of its values. "
        + "It is not connected.",
        "M3 17h14M3 3v14M6 13l3-4 3 2 4-6")
    {
        IsShared = true, HasEntry = false,
        Fields = [
            new(Kind, "Collect", FieldKind.Choice) { Options = [
                new(OverTime, "Its average over time", "Arena's time-persistent statistic, with its smallest and largest values, such as NQ(Paint) + NQ(Dry). DAVG reads the average so far."),
                new(AtEnd, "Its value at the end of each repeat", "Arena's output statistic, such as NC(Done) / (TNOW / 3600)."),
                new(Frequency, "The share of the time at each of its values", "Arena's frequency statistic, for states and counts, such as STATE(Machine) "
                    + "or NQ(Paint). The values of STATE are named as the resource's states: idle, busy, inactive and failed, and those of its state set.")],
                Arena = "Type: Time-Persistent, Output or Frequency. Record makes Arena's Counter and Tally statistics." },
            new(Formula, "Formula", FieldKind.Script) { Arena = "Expression" }]
    };

    public static string NameOf(Element e) => e.Name.Trim();
    public static bool OverTimeNamed(ModelDoc doc, string name) => doc.Elements.Any(e => e.Type == ElementTypes.Statistic && e.Choice(Kind) == OverTime
        && NameOf(e).Equals(name, StringComparison.OrdinalIgnoreCase));

    public static string Summary(Element e) => e.Choice(Kind) switch { AtEnd => "At the end", Frequency => "Frequency", _ => "Over time" };

    private static readonly Regex OneState = new(@"^\s*STATE\s*\(\s*([^()]+?)\s*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// A frequency of one resource's state, whose values are named as Arena names the states.
    public static bool ReadsState(Element e) => e.Choice(Kind) == Frequency && OneState.IsMatch(e.Choice(Formula));
    /// The names of the values of a frequency of STATE, in the order a report lists them.
    public static IReadOnlyList<(double Value, string Name)> StateNames(ModelDoc doc, Element statistic)
    {
        string name = OneState.Match(statistic.Choice(Formula)).Groups[1].Value;
        return StateSetBlock.Names(doc, doc.Find(name) ?? doc.Elements.FirstOrDefault(e => e.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)));
    }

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
        switch (e.Choice(Kind))
        {
            case AtEnd: sim.Statistics.DefineOutput(NameOf(e), () => value(none)); break;
            case Frequency: sim.Statistics.DefineFrequency(NameOf(e), () => value(none)); break;
            default: sim.Statistics.DefineLevel(NameOf(e), () => value(none)); break;
        }
    }
}
