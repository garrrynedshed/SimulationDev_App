using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Advanced Process modules that keep values: Store and Unstore, which count parts in storages for NSTO, and
/// Adjust Variable, which moves a variable to a value at a rate.
public static class VariableBlocks
{
    public const string Storage = "storage", Target = "adjustTarget", To = "adjustTo", Rate = "adjustRate", RateUnit = "adjustRateUnit",
        Every = "adjustEvery";
    /// Fields that hold one name or formula on one line.
    public static readonly string[] OneLineFields = [Storage, Target, To, Rate];

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Store, "Store", "Flow",
            "Puts each part in a storage as it moves on, for formulas to count with NSTO. Takes no time. The part stays in the storage until an Unstore.",
            "M9 5h8v10H9zM2 10h9M8 7l3 3-3 3")
        {
            Exits = [""],
            Fields = [new(Storage, "Storage", FieldKind.Script) { Arena = "Storage Name, with Type Storage" }]
        },
        new(ElementTypes.Unstore, "Unstore", "Flow", "Takes each part out of a storage as it moves on. Takes no time.",
            "M3 5h8v10H3zM7 10h11M15 7l3 3-3 3")
        {
            Exits = [""],
            Fields = [new(Storage, "Storage (blank: the last one the part entered)", FieldKind.Script)
                { MissingValue = Value.Blank, Arena = "Type: Default or Storage, and Storage Name" }]
        },
        new(ElementTypes.AdjustVariable, "Adjust Variable", "Flow",
            "Moves a variable to a value at a rate while each part waits, and updates it at intervals on the way. Then the part moves on.",
            "M3 16h14M5 16v-4M10 16V8M15 16V4")
        {
            Exits = [""],
            Fields = [
                new(Target, "Variable (such as Level, or Level(2) in an array)", FieldKind.Script) { Arena = "Variable Name, with its Row and Column in an array" },
                new(To, "Adjust it to (formula)", FieldKind.Script) { Arena = "To Value" },
                new(Rate, "At a rate of (formula)", FieldKind.Script) { Arena = "Rate" },
                new(RateUnit, "Rate per", FieldKind.Choice)
                    { Options = [new("s", "Second"), new("min", "Minute"), new("h", "Hour")], Arena = "Units, of the rate" },
                ElementTypes.Time(Every, "Update it every", "s") with { Arena = "Update Interval and its Units" },
                TimeAllocations.Definition()]
        },
    ];

    public static bool Uses(Element e) => e.Type is ElementTypes.Store or ElementTypes.Unstore or ElementTypes.AdjustVariable;

    /// The canvas summary.
    public static string Summary(Element e) => e.Type switch
    {
        ElementTypes.Store => e.Choice(Storage).Trim(),
        ElementTypes.Unstore => e[Storage].IsBlank ? "Last storage" : e.Choice(Storage).Trim(),
        ElementTypes.AdjustVariable => e[Target].IsBlank || e[To].IsBlank ? "" : $"{e.Choice(Target).Trim()} to {e.Choice(To).Trim()}",
        _ => ""
    };

    /// The storages that Store elements put parts in.
    internal static IEnumerable<string> Storages(ModelDoc doc) => doc.Elements.Where(e => e.Type == ElementTypes.Store && !e[Storage].IsBlank)
        .Select(e => e.Choice(Storage).Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- checking
    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        switch (e.Type)
        {
            case ElementTypes.Store:
                if (e.Choice(Storage).Trim() == "") faults.Add(new(Storage, "Enter the storage to put parts in, such as Oven.", true));
                break;
            case ElementTypes.Unstore:
                if (e.Choice(Storage).Trim() is { Length: > 0 } storage && !Storages(doc).Contains(storage, StringComparer.OrdinalIgnoreCase))
                    faults.Add(new(Storage, $"No Store puts parts in a storage named {storage}.", false));
                break;
            case ElementTypes.AdjustVariable:
                if (e.Choice(Target).Trim() == "") faults.Add(new(Target, "Enter the variable to adjust, such as Level.", true));
                else
                    try { formulas?.NumericVariable(e.Choice(Target), $"{e.DisplayName}, variable", e.Id + "/" + Target); }
                    catch (FormatException ex) { faults.Add(new(Target, ex.Message, false)); }
                foreach (var (field, example) in new[] { (To, "100"), (Rate, "5") })
                    if (e.Choice(field).Trim() == "") faults.Add(new(field, $"Enter a formula, such as {example}.", true));
                    else
                        try { Formula(e, e.Id, field, formulas); }
                        catch (FormatException ex) { faults.Add(new(field, ex.Message, false)); }
                break;
        }
    }

    private static Func<Part, double>? Formula(Element e, string key, string field, ModelFormulas? formulas) =>
        formulas?.Numeric($"{e.DisplayName}, {(field == To ? "value to adjust to" : "rate")}", e.Choice(field), key + "/" + field);

    // ---------------------------------------------------------------- building
    internal static Engine.Store BuildStore(Simulation sim, Element e, string key) => new(sim, key, e.Choice(Storage).Trim());

    internal static Engine.Unstore BuildUnstore(Simulation sim, Element e, string key) =>
        new(sim, key, e.Choice(Storage).Trim() is { Length: > 0 } storage ? storage : null);

    internal static Engine.AdjustVariable BuildAdjust(Simulation sim, Element e, string key, ModelFormulas formulas)
    {
        var variable = formulas.NumericVariable(e.Choice(Target), $"{e.DisplayName}, variable", key + "/" + Target);
        var to = Formula(e, key, To, formulas)!;
        var rate = Formula(e, key, Rate, formulas)!;
        string unit = e.Choice(RateUnit) is "min" or "h" ? e.Choice(RateUnit) : "s";
        double seconds = ElementTypes.SecondsPerUnit[unit];
        string per = unit switch { "min" => "minute", "h" => "hour", _ => "second" };
        return new(sim, key, part =>
        {
            var (value, set) = variable(part);
            double target = to(part), change = rate(part);
            if (!(change > 0))
                throw new FormatException($"{e.DisplayName}: the rate came out as {change.ToString(CultureInfo.InvariantCulture)} per {per}. It must be above 0.");
            return new(value, target, change / seconds, set);
        }, Simulation.ToMicroseconds(e.Seconds(Every)), TimeAllocations.Of(e));
    }
}
