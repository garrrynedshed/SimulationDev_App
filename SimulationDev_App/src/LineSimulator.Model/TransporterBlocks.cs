using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's transporters: the Transporter and Distance data modules, and the Request, Transport and Free modules.
public static class TransporterBlocks
{
    public const string Carrier = "transporter", Units = "units", Speed = "speed", Home = "home", Distances = "distances",
        Selection = "selectionRule", Member = "unitNumber", Priority = "priority";
    public const string Cyclical = "cyclical", AtRandom = "random", PreferredOrder = "preferred", SpecificMember = "specific",
        Farthest = "largestDistance", Nearest = "smallestDistance";
    /// Fields that hold one formula on one line.
    public static readonly string[] OneLineFields = [Member];

    internal static Field CarrierField() =>
        new(Carrier, "Transporter", FieldKind.Reference) { ReferenceTo = ElementTypes.Transporter, Arena = "Transporter Name" };
    internal static Field SelectionField() => new(Selection, "Which free unit", FieldKind.Choice)
    {
        Options = [
            new(Cyclical, "The next in turn", "The first free unit after the one chosen last."),
            new(AtRandom, "Any, at random"),
            new(PreferredOrder, "The lowest-numbered"),
            new(SpecificMember, "A specific unit", "Waits for the unit that a formula numbers, even while others are free."),
            new(Farthest, "The farthest from the part"),
            new(Nearest, "The nearest to the part")],
        Arena = "Selection Rule: Cyclical, Random, Preferred Order, Specific Member, Largest Distance or Smallest Distance"
    };
    internal static Field MemberField() => new(Member, "Unit number (formula)", FieldKind.Script)
        { MissingValue = Value.Blank, Shown = e => e.Choice(Selection) == SpecificMember, Arena = "Unit Number" };

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Transporter, "Transporter", "Transfer",
            "Vehicles, such as forklifts, that each carry one part at a time between locations. A unit stays where it is freed. "
            + "It is not connected: Request, Transport and Free name it.",
            "M2 14h9V7h3l3 4v3M2 14V4M5 16.5a1.5 1.5 0 1 0 .01 0M14 16.5a1.5 1.5 0 1 0 .01 0")
        {
            IsShared = true, HasEntry = false,
            Fields = [
                new(Units, "Units", FieldKind.Whole, "units") { MissingValue = new Value(1), Arena = "Number of Units" },
                new(Speed, "Speed", FieldKind.Number, "metres per second") { Min = 0.001, Max = 1000, Arena = "Velocity" },
                new(Home, "Units start at", FieldKind.Reference) { ReferenceTo = ElementTypes.Location, Arena = "Initial Position" },
                new(Distances, "Distances, one per line: location | location | metres", FieldKind.Script)
                    { Arena = "Distance Set: the Distance data module's Beginning Station, Ending Station and Distance" }]
        },
        new(ElementTypes.Request, "Request", "Transfer",
            "Waits for a unit of a transporter, then for the unit to come to the part's location. Both count as transfer time. "
            + "The part keeps the unit until a Free.",
            "M10 3v2M5 13V9a5 5 0 0 1 10 0v4l1.5 2h-13zM8.5 17h3")
        {
            Exits = [""],
            Fields = [
                CarrierField(),
                SelectionField(),
                MemberField(),
                new(Priority, "Queue priority formula (lower goes first)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Priority" }]
        },
        new(ElementTypes.Transport, "Transport", "Transfer",
            "Takes each part on its unit to a location, for the distance there at the transporter's speed. The part keeps the unit "
            + "until a Free. It is not connected onward: the location leads on.",
            "M2 6h9v8H2zM11 9h4l3 3v2h-7M5 16.5a1.5 1.5 0 1 0 .01 0M14.5 16.5a1.5 1.5 0 1 0 .01 0")
        {
            Fields = [CarrierField(), .. TransferBlocks.DestinationFields()]
        },
        new(ElementTypes.Free, "Free", "Transfer",
            "Gives back the part's unit of a transporter. The unit stays where it is until another part requests it.",
            "M6 9V6a4 4 0 0 1 7.7-1.5M4 9h12v8H4zM10 12v2")
        {
            Exits = [""],
            Fields = [CarrierField()]
        },
    ];

    public static bool Uses(Element e) => e.Type is ElementTypes.Transporter or ElementTypes.Request or ElementTypes.Transport or ElementTypes.Free;

    /// The canvas summary.
    public static string Summary(Element e) => e.Type switch
    {
        ElementTypes.Transporter => e[Units].Number is { } n && e[Speed].Number is { } speed
            ? $"{Value.ShowNumber(n, CultureInfo.CurrentCulture)} × {Value.ShowNumber(speed, CultureInfo.CurrentCulture)} m/s" : "",
        ElementTypes.Request => e.Kind.Fields.First(f => f.Key == Selection).Options.First(o => o.Code == e.Choice(Selection)).Label,
        ElementTypes.Transport => TransferBlocks.Sending(e).TrimStart(',', ' '),
        _ => ""
    };

    /// The locations a transporter's distances name, which the model's structure follows as it follows connections.
    internal static IEnumerable<string> NamedLocations(ModelDoc doc, Element e) => e.Type == ElementTypes.Transporter
        ? TransferBlocks.Lines(e, Distances).SelectMany(line => line.Split('|').Take(2))
            .Select(name => TransferBlocks.FindLocation(doc, name.Trim())?.Id).OfType<string>()
        : [];

    /// The locations that transporters name, where their units start or in their distances. One that no part is sent to
    /// is a place for units only, such as a depot, and needs no connections.
    internal static HashSet<string> UnitPlaces(ModelDoc doc) => doc.Elements.Where(e => e.Type == ElementTypes.Transporter)
        .SelectMany(e => NamedLocations(doc, e).Append(e.Choice(Home))).ToHashSet();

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
            case ElementTypes.Transporter:
                var lines = TransferBlocks.Lines(e, Distances);
                if (lines.Length == 0)
                    faults.Add(new(Distances, "Enter the distance between each pair of locations that units travel between, such as Dock | Store | 40.", true));
                var given = new Dictionary<(string, string), int>();
                for (int i = 0; i < lines.Length; i++)
                {
                    int line = i + 1;
                    string[] parts = lines[i].Split('|');
                    if (parts.Length != 3)
                    {
                        faults.Add(new(Distances, $"Line {line}: enter two locations and the metres between them, such as Dock | Store | 40.", false));
                        continue;
                    }
                    if (parts.Take(2).Select(p => p.Trim()).FirstOrDefault(p => TransferBlocks.FindLocation(doc, p) == null) is { } missing)
                    {
                        faults.Add(new(Distances, $"Line {line}: there is no location named '{missing}'.", false));
                        continue;
                    }
                    var (from, to, metres) = Distance(doc, lines[i])!.Value;
                    if (from!.Id == to!.Id) faults.Add(new(Distances, $"Line {line}: give the distance between two different locations.", false));
                    else if (!(metres > 0) || !double.IsFinite(metres)) faults.Add(new(Distances, $"Line {line}: the distance must be a number of metres above 0.", false));
                    else if (given.TryGetValue(Pair(from.Id, to.Id), out int first))
                        faults.Add(new(Distances, $"Line {line}: line {first} already gives the distance between {from.DisplayName} and {to.DisplayName}.", false));
                    else given[Pair(from.Id, to.Id)] = line;
                }
                break;
            case ElementTypes.Request:
                CheckMember(e, formulas, faults);
                if (!e[Priority].IsBlank) Try(Priority, () => formulas?.Numeric($"{e.DisplayName}, priority", e.Choice(Priority), e.Id));
                break;
            case ElementTypes.Transport:
                TransferBlocks.CheckDestination(doc, e, formulas, faults);
                break;
        }
    }

    /// The unit number of a request for a specific unit.
    internal static void CheckMember(Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        if (e.Choice(Selection) != SpecificMember) return;
        if (e[Member].IsBlank) faults.Add(new(Member, "Enter the unit's number, such as 1, or a formula that gives it.", true));
        else
            try { formulas?.Numeric($"{e.DisplayName}, unit number", e.Choice(Member), e.Id); }
            catch (FormatException ex) { faults.Add(new(Member, ex.Message, false)); }
    }

    private static (string, string) Pair(string a, string b) => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);

    /// A line of distances: the two locations, and the metres between them. NaN when the metres are not a number.
    private static (Element? From, Element? To, double Metres)? Distance(ModelDoc doc, string line)
    {
        string[] parts = line.Split('|');
        if (parts.Length != 3) return null;
        double metres = double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : double.NaN;
        return (TransferBlocks.FindLocation(doc, parts[0].Trim()), TransferBlocks.FindLocation(doc, parts[1].Trim()), metres);
    }

    // ---------------------------------------------------------------- building
    /// The model's transporters, by element Id.
    internal static Dictionary<string, Transporter> Build(Simulation sim, ModelDoc doc, Structure structure)
    {
        var built = new Dictionary<string, Transporter>();
        foreach (var e in structure.InOrder.Where(e => e.Type == ElementTypes.Transporter))
        {
            // As in Arena, a distance is the same both ways.
            var metres = new Dictionary<(string, string), double>();
            foreach (string line in TransferBlocks.Lines(e, Distances))
            {
                var (from, to, distance) = Distance(doc, line)!.Value;
                string a = structure.KeyOf(from!.Id), b = structure.KeyOf(to!.Id);
                metres[(a, b)] = metres[(b, a)] = distance;
            }
            string name = e.DisplayName;
            built[e.Id] = new Transporter(sim, structure.KeyOf(e.Id), (int)e.Number(Units), e.Number(Speed), structure.KeyOf(e.Choice(Home)),
                (from, to) => metres.TryGetValue((from.Key, to.Key), out double m) ? m
                    : throw new FormatException($"{name}: no distance is given between {from.Key} and {to.Key}. Add it to the transporter's distances."));
        }
        return built;
    }

    internal static Engine.Request BuildRequest(Simulation sim, Element e, string key, Transporter transporter, ModelFormulas formulas)
    {
        var rule = e.Choice(Selection) switch
        {
            AtRandom => Transporter.Rule.Random,
            PreferredOrder => Transporter.Rule.PreferredOrder,
            SpecificMember => Transporter.Rule.SpecificMember,
            Farthest => Transporter.Rule.LargestDistance,
            Nearest => Transporter.Rule.SmallestDistance,
            _ => Transporter.Rule.Cyclical
        };
        var member = rule == Transporter.Rule.SpecificMember ? formulas.Numeric($"{e.DisplayName}, unit number", e.Choice(Member), key + "/unit") : null;
        var priority = e[Priority].IsBlank ? null : formulas.Numeric($"{e.DisplayName}, priority", e.Choice(Priority), key + "/priority");
        return new(sim, key, transporter, rule, member, priority);
    }
}
