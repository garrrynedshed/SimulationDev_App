namespace LineSimulator.Engine;

/// Playback uses frame indices. Each frame is the settled state at its recorded simulation clock.
/// Truncated means at least one later clock (or an oversized first frame) was omitted.
public sealed record AnimationTrace(AnimationFrame[] Frames, bool Truncated)
{
    public long WarmupMicroseconds { get; init; }
    /// Complete run horizon, or the last complete frame when bounded. Null for an empty prefix or older file.
    public long? PlaybackEndMicroseconds { get; init; }
}

public sealed record AnimationFrame(long Microseconds, long Created, long Disposed, AnimationNode[] Nodes)
{
    /// Apply in array order, once per frame, starting at frame zero. Seeking never advances the simulation.
    public AnimationMovement[] Movements { get; init; } = [];
}

public enum AnimationMovementKind { Created, Entered, Queued, Blocked, WorkStarted, Disposed }

/// RelatedKey is the previous location on entry/disposal, the destination on blocking, or the resource on work start.
/// TransitEndMicroseconds is physical arrival at a Travel endpoint. A blocked entity remains there until release.
public sealed record AnimationMovement(long EntityId, string CreateKey, long Microseconds,
    AnimationMovementKind Kind, string Key, string? RelatedKey, long? TransitEndMicroseconds);

/// Inside counts parts. Busy counts seized resource units. Queued counts process resource requests.
public sealed record AnimationNode(string Key, long Inside, long? Queued, StationState? State, int? Busy);

internal sealed class AnimationTraceRecorder
{
    internal const int MaxFrames = 1024, MaxNodeSamples = 16384;
    internal const int MaxMovements = 8192;
    private readonly List<AnimationFrame> frames = [];
    private readonly List<AnimationMovement> pending = [];
    private int movementCount;
    private int samples;
    internal bool Truncated { get; private set; }

    internal void Record(Part part, long clock, AnimationMovementKind kind, string key,
        string? related = null, long? transitEnd = null)
    {
        if (Truncated) return;
        if (movementCount == MaxMovements)
        {
            // A clock is atomic. Publishing only its first moves would disagree with its settled node counts.
            pending.Clear();
            Truncated = true;
            return;
        }
        pending.Add(new(part.Id, part.CreateKey, clock, kind, key, related, transitEnd));
        movementCount++;
    }

    internal void Move(Part part, Element from, Element to, long clock)
    {
        if (Truncated) return;
        string previous = from.Key;
        foreach (var via in part.Passing)
        {
            Record(part, clock, AnimationMovementKind.Entered, via.Key, previous);
            if (Truncated) return;
            previous = via.Key;
        }
        Record(part, clock, to is Dispose ? AnimationMovementKind.Disposed : AnimationMovementKind.Entered,
            to.Key, previous, to is Travel route ? clock + route.DurationMicroseconds : null);
    }

    internal void Capture(Simulation sim, bool anotherClockPending = false)
    {
        if (Truncated) return;
        int width = sim.Nodes.Count + sim.Resources.Count;
        if (frames.Count >= MaxFrames || width > MaxNodeSamples - samples)
        {
            Truncated = true;
            return;
        }
        var nodes = new AnimationNode[width];
        int i = 0;
        foreach (var node in sim.Nodes)
            nodes[i++] = new(node.Key, (node as Element)?.Inside ?? 0, (node as Process)?.Queued,
                (node as Station)?.State, null);
        foreach (var resource in sim.Resources)
            nodes[i++] = new(resource.Key, 0, null, null, resource.Busy);
        frames.Add(new(sim.Now, sim.Created, sim.Disposed, nodes) { Movements = pending.ToArray() });
        pending.Clear();
        samples += width;
        if (anotherClockPending && (frames.Count == MaxFrames || width > MaxNodeSamples - samples))
            Truncated = true;
    }

    internal AnimationTrace Finish(Simulation sim) => new(frames.ToArray(), Truncated)
    {
        WarmupMicroseconds = sim.Warmup,
        PlaybackEndMicroseconds = Truncated ? frames.LastOrDefault()?.Microseconds : sim.Now
    };
}
