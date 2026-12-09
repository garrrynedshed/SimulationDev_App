using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace LineSimulator.Engine;

/// Playback uses frame indices. Each frame is the settled state at its recorded simulation clock.
/// Truncated means at least one later clock (or an oversized first frame) was omitted.
public sealed record AnimationTrace
{
    public AnimationFrame[] Frames { get; }
    public bool Truncated { get; }

    public AnimationTrace(AnimationFrame[] frames, bool truncated)
    {
        (Frames, Truncated) = (frames, truncated);
        if (!frames.Any(frame => frame.ChangedIndices != null)) return;
        var snapshot = ImmutableList<AnimationNode>.Empty;
        foreach (var frame in frames)
        {
            if (frame.ChangedIndices == null)
            {
                snapshot = frame.RecordedNodes.ToImmutableList();
                continue;
            }
            for (int i = 0; i < frame.ChangedIndices.Length; i++)
                snapshot = snapshot.SetItem(frame.ChangedIndices[i], frame.RecordedNodes[i]);
            frame.Snapshot = snapshot;
        }
    }
    public long WarmupMicroseconds { get; init; }
    /// Complete run horizon, or the last complete frame when bounded. Null for an empty prefix or older file.
    public long? PlaybackEndMicroseconds { get; init; }
}

public sealed record AnimationFrame(long Microseconds, long Created, long Disposed,
    [property: JsonPropertyName("Nodes")] AnimationNode[] RecordedNodes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? ChangedIndices { get; init; }
    internal ImmutableList<AnimationNode>? Snapshot { get; set; }
    /// Full settled state, including nodes unchanged since earlier clocks.
    [JsonIgnore] public AnimationNode[] Nodes => Snapshot?.ToArray() ?? RecordedNodes;
    /// Apply in array order, once per frame, starting at frame zero. Seeking never advances the simulation.
    public AnimationMovement[] Movements { get; init; } = [];
    /// The inspection chart's formula values for parts that completed at this clock, in completion order.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double[]? InspectionValues { get; init; }
}

public enum AnimationMovementKind { Created, Entered, Queued, Blocked, WorkStarted, Disposed, WorkEnded }

/// RelatedKey is the previous location on entry/disposal, the destination on blocking, or the resource on work start.
/// TransitEndMicroseconds is physical arrival at a Travel endpoint. A blocked entity remains there until release.
public sealed record AnimationMovement(long EntityId, string CreateKey, long Microseconds,
    AnimationMovementKind Kind, string Key, string? RelatedKey, long? TransitEndMicroseconds);

/// Inside counts parts. Busy counts seized resource units. Queued counts process resource requests.
public sealed record AnimationNode(string Key, long Inside, long? Queued, StationState? State, int? Busy)
{
    public int? Staffed { get; init; }
}

internal sealed class AnimationTraceRecorder
{
    internal const int MaxFrames = 1024, MaxNodeSamples = 16384;
    internal const int MaxMovements = 8192;
    private readonly List<AnimationFrame> frames = [];
    private readonly List<AnimationMovement> pending = [];
    private readonly List<double> inspectionValues = [];
    private int movementCount;
    private int samples;
    private AnimationNode[]? previous;
    internal bool Truncated { get; private set; }

    /// Every completion follows a recorded entry, so these need no limit of their own and never shorten the preview.
    internal void CompleteInspection(Part part, Func<Part, double> value)
    {
        if (!Truncated) inspectionValues.Add(value(part));
    }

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
        // The end of a trip is filled in as the part arrives in the Travel, after anything it passed on the way has set its values.
        Record(part, clock, to is Dispose ? AnimationMovementKind.Disposed : AnimationMovementKind.Entered, to.Key, previous);
    }

    /// A part's trip in a Travel, which it has just entered, ends at this clock.
    internal void TripStarted(Part part, string key, long transitEnd)
    {
        if (Truncated) return;
        int last = pending.FindLastIndex(m => m.EntityId == part.Id);
        if (last >= 0 && pending[last] is { Kind: AnimationMovementKind.Entered, TransitEndMicroseconds: null } entry && entry.Key == key)
            pending[last] = entry with { TransitEndMicroseconds = transitEnd };
    }

    internal void Capture(Simulation sim, long microseconds, bool anotherClockPending = false)
    {
        if (Truncated) return;
        int width = sim.Nodes.Count + sim.Resources.Count;
        if (frames.Count >= MaxFrames || previous == null && width > MaxNodeSamples - samples)
        {
            Truncated = true;
            return;
        }
        var nodes = new AnimationNode[width];
        int i = 0;
        foreach (var node in sim.Nodes)
            nodes[i++] = new(node.Key, (node as Element)?.Inside ?? 0, node is Process process ? process.Queued : (node as Seize)?.Queued,
                (node as Station)?.State, null);
        foreach (var resource in sim.Resources)
            nodes[i++] = new(resource.Key, 0, null, null, resource.Busy)
                { Staffed = resource.IsScheduled ? resource.StaffedCapacity : null };
        // Settled state usually changes at only a few nodes. Store those changes for wide models,
        // sharing the rest of each immutable snapshot so both reverse seeks and wire size stay bounded.
        bool wide = width > MaxNodeSamples / MaxFrames;
        var changed = previous != null && wide
            ? Enumerable.Range(0, width).Where(index => nodes[index] != previous[index]).ToArray() : null;
        var recorded = changed == null ? nodes : changed.Select(index => nodes[index]).ToArray();
        if (recorded.Length > MaxNodeSamples - samples)
        {
            pending.Clear();
            Truncated = true;
            return;
        }
        frames.Add(new(microseconds, sim.Created, sim.Disposed, recorded)
        {
            ChangedIndices = changed, Movements = pending.ToArray(),
            InspectionValues = inspectionValues.Count == 0 ? null : inspectionValues.ToArray()
        });
        previous = nodes;
        pending.Clear();
        inspectionValues.Clear();
        samples += recorded.Length;
        if (anotherClockPending && (frames.Count == MaxFrames || !wide && width > MaxNodeSamples - samples))
            Truncated = true;
    }

    internal AnimationTrace Finish(Simulation sim) => new(frames.ToArray(), Truncated)
    {
        WarmupMicroseconds = sim.Warmup,
        PlaybackEndMicroseconds = Truncated ? frames.LastOrDefault()?.Microseconds : sim.Now
    };
}
