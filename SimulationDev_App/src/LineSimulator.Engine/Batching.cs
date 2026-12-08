namespace LineSimulator.Engine;

/// Arena's save criterion: the attribute values a batch takes from the parts in it.
public enum BatchSave { First, Last, Sum, Product }

/// <param name="Size">Parts per batch.</param>
/// <param name="Permanent">The parts end; otherwise a Separate can take them out again.</param>
/// <param name="GroupOf">Arena's "By attribute": only parts with the same value form a batch. Null: any parts.</param>
/// <param name="EntityType">The batch's Entity.Type. Null keeps that of the part whose values it takes.</param>
/// <param name="MaximumWaitMicroseconds">Optional time from the first member's arrival until the group can form a partial batch.</param>
public sealed record BatchRule(int Size, bool Permanent, BatchSave Save = BatchSave.First, Func<Part, object?>? GroupOf = null,
    string? EntityType = null, long? MaximumWaitMicroseconds = null);

/// Arena's Batch. Parts wait here, without limit, until enough of them are in; then they leave as one part.
/// Batches that cannot move on yet wait here in the order they were formed.
public sealed class Batch : Element
{
    private static readonly object AnyGroup = new();
    private readonly BatchRule rule;
    private sealed class WaitingGroup(object key)
    {
        internal object Key { get; } = key;
        internal List<Part> Members { get; } = [];
    }
    private readonly Dictionary<object, WaitingGroup> groups = [];
    private readonly Queue<(Part Part, bool TimedOut)> ready = new();
    private bool offered;

    public Batch(Simulation sim, string key, BatchRule rule) : base(sim, key)
    {
        if (rule.Size < 1) throw new ArgumentOutOfRangeException(nameof(rule), "A batch needs at least one part.");
        if (rule.MaximumWaitMicroseconds is <= 0) throw new ArgumentOutOfRangeException(nameof(rule), "Maximum wait must be positive.");
        this.rule = rule;
    }

    /// Parts waiting for their batch to be complete.
    public long Waiting { get; private set; }
    public bool HasMaximumWait => rule.MaximumWaitMicroseconds.HasValue;
    public long ReleasedBySize { get; private set; }
    public long ReleasedByMaximumWait { get; private set; }
    public override long Inside => Waiting + ready.Count;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        object key = rule.GroupOf == null ? AnyGroup : rule.GroupOf(part) ?? AnyGroup;
        if (!groups.TryGetValue(key, out var group))
        {
            groups[key] = group = new(key);
            if (rule.MaximumWaitMicroseconds is { } wait && rule.Size > 1) Sim.ScheduleBatchDeadline(wait, this, group);
        }
        group.Members.Add(part);
        Waiting++;
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
        if (group.Members.Count < rule.Size) return;
        if (HasMaximumWait && rule.Size > 1) Sim.CancelBatchDeadline(this, group);
        Form(group, timedOut: false);
    }

    protected internal override void Timer(object? subject) => Form((WaitingGroup)subject!, timedOut: true);

    private void Form(WaitingGroup group, bool timedOut)
    {
        groups.Remove(group.Key);
        var members = group.Members;
        Waiting -= members.Count;
        var batch = Produce(rule.Save == BatchSave.Last ? members[^1] : members[0], copy: false, rule.EntityType);
        if (rule.Save is BatchSave.Sum or BatchSave.Product) batch.Combine(members, rule.Save == BatchSave.Sum);
        foreach (var member in members) Absorb(member, rule.Permanent ? null : batch);
        ready.Enqueue((batch, timedOut));
        if (!offered) Sim.Wake(this);
    }

    protected override void OfferNext()
    {
        if (offered || ready.Count == 0) return;
        offered = true;
        Offer(ready.Peek().Part);
    }

    protected override void Departed(Part part)
    {
        var released = ready.Dequeue();
        if (HasMaximumWait && Sim.Recording)
        {
            if (released.TimedOut) ReleasedByMaximumWait++;
            else ReleasedBySize++;
        }
        offered = false;
        Sim.Wake(this);
    }
}

/// Arena's Separate. Copies: each part leaves by exit 0 and its copies by exit 1. Split: the parts a temporary batch
/// holds come out again and leave by exit 0, and the batch ends. Nothing waits for room here.
public sealed class Separate : Element
{
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private readonly Func<Part, int>? copies;
    private readonly bool takeBatchValues;
    private long inside;

    public Separate(Simulation sim, string key, Func<Part, int> copies) : base(sim, key, 2) => this.copies = copies;

    /// <param name="takeBatchValues">The parts take the batch's attribute values and Entity.Type instead of keeping their own.</param>
    public Separate(Simulation sim, string key, bool takeBatchValues = false) : base(sim, key, 1) => this.takeBatchValues = takeBatchValues;

    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        if (copies != null)
        {
            int count = copies(part);
            if (count < 0) throw new FormatException($"{Key}: the number of copies cannot be negative.");
            inside++;
            ready.Enqueue((part, 0));
            for (int i = 0; i < count; i++)
            {
                inside++;
                ready.Enqueue((Produce(part, copy: true), 1));
            }
        }
        else
        {
            if (part.Members is not { Count: > 0 } members)
                throw new FormatException($"{Key}: part {part.Id} is not a temporary batch, so there is nothing to split. Only a temporary Batch makes parts that can be split.");
            part.Members = null;
            Absorb(part, null);
            foreach (var member in members)
            {
                if (takeBatchValues) member.TakeValuesOf(part);
                Restore(member);
                inside++;
                ready.Enqueue((member, 0));
            }
        }
        Sim.Wake(this);
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var entry)) Offer(entry.Part, entry.Exit);
    }

    protected override void Departed(Part part) => inside--;
}
