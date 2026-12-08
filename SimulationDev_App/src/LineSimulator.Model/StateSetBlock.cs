namespace LineSimulator.Model;

/// Arena's StateSet module: states that a resource can be in besides idle, busy, inactive and failed, such as Setup, and
/// names for those four. A Resource names the set it uses. A Seize, or a Process that takes the resource, names the state
/// the resource is in while the part holds it. STATE gives such a state as its place in the set, counting from 1.
public static class StateSetBlock
{
    public const string States = "states", Set = "stateSet", ResourceState = "resourceState";
    /// Fields that hold one name on one line.
    public static readonly string[] OneLineFields = [ResourceState];

    /// One state of a set. Autostate is the value of STATE whose name it gives: -1 for idle, -2 busy, -3 inactive and
    /// -4 failed. It is 0 for a state of its own, which a Seize or Process puts the resource in.
    public sealed record State(string Name, int Autostate);

    /// The states every resource has, with the values STATE gives them, in Arena's order.
    private static readonly (string Name, int Value)[] Autostates = [("Idle", -1), ("Busy", -2), ("Inactive", -3), ("Failed", -4)];

    internal static readonly ElementType Type = new(ElementTypes.StateSet, "StateSet", "Flow",
        "States that resources can be in besides idle, busy, inactive and failed, such as Setup. A Resource names the set it uses; a Seize or Process "
        + "names the state it puts the resource in. It is not connected.",
        "M3 5h2M8 5h9M3 10h2M8 10h9M3 15h2M8 15h9")
    {
        IsShared = true, HasEntry = false,
        Fields = [new(States, "States, one per line (Waiting = Idle gives the idle state a name)", FieldKind.Script)
            { Arena = "States: State Name, and AutoState or Failure" }]
    };

    /// The field on a Resource: the set it uses.
    internal static Field SetChoice() => new(Set, "State set", FieldKind.Reference)
        { ReferenceTo = ElementTypes.StateSet, MissingValue = Value.Blank, OmitWhenDefault = true, Arena = "StateSet Name" };

    /// The field on a Seize, or on a Process that takes a resource: the state the resource is in while the part holds it.
    internal static Field StateChoice(Func<Element, bool> shown) => new(ResourceState, "Resource state while in use (blank: Busy)", FieldKind.Script)
        { MissingValue = Value.Blank, OmitWhenDefault = true, Shown = shown, Arena = "Resource State" };

    /// The canvas summary.
    public static string Summary(Element e) => e.Choice(States).Split('\n').Count(line => line.Trim() != "") switch
    {
        1 => "1 state",
        var count => $"{count} states"
    };

    /// The states of a set, in order. Blank lines do not count.
    public static State[] Parse(Element set)
    {
        var states = new List<State>();
        int line = 0;
        foreach (string raw in set.Choice(States).Split('\n'))
        {
            line++;
            string text = raw.Trim();
            if (text == "") continue;
            int equals = text.IndexOf('=');
            string name = (equals < 0 ? text : text[..equals]).Trim();
            try
            {
                if (name == "") throw new FormatException("Enter the state's name before =.");
                int autostate = 0;
                if (equals >= 0)
                {
                    string named = text[(equals + 1)..].Trim();
                    var match = Autostates.FirstOrDefault(a => a.Name.Equals(named, StringComparison.OrdinalIgnoreCase));
                    if (match.Name == null) throw new FormatException("After =, write Idle, Busy, Inactive or Failed.");
                    if (states.FirstOrDefault(s => s.Autostate == match.Value) is { } earlier)
                        throw new FormatException($"{earlier.Name} already names {match.Name}. Give it one name.");
                    autostate = match.Value;
                }
                if (Autostates.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && a.Value != autostate))
                    throw new FormatException($"{name} is already one of the states of every resource. Give this one another name.");
                if (states.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("Another state has this name. Give each its own.");
                states.Add(new(name, autostate));
            }
            catch (FormatException ex) { throw new FormatException($"Line {line}, {text}: {ex.Message}"); }
        }
        return [.. states];
    }

    /// The set a resource uses, or null.
    public static Element? SetOf(ModelDoc doc, Element resource) => doc.Find(resource.Choice(Set)) is { Type: ElementTypes.StateSet } set ? set : null;

    /// The state a Seize or Process names; "" for Busy, or when it takes no resource.
    private static string Named(Element e) => e.ShownFields.Any(f => f.Key == ResourceState) ? e.Choice(ResourceState).Trim() : "";

    /// The resources whose state a Seize or Process sets: its resource, or each member of its set.
    private static IEnumerable<string> Resources(Element e) => e.Cyclic ? e.MemberIds : [e.Choice("resource")];

    /// The value of STATE while a part of this Seize or Process holds the resource: the place of the state it names in the
    /// resource's set, counting from 1. 0 for busy, also when the state it names is the set's name for Busy.
    public static int Place(ModelDoc doc, Element e, string resourceId)
    {
        string name = Named(e);
        if (name == "" || doc.Find(resourceId) is not { } resource || SetOf(doc, resource) is not { } set) return 0;
        var states = Parse(set);
        int i = Array.FindIndex(states, s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i < 0 || states[i].Autostate != 0 ? 0 : i + 1;
    }

    /// The place of the state each resource a Process can take goes into; null when it names no state.
    internal static Func<Engine.Resource, int>? Places(ModelDoc doc, Element e, IReadOnlyDictionary<string, Engine.Resource> resources)
    {
        if (Named(e) == "") return null;
        var places = Resources(e).Where(resources.ContainsKey).Distinct().ToDictionary(id => resources[id], id => Place(doc, e, id));
        return resource => places.GetValueOrDefault(resource);
    }

    /// The values of STATE for a resource, with their names, in the order a report lists them: the states of its set, in
    /// the set's order, then those of every resource that the set does not name, in Arena's order: idle, busy, inactive
    /// and failed.
    public static IReadOnlyList<(double Value, string Name)> Names(ModelDoc doc, Element? resource)
    {
        State[] states = [];
        if (resource is { Type: ElementTypes.Resource } && SetOf(doc, resource) is { } set)
            try { states = Parse(set); }
            catch (FormatException) { } // The set's own fault says why.
        return [.. states.Select((s, i) => (s.Autostate != 0 ? (double)s.Autostate : i + 1, s.Name)),
            .. Autostates.Where(a => !states.Any(s => s.Autostate == a.Value)).Select(a => ((double)a.Value, a.Name))];
    }

    internal static void Check(Element e, List<Fault> faults)
    {
        if (e.Choice(States).Trim() == "") faults.Add(new(States, "Enter the states, one per line, such as Setup.", true));
        else
            try { Parse(e); }
            catch (FormatException ex) { faults.Add(new(States, ex.Message, false)); }
    }

    /// A Seize or Process that names a state: each resource it can take needs a set with that state, of its own or the
    /// set's name for Busy.
    internal static void CheckState(ModelDoc doc, Element e, List<Fault> faults)
    {
        string name = Named(e);
        if (name == "") return;
        foreach (var resource in Resources(e).Select(doc.Find).OfType<Element>().Where(r => r.Type == ElementTypes.Resource))
        {
            string? fix = null;
            if (SetOf(doc, resource) is not { } set) fix = $"{resource.DisplayName} has no state set. Choose one for it, or leave the state blank for Busy.";
            else
            {
                State[] states;
                try { states = Parse(set); }
                catch (FormatException) { continue; } // The set's own fault says why.
                if (states.Length == 0) continue;
                var state = states.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (state == null) fix = $"{set.DisplayName} has no state named {name}. Its states are {string.Join(", ", states.Select(s => s.Name))}.";
                else if (state.Autostate is not (0 or -2))
                    fix = $"{state.Name} is the name in {set.DisplayName} for {Autostates.Single(a => a.Value == state.Autostate).Name}, which a part cannot put "
                        + "the resource in. Name a state of its own, or leave it blank for Busy.";
            }
            if (fix == null) continue;
            faults.Add(new(ResourceState, fix, false));
            return;
        }
    }
}
