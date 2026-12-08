using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Advanced Transfer: locations that parts are routed to (Arena's Station), Route, PickStation and Sequence.
public static class TransferBlocks
{
    public const string RouteTime = "routeTime", RouteTimeVaries = "routeTimeVaries", SendTo = "destinationType", Destination = "destination",
        DestinationFormula = "destinationFormula", PickRule = "pickRule", Choices = "pickLines", Steps = "steps";
    public const string ToLocation = "location", BySequence = "sequence", ByFormula = "formula", Smallest = "smallest", Largest = "largest";
    /// Fields that hold one formula on one line.
    public static readonly string[] OneLineFields = [DestinationFormula];

    /// Where a Route or a Transport sends each part.
    internal static Field[] DestinationFields() =>
    [
        new(SendTo, "Send each part to", FieldKind.Choice) { Options = [
            new(ToLocation, "A location"),
            new(BySequence, "The next location in its sequence",
                "Adds 1 to Entity.Jobstep, then goes to that step of the Sequence that Entity.Sequence names, and makes the step's assignments."),
            new(ByFormula, "The location a formula names", "A text formula, such as Entity.Type when the entity types are named after locations.")],
            Arena = "Destination Type: Station, By Sequence, or Expression" },
        new(Destination, "Location", FieldKind.Reference)
            { ReferenceTo = ElementTypes.Location, Shown = e => e.Choice(SendTo) == ToLocation, Arena = "Station Name" },
        new(DestinationFormula, "Location name (text formula)", FieldKind.Script)
            { MissingValue = Value.Blank, Shown = e => e.Choice(SendTo) == ByFormula, Arena = "Expression" },
    ];

    internal static Field[] Trip() =>
    [
        ElementTypes.Time(RouteTime, "Route time", "s", "per trip") with { Arena = "Route Time" },
        ElementTypes.Varying(RouteTimeVaries, "That time is", "The same for every trip")
    ];

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Location, "Location", "Transfer",
            "A place that parts are routed to. A part that arrives goes on to the element connected after it. Takes no time.",
            "M10 2.5c-3 0-5.5 2.4-5.5 5.4 0 4 5.5 9.6 5.5 9.6s5.5-5.6 5.5-9.6c0-3-2.5-5.4-5.5-5.4zM10 6a2 2 0 1 0 .01 0")
        {
            Exits = [""],
            Arena = "Arena's Station module. Station is this application's machine, so the place is called Location here."
        },
        new(ElementTypes.Route, "Route", "Transfer",
            "Sends each part to a location, after a route time. Parts travel on their own, and each waits at the end until there is room after the location. "
            + "It is not connected onward.",
            "M3 16c2-7 6-9 8-5s4 4 6-3M14.5 6.5l2.5 1.5 1-2.8")
        {
            Fields = [.. DestinationFields(), .. Trip()]
        },
        new(ElementTypes.PickStation, "PickStation", "Transfer",
            "Sends each part to the location with the smallest, or the largest, value of a formula, such as the fewest parts on their way there. "
            + "Then routes it there. It is not connected onward.",
            "M3 10h5M8 10l4-5h5M8 10l4 5h5M15 3l2 2-2 2")
        {
            Fields = [
                new(PickRule, "Pick the location with", FieldKind.Choice)
                    { Options = [new(Smallest, "The smallest value"), new(Largest, "The largest value")], Arena = "Test Condition: Minimum or Maximum" },
                new(Choices, "Locations and their values, one per line: location | formula", FieldKind.Script)
                    { Arena = "Stations, each with the Number En Route, Number in Queue, Number of Resources Busy or an Expression" },
                .. Trip()]
        },
        new(ElementTypes.Sequence, "Sequence", "Transfer",
            "The locations a part visits, in order, with values to set at each step. A part follows it when Entity.Sequence names it and a Route "
            + "sends it by sequence. It is not connected.",
            "M3 4h4v4H3zM13 4h4v4h-4zM8 13h4v4H8zM7 6h6M15 8l-3.5 5")
        {
            IsShared = true, HasEntry = false,
            Fields = [new(Steps, "Steps, one per line: location | assignments", FieldKind.Script) { Arena = "Steps: Station Name, and Assignments" }]
        },
    ];

    public static bool Uses(Element e) => e.Type is ElementTypes.Location or ElementTypes.Route or ElementTypes.PickStation or ElementTypes.Sequence;

    /// The canvas summary.
    public static string Summary(Element e) => e.Type switch
    {
        ElementTypes.Route => Trip(e) + Sending(e),
        ElementTypes.PickStation => $"{(e.Choice(PickRule) == Largest ? "Largest" : "Smallest")} of {Lines(e, Choices).Length}",
        ElementTypes.Sequence => Lines(e, Steps).Length == 1 ? "1 step" : $"{Lines(e, Steps).Length} steps",
        _ => ""
    };
    internal static string Sending(Element e) => e.Choice(SendTo) switch { BySequence => ", by sequence", ByFormula => ", by formula", _ => "" };
    internal static string Trip(Element e) => e.Choice(RouteTimeVaries) == "formula" ? "Formula"
        : e[RouteTime].Number is { } n ? $"{Value.ShowNumber(n, CultureInfo.CurrentCulture)} {e[RouteTime].Unit}" : "";

    internal static string[] Lines(Element e, string field) =>
        e.Choice(field).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    /// "location | rest": the location's name, and the rest, which may be empty.
    internal static (string Location, string After) Split(string line)
    {
        int bar = line.IndexOf('|');
        return bar < 0 ? (line.Trim(), "") : (line[..bar].Trim(), line[(bar + 1)..].Trim());
    }
    /// A location named in a line, by its name, ignoring case, or by its Id. An Enter is a location too.
    internal static Element? FindLocation(ModelDoc doc, string name) =>
        doc.Elements.FirstOrDefault(e => ElementTypes.IsPlace(e.Type) && (e.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase) || e.Id == name));

    /// The locations an element names in its text, in order: a PickStation's choices and a Sequence's steps. The model's
    /// structure follows them as it follows connections.
    internal static IEnumerable<string> NamedLocations(ModelDoc doc, Element e) => e.Type is ElementTypes.PickStation or ElementTypes.Sequence
        ? Lines(e, e.Type == ElementTypes.Sequence ? Steps : Choices).Select(line => FindLocation(doc, Split(line).Location)?.Id).OfType<string>()
        : [];

    /// The locations that an element can send parts to, for the checks: the location of a Route, a Transport, a Convey or
    /// a Leave, every location in a Sequence for one by sequence, every location for one by formula, and a PickStation's.
    public static IEnumerable<string> Destinations(ModelDoc doc, Element e) => e.Type switch
    {
        ElementTypes.Route or ElementTypes.Transport or ElementTypes.Convey => Sent(doc, e),
        ElementTypes.Leave when EnterLeaveBlocks.Moves(e) => Sent(doc, e),
        ElementTypes.PickStation => NamedLocations(doc, e),
        _ => []
    };

    private static IEnumerable<string> Sent(ModelDoc doc, Element e) => e.Choice(SendTo) switch
    {
        BySequence => doc.Elements.Where(s => s.Type == ElementTypes.Sequence).SelectMany(s => NamedLocations(doc, s)),
        ByFormula => doc.Elements.Where(l => ElementTypes.IsPlace(l.Type)).Select(l => l.Id),
        _ => doc.Find(e.Choice(Destination)) is { } location && ElementTypes.IsPlace(location.Type) ? [location.Id] : []
    };

    // ---------------------------------------------------------------- checking
    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        void Try(string field, Action check)
        {
            try { check(); }
            catch (FormatException ex) { faults.Add(new(field, ex.Message, false)); }
        }
        switch (e.Type)
        {
            case ElementTypes.Route:
                CheckDestination(doc, e, formulas, faults);
                break;
            case ElementTypes.PickStation:
                var choices = Lines(e, Choices);
                if (choices.Length == 0)
                    faults.Add(new(Choices, "Enter the locations to choose from, one per line, each with the value to compare, such as Drill | NE(Drill).", true));
                for (int i = 0; i < choices.Length; i++)
                {
                    var (name, formula) = Split(choices[i]);
                    int line = i + 1;
                    if (FindLocation(doc, name) == null) faults.Add(new(Choices, $"Line {line}: there is no location named '{name}'.", false));
                    else if (formula == "") faults.Add(new(Choices, $"Line {line}: enter the value to compare after |, such as NE({name}).", true));
                    else Try(Choices, () => formulas?.Numeric($"{e.DisplayName}, line {line}", formula, e.Id));
                }
                break;
            case ElementTypes.Sequence:
                var steps = Lines(e, Steps);
                if (steps.Length == 0) faults.Add(new(Steps, "Enter the locations in the order parts visit them, one per line.", true));
                for (int i = 0; i < steps.Length; i++)
                {
                    var (name, assignments) = Split(steps[i]);
                    int step = i + 1;
                    if (FindLocation(doc, name) == null) faults.Add(new(Steps, $"Step {step}: there is no location named '{name}'.", false));
                    else if (assignments != "") Try(Steps, () => formulas?.Assignments(Assignments(assignments), n => $"{e.DisplayName}, step {step}, assignment {n}", e.Id));
                }
                break;
        }
    }

    /// The checks of a Route's or a Transport's destination, beyond the location it names.
    internal static void CheckDestination(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        if (e.Choice(SendTo) == ByFormula)
        {
            if (e[DestinationFormula].IsBlank) faults.Add(new(DestinationFormula, "Enter a formula that gives a location's name, such as Entity.Type.", true));
            else
                try { formulas?.Text(e.DisplayName, e.Choice(DestinationFormula), e.Id); }
                catch (FormatException ex) { faults.Add(new(DestinationFormula, ex.Message, false)); }
        }
        else if (e.Choice(SendTo) == BySequence && !doc.Elements.Any(s => s.Type == ElementTypes.Sequence))
            faults.Add(new(SendTo, $"Add a Sequence that lists the locations, and set Entity.Sequence with an Assign before the {e.Kind.Name}.", true));
    }

    /// The assignments of a sequence step, separated by semicolons outside quotes.
    internal static List<string> Assignments(string text)
    {
        var list = new List<string>();
        bool quoted = false;
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] == '"') quoted = !quoted;
            if (i < text.Length && (text[i] != ';' || quoted)) continue;
            if (text[start..i].Trim() is { Length: > 0 } one) list.Add(one);
            start = i + 1;
        }
        return list;
    }

    // ---------------------------------------------------------------- building
    /// The model's sequences, by name, for routes by sequence.
    internal sealed class SequenceSet
    {
        private sealed record Step(string Location, Action<Part>? Assign);
        private readonly Dictionary<string, (string Name, Step[] Steps)> byName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Simulation sim;

        public SequenceSet(ModelDoc doc, Structure structure, Simulation sim, ModelFormulas formulas)
        {
            this.sim = sim;
            foreach (var sequence in structure.InOrder.Where(e => e.Type == ElementTypes.Sequence))
            {
                string key = structure.KeyOf(sequence.Id);
                byName[sequence.Name.Trim()] = (sequence.Name.Trim(), [.. Lines(sequence, Steps).Select((line, i) =>
                {
                    var (name, assignments) = Split(line);
                    var location = FindLocation(doc, name) ?? throw new FormatException($"{sequence.DisplayName}, step {i + 1}: there is no location named '{name}'.");
                    return new Step(structure.KeyOf(location.Id), assignments == "" ? null
                        : formulas.Assignments(Assignments(assignments), n => $"{sequence.DisplayName}, step {i + 1}, assignment {n}", $"{key}/step {i + 1}"));
                })]);
            }
        }

        /// Arena's routing by sequence: the next step of the part's sequence, whose assignments are made as it sets off.
        public Location Next(Part part, string route)
        {
            string name = part.Sequence.Trim();
            if (name == "") throw new FormatException($"{route}: part {part.Id} follows no sequence. Set Entity.Sequence with an Assign before the Route.");
            if (!byName.TryGetValue(name, out var sequence))
                throw new FormatException($"{route}: part {part.Id} follows the sequence '{name}', but no Sequence is named that.");
            double next = part.Jobstep + 1;
            if (next != Math.Floor(next) || next < 1)
                throw new FormatException($"{route}: part {part.Id} is at step {part.Jobstep} of {sequence.Name}. Entity.Jobstep must be a whole number, 0 or more.");
            if (next > sequence.Steps.Length)
                throw new FormatException($"{route}: part {part.Id} has finished its sequence, {sequence.Name}, which has {sequence.Steps.Length} steps.");
            var step = sequence.Steps[(int)next - 1];
            part.Jobstep = next;
            step.Assign?.Invoke(part);
            return (Location)sim[step.Location];
        }
    }

    /// The engine element of a Route or a PickStation.
    internal static Engine.Route Build(Simulation sim, Element e, string key, ModelDoc doc, Structure structure, ModelFormulas formulas,
        SequenceSet? sequences, Duration time, Func<Part, long>? formulaTime) =>
        new(sim, key, WhereTo(sim, e, key, doc, structure, formulas, sequences), time, formulaTime);

    /// Where each part goes, for a Route, a PickStation or a Transport.
    internal static Func<Part, Location> WhereTo(Simulation sim, Element e, string key, ModelDoc doc, Structure structure, ModelFormulas formulas,
        SequenceSet? sequences)
    {
        if (e.Type == ElementTypes.PickStation)
        {
            var options = Lines(e, Choices).Select((line, i) =>
            {
                var (name, formula) = Split(line);
                return (Key: structure.KeyOf(FindLocation(doc, name)!.Id), Value: formulas.Numeric($"{e.DisplayName}, line {i + 1}", formula, $"{key}/line {i + 1}"));
            }).ToArray();
            bool largest = e.Choice(PickRule) == Largest;
            // As in Arena, a tie goes to the location listed first.
            return part =>
            {
                int best = 0;
                double bestValue = options[0].Value(part);
                for (int i = 1; i < options.Length; i++)
                {
                    double value = options[i].Value(part);
                    if (largest ? value > bestValue : value < bestValue) (best, bestValue) = (i, value);
                }
                return (Location)sim[options[best].Key];
            };
        }
        switch (e.Choice(SendTo))
        {
            case BySequence:
                return part => sequences!.Next(part, e.DisplayName);
            case ByFormula:
                var named = formulas.Text(e.DisplayName, e.Choice(DestinationFormula), key + "/destination");
                var locations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in structure.InOrder.Where(l => ElementTypes.IsPlace(l.Type))) locations.TryAdd(l.Name.Trim(), structure.KeyOf(l.Id));
                return part =>
                {
                    string name = named(part).Trim();
                    return locations.TryGetValue(name, out var at) ? (Location)sim[at]
                        : throw new FormatException($"{e.DisplayName}: part {part.Id} is sent to '{name}', but no location is named that.");
                };
            default:
                string target = structure.KeyOf(e.Choice(Destination));
                return _ => (Location)sim[target];
        }
    }
}
