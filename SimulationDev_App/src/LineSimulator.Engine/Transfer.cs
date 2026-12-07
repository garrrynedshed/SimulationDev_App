namespace LineSimulator.Engine;

/// Arena's Station: a named place that parts are routed to. It takes no time and holds no parts. A part that arrives
/// goes straight on to the element connected after it; until that element has room, it waits at the end of its route.
public sealed class Location(Simulation sim, string key) : PassThrough(sim, key)
{
    /// Arena's NE: parts on their way here, from the moment they set off until they arrive.
    public long EnRoute { get; internal set; }
    /// Parts that have arrived here, by a route or by a connection.
    public long Arrivals { get; private set; }
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part)
    {
        if (part.HeadingTo == this)
        {
            EnRoute--;
            part.HeadingTo = null;
        }
        part.Station = this;
        Arrivals++;
    }
}

/// Arena's Route, and the move that ends Arena's PickStation: each part travels on its own, for its own time, to a
/// location chosen as it sets off. Route time counts as transfer time. At the end, a part waits here until the element
/// after its location has room. A route is not connected onward: its location leads on.
public sealed class Route : Element
{
    private readonly Dictionary<Part, Location> trips = [];
    private readonly Func<Part, Location> destination;
    private readonly Duration time;
    private readonly Func<Part, long>? formulaTime;
    private readonly RandomStream rng;
    private readonly long fixedTrip;

    /// <param name="destination">Where each part goes, chosen as it sets off, before its route time is worked out.</param>
    /// <param name="formulaTime">Each part's route time in microseconds, worked out as it sets off, in place of the time.</param>
    public Route(Simulation sim, string key, Func<Part, Location> destination, Duration time, Func<Part, long>? formulaTime = null) : base(sim, key, 0)
    {
        (this.destination, this.time, this.formulaTime, rng) = (destination, time, formulaTime, sim.Stream(key + "/route"));
        if (formulaTime != null) return;
        if (!double.IsFinite(time.MeanSeconds) || time.MeanSeconds < 0 || time.MeanSeconds >= long.MaxValue / 1e6)
            throw new ArgumentOutOfRangeException(nameof(time), "A route time must be 0 or more, and within the simulation clock range.");
        if (!time.IsRandom) fixedTrip = Simulation.ToMicroseconds(time.MeanSeconds);
    }

    public override long Inside => trips.Count;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        var to = destination(part);
        // As Arena's Entity.Station, the destination is known from the start, so a formula for the route time can use it.
        part.Station = to;
        long trip = formulaTime?.Invoke(part) ?? (time.IsRandom ? rng.NextMicroseconds(time) : fixedTrip);
        if (trip > long.MaxValue - Sim.Now)
            throw new InvalidOperationException($"{Key}: the trip ends beyond the simulation clock range.");
        trips[part] = to;
        to.EnRoute++;
        part.HeadingTo = to;
        part.Transfer += trip;
        Sim.MovementTrace?.TripStarted(part, Key, Sim.Now + trip);
        Sim.Schedule(trip, this, part);
    }

    protected internal override void Timer(object? subject)
    {
        var part = (Part)subject!;
        OfferAlong(part, trips[part]);
    }
    protected override void Departed(Part part) => trips.Remove(part);
}
