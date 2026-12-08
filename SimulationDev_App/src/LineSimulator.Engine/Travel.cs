namespace LineSimulator.Engine;

/// Parts travel independently, each for its own trip time. A part waits at the end until the next element has room.
public sealed class Travel : Element
{
    private readonly HashSet<Part> occupants = [];
    private readonly Duration time;
    private readonly Func<Part, long>? formulaTime;
    private readonly RandomStream rng;

    /// The trip time when it is the same for every part, in microseconds; 0 when it varies.
    public long DurationMicroseconds { get; }
    public override long Inside => occupants.Count;
    protected internal override bool HasRoom => true;

    public Travel(Simulation sim, string key, double seconds) : this(sim, key, Duration.Fixed(seconds)) { }

    /// <param name="formulaTime">Each part's trip time in microseconds, worked out as it sets off, in place of the time.</param>
    public Travel(Simulation sim, string key, Duration time, Func<Part, long>? formulaTime = null) : base(sim, key)
    {
        (this.time, this.formulaTime, rng) = (time, formulaTime, sim.Stream(key + "/travel"));
        if (formulaTime != null) return;
        if (!double.IsFinite(time.MeanSeconds) || time.MeanSeconds < 1e-6 || time.MeanSeconds >= long.MaxValue / 1e6)
            throw new ArgumentOutOfRangeException(nameof(time), "The trip time must be at least one microsecond and within the simulation clock range.");
        if (!time.IsRandom) DurationMicroseconds = Simulation.ToMicroseconds(time.MeanSeconds);
    }

    protected override void Arrive(Part part)
    {
        long trip = formulaTime?.Invoke(part) ?? (time.IsRandom ? rng.NextMicroseconds(time) : DurationMicroseconds);
        if (trip > long.MaxValue - Sim.Now)
            throw new InvalidOperationException($"{Key}: the trip ends beyond the simulation clock range.");
        occupants.Add(part);
        // Arena counts travel as transfer time. Waiting at the end for room counts as blocked.
        part.Transfer += trip;
        Sim.MovementTrace?.TripStarted(part, Key, Sim.Now + trip);
        Sim.Schedule(trip, this, part);
    }

    protected internal override void Timer(object? subject) => Offer((Part)subject!);
    protected override void Departed(Part part) => occupants.Remove(part);
}
