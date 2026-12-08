namespace LineSimulator.Model;

/// Arena's Process actions, queue order and resource set rules.
public static class ProcessActions
{
    public const string Field = "action", SeizeDelayRelease = "seizeDelayRelease", SeizeDelay = "seizeDelay",
        DelayRelease = "delayRelease", Delay = "delay";
    public const string Ranking = "ranking", LowFirst = "low", HighFirst = "high", LastInFirstOut = "lifo";
    public const string SetRule = "setRule", Cyclic = "cyclic", Preferred = "preferred", Random = "random",
        MostFree = "mostFree", FewestBusy = "fewestBusy", Specific = "specific";
    /// Arena's Set Index, for the specific member rule, and Save Attribute.
    public const string SetIndex = "setIndex", SaveAttribute = "saveAttribute";
    public static readonly string[] OneLineFields = [SetIndex, SaveAttribute];

    /// What a Process does. Elements made before actions existed seize, work and release.
    public static string Of(Element e) => e.Choice(Field) is { Length: > 0 } action ? action : SeizeDelayRelease;
    /// Parts queue for a resource here.
    public static bool Seizes(Element e) => e.Type is ElementTypes.Seize || e.Type is ElementTypes.Process && Of(e) is SeizeDelayRelease or SeizeDelay;
    /// The Process names a resource: to take it, or to give it back.
    public static bool UsesResource(Element e) => e.Type != ElementTypes.Process || Of(e) != Delay;
    public static bool HighestFirst(Element e) => e.Choice(Ranking) == HighFirst;
    /// The Process takes the member of its set that a formula gives.
    public static bool TakesSpecificMember(Element e) => e.Cyclic && e.Choice(SetRule) == Specific;
}
