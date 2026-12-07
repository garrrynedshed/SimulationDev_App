using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Failure module: a resource that fails now and then. After an up time, or a number of uses, all its units are
/// down for a down time. Each Failure element names the resource it fails; a resource can have several.
public static class FailureBlock
{
    public const string Resource = "failureResource", Kind = "failureType", AfterTime = "time", AfterUses = "count",
        UpTime = "upTime", UpUnit = "upTimeUnit", Counts = "upTimeCounts", Always = "always", WhileBusy = "busy",
        Uses = "failureCount", DownTime = "downTime", DownUnit = "downTimeUnit",
        Rule = "failureRule", Ignore = "ignore", Wait = "wait", Preempt = "preempt";
    public static readonly string[] FormulaFields = [UpTime, Uses, DownTime];

    private static readonly Option[] Units = [new("min", "Minutes"), new("h", "Hours"), new("s", "Seconds")];

    internal static readonly ElementType Type = new(ElementTypes.Failure, "Failure", "Flow",
        "Makes a resource fail now and then: after an up time or a number of uses, all its units are down for a while. It is not connected.",
        "M11 2 5 11h4l-1 7 6-9h-4z")
    {
        IsShared = true, HasEntry = false,
        Fields = [
            new(Resource, "Resource that fails", FieldKind.Reference) { ReferenceTo = ElementTypes.Resource, Arena = "Failures, in the Resource data module" },
            new(Kind, "It fails after", FieldKind.Choice) { Options = [
                new(AfterTime, "An up time", "Arena's time failure: the up time runs from the start, and again from the end of each repair."),
                new(AfterUses, "A number of uses", "Arena's count failure: each time a part gives the resource back is one use.")], Arena = "Type: Time or Count" },
            new(UpTime, "Up time (formula)", FieldKind.Script) { Shown = ByTime, Arena = "Up Time" },
            new(UpUnit, "Up time is in", FieldKind.Choice) { Options = Units, Shown = ByTime, Arena = "Up Time Units" },
            new(Counts, "The up time counts", FieldKind.Choice) { Options = [
                new(Always, "All the time"),
                new(WhileBusy, "Only while it is busy", "Arena's Uptime in this State only: Busy, for wear that comes with use.")], Shown = ByTime,
                Arena = "Uptime in this State only" },
            new(Uses, "Uses before it fails (formula)", FieldKind.Script) { Shown = e => !ByTime(e), Arena = "Count" },
            new(DownTime, "Down time (formula)", FieldKind.Script) { Arena = "Down Time" },
            new(DownUnit, "Down time is in", FieldKind.Choice) { Options = Units, Arena = "Down Time Units" },
            new(Rule, "If parts are at work when it fails", FieldKind.Choice) { Options = [
                new(Ignore, "They finish; the down time starts at once", "Arena's Ignore: once they finish, the resource is down for what is left of the down time."),
                new(Wait, "They finish first; then the down time starts", "Arena's Wait: no other part starts in the meantime."),
                new(Preempt, "They stop, and finish after the repair", "Arena's Preempt: parts in a Process stop at once and finish their remaining time after the repair, ahead of the parts that came after them.")],
                Arena = "Failure Rule, in the Resource data module: Ignore, Wait or Preempt" }]
    };

    private static bool ByTime(Element e) => e.Choice(Kind) != AfterUses;

    public static string Summary(Element e) => ByTime(e) ? e.Choice(Counts) == WhileBusy ? "Up time while busy" : "Up time" : "Count of uses";

    internal static void Check(Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        foreach (string field in ByTime(e) ? [UpTime, DownTime] : new[] { Uses, DownTime })
            if (e[field].IsBlank)
                faults.Add(new(field, field switch
                {
                    UpTime => "Enter the up time, such as EXPO(60).",
                    Uses => "Enter how many uses before it fails, such as 100.",
                    _ => "Enter the down time, such as UNIF(5, 15)."
                }, true));
            else
                try { formulas?.Numeric(e, e.Id, field); }
                catch (FormatException ex) { faults.Add(new(field, ex.Message, false)); }
    }

    /// Makes the failure part of the simulation, for the resource it names.
    internal static void Build(Element e, string key, Engine.Resource resource, ModelFormulas formulas)
    {
        var none = new Part();
        Func<long> Time(string field, string unit)
        {
            var value = formulas.Numeric(e, key, field);
            double seconds = ElementTypes.SecondsPerUnit[e.Choice(unit)];
            return () => Simulation.ToMicroseconds(value(none) * seconds);
        }
        Func<long>? up = null, uses = null;
        if (ByTime(e)) up = Time(UpTime, UpUnit);
        else
        {
            var count = formulas.Numeric(e, key, Uses);
            uses = () => (long)Math.Min(Math.Floor(count(none)), long.MaxValue);
        }
        var rule = e.Choice(Rule) switch { Wait => FailureRule.Wait, Preempt => FailureRule.Preempt, _ => FailureRule.Ignore };
        _ = new ResourceFailure(resource, new(Time(DownTime, DownUnit), up, uses, ByTime(e) && e.Choice(Counts) == WhileBusy, rule));
    }
}
