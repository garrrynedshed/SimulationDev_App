namespace LineSimulator.Model;

public enum FieldKind { Time, Number, Whole, Percent, Choice, Reference, Script, Distribution }
public sealed record Option(string Code, string Label, string? Hint = null);

/// One value the user can enter. Times carry their own unit; Suffix is the rest of the unit, shown after the field.
public sealed record Field(string Key, string Label, FieldKind Kind, string Suffix = "")
{
    public Value? MissingValue { get; init; }
    public string DefaultUnit { get; init; } = "";
    /// The units the user can choose, each with its size in the base unit. Null for a value without its own unit.
    public IReadOnlyDictionary<string, double>? Units { get; init; }
    public Option[] Options { get; init; } = [];
    /// For Reference: the element type to choose from.
    public string ReferenceTo { get; init; } = "";
    public double Min { get; init; } = 1;
    public double Max { get; init; } = 1_000_000;
    public Func<Element, bool> Shown { get; init; } = _ => true;
    /// Not written to the file while it holds MissingValue, so that models which do not use a newer option still open
    /// in versions of the application that predate it.
    public bool OmitWhenDefault { get; init; }
    /// What Arena calls this value, for people who know Arena. The properties panel shows it when the pointer rests on the field.
    public string? Arena { get; init; }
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
    /// How Arena models this element, for an element Arena does not have under the same name. Shown with the description.
    public string? Arena { get; init; }
}

/// Every element the application offers. The toolbox, properties panel, checks and files all use this list.
public static class ElementTypes
{
    public const string Create = "create", Process = "process", Decide = "decide", Dispose = "dispose", Resource = "resource",
        Assign = "assign", Travel = "travel", Station = "station", Buffer = "buffer", Breakdown = "breakdown", Changeover = "changeover",
        Seize = "seize", TrySeize = "trySeize", Release = "release", ShiftClock = "shiftClock", Record = "record",
        Batch = "batch", Separate = "separate", Hold = "hold", Signal = "signal", Search = "search", Remove = "remove",
        Match = "match", Pickup = "pickup", Dropoff = "dropoff", Statistic = "statistic", Failure = "failure", ReadWrite = "readWrite",
        Location = "location", Route = "route", PickStation = "pickStation", Sequence = "sequence", Enter = "enter", Leave = "leave",
        Transporter = "transporter", Request = "request", Transport = "transport", Free = "free",
        Conveyor = "conveyor", Access = "access", Convey = "convey", Exit = "exit", StartConveyor = "startConveyor", StopConveyor = "stopConveyor",
        Store = "store", Unstore = "unstore", AdjustVariable = "adjustVariable", StateSet = "stateSet", Set = "set", Variables = "variables", Formulas = "formulas";
    public const string BatchMaximumWait = "batchMaxWait";
    public const string Same = "same", Random = "random", Always = "always", Output = "output", Scrap = "scrap", Neither = "neither";

    public static readonly IReadOnlyDictionary<string, double> SecondsPerUnit =
        new Dictionary<string, double> { ["s"] = 1, ["min"] = 60, ["h"] = 3600 };

    /// How a time varies. Every time can be a formula, worked out each time, as in Arena.
    /// <param name="randomFirst">Random is the first option, for times that have always been random, such as breakdowns.</param>
    internal static Field Varying(string key, string label, string same, Func<Element, bool>? shown = null, bool randomFirst = false)
    {
        Option[] usual = [new(Same, same), new(Random, "Random, on average", "Many short times and a few long ones (exponential).")];
        return new(key, label, FieldKind.Choice)
        {
            Options = [.. randomFirst ? usual.Reverse() : usual,
                new("formula", "Formula (seconds)", "An expression worked out each time, such as TRIA(5, 8, 12), NORM(10, 2) or Size * 3."),
                .. (key is "cycleVaries" or "workVaries" ? new Option[] { new(SavedDistributions.Mode,"Saved distribution") } : [])],
            Shown = shown ?? (_ => true)
        };
    }
    internal static Field Time(string key, string label, string unit, string suffix = "", Func<Element, bool>? shown = null) =>
        new(key, label, FieldKind.Time, suffix) { DefaultUnit = unit, Units = SecondsPerUnit, Shown = shown ?? (_ => true) };
    private static Field ResourceChoice(string label) => new("resource", label, FieldKind.Reference) { ReferenceTo = Resource, Arena = "Resource Name" };
    private static Field ResourceUnits(Func<Element,bool>? shown = null) => new("units", "Units requested", FieldKind.Whole)
        { MissingValue = new Value(1), Shown = shown ?? (_ => true), Arena = "Quantity" };
    private static Field Priority() => new("priority", "Queue priority formula (lower goes first)", FieldKind.Script)
        { MissingValue = Value.Blank, Arena = "Priority: High(1), Medium(2), Low(3) or an expression" };
    /// Arena's queue ranking. Parts waiting for one resource at several elements share its queue, in priority order.
    private static Field Ranking() => new(ProcessActions.Ranking, "Queue order", FieldKind.Choice)
    {
        Options = [
            new(ProcessActions.LowFirst, "First in, first out, or lowest priority first", "With a priority formula, the lowest value goes first. Equal values go in the order they came."),
            new(ProcessActions.HighFirst, "Highest priority first", "Equal values go in the order they came."),
            new(ProcessActions.LastInFirstOut, "Last in, first out", "After the priority formula, if there is one, the part that came last goes first.")],
        MissingValue = Value.Choice(ProcessActions.LowFirst), OmitWhenDefault = true, Shown = ProcessActions.Seizes,
        Arena = "Type, in the Queue data module: First In First Out, Last In First Out, Lowest or Highest Attribute Value"
    };
    private static Field Distribution(string label) => new(SavedDistributions.Field, label, FieldKind.Distribution)
        { MissingValue = Value.Blank, Shown = SavedDistributions.IsActive };

    public static readonly ElementType[] All =
    [
        new(Create, "Create", "Flow", "Where parts enter the model.", "M3 4v12M7 10h10M13 6l4 4-4 4")
        {
            Exits = [""], HasEntry = false,
            Fields = [
                new("arrivals", "Parts arrive", FieldKind.Choice) { Options = [new(Always, "Always available"),
                    new(Random, "At random times", "Many short gaps and a few long ones (exponential)."), new("distribution","Specified distribution","Enter a constant, EXPONENTIAL(mean), UNIFORM(min,max) or TRIANGULAR(min,mode,max), in seconds."),
                    new(SavedDistributions.Mode,"Saved distribution"),
                    new(CreateArrivals.Formula, "Formula (seconds)", "Worked out again before each arrival, such as NORM(60, 10) or 30 + EXPO(20)."),
                    new(CreateArrivals.Schedule, "By schedule", "At random times, with a rate per hour that changes with the time of day.")],
                    Arena = "Time Between Arrivals, Type: Random (Expo), Constant, Expression or Schedule" },
                new("firstArrival","First arrival",FieldKind.Choice) { Options = [new("interval","After the first interval"),new("zero","At time zero")],
                    Shown = e => e.Choice("arrivals") is not (Always or CreateArrivals.Schedule), Arena = "First Creation" },
                Time("interval", "One part every", "min", "on average",
                    e => e.Choice("arrivals") is not (Always or CreateArrivals.Schedule) && !SavedDistributions.IsActive(e))
                    with { Arena = "Time Between Arrivals: Value and Units" },
                Distribution("Interarrival distribution"),
                new(CreateArrivals.ScheduleField, "Arrivals per hour, by time of day (one period per line)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Shown = e => e.Choice("arrivals") == CreateArrivals.Schedule,
                        Arena = "Schedule Name, for a Schedule data module of arrival rates" },
                new(CreateArrivals.PerArrival, "Parts per arrival (formula; blank: 1)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Shown = e => e.Choice("arrivals") != Always, Arena = "Entities per Arrival" },
                new(CreateArrivals.Max, "Stop after this many arrivals (formula; blank: no limit)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Arena = "Max Arrivals" },
                new(CreateArrivals.EntityType, "Entity type of its parts (blank: none)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Arena = "Entity Type" }]
        },
        new(Process, "Process", "Flow", "Work done by a shared resource. Parts wait in a queue until it is free. The resource stays with a finished part that cannot move on.",
            "M10 3a7 7 0 1 0 .01 0M10 6v4l3 2")
        {
            Exits = [""],
            Fields = [
                new(ProcessActions.Field, "Action", FieldKind.Choice) { Options = [
                    new(ProcessActions.SeizeDelayRelease, "Take a resource, work, give it back"),
                    new(ProcessActions.SeizeDelay, "Take a resource and work; a Release gives it back", "The part keeps the resource when it leaves, until it reaches a Release."),
                    new(ProcessActions.DelayRelease, "Work, then give back a resource the part holds", "For a resource taken earlier by a Seize, or by a Process that keeps it."),
                    new(ProcessActions.Delay, "Work only, without a resource", "Every part works at once, for its own time.")],
                    MissingValue = Value.Choice(ProcessActions.SeizeDelayRelease), OmitWhenDefault = true,
                    Arena = "Action: Seize Delay Release, Seize Delay, Delay Release or Delay" },
                new("resourceMode", "Resource selection", FieldKind.Choice) { Options = [new("single","One resource"),new("cyclic","A set of resources")],
                    Shown = e => ProcessActions.Of(e) == ProcessActions.SeizeDelayRelease, Arena = "Resources, Type: Resource or Set" },
                new(ProcessActions.SetRule, "Which member of the set", FieldKind.Choice) { Options = [
                    new(ProcessActions.Cyclic, "Each in turn", "The next member after the one used last, in the order listed."),
                    new(ProcessActions.Preferred, "The first free one in the list"),
                    new(ProcessActions.Random, "Any free one, at random"),
                    new(ProcessActions.MostFree, "The one with the most units free", "For members with several units. Ties go to the first in the list."),
                    new(ProcessActions.FewestBusy, "The one with the fewest units busy", "For members with several units. Ties go to the first in the list."),
                    new(ProcessActions.Specific, "The one a formula gives",
                        "Its place in the list, counting from 1, such as an attribute saved by an earlier Process. The part waits for that member, even while others are free.")],
                    MissingValue = Value.Choice(ProcessActions.Cyclic), OmitWhenDefault = true, Shown = e => e.Cyclic,
                    Arena = "Selection Rule: Cyclical, Random, Preferred Order, Specific Member, Largest Remaining Capacity or Smallest Number Busy" },
                new(ProcessActions.SetIndex, "Member's place in the list (formula)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Shown = ProcessActions.TakesSpecificMember, Arena = "Set Index" },
                new("resource", "Done by", FieldKind.Reference) { ReferenceTo = Resource, Shown = e => !e.Cyclic && ProcessActions.UsesResource(e), Arena = "Resource Name" },
                new("resourceMembers","Ordered Resource IDs (one per line)",FieldKind.Script) { Shown = e => e.Cyclic, Arena = "Members, in the Set data module" },
                new(ProcessActions.SaveAttribute, "Save the member's place in attribute (blank: none)", FieldKind.Script)
                    { MissingValue = Value.Blank, OmitWhenDefault = true, Shown = e => e.Cyclic, Arena = "Save Attribute" },
                ResourceUnits(e => !e.Cyclic && ProcessActions.UsesResource(e)),
                new("additionalResources", "Additional resources (one ID or ID:units per line)", FieldKind.Script)
                    { MissingValue = Value.Blank, Shown = ProcessActions.UsesResource, Arena = "More rows under Resources" },
                StateSetBlock.StateChoice(ProcessActions.Seizes),
                Priority() with { Shown = ProcessActions.Seizes },
                Ranking(),
                new("preemption", "When this request is blocked", FieldKind.Choice)
                    { Options = [new("wait", "Wait for all needed resources"), new("interrupt", "Can interrupt lower-priority work")],
                        MissingValue = Value.Choice("wait"), Shown = ProcessActions.Seizes },
                new("interruptible", "Can its work be interrupted?", FieldKind.Choice)
                    { Options = [new("no","No"),new("yes","Yes, resume remaining work")], MissingValue = Value.Choice("no"), Shown = ProcessActions.Seizes },
                new("startTimeAttribute", "Record first service start in attribute (seconds)", FieldKind.Script)
                    { MissingValue = Value.Blank, Shown = ProcessActions.Seizes },
                Time("work", "Work takes", "min", "per part", e => !SavedDistributions.IsActive(e)) with { Arena = "Value and Units of the delay" },
                Varying("workVaries", "That time is", "The same for every part") with { Arena = "Delay Type: Constant, Expression, or a distribution" },
                Distribution("Service distribution"),
                TimeAllocations.Definition()]
        },
        new(Seize, "Seize", "Flow", "Reserves units of a resource until this part reaches its Release block.",
            "M3 10h6m4 0h4M7 6l4 4-4 4M12 6h4v8h-4")
        {
            Exits = [""], Fields = [ResourceChoice("Reserve"), ResourceUnits(), StateSetBlock.StateChoice(_ => true), Priority(), Ranking()]
        },
        new(TrySeize, "Try Seize", "Flow", "If the resource is free, reserves it and takes Yes. If it is busy, takes No immediately.",
            "M3 10h6l7-5M8 10l7 5M12 4.5l3.5.3-.8 3.4M12 15.5l3.5-.3-.8-3.4")
        {
            Exits = ["Reserved", "Unavailable"], Fields = [ResourceChoice("Try to reserve"), ResourceUnits()],
            Arena = "A Decide by condition, such as NR(Machine) < MR(Machine), with a Seize on its True branch."
        },
        new(Release, "Release", "Flow", "Returns units this part previously reserved with Seize or Try Seize.",
            "M3 6h4v8H3M8 10h9m-4-4 4 4-4 4")
        {
            Exits = [""], Fields = [ResourceChoice("Return"), ResourceUnits()]
        },
        new(Decide, "Decide", "Flow", "Sends each part one of two or more ways. If that way is full, the part waits. It does not switch.",
            "M2 10h6l7-5M8 10l7 5M12 4.5l3.5.3-.8 3.4M12 15.5l3.5-.3-.8-3.4")
        {
            Exits = ["Yes", "No"],
            Fields = [
                new("decideMode", "Branch by", FieldKind.Choice) { Options = [new("percent", "Percent"), new("formula", "Condition"),
                    new("shift", "Current shift"), new("hour", "Clock hour range"),
                    new(DecideBranches.Chance, "Percent, N ways", "One percent per branch. The parts left over take Else."),
                    new(DecideBranches.Condition, "Conditions, N ways", "Checked in order. The first that is true wins; if none is, Else.")],
                    MissingValue = Value.Choice("percent"), Arena = "Type: 2-way by Chance, 2-way by Condition, N-way by Chance or N-way by Condition" },
                new("chances", "Percent for each branch (one per line)", FieldKind.Script)
                    { Shown = e => e.Choice("decideMode") == DecideBranches.Chance, MissingValue = Value.Blank, OmitWhenDefault = true, Arena = "Percentages" },
                new("conditions", "Condition for each branch, checked in order (one per line)", FieldKind.Script)
                    { Shown = e => e.Choice("decideMode") == DecideBranches.Condition, MissingValue = Value.Blank, OmitWhenDefault = true, Arena = "Conditions" },
                new("yes", "Parts that go to Yes", FieldKind.Percent, "%") { Min = 0, Max = 100,
                    Shown = e => e.Choice("decideMode") is "" or "percent", MissingValue = Value.Blank, Arena = "Percent True (0-100)" },
                new("condition", "Yes if nonzero", FieldKind.Script) { Shown = e => e.Choice("decideMode") == "formula", MissingValue = Value.Blank,
                    Arena = "If: Expression, and its Value" },
                new("shiftMember", "Shift for Yes", FieldKind.Script) { Shown = e => e.Choice("decideMode") == "shift", MissingValue = Value.Blank },
                new("hourStart", "From hour (included)", FieldKind.Whole) { Shown = e => e.Choice("decideMode") == "hour", MissingValue = Value.Blank, Min = 0, Max = 23 },
                new("hourEnd", "To hour (excluded)", FieldKind.Whole) { Shown = e => e.Choice("decideMode") == "hour", MissingValue = Value.Blank, Min = 0, Max = 23 }]
        },
        new(ShiftClock, "Shift Clock", "Control", "Updates Clock.Shift and Clock.Hour on the simulation clock.",
            "M10 3a7 7 0 1 0 .01 0M10 6v4l3 2")
        {
            IsShared = true, HasEntry = false,
            Fields = [new("shiftSet", "Shift set", FieldKind.Script) { MissingValue = Value.Blank }],
            Arena = "No single module. In Arena, Schedule data modules change capacity over the day, and conditions work out the time of day from TNOW. "
                + "Here, they read Clock.Shift and Clock.Hour."
        },
        StatisticBlock.Type,
        new(Assign, "Assign", "Flow", "Set values in order when a part moves on. Formula times are in seconds.", "M3 7h14M3 12h14")
        {
            Exits = [""], Fields = [new("lines", "Assignments (one per line)", FieldKind.Script) { Arena = "Assignments" }]
        },
        new(Record, "Record", "Flow", "Counts parts, or collects a statistic, as each part passes. Takes no time. The statistics are cleared when the warm-up ends.",
            "M5 3h10v14H5zM8 7h4M8 10h4M8 13h2")
        {
            Exits = [""],
            Fields = [
                new("recordType", "Record", FieldKind.Choice) { Options = [
                    new(RecordBlock.Count, "Count", "Adds the value to a counter."),
                    new(RecordBlock.Interval, "Time interval", "Time since the time a value holds, such as Entity.CreateTime."),
                    new(RecordBlock.Between, "Time between", "Time since the previous part passed here."),
                    new(RecordBlock.Expression, "Expression", "The value of a formula.")],
                    Arena = "Type: Count, Time Interval, Time Between or Expression" },
                new("statistic", "Counter or tally name (blank: this element's name)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Counter Name or Tally Name" },
                new("value", "Add (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Shown = e => e.Choice("recordType") == RecordBlock.Count, Arena = "Value" },
                new("expression", "Formula to record", FieldKind.Script) { MissingValue = Value.Blank, Shown = e => e.Choice("recordType") == RecordBlock.Expression, Arena = "Value" },
                new("since", "Start time, in seconds (such as Entity.CreateTime)", FieldKind.Script)
                    { MissingValue = Value.Blank, Shown = e => e.Choice("recordType") == RecordBlock.Interval, Arena = "Attribute Name" }]
        },
        new(Batch, "Batch", "Flow", "Collects parts until a batch is complete, then sends them on as one part. A Separate can split a temporary batch again.",
            "M3 3.5h4v4H3zM3 12.5h4v4H3zM7 5.5l4 4.5-4 4.5M11 7h6v6h-6z")
        {
            Exits = [""],
            Fields = [
                new("batchType", "Batch type", FieldKind.Choice) { Options = [new("temporary", "Temporary", "A Separate can take the parts out again."),
                    new("permanent", "Permanent", "The parts become one for good.")], Arena = "Type: Temporary or Permanent" },
                new("batchSize", "Parts per batch", FieldKind.Whole, "parts") { Arena = "Batch Size" },
                Time(BatchMaximumWait, "Maximum wait", "s") with { MissingValue = new Value(null, "", "s"), OmitWhenDefault = true },
                new("batchRule", "Which parts go together", FieldKind.Choice) { Options = [new("any", "Any, in the order they arrive"),
                    new("attribute", "Only parts with the same value of")], Arena = "Rule: Any Entity or By Attribute" },
                new("batchBy", "Value that must match (such as Entity.Type)", FieldKind.Script) { MissingValue = Value.Blank, Shown = e => e.Choice("batchRule") == "attribute",
                    Arena = "Attribute Name" },
                new("saveCriterion", "The batch takes the attribute values of", FieldKind.Choice) { Options = [new("first", "The first part"),
                    new("last", "The last part"), new("sum", "All parts, added up"), new("product", "All parts, multiplied")],
                    Arena = "Save Criterion: First, Last, Sum or Product" },
                new("batchEntityType", "Entity type of the batch (blank: unchanged)", FieldKind.Script) { MissingValue = Value.Blank }]
        },
        new(Separate, "Separate", "Flow", "Splits a temporary batch into its parts again, or sends copies of each part on.",
            "M3 7h6v6H3zM9 10l4-4.5M9 10l4 4.5M13 2.5h4v4h-4zM13 13.5h4v4h-4z")
        {
            Exits = ["Original", "Duplicate"],
            Fields = [
                new("separateType", "Separate by", FieldKind.Choice) { Options = [new("duplicate", "Copying each part", "The part leaves by Original, its copies by Duplicate."),
                    new("split", "Splitting a temporary batch", "Its parts come out again and leave together.")],
                    Arena = "Type: Duplicate Original or Split Existing Batch" },
                new("copies", "Copies of each part (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Shown = e => e.Choice("separateType") == "duplicate", Arena = "# of Duplicates" },
                new("memberValues", "The parts' attribute values", FieldKind.Choice) { Options = [new("retain", "Keep their own"),
                    new("take", "Take those of the batch")], Shown = e => e.Choice("separateType") == "split",
                    Arena = "Member Attributes: Retain Original Entity Values or Take All Representative Values" }]
        },
        .. AdvancedBlocks.Types,
        .. VariableBlocks.Types,
        CollectionBlock.Type,
        ReadWriteBlock.Type,
        .. TransferBlocks.Types,
        .. EnterLeaveBlocks.Types,
        .. TransporterBlocks.Types,
        .. ConveyorBlocks.Types,
        new(Variables, "Variables", "Definitions", "Shared starting values. Assign can change them during a repeat.",
            "M3 5h18M3 12h18M3 19h18M7 2v6M16 9v6M10 16v6")
        {
            Arena = "Use the Variable data module for model-wide values.",
            IsShared = true,
            Fields = [new(DefinitionBlocks.Field, "Definitions", FieldKind.Script) { MissingValue = Value.Blank, Shown = _ => false }]
        },
        new(Formulas, "Formulas", "Definitions", "Named expressions, evaluated when a block reads their names.",
            "M8 21L13 3h5M6 9h10M16 15l5 5M21 15l-5 5")
        {
            Arena = "Use the Expression data module for named formulas.",
            IsShared = true,
            Fields = [new(DefinitionBlocks.Field, "Definitions", FieldKind.Script) { MissingValue = Value.Blank, Shown = _ => false }]
        },
        new(Dispose, "Dispose", "Flow", "Where parts leave the model.", "M17 4v12M3 10h10M9 6l4 4-4 4")
        {
            Fields = [new("countAs", "Count these parts as", FieldKind.Choice) { Options = [new(Output, "Output"), new(Scrap, "Scrap"), new(Neither, "Neither")] }]
        },
        new(Resource, "Resource", "Flow", "People or tools shared by several elements. It is not connected; a Process names it under \"Done by\".",
            "M10 3a3 3 0 1 0 .01 0M4 17c0-9 12-9 12 0z")
        {
            IsShared = true,
            Fields = [
                new("count", "How many", FieldKind.Whole, "units") { Arena = "Capacity" },
                new("staffingSchedule", "Daily staffing shifts", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Type: Based on Schedule, with a Schedule data module" },
                StateSetBlock.SetChoice()]
        },
        FailureBlock.Type,
        StateSetBlock.Type,
        SetBlock.Type,
        new(Station, "Station", "Production", "A machine that works on one part at a time. It stops when the next element is full.",
            "M2 17.5h16M4.5 17V7h11v10M8 7V3h4v4M8 11.5h4")
        {
            Exits = [""],
            Fields = [
                Time("cycle", "Cycle time", "s", "per part", e => !SavedDistributions.IsActive(e)) with { Arena = "Value and Units of a Process's delay" },
                Varying("cycleVaries", "That time is", "The same for every part") with { Arena = "Delay Type of a Process: Constant, Expression, or a distribution" },
                Distribution("Cycle time distribution"),
                TimeAllocations.Definition(),
                Time("breakdownEvery", "Breaks down every", "min", "of running", e => e.Breakdowns)
                    with { Arena = "Up Time of a Failure, with Uptime in this State only: Busy" },
                Varying("breakdownEveryVaries", "That time is", "The same every time", e => e.Breakdowns, randomFirst: true)
                    with { MissingValue = Value.Choice(Random), OmitWhenDefault = true },
                Time("repair", "Repair takes", "min", "", e => e.Breakdowns) with { Arena = "Down Time of a Failure" },
                Varying("repairVaries", "That time is", "The same every time", e => e.Breakdowns, randomFirst: true)
                    with { MissingValue = Value.Choice(Random), OmitWhenDefault = true },
                new("changeoverEvery", "Changeover every", FieldKind.Whole, "parts") { Shown = e => e.Changeovers },
                Time("changeover", "Changeover takes", "min", shown: e => e.Changeovers),
                Varying("changeoverVaries", "That time is", "The same every time", e => e.Changeovers)],
            Arena = "A Process that seizes, works and releases a resource with a capacity of 1. In Arena, a part moves on even when the next queue is full; "
                + "to stop the machine, as a Station does, seize space downstream before releasing it. Arena's Station module is different: a place that parts are routed to."
        },
        new(Travel, "Route (time or distance)", "Production", "Moves parts to the next station, each on its own. Enter how long a trip takes, or how far it is and how fast parts move. A part waits at the end until the next element has room.",
            "M2 14h5l5-8h6M14 3l4 3-4 3")
        {
            Exits = [""],
            Fields = RouteBlock.Fields(),
            Arena = "A Route between stations, from the Advanced Transfer panel, or a Delay. Its time is the Route Time."
        },
        new(Buffer, "Buffer", "Production", "Space for a limited number of waiting parts. When it is full, the element before it has to stop.",
            "M4 3v14M16 3v14M4 8h12M4 13.5h12")
        {
            Exits = [""],
            Fields = [new("holds", "Holds up to", FieldKind.Whole, "parts")],
            Arena = "No single module: Arena's queues have no limit. To limit the space, seize a resource with that capacity on the way in, and release it on the way out."
        },
        new(Breakdown, "Breakdown", "Production", "Drop it onto a station.", "M11 2L5 11h4l-1 7 7-10h-5z")
            { IsAttachment = true, Arena = "A Failure on the station's resource, whose up time counts only while it is busy." },
        new(Changeover, "Changeover", "Production", "Drop it onto a station.", "M4 6.5h12M13 3.5l3 3-3 3M16 13.5H4M7 10.5l-3 3 3 3")
            { IsAttachment = true, Arena = "No single module. Arena adds the time as a further delay every so many parts, counted in a variable." },
    ];

    public static readonly Field[] SettingsFields =
    [
        new("declarations", "Model names (one declaration per line)", FieldKind.Script) { Arena = "The Attribute, Variable and Expression data modules, with their rows and columns" },
        new("scheduleClockStart", "Clock at simulation start (HH:mm)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Start Date and Time, in Run Setup" },
        new("hours", "Simulated time, each repeat", FieldKind.Number, "h of production") { Min = 0.001, Max = 100_000, Arena = "Replication Length less the Warm-up Period, in Run Setup: Arena counts the warm-up in the replication" },
        new("warmup", "Warm-up, not counted", FieldKind.Number, "h") { Min = 0, Max = 100_000, Arena = "Warm-up Period, in Run Setup" },
        new("repeats", "Repeats", FieldKind.Whole, "runs") { Min = 1, Max = 1000, Arena = "Number of Replications, in Run Setup" },
        new(StopWhen, "Stop each repeat early when", FieldKind.Script) { MissingValue = Value.Blank, Arena = "Terminating Condition, in Run Setup" },
    ];
    /// Run setting: Arena's terminating condition, a formula asked after every event. Blank runs the full time.
    public const string StopWhen = "stopWhen";

    private static readonly Dictionary<string, ElementType> byKey = All.ToDictionary(t => t.Key);
    public static ElementType Get(string key) => byKey[key];
    /// The exits an element has now. Most types have fixed exits; an N-way Decide has one per branch, then Else, and a
    /// Match one per queue.
    public static string[] ExitsOf(Element e) => DecideBranches.IsNWay(e) ? DecideBranches.Labels(e) : e.Type == Match ? AdvancedBlocks.MatchExits(e)
        : e.Type == ReadWrite ? ReadWriteBlock.Exits(e) : e.Type == Leave ? EnterLeaveBlocks.Exits(e)
        : e.Type == Separate && e.Choice("separateType") == "split" ? [""] : Get(e.Type).Exits;
    /// Arena's Station: a place that parts are routed to, which is a Location or an Enter.
    public static bool IsPlace(string type) => type is Location or Enter;
    /// The element can be named in the reference field: an Enter wherever a Location can be.
    public static bool Fits(Field f, Element e) => e.Type == f.ReferenceTo || f.ReferenceTo == Location && e.Type == Enter;
    /// True for elements that stand on the canvas by themselves.
    public static bool Exists(string key) => byKey.TryGetValue(key, out var t) && !t.IsAttachment;
}
