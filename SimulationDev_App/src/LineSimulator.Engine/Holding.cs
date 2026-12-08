namespace LineSimulator.Engine;

/// What the parts in a Hold wait for, as Arena's Hold types.
public enum HoldKind
{
    /// A Signal with the value the part waits for.
    Signal,
    /// A condition to be true. It is checked as each part comes in, and again after every change.
    Scan,
    /// Nothing: a Remove takes the part out.
    Infinite
}

/// <param name="WaitFor">Signal: the value each part waits for, worked out as it comes in.</param>
/// <param name="Limit">Signal: the most parts one signal releases here, worked out at each signal. Null for all.</param>
/// <param name="Condition">Scan: true lets the first waiting part go.</param>
public sealed record HoldRule(HoldKind Kind, Func<Part, long>? WaitFor = null, Func<long>? Limit = null, Func<Part, bool>? Condition = null);

/// Arena's Hold. Parts wait here, without limit, in the order they came, until a Signal releases them, the condition is
/// true or a Remove takes them out. A released part leaves as soon as there is room after it, and released parts leave
/// in the order they were released.
public sealed class Hold : Element
{
    private sealed record Waiter(Part Part, long Code);
    private readonly List<Waiter> waiting = [];
    private readonly Queue<(Part Part, Node? Along)> ready = new();
    private readonly HoldRule rule;
    private long inside;

    public Hold(Simulation sim, string key, HoldRule rule) : base(sim, key)
    {
        if (rule.Kind == HoldKind.Signal && rule.WaitFor == null || rule.Kind == HoldKind.Scan && rule.Condition == null)
            throw new ArgumentException("A Hold that waits for a signal needs the value; one that waits for a condition needs the condition.", nameof(rule));
        this.rule = rule;
        if (rule.Kind == HoldKind.Signal) sim.Listen(this);
        else if (rule.Kind == HoldKind.Scan) sim.Watch(this);
    }

    /// Parts waiting to be released, as Arena's number in queue.
    public long Queued => waiting.Count;
    public Tally WaitSeconds { get; } = new();
    private TimeAverage? partsWaiting;
    /// Arena's number waiting in the queue, on average over the measured time.
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    /// The part waiting at this place in the queue, counted from 1.
    internal Part WaitingAt(int place) => waiting[place - 1].Part;

    protected override void Arrive(Part part)
    {
        // Arena: a part that finds the condition true leaves at once, waiting 0 s, unless parts are still here ahead of it.
        bool go = rule.Kind == HoldKind.Scan && inside == 0 && rule.Condition!(part);
        inside++;
        PartsWaiting.Add(1);
        if (go) { Release(part, null); return; }
        waiting.Add(new(part, rule.Kind == HoldKind.Signal ? rule.WaitFor!(part) : 0));
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    private void Release(Part part, Node? along)
    {
        PartsWaiting.Add(-1);
        long waited = Sim.Now - part.EnteredAt;
        part.Waiting += waited;
        if (Sim.Recording) WaitSeconds.Add(waited / 1e6);
        ready.Enqueue((part, along));
        Sim.Wake(this);
    }

    /// A signal with this value: releases up to "most" parts that wait for it, and this Hold's limit. Returns how many.
    internal long Signal(long code, long most)
    {
        if (!waiting.Exists(w => w.Code == code)) return 0;
        long allowed = Math.Min(most, rule.Limit?.Invoke() ?? long.MaxValue), released = 0;
        int kept = 0;
        for (int i = 0; i < waiting.Count; i++)
        {
            var w = waiting[i];
            if (released < allowed && w.Code == code) { Release(w.Part, null); released++; }
            else waiting[kept++] = w;
        }
        waiting.RemoveRange(kept, waiting.Count - kept);
        return released;
    }

    /// Lets the first waiting part go if the condition is true. One part at a time: the next is checked once the part
    /// released before it has left. Returns true if a part was released.
    internal bool Scan()
    {
        if (waiting.Count == 0 || inside > waiting.Count || !rule.Condition!(waiting[0].Part)) return false;
        var first = waiting[0];
        waiting.RemoveAt(0);
        Release(first.Part, null);
        return true;
    }

    /// Arena's Remove: takes the part at this place in the queue, counted from 1, out along another element's exit.
    /// False if no part waits there.
    internal bool Remove(long place, Node along)
    {
        if (place < 1 || place > waiting.Count) return false;
        var w = waiting[(int)place - 1];
        waiting.RemoveAt((int)place - 1);
        Release(w.Part, along);
        return true;
    }

    /// Arena's Pickup: the parts from this place in the queue on, as many as wait there up to "count", join the group of
    /// the part that takes them.
    internal void PickUp(Part carrier, long place, long count)
    {
        if (place < 1 || place > waiting.Count || count < 1) return;
        int start = (int)place - 1, taken = (int)Math.Min(count, waiting.Count - start);
        var picked = waiting.GetRange(start, taken);
        waiting.RemoveRange(start, taken);
        foreach (var w in picked)
        {
            PartsWaiting.Add(-1);
            long waited = Sim.Now - w.Part.EnteredAt;
            w.Part.Waiting += waited;
            if (Sim.Recording) WaitSeconds.Add(waited / 1e6);
            inside--;
            Absorb(w.Part, carrier);
        }
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var r))
            if (r.Along is { } along) OfferAlong(r.Part, along);
            else Offer(r.Part);
    }

    protected override void Departed(Part part) => inside--;

    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
}

/// Arena's Signal: as each part passes, releases the parts that wait in Holds for its value, in the order of the Holds in
/// the model, up to the limit in all. A fraction is cut off both. The part that sends the signal goes on first.
/// <param name="limit">The most parts released in all, worked out as the part passes. Null for all.</param>
public sealed class Signal(Simulation sim, string key, Func<Part, long> value, Func<Part, long>? limit = null) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => Sim.SendSignal(value(part), limit?.Invoke(part) ?? long.MaxValue);
}

/// Arena's Remove: as each part passes, takes the part at a place in a Hold's queue out, along exit 1 (Removed). The part
/// that takes it goes on by exit 0 (Original), first. If no part waits at that place, nothing is taken.
/// <param name="holdKey">The Hold, which may be built after this element.</param>
/// <param name="place">Counted from 1, worked out as the part passes, such as J after a Search.</param>
public sealed class Remove(Simulation sim, string key, string holdKey, Func<Part, long> place) : PassThrough(sim, key, 2)
{
    private Hold? from;
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => (from ??= Sim.HoldOf(holdKey, Key)).Remove(place(part), Next(1));
}

/// What a Search looks through, as Arena's Search types.
public enum SearchKind
{
    /// The parts waiting in a Hold, by their place in its queue.
    Queue,
    /// The parts a temporary batch holds, by their place in it.
    Batch,
    /// Values of J, from one to another.
    Expression
}

/// <param name="Condition">Read with each part looked at, or with the part searching for an expression search, and J.</param>
/// <param name="QueueKey">The Hold whose queue a queue search looks through. It may be built after the Search.</param>
/// <param name="From">The first place or value of J, worked out as the part comes in. Null: 1.</param>
/// <param name="To">The last place or value. Null: the last part in the queue or batch.</param>
public sealed record SearchRule(SearchKind Kind, Func<Part, bool> Condition, string? QueueKey = null, Func<Part, long>? From = null, Func<Part, long>? To = null);

/// Arena's Search: as each part comes in, looks for the first place, or value of J, at which the condition is true, and
/// sets J to it, or to 0 if there is none. It looks backwards when the first place is after the last. The part leaves by
/// exit 0 (Found) or 1 (Not found) at once, and J is set again as it leaves, for a Remove after it.
public sealed class Search : Element
{
    private const long MostSteps = 10_000_000;
    private readonly SearchRule rule;
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private readonly Dictionary<Part, long> found = [];
    private Hold? queue;

    public Search(Simulation sim, string key, SearchRule rule) : base(sim, key, 2)
    {
        if (rule.Kind == SearchKind.Queue && rule.QueueKey == null || rule.Kind == SearchKind.Expression && rule.To == null)
            throw new ArgumentException("A queue search needs the Hold; an expression search needs the last value.", nameof(rule));
        this.rule = rule;
    }

    protected internal override void Start()
    {
        if (rule.QueueKey != null) queue = Sim.HoldOf(rule.QueueKey, Key);
    }

    public override long Inside => found.Count;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        long j = Find(part);
        SetJ(j);
        found.Add(part, j);
        ready.Enqueue((part, j > 0 ? 0 : 1));
        Sim.Wake(this);
    }

    /// Arena's J, the place a Search found. A variable, so that formulas such as a Remove's place can read it.
    private void SetJ(long j) => Sim.Variables["J"] = (double)j;

    private long Find(Part part)
    {
        long count = rule.Kind switch { SearchKind.Queue => queue!.Queued, SearchKind.Batch => part.Members?.Count ?? 0, _ => 0 };
        long from = rule.From?.Invoke(part) ?? 1, to = rule.To?.Invoke(part) ?? count;
        if (rule.Kind != SearchKind.Expression)
        {
            if (count == 0) return 0;
            (from, to) = (Math.Clamp(from, 1, count), Math.Clamp(to, 1, count));
        }
        if (Math.Abs((double)to - from) >= MostSteps)
            throw new FormatException($"{Key}: a search from {from} to {to} would take more than {MostSteps:N0} steps.");
        long step = from <= to ? 1 : -1;
        for (long j = from; ; j += step)
        {
            SetJ(j);
            var looked = rule.Kind switch
            {
                SearchKind.Queue => queue!.WaitingAt((int)j),
                SearchKind.Batch => part.Members![(int)j - 1],
                _ => part
            };
            if (rule.Condition(looked)) return j;
            if (j == to) return 0;
        }
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var entry)) Offer(entry.Part, entry.Exit);
    }

    protected override void Departed(Part part)
    {
        found.Remove(part, out long j);
        SetJ(j);
    }
}
