namespace LineSimulator.Engine;

/// Arena's storages: the parts in each, for formulas to read with NSTO. Store and Unstore keep them. A part can be in
/// several storages at once, and in each only once. Storages only count; they hold no parts.
public sealed class Storages
{
    private readonly Dictionary<string, long> counts = new(StringComparer.OrdinalIgnoreCase);

    /// Arena's NSTO: the parts in a storage now.
    public long Count(string storage) => counts.GetValueOrDefault(storage);

    internal void Add(Part part, string storage, string by)
    {
        if (part.Storages?.Contains(storage, StringComparer.OrdinalIgnoreCase) == true)
            throw new FormatException($"{by}: part {part.Id} is already in the storage {storage}. Add an Unstore before it is stored there again.");
        (part.Storages ??= []).Add(storage);
        counts[storage] = Count(storage) + 1;
    }

    /// Takes the part out of a storage, or out of the last one it entered.
    internal void Remove(Part part, string? storage, string by)
    {
        if (part.Storages is not [_, ..] stored)
            throw new FormatException($"{by}: part {part.Id} is in no storage, so it cannot leave one. Add a Store before it.");
        int at = storage == null ? stored.Count - 1 : stored.FindLastIndex(s => s.Equals(storage, StringComparison.OrdinalIgnoreCase));
        if (at < 0) throw new FormatException($"{by}: part {part.Id} is not in the storage {storage}. It is in {string.Join(", ", stored)}.");
        string name = stored[at];
        stored.RemoveAt(at);
        if (stored.Count == 0) part.Storages = null;
        counts[name] = Count(name) - 1;
    }
}

/// Arena's Store: puts each part in a storage as it moves on. Takes no time.
public sealed class Store(Simulation sim, string key, string storage) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => Sim.Storages.Add(part, storage, Key);
}

/// Arena's Unstore: takes each part out of a storage as it moves on, or, without one named, out of the last storage it
/// entered. Takes no time.
public sealed class Unstore(Simulation sim, string key, string? storage) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => Sim.Storages.Remove(part, storage, Key);
}

/// What an Adjust Variable does for one part: moves a value from From to To at PerSecond, writing it with Set.
public sealed record Adjustment(double From, double To, double PerSecond, Action<double> Set);

/// Arena's Adjust Variable: moves a variable to a value at a rate, while the part waits. The variable goes in a
/// straight line from its value when the part came, and is written at each update interval and at the end. Each part
/// adjusts on its own, at once. Then the part moves on, or waits here until the next element has room.
public sealed class AdjustVariable : Element
{
    private readonly Func<Part, Adjustment> begin;
    private readonly long every;
    private readonly TimeAllocation allocation;
    private readonly Dictionary<Part, Adjustment> adjusting = [];
    public override long Inside => adjusting.Count;
    protected internal override bool HasRoom => true;

    /// <param name="every">The update interval, in microseconds.</param>
    public AdjustVariable(Simulation sim, string key, Func<Part, Adjustment> begin, long every, TimeAllocation allocation = TimeAllocation.ValueAdded)
        : base(sim, key)
    {
        if (every <= 0) throw new ArgumentOutOfRangeException(nameof(every), "The update interval must be above 0.");
        (this.begin, this.every, this.allocation) = (begin, every, allocation);
    }

    protected override void Arrive(Part part)
    {
        var a = begin(part);
        if (!double.IsFinite(a.From) || !double.IsFinite(a.To))
            throw new FormatException($"{Key}: the variable is {a.From} and the value to adjust it to is {a.To}. Both must be numbers.");
        if (!(a.PerSecond > 0) || !double.IsFinite(a.PerSecond))
            throw new FormatException($"{Key}: the rate came out as {a.PerSecond * 3600:0.######} per hour. It must be above 0.");
        double seconds = Math.Abs(a.To - a.From) / a.PerSecond;
        if (seconds >= (long.MaxValue - Sim.Now) / 1e6)
            throw new FormatException($"{Key}: adjusting from {a.From} to {a.To} at that rate takes {seconds:0.###} s, beyond the end of the simulation clock.");
        long total = Simulation.ToMicroseconds(seconds);
        adjusting.Add(part, a);
        part.AddTime(allocation, total);
        long started = Sim.Now;
        void Update()
        {
            if (!adjusting.ContainsKey(part)) return;
            long elapsed = Sim.Now - started;
            a.Set(a.From + Math.Sign(a.To - a.From) * a.PerSecond * (elapsed / 1e6));
            if (elapsed + every < total) Sim.ScheduleAction(every, Key, Update);
        }
        if (every < total) Sim.ScheduleAction(every, Key, Update);
        Sim.Schedule(total, this, part);
    }

    /// The end: the variable takes the value exactly, and the part is ready to move on.
    protected internal override void Timer(object? subject)
    {
        var part = (Part)subject!;
        adjusting[part].Set(adjusting[part].To);
        Offer(part);
    }

    protected override void Departed(Part part) => adjusting.Remove(part);
}
