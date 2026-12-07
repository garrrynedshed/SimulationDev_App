namespace LineSimulator.Engine;

/// Each entity has its own arrival timer. Finished trips stay here until the destination accepts the entity.
public sealed class Travel : Element
{
    private readonly HashSet<Part> occupants = [];
    public long DurationMicroseconds { get; }
    public override long Inside => occupants.Count;
    protected internal override bool HasRoom => true;

    public Travel(Simulation sim, string key, double seconds) : this(sim,key,ToTicks(seconds)) { }

    private Travel(Simulation sim, string key, long ticks) : base(sim,key) => DurationMicroseconds = ticks;

    private static long ToTicks(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 1e-6 || seconds >= long.MaxValue / 1e6)
            throw new ArgumentOutOfRangeException(nameof(seconds), "Travel time must be at least one microsecond and within the simulation clock range.");
        return Simulation.ToMicroseconds(seconds);
    }

    protected override void Arrive(Part part)
    {
        if (DurationMicroseconds > long.MaxValue - Sim.Now)
            throw new InvalidOperationException($"{Key}: the trip ends beyond the simulation clock range.");
        occupants.Add(part);
        // Arena counts travel as transfer time. Waiting at the end for room counts as blocked.
        part.Transfer += DurationMicroseconds;
        Sim.Schedule(DurationMicroseconds,this,part);
    }

    protected internal override void Timer(object? subject) => Offer((Part)subject!);
    protected override void Departed(Part part) => occupants.Remove(part);
}
