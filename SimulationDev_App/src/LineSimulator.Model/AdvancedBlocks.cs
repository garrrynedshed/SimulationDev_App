using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Advanced Process modules that work with queues and groups: Hold, Signal, Search, Remove, Match, Pickup and
/// Dropoff. A Search, Remove or Pickup names the Hold whose queue it uses.
public static class AdvancedBlocks
{
    public const string Kind = "holdType", ForSignal = "signal", ForCondition = "scan", ForRemove = "infinite",
        WaitFor = "waitFor", Limit = "holdLimit", Condition = "holdCondition",
        SignalValue = "signalValue", SignalLimit = "signalLimit",
        SearchType = "searchType", InQueue = "queue", InBatch = "batch", ForValues = "expression",
        Queue = "holdQueue", From = "searchFrom", To = "searchTo", SearchCondition = "searchCondition",
        Place = "removePlace",
        MatchCount = "matchCount", MatchQueue = "matchQueue", MatchType = "matchType", AnyParts = "any", SameValue = "attribute", MatchBy = "matchBy",
        PickupCount = "pickupCount", PickupFrom = "pickupFrom",
        DropCount = "dropCount", DropFrom = "dropFrom", DropValues = "dropValues", Retain = "retain", Take = "take";

    /// Formulas, each on one line.
    public static readonly string[] FormulaFields = [WaitFor, Limit, Condition, SignalValue, SignalLimit, From, To, SearchCondition, Place,
        MatchQueue, PickupCount, PickupFrom, DropCount, DropFrom];
    /// Plain values read from each part, on one line.
    public static readonly string[] OneLineFields = [.. FormulaFields, MatchBy];

    public static bool Uses(Element e) => e.Type is ElementTypes.Hold or ElementTypes.Signal or ElementTypes.Search or ElementTypes.Remove
        or ElementTypes.Match or ElementTypes.Pickup or ElementTypes.Dropoff;

    /// A Match has one exit per queue: 2 to 5.
    public static int Queues(Element e) => (int)Math.Clamp(Math.Truncate(e[MatchCount].Number ?? 2), 2, 5);
    internal static string[] MatchExits(Element e) => [.. Enumerable.Range(1, Queues(e)).Select(i => $"Queue {i}")];

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Hold, "Hold", "Flow", "Parts wait here, in the order they came, until a Signal releases them, a condition is true, or a Remove takes them out.",
            "M4 4h12v12H4zM8.5 7.5v5M11.5 7.5v5")
        {
            Exits = [""],
            Fields = [
                new(Kind, "Parts wait for", FieldKind.Choice) { Options = [
                    new(ForSignal, "A signal", "A Signal element with the value each part waits for releases it."),
                    new(ForCondition, "A condition to be true", "Checked as each part comes in, and again after every change. The parts go one at a time, in the order they came."),
                    new(ForRemove, "A Remove to take them out", "Until then they wait, as in Arena's infinite hold.")],
                    Arena = "Type: Wait for Signal, Scan for Condition or Infinite Hold" },
                new(WaitFor, "Signal value each part waits for (formula)", FieldKind.Script) { Shown = e => e.Choice(Kind) == ForSignal, Arena = "Wait for Value" },
                new(Limit, "Most parts one signal releases here (formula; blank: all)", FieldKind.Script)
                    { MissingValue = Value.Blank, Shown = e => e.Choice(Kind) == ForSignal, Arena = "Limit" },
                new(Condition, "Let the first part go when this is true", FieldKind.Script) { Shown = e => e.Choice(Kind) == ForCondition, Arena = "Condition" }]
        },
        new(ElementTypes.Signal, "Signal", "Flow", "Sends a signal as each part passes. It releases the parts in Holds that wait for its value. Takes no time.",
            "M10 9.5a1 1 0 1 0 .01 0M10 12v5M6.5 6a5 5 0 0 0 0 7M13.5 6a5 5 0 0 1 0 7M4 3.5a9 9 0 0 0 0 12M16 3.5a9 9 0 0 1 0 12")
        {
            Exits = [""],
            Fields = [
                new(SignalValue, "Signal value (formula)", FieldKind.Script) { Arena = "Signal Value" },
                new(SignalLimit, "Most parts it releases in all (formula; blank: all)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Limit" }]
        },
        new(ElementTypes.Search, "Search", "Flow", "Finds the first part in a Hold's queue or a batch, or the first value, for which a condition is true, and puts its place in J. Takes no time.",
            "M8.5 3.5a5 5 0 1 0 .01 0M12 12l5 5")
        {
            Exits = ["Found", "Not found"],
            Fields = [
                new(SearchType, "Search", FieldKind.Choice) { Options = [
                    new(InQueue, "A Hold's queue", "J is the place of the part found, counted from 1."),
                    new(InBatch, "The parts in this batch", "The parts a temporary batch holds. J is the place of the part found."),
                    new(ForValues, "Values of J", "J goes from the first value to the last, until the condition is true.")],
                    Arena = "Type: Search a Queue, Search a Batch or Search an Expression" },
                new(Queue, "Hold", FieldKind.Reference) { ReferenceTo = ElementTypes.Hold, Shown = e => e.Choice(SearchType) == InQueue, Arena = "Queue Name" },
                new(SearchCondition, "Condition (true for the one looked for)", FieldKind.Script) { Arena = "Search Condition" },
                new(From, "First place or value of J (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Starting Value" },
                new(To, "Last place or value of J (formula; blank: the last part)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Ending Value" }]
        },
        new(ElementTypes.Remove, "Remove", "Flow", "As each part passes, takes the part at a place in a Hold's queue out, by Removed. The part goes on by Original, first. Takes no time.",
            "M3 4h9v12H3zM8 10h9M14 7l3 3-3 3")
        {
            Exits = ["Original", "Removed"],
            Fields = [
                new(Queue, "From the queue of", FieldKind.Reference) { ReferenceTo = ElementTypes.Hold, Arena = "Queue Name" },
                new(Place, "Place in the queue (formula; blank: 1, the first)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Rank of Entity" }]
        },
        new(ElementTypes.Match, "Match", "Flow", "Parts wait in up to five queues until there is one in each, then one from each queue leaves at once, by its queue's exit.",
            "M3 5h5l3 5M3 15h5l3-5M11 10h6M14 7l3 3-3 3")
        {
            Exits = ["Queue 1", "Queue 2"],
            Fields = [
                new(MatchCount, "Parts to match, one from each queue", FieldKind.Whole, "queues") { MissingValue = new Value(2), Min = 2, Max = 5, Arena = "Number to Match" },
                new(MatchQueue, "Queue of each part (formula, from 1)", FieldKind.Script),
                new(MatchType, "Which parts match", FieldKind.Choice) { Options = [new(AnyParts, "Any, in the order they came"),
                    new(SameValue, "Only parts with the same value of")], Arena = "Type: Any Entities or Based on Attribute" },
                new(MatchBy, "Value that must match (such as Order)", FieldKind.Script) { MissingValue = Value.Blank, Shown = e => e.Choice(MatchType) == SameValue,
                    Arena = "Attribute Name" }]
        },
        new(ElementTypes.Pickup, "Pickup", "Flow", "As each part passes, it takes parts waiting in a Hold's queue with it, as a group. A Dropoff or Separate takes them out again. Takes no time.",
            "M3 13h9v4H3zM5 3h5v5H5zM7.5 8v4M13 15h4M15 12v6")
        {
            Exits = [""],
            Fields = [
                new(Queue, "From the queue of", FieldKind.Reference) { ReferenceTo = ElementTypes.Hold, Arena = "Queue Name" },
                new(PickupCount, "How many (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Quantity" },
                new(PickupFrom, "From place in the queue (formula; blank: 1, the first)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Starting Rank" }]
        },
        new(ElementTypes.Dropoff, "Dropoff", "Flow", "Takes parts out of the group each part carries, after a Pickup or a temporary Batch. The part goes on by Original, first, and those dropped off by Members.",
            "M3 3h9v4H3zM5 12h5v5H5zM7.5 7v4M13 5h4")
        {
            Exits = ["Original", "Members"],
            Fields = [
                new(DropCount, "How many (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Quantity" },
                new(DropFrom, "From place in the group (formula; blank: 1, the first)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Starting Rank" },
                new(DropValues, "Their attribute values", FieldKind.Choice) { Options = [new(Retain, "Keep their own"),
                    new(Take, "Take those of the part that carried them")], Arena = "Member Attributes" }]
        }
    ];

    /// The canvas summary.
    public static string Summary(Element e) => e.Type switch
    {
        ElementTypes.Hold => e.Choice(Kind) switch { ForCondition => "Until condition", ForRemove => "Until removed", _ => Short(e, "Signal", WaitFor) },
        ElementTypes.Signal => Short(e, "Signal", SignalValue),
        ElementTypes.Search => e.Choice(SearchType) switch { InBatch => "In the batch", ForValues => "Values of J", _ => "In a queue" },
        ElementTypes.Match => $"{Queues(e)} queues" + (e.Choice(MatchType) == SameValue ? ", same value" : ""),
        ElementTypes.Pickup => e[PickupCount].IsBlank ? "Picks up 1" : Short(e, "Picks up", PickupCount),
        ElementTypes.Dropoff => e[DropCount].IsBlank ? "Drops off 1" : Short(e, "Drops off", DropCount),
        _ => e[Place].IsBlank ? "First in queue" : Short(e, "Place", Place)
    };
    /// "Signal 3", or "Signal" alone when the formula is too long to show.
    private static string Short(Element e, string what, string field) =>
        e[field].Show(CultureInfo.CurrentCulture).Trim() is { Length: > 0 and <= 12 } text ? $"{what} {text}" : what;

    internal static void Check(Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        void Required(string field, string fix)
        {
            if (!e.ShownFields.Any(f => f.Key == field)) return;
            if (e[field].IsBlank) faults.Add(new(field, fix, true));
        }
        Required(WaitFor, "Enter the signal value each part waits for, such as 1 or Entity.SerialNumber.");
        Required(Condition, "Enter the condition, such as NQ(Packing) < 5.");
        Required(SignalValue, "Enter the signal value to send, such as 1.");
        Required(SearchCondition, "Enter the condition, such as Entity.Type == \"Rush\".");
        Required(MatchQueue, "Enter the queue of each part, from 1, such as Kind for an attribute Kind that is 1 or 2.");
        if (e.ShownFields.Any(f => f.Key == MatchBy))
        {
            if (e[MatchBy].Text.Trim() == "") faults.Add(new(MatchBy, "Enter the value that matched parts share, such as Order.", true));
            else
                try { formulas?.Reader(e[MatchBy].Text.Trim()); }
                catch (FormatException ex) { faults.Add(new(MatchBy, ex.Message, false)); }
        }
        if (e.Type == ElementTypes.Search && e.Choice(SearchType) == ForValues && e[To].IsBlank)
            faults.Add(new(To, "Enter the last value of J.", true));
        foreach (string field in FormulaFields)
        {
            if (!e.ShownFields.Any(f => f.Key == field) || e[field].IsBlank) continue;
            try { formulas?.Numeric(e, e.Id, field); }
            catch (FormatException ex) { faults.Add(new(field, ex.Message, false)); }
        }
        if (e.Type == ElementTypes.Search)
            try { formulas?.CheckJ(); }
            catch (FormatException ex) { faults.Add(new(SearchType, ex.Message, false)); }
    }

    // ---------------------------------------------------------------- building
    internal static HoldRule Rule(Element e, string key, ModelFormulas formulas)
    {
        switch (e.Choice(Kind))
        {
            case ForCondition:
                var condition = formulas.Numeric(e, key, Condition);
                return new(HoldKind.Scan, Condition: part => condition(part) != 0);
            case ForRemove:
                return new(HoldKind.Infinite);
            default:
                var limit = e[Limit].IsBlank ? null : formulas.Whole(e, key, Limit, 0);
                var none = new Part();
                return new(HoldKind.Signal, formulas.Whole(e, key, WaitFor), limit == null ? null : () => limit(none));
        }
    }

    internal static Engine.Signal Signal(Simulation sim, Element e, string key, ModelFormulas formulas) =>
        new(sim, key, formulas.Whole(e, key, SignalValue), e[SignalLimit].IsBlank ? null : formulas.Whole(e, key, SignalLimit, 0));

    internal static Engine.Search Search(Simulation sim, Element e, string key, ModelFormulas formulas, Structure structure)
    {
        formulas.CheckJ();
        var condition = formulas.Numeric(e, key, SearchCondition);
        var kind = e.Choice(SearchType) switch { InBatch => SearchKind.Batch, ForValues => SearchKind.Expression, _ => SearchKind.Queue };
        return new(sim, key, new(kind, part => condition(part) != 0, kind == SearchKind.Queue ? structure.KeyOf(e.Choice(Queue)) : null,
            e[From].IsBlank ? null : formulas.Whole(e, key, From), e[To].IsBlank ? null : formulas.Whole(e, key, To)));
    }

    internal static Engine.Remove Remove(Simulation sim, Element e, string key, ModelFormulas formulas, Structure structure) =>
        new(sim, key, structure.KeyOf(e.Choice(Queue)), OneOr(e, key, Place, formulas));

    internal static Engine.Match Match(Simulation sim, Element e, string key, ModelFormulas formulas)
    {
        var queue = formulas.Whole(e, key, MatchQueue);
        return new(sim, key, Queues(e), part => (int)Math.Clamp(queue(part), int.MinValue, int.MaxValue),
            e.Choice(MatchType) == SameValue ? formulas.Reader(e.Choice(MatchBy).Trim()) : null);
    }

    internal static Pickup Pickup(Simulation sim, Element e, string key, ModelFormulas formulas, Structure structure) =>
        new(sim, key, structure.KeyOf(e.Choice(Queue)), OneOr(e, key, PickupCount, formulas), OneOr(e, key, PickupFrom, formulas));

    internal static Dropoff Dropoff(Simulation sim, Element e, string key, ModelFormulas formulas) =>
        new(sim, key, OneOr(e, key, DropCount, formulas), OneOr(e, key, DropFrom, formulas), e.Choice(DropValues) == Take);

    /// A whole-number formula, or 1 when it is blank.
    private static Func<Part, long> OneOr(Element e, string key, string field, ModelFormulas formulas) =>
        e[field].IsBlank ? _ => 1 : formulas.Whole(e, key, field);
}
