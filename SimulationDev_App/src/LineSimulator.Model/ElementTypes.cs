namespace LineSimulator.Model;

public enum FieldKind { Time, Number, Whole, Percent, Choice, Reference, Script }
public sealed record Option(string Code, string Label, string? Hint = null);

/// One value the user can enter. Times carry their own unit; Suffix is the rest of the unit, shown after the field.
public sealed record Field(string Key, string Label, FieldKind Kind, string Suffix = "")
{
    public string DefaultUnit { get; init; } = "";
    public Option[] Options { get; init; } = [];
    /// For Reference: the element type to choose from.
    public string ReferenceTo { get; init; } = "";
    public double Min { get; init; } = 1;
    public double Max { get; init; } = 1_000_000;
    public Func<Element, bool> Shown { get; init; } = _ => true;
}

public sealed record ElementType(string Key, string Name, string Group, string Description, string Icon)
{
    public string[] Exits { get; init; } = [];
    public bool HasEntry { get; init; } = true;
    /// Named by other elements instead of being connected.
    public bool IsShared { get; init; }
    /// Dropped onto a station instead of onto the canvas.
    public bool IsAttachment { get; init; }
    public Field[] Fields { get; init; } = [];
    public bool CanBeConnectedTo => HasEntry && !IsShared;
}

/// Every element the application offers. The toolbox, properties panel, checks and files all use this list.
public static class ElementTypes
{
    public const string Create = "create", Process = "process", Decide = "decide", Dispose = "dispose", Resource = "resource",
        Assign = "assign", Travel = "travel", Station = "station", Buffer = "buffer", Breakdown = "breakdown", Changeover = "changeover";
    public const string Same = "same", Random = "random", Always = "always", Output = "output", Scrap = "scrap", Neither = "neither";

    public static readonly IReadOnlyDictionary<string, double> SecondsPerUnit =
        new Dictionary<string, double> { ["s"] = 1, ["min"] = 60, ["h"] = 3600 };

    private static Field Varying(string key, string label, string same, Func<Element, bool>? shown = null) =>
        new(key, label, FieldKind.Choice)
        {
            Options = [new(Same, same), new(Random, "Random, on average", "Many short times and a few long ones (exponential)."), .. (key is "workVaries" or "cycleVaries" ? new Option[] { new("formula","Formula (seconds)") } : [])],
            Shown = shown ?? (_ => true)
        };
    private static Field Time(string key, string label, string unit, string suffix = "", Func<Element, bool>? shown = null) =>
        new(key, label, FieldKind.Time, suffix) { DefaultUnit = unit, Shown = shown ?? (_ => true) };

    public static readonly ElementType[] All =
    [
        new(Create, "Create", "Flow", "Where parts enter the model.", "M3 4v12M7 10h10M13 6l4 4-4 4")
        {
            Exits = [""], HasEntry = false,
            Fields = [
                new("arrivals", "Parts arrive", FieldKind.Choice) { Options = [new(Always, "Always available"),
                    new(Random, "At random times", "Many short gaps and a few long ones (exponential)."), new("distribution","Specified distribution","Enter a constant, EXPONENTIAL(mean), UNIFORM(min,max) or TRIANGULAR(min,mode,max), in seconds.")] },
                new("firstArrival","First arrival",FieldKind.Choice) { Options = [new("interval","After the first interval"),new("zero","At time zero")], Shown = e => e.Choice("arrivals") != Always },
                Time("interval", "One part every", "min", "on average", e => e.Choice("arrivals") != Always)]
        },
        new(Process, "Process", "Flow", "Work done by a shared resource. Parts wait in a queue until it is free. The resource stays with a finished part that cannot move on.",
            "M10 3a7 7 0 1 0 .01 0M10 6v4l3 2")
        {
            Exits = [""],
            Fields = [
                new("resourceMode", "Resource selection", FieldKind.Choice) { Options = [new("single","One resource"),new("cyclic","Cyclic ordered set")] },
                new("resource", "Done by", FieldKind.Reference) { ReferenceTo = Resource, Shown = e => !e.Cyclic },
                new("resourceMembers","Ordered Resource IDs (one per line)",FieldKind.Script) { Shown = e => e.Cyclic },
                Time("work", "Work takes", "min", "per part"),
                Varying("workVaries", "That time is", "The same for every part")]
        },
        new(Decide, "Decide", "Flow", "Sends each part one of two ways. If that way is full, the part waits. It does not switch.",
            "M2 10h6l7-5M8 10l7 5M12 4.5l3.5.3-.8 3.4M12 15.5l3.5-.3-.8-3.4")
        {
            Exits = ["Yes", "No"],
            Fields = [new("yes", "Parts that go to Yes", FieldKind.Percent, "%") { Min = 0, Max = 100 }]
        },
        new(Assign, "Assign", "Flow", "Set values in order when a part moves on. Formula times are in seconds.", "M3 7h14M3 12h14")
        {
            Exits = [""], Fields = [new("lines", "Assignments (one per line)", FieldKind.Script)]
        },
        CollectionBlock.Type,
        new(Dispose, "Dispose", "Flow", "Where parts leave the model.", "M17 4v12M3 10h10M9 6l4 4-4 4")
        {
            Fields = [new("countAs", "Count these parts as", FieldKind.Choice) { Options = [new(Output, "Output"), new(Scrap, "Scrap"), new(Neither, "Neither")] }]
        },
        new(Resource, "Resource", "Flow", "People or tools shared by several elements. It is not connected; a Process names it under \"Done by\".",
            "M10 3a3 3 0 1 0 .01 0M4 17c0-9 12-9 12 0z")
        {
            IsShared = true,
            Fields = [new("count", "How many", FieldKind.Whole, "people or tools")]
        },
        new(Station, "Station", "Production", "A machine that works on one part at a time. It stops when the next element is full.",
            "M2 17.5h16M4.5 17V7h11v10M8 7V3h4v4M8 11.5h4")
        {
            Exits = [""],
            Fields = [
                Time("cycle", "Cycle time", "s", "per part"),
                Varying("cycleVaries", "That time is", "The same for every part"),
                Time("breakdownEvery", "Breaks down every", "min", "of running, average", e => e.Breakdowns),
                Time("repair", "Repair takes", "min", "on average", e => e.Breakdowns),
                new("changeoverEvery", "Changeover every", FieldKind.Whole, "parts") { Shown = e => e.Changeovers },
                Time("changeover", "Changeover takes", "min", shown: e => e.Changeovers),
                Varying("changeoverVaries", "That time is", "The same every time", e => e.Changeovers)]
        },
        new(Travel, "Travel", "Production", "Parts travel independently for the specified time. A part waits at the end until the next element has room.",
            "M2 14h5l5-8h6M14 3l4 3-4 3")
        {
            Exits = [""],
            Fields = [Time("travelTime", "Travel time", "s", "per trip")]
        },
        new(Buffer, "Buffer", "Production", "Space for a limited number of waiting parts. When it is full, the element before it has to stop.",
            "M4 3v14M16 3v14M4 8h12M4 13.5h12")
        {
            Exits = [""],
            Fields = [new("holds", "Holds up to", FieldKind.Whole, "parts")]
        },
        new(Breakdown, "Breakdown", "Production", "Drop it onto a station.", "M11 2L5 11h4l-1 7 7-10h-5z") { IsAttachment = true },
        new(Changeover, "Changeover", "Production", "Drop it onto a station.", "M4 6.5h12M13 3.5l3 3-3 3M16 13.5H4M7 10.5l-3 3 3 3") { IsAttachment = true },
    ];

    public static readonly Field[] SettingsFields =
    [
        new("declarations", "Model names (one declaration per line)", FieldKind.Script),
        new("hours", "Simulated time, each repeat", FieldKind.Number, "h of production") { Min = 0.001, Max = 100_000 },
        new("warmup", "Warm-up, not counted", FieldKind.Number, "h") { Min = 0, Max = 100_000 },
        new("repeats", "Repeats", FieldKind.Whole, "runs") { Min = 1, Max = 1000 },
    ];

    private static readonly Dictionary<string, ElementType> byKey = All.ToDictionary(t => t.Key);
    public static ElementType Get(string key) => byKey[key];
    /// True for elements that stand on the canvas by themselves.
    public static bool Exists(string key) => byKey.TryGetValue(key, out var t) && !t.IsAttachment;
}
