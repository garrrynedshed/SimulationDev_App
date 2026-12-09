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
    private readonly Dictionary<string, long[]> exits = trace.Frames.SelectMany(frame => frame.Movements)
        .Where(move => move.Kind == AnimationMovementKind.Disposed)
        .GroupBy(move => move.Key)
        .ToDictionary(group => group.Key, group => group.Select(move => move.Microseconds).ToArray());

    internal static bool Supports(Element element) => element.Type is ElementTypes.Create or ElementTypes.Process or
        ElementTypes.Station or ElementTypes.Batch or ElementTypes.Separate or ElementTypes.Dispose;

    internal (int Count, long? Interval) Departures(string key, long clock)
    {
        if (!exits.TryGetValue(key, out var clocks)) return (0, null);
        int first = 0, end = clocks.Length;
        while (first < end)
        {
            int middle = first + (end - first) / 2;
            if (clocks[middle] <= clock) first = middle + 1;
            else end = middle;
        }
        return (first, first < 2 ? null : clocks[first - 1] - clocks[first - 2]);
    }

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
