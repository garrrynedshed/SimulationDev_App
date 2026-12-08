using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's allocation of the time of a Process or Station: which of a part's times it adds to in the entity statistics.
public static class TimeAllocations
{
    public const string Field = "allocation", ValueAdded = "va", NonValueAdded = "nva", Transfer = "transfer", Wait = "wait", Other = "other";

    internal static Model.Field Definition() => new(Field, "Time counts as", FieldKind.Choice)
    {
        Options = [new(ValueAdded, "Value added"), new(NonValueAdded, "Non-value added", "Working time that adds no value, such as inspection."),
            new(Transfer, "Transfer", "Like time on a Route."), new(Wait, "Wait", "Like waiting in a queue."), new(Other, "Other", "None of those.")],
        MissingValue = Value.Choice(ValueAdded), OmitWhenDefault = true, Arena = "Allocation: Value Added, Non-Value Added, Transfer, Wait or Other"
    };

    public static TimeAllocation Of(Element e) => e.Choice(Field) switch
    {
        NonValueAdded => TimeAllocation.NonValueAdded,
        Transfer => TimeAllocation.Transfer,
        Wait => TimeAllocation.Wait,
        Other => TimeAllocation.Other,
        _ => TimeAllocation.ValueAdded
    };
}
