using LineSimulator.Engine;
using LineSimulator.Model;
using Element = LineSimulator.Model.Element;

namespace LineSimulator.App;

/// Actual forward transfers indexed once per captured preview. The same query works while playing or seeking backwards.
internal sealed class AnimationTiming(AnimationTrace trace)
{
    private readonly Dictionary<string, long[]> transfers = trace.Frames.SelectMany(frame => frame.Movements)
        .Where(move => move.RelatedKey != null && move.Kind is AnimationMovementKind.Entered or AnimationMovementKind.Disposed)
        .GroupBy(move => move.RelatedKey!)
        .ToDictionary(group => group.Key, group => group.Select(move => move.Microseconds).Distinct().Order().ToArray());
    internal static bool Supports(Element element) => element.Type is ElementTypes.Create or ElementTypes.Process or
        ElementTypes.Station or ElementTypes.Batch or ElementTypes.Separate;

    internal long? NextTransfer(string key, long clock)
    {
        if (!transfers.TryGetValue(key, out var clocks)) return null;
        int index = Array.BinarySearch(clocks, clock);
        int next = index < 0 ? ~index : index + 1;
        return next < clocks.Length ? clocks[next] : null;
    }

    internal string Label(Element element, string key, long clock)
    {
        bool source = element.Type == ElementTypes.Create;
        if (source && element.Choice("arrivals") == ElementTypes.Always && CreateArrivals.Unlimited(element))
            return "Always available";
        if (NextTransfer(key, clock) is not { } next) return source ? "No later release" : "No later exit";
        double seconds = Math.Ceiling((next - clock) / 10_000.0) / 100;
        return $"{(source ? "Next release" : "Next exit")} {seconds:0.##} s";
    }
}
