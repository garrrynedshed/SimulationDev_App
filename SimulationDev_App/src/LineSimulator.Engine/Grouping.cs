namespace LineSimulator.Engine;

/// Arena's Match. Each part waits in one of several queues, chosen as it comes in, until a part waits in every queue,
/// with the same value if a value must match. Then one part from each queue leaves at once, by the exit of its queue:
/// queue 1 by exit 0. A part that completes a match does not wait.
public sealed class Match : Element
{
    private sealed record Waiter(Part Part, object? Value);
    private readonly List<Waiter>[] queues;
    private readonly Func<Part, int> queueOf;
    private readonly Func<Part, object?>? matchBy;
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private long inside;

    /// <param name="queueOf">The part's queue, from 1 to the number of queues.</param>
    /// <param name="matchBy">Null: any parts match.</param>
    public Match(Simulation sim, string key, int queues, Func<Part, int> queueOf, Func<Part, object?>? matchBy = null) : base(sim, key, queues)
    {
        if (queues is < 2 or > 5) throw new ArgumentOutOfRangeException(nameof(queues), "A Match brings together 2 to 5 parts.");
        this.queues = [.. Enumerable.Range(0, queues).Select(_ => new List<Waiter>())];
        (this.queueOf, this.matchBy) = (queueOf, matchBy);
    }

    /// Parts waiting for a match, in all queues.
    public long Queued { get; private set; }
    public Tally WaitSeconds { get; } = new();
    private TimeAverage? partsWaiting;
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        int queue = queueOf(part);
        if (queue < 1 || queue > queues.Length)
            throw new FormatException($"{Key}: part {part.Id} came out for queue {queue}, but the queues are numbered 1 to {queues.Length}.");
        inside++;
        object? value = matchBy?.Invoke(part);
        var partners = new Waiter?[queues.Length];
        bool complete = true;
        for (int q = 0; q < queues.Length; q++)
            if (q != queue - 1 && (partners[q] = queues[q].Find(w => matchBy == null || Equals(w.Value, value))) == null) complete = false;
        if (!complete)
        {
            queues[queue - 1].Add(new(part, value));
            Queued++;
            PartsWaiting.Add(1);
            Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
            return;
        }
        partners[queue - 1] = new(part, value);
        for (int q = 0; q < queues.Length; q++)
        {
            var w = partners[q]!;
            if (q != queue - 1)
            {
                queues[q].Remove(w);
                Queued--;
                PartsWaiting.Add(-1);
            }
            long waited = Sim.Now - w.Part.EnteredAt;
            w.Part.Waiting += waited;
            if (Sim.Recording) WaitSeconds.Add(waited / 1e6);
            ready.Enqueue((w.Part, q));
        }
        Sim.Wake(this);
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var entry)) Offer(entry.Part, entry.Exit);
    }

    protected override void Departed(Part part) => inside--;

    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
}

/// Arena's Pickup: as each part passes, it takes parts waiting in a Hold's queue into its group, from a place on,
/// as many as wait there up to the number asked. A Dropoff or a Separate takes them out again.
/// <param name="holdKey">The Hold, which may be built after this element.</param>
/// <param name="count">How many, worked out as the part passes.</param>
/// <param name="from">The place of the first, counted from 1.</param>
public sealed class Pickup(Simulation sim, string key, string holdKey, Func<Part, long> count, Func<Part, long> from) : PassThrough(sim, key)
{
    private Hold? queue;
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => (queue ??= Sim.HoldOf(holdKey, Key)).PickUp(part, from(part), count(part));
}

/// Arena's Dropoff: takes parts out of the group of each part that comes in, from a place on, as many as the group holds up
/// to the number asked. The part leaves by exit 0 (Original), and then the parts dropped off by exit 1 (Members).
/// <param name="takeValues">The parts dropped off take the attribute values and Entity.Type of the part that carried them.</param>
public sealed class Dropoff(Simulation sim, string key, Func<Part, long> count, Func<Part, long> from, bool takeValues = false) : Element(sim, key, 2)
{
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private long inside;
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        inside++;
        ready.Enqueue((part, 0));
        long first = from(part), many = count(part);
        if (part.Members is { Count: > 0 } members && first >= 1 && first <= members.Count && many > 0)
        {
            int start = (int)first - 1, taken = (int)Math.Min(many, members.Count - start);
            var dropped = members.GetRange(start, taken);
            members.RemoveRange(start, taken);
            if (members.Count == 0) part.Members = null;
            foreach (var member in dropped)
            {
                if (takeValues) member.TakeValuesOf(part);
                Restore(member);
                inside++;
                ready.Enqueue((member, 1));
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
