using System.Globalization;

namespace LineSimulator.Model;

/// A Route moves parts between stations, for a typed time or for a typed distance at a typed speed.
/// Its saved type is still "travel", so that older models open unchanged.
public static class RouteBlock
{
    public const string MoveBy = "moveBy", ByTime = "time", ByDistance = "distance", Time = "travelTime", Distance = "distance", Speed = "speed";
    public const double ShortestSeconds = 1e-6, LongestSeconds = 1_000_000 * 3600.0;

    public static readonly IReadOnlyDictionary<string, double> MetersPerUnit =
        new Dictionary<string, double> { ["m"] = 1, ["km"] = 1000, ["ft"] = 0.3048, ["yd"] = 0.9144, ["mi"] = 1609.344 };
    public static readonly IReadOnlyDictionary<string, double> MetersPerSecondPerUnit = new Dictionary<string, double>
        { ["m/s"] = 1, ["m/min"] = 1 / 60.0, ["km/h"] = 1 / 3.6, ["ft/s"] = 0.3048, ["ft/min"] = 0.00508, ["mph"] = 0.44704 };

    internal static Field[] Fields() =>
    [
        new(MoveBy, "Move between stations by", FieldKind.Choice)
            { Options = [new(ByTime, "Time"), new(ByDistance, "Distance")], MissingValue = Value.Choice(ByTime), OmitWhenDefault = true },
        ElementTypes.Varying("travelTimeVaries", "That time is", "The same for every trip") with { MissingValue = Value.Choice(ElementTypes.Same), OmitWhenDefault = true, Shown = e => !UsesDistance(e) },
        new(Time, "Time", FieldKind.Time, "per trip") { DefaultUnit = "s", Units = ElementTypes.SecondsPerUnit, Shown = e => !UsesDistance(e), Arena = "Route Time of a Route" },
        Quantity(Distance, "Distance", "m", MetersPerUnit),
        Quantity(Speed, "Speed", "m/s", MetersPerSecondPerUnit)
    ];
    private static Field Quantity(string key, string label, string unit, IReadOnlyDictionary<string, double> units) =>
        new(key, label, FieldKind.Number) { DefaultUnit = unit, Units = units, MissingValue = new Value(null, "", unit), OmitWhenDefault = true, Shown = UsesDistance };

    public static bool UsesDistance(Element e) => e.Choice(MoveBy) == ByDistance;

    /// The time of one trip. Null while a value is missing, not above 0, or gives a trip the simulation clock cannot hold.
    public static double? Seconds(Element e)
    {
        double? In(string key, IReadOnlyDictionary<string, double> units) => e[key] is { Number: > 0 } v ? v.Number * units[v.Unit] : null;
        double? seconds = UsesDistance(e) ? In(Distance, MetersPerUnit) / In(Speed, MetersPerSecondPerUnit) : In(Time, ElementTypes.SecondsPerUnit);
        return seconds is >= ShortestSeconds and <= LongestSeconds ? seconds : null;
    }

    /// What was typed, such as "12 s" or "30 m at 1.2 m/s". Empty while a value is missing.
    public static string Describe(Element e, CultureInfo culture)
    {
        string? Show(string key) => e[key].Number is { } n ? $"{Value.ShowNumber(n, culture)} {e[key].Unit}" : null;
        return !UsesDistance(e) ? Show(Time) ?? "" : Show(Distance) is { } distance && Show(Speed) is { } speed ? $"{distance} at {speed}" : "";
    }

    /// One row per Route, for reports.
    public static IEnumerable<(string Name, string MoveBy, string Setting, double? Seconds)> List(ModelDoc doc, CultureInfo culture) =>
        doc.Elements.Where(e => e.Type == ElementTypes.Travel)
            .Select(e => (e.DisplayName, UsesDistance(e) ? "Distance" : "Time", Describe(e, culture), Seconds(e)));
}
