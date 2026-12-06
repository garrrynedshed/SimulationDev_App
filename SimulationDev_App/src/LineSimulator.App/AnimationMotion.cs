using System.Windows;
using LineSimulator.Engine;

namespace LineSimulator.App;

/// Cumulative distances are measured in floor-plan pixels after scaling each axis.
internal sealed class AnimationMotionPath
{
    private readonly Point[] vertices;
    private readonly double[] lengths;

    internal AnimationMotionPath(IEnumerable<Point> points)
    {
        var distinct = new List<Point>();
        foreach (var point in points)
            if (distinct.Count == 0 || distinct[^1] != point) distinct.Add(point);
        if (distinct.Count == 0) throw new ArgumentException("A motion path needs a vertex.", nameof(points));
        vertices = distinct.ToArray();
        lengths = new double[vertices.Length];
        for (int i = 1; i < vertices.Length; i++)
            lengths[i] = lengths[i-1] + (vertices[i] - vertices[i-1]).Length;
    }

    internal Point At(long entered, long due, long clock)
    {
        if (clock >= due) return vertices[^1];
        if (clock <= entered || vertices.Length == 1) return vertices[0];
        double distance = lengths[^1] * ((double)(clock-entered) / (due-entered));
        int i = Array.BinarySearch(lengths, distance);
        if (i >= 0) return vertices[i];
        i = ~i;
        return vertices[i-1] + (vertices[i] - vertices[i-1]) * ((distance-lengths[i-1]) / (lengths[i]-lengths[i-1]));
    }
}

/// Replay only settled simulation frames. A blocked entity retains its last entry and travel deadline.
internal sealed class AnimationMotion(AnimationTrace trace)
{
    internal long EndMicroseconds { get; } = trace.PlaybackEndMicroseconds ?? trace.Frames.LastOrDefault()?.Microseconds ?? 0;
    private readonly Dictionary<AnimationFrame, int> indices = new(
        trace.Frames.Select((frame, index) => KeyValuePair.Create(frame, index)), ReferenceEqualityComparer.Instance);
    private readonly Dictionary<long, AnimationMovement> active = [];
    private int cursor = -1;

    internal IReadOnlyDictionary<long, AnimationMovement> Seek(AnimationFrame frame)
    {
        int target = indices[frame];
        if (target < cursor)
        {
            active.Clear();
            cursor = -1;
        }
        while (cursor < target)
            foreach (var movement in trace.Frames[++cursor].Movements)
            {
                switch (movement.Kind)
                {
                    case AnimationMovementKind.Created:
                    case AnimationMovementKind.Entered:
                        active[movement.EntityId] = movement;
                        break;
                    case AnimationMovementKind.Disposed:
                        active.Remove(movement.EntityId);
                        break;
                }
            }
        return active;
    }
}
