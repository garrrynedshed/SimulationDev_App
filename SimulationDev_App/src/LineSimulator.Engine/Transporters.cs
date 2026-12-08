namespace LineSimulator.Engine;

/// Arena's free-path Transporter: units that each carry one part at a time between locations, at a speed, over the
/// distances between the locations. A unit stays where it was freed until a part requests it, then goes to the part.
public sealed class Transporter
{
    /// Arena's selection rules, for choosing among the free units.
    public enum Rule { Cyclical, Random, PreferredOrder, SpecificMember, LargestDistance, SmallestDistance }

    public sealed class Unit
    {
        internal Unit(Transporter owner, int number) => (Owner, Number) = (owner, number);
        public Transporter Owner { get; }
        /// 1 for the first unit.
        public int Number { get; }
        /// Where the unit is or, while it moves, where it is going.
        public Location? Place { get; internal set; }
        /// The part the unit belongs to until the part frees it.
        public Part? Holder { get; internal set; }
    }

    /// A part's request, waiting until a unit is free.
    internal sealed class Claim(Part part, double priority, Rule rule, int member, Location at, Action<Unit> granted)
    {
        public Part Part => part;
        public double Priority => priority;
        public Rule Rule => rule;
        /// The unit asked for, by the specific member rule.
        public int Member => member;
        /// Where the part is.
        public Location At => at;
        public Action<Unit> Granted => granted;
    }

    private readonly Simulation sim;
    private readonly string homeKey;
    private readonly Func<Location, Location, double> distance;
    private readonly RandomStream rng;
    private readonly Unit[] units;
    /// In order of priority, lower first, then of arrival.
    private readonly List<Claim> waiting = [];
    private int last = -1;
    private bool placed;

    public string Key { get; }
    public double MetresPerSecond { get; }
    public IReadOnlyList<Unit> Units => units;
    /// Arena's NT: units that belong to a part.
    public int Busy { get; private set; }
    /// Units busy, on average over the measured time.
    public TimeAverage BusyUnits { get; }
    /// Parts waiting for a unit.
    public int Waiting => waiting.Count;

    /// <param name="homeKey">The location where every unit starts.</param>
    /// <param name="distance">Metres between two different locations. Throws a FormatException for a pair it does not know.</param>
    public Transporter(Simulation sim, string key, int units, double metresPerSecond, string homeKey, Func<Location, Location, double> distance)
    {
        if (units < 1) throw new ArgumentOutOfRangeException(nameof(units), "A transporter needs at least one unit.");
        if (!double.IsFinite(metresPerSecond) || metresPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(metresPerSecond), "A transporter's speed must be above 0.");
        (this.sim, Key, MetresPerSecond, this.homeKey, this.distance) = (sim, key, metresPerSecond, homeKey, distance);
        this.units = [.. Enumerable.Range(1, units).Select(n => new Unit(this, n))];
        rng = sim.Stream(key + "/units");
        BusyUnits = new(sim);
        sim.Add(this);
    }

    /// The time a unit takes between two locations, in microseconds.
    internal long Trip(Location from, Location to)
    {
        double seconds = Metres(from, to) / MetresPerSecond;
        if (!double.IsFinite(seconds) || seconds < 0 || seconds >= long.MaxValue / 1e6)
            throw new InvalidOperationException($"{Key}: the trip from {from.Key} to {to.Key} is beyond the simulation clock range.");
        return Simulation.ToMicroseconds(seconds);
    }
    private double Metres(Location from, Location to) => from == to ? 0 : distance(from, to);

    /// A unit for the part: at once if one is free, as the rule chooses, or else when one is freed.
    internal void Ask(Claim claim)
    {
        if (!placed)
        {
            placed = true;
            var home = (Location)sim[homeKey];
            foreach (var unit in units) unit.Place = home;
        }
        // A free unit can serve no part already waiting, or it would have, so a new part can take it at once.
        if (Choose(claim) is { } free)
        {
            Grant(free, claim);
            return;
        }
        int after = waiting.FindIndex(w => w.Priority > claim.Priority);
        waiting.Insert(after < 0 ? waiting.Count : after, claim);
    }

    private Unit? Choose(Claim claim)
    {
        switch (claim.Rule)
        {
            case Rule.SpecificMember:
                return units[claim.Member - 1] is { Holder: null } wanted ? wanted : null;
            case Rule.PreferredOrder:
                return units.FirstOrDefault(u => u.Holder == null);
            case Rule.Cyclical:
                // The next free unit after the one chosen last.
                for (int i = 1; i <= units.Length; i++)
                    if (units[(last + i) % units.Length] is { Holder: null } next) return next;
                return null;
            case Rule.Random:
                var free = units.Where(u => u.Holder == null).ToArray();
                return free.Length == 0 ? null : free[(int)(rng.NextUnit() * free.Length)];
            default:
                // The nearest or the farthest free unit; of equal distances, the lower-numbered unit.
                Unit? best = null;
                double bestMetres = 0;
                foreach (var unit in units.Where(u => u.Holder == null))
                {
                    double metres = Metres(unit.Place!, claim.At);
                    if (best == null || (claim.Rule == Rule.LargestDistance ? metres > bestMetres : metres < bestMetres)) (best, bestMetres) = (unit, metres);
                }
                return best;
        }
    }

    private void Grant(Unit unit, Claim claim)
    {
        unit.Holder = claim.Part;
        last = unit.Number - 1;
        Busy++;
        BusyUnits.Add(1);
        claim.Granted(unit);
    }

    /// The unit is free where it is. It goes to the first waiting part, in priority order, that it can serve.
    internal void Free(Unit unit)
    {
        unit.Holder = null;
        Busy--;
        BusyUnits.Add(-1);
        int next = waiting.FindIndex(w => w.Rule != Rule.SpecificMember || w.Member == unit.Number);
        if (next < 0) return;
        var claim = waiting[next];
        waiting.RemoveAt(next);
        Grant(unit, claim);
    }

    internal void Finish() => BusyUnits.Add(0);
}

/// Arena's Request: a part waits for a unit of a transporter, and then for the unit to come to its location. Both count
/// as transfer time. The part keeps the unit until it passes a Free.
public sealed class Request : Element
{
    private readonly Transporter transporter;
    private readonly Transporter.Rule rule;
    private readonly Func<Part, double>? member, priority;
    private long inside;

    /// Parts waiting for a unit to be free.
    public long Queued { get; private set; }
    public Tally WaitSeconds { get; } = new();
    private TimeAverage? partsWaiting;
    /// Arena's number waiting in the queue, on average over the measured time.
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    /// <param name="member">The number of the unit to wait for, by the specific member rule.</param>
    /// <param name="priority">Lower goes first among parts waiting for the transporter.</param>
    public Request(Simulation sim, string key, Transporter transporter, Transporter.Rule rule, Func<Part, double>? member = null,
        Func<Part, double>? priority = null) : base(sim, key)
    {
        if (rule == Transporter.Rule.SpecificMember && member == null)
            throw new ArgumentException("A request for a specific unit needs its number.", nameof(member));
        (this.transporter, this.rule, this.member, this.priority) = (transporter, rule, member, priority);
    }

    protected override void Arrive(Part part)
    {
        inside++;
        if (part.Carrier(transporter) != null)
            throw new FormatException($"{Key}: part {part.Id} already has a unit of {transporter.Key}. Add a Free before it asks for another.");
        var at = part.Station
            ?? throw new FormatException($"{Key}: part {part.Id} is at no location, so no unit can come to it. Send it to a Location before the Request.");
        int number = 0;
        if (member != null)
        {
            double n = member(part);
            if (n != Math.Floor(n) || n < 1 || n > transporter.Units.Count)
                throw new FormatException($"{Key}: part {part.Id} asks for unit {n} of {transporter.Key}, which has units 1 to {transporter.Units.Count}.");
            number = (int)n;
        }
        Queued++;
        PartsWaiting.Add(1);
        bool granted = false;
        transporter.Ask(new(part, priority?.Invoke(part) ?? 0, rule, number, at, unit =>
        {
            granted = true;
            Queued--;
            PartsWaiting.Add(-1);
            long waited = Sim.Now - part.EnteredAt;
            if (Sim.Recording) WaitSeconds.Add(waited / 1e6);
            long move = transporter.Trip(unit.Place!, at);
            unit.Place = at;
            (part.Carriers ??= []).Add(unit);
            part.Transfer += waited + move;
            Sim.Schedule(move, this, part);
        }));
        if (!granted) Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    protected internal override void Timer(object? subject) => Offer((Part)subject!);
    protected override void Departed(Part part) => inside--;
    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
}

/// Arena's Transport: the part rides its unit to a location, for the distance there at the transporter's speed.
public sealed class Transport : Mover
{
    private readonly Transporter transporter;
    private readonly Func<Part, Location> destination;

    /// <param name="destination">Where each part goes, chosen as it sets off.</param>
    public Transport(Simulation sim, string key, Transporter transporter, Func<Part, Location> destination) : base(sim, key) =>
        (this.transporter, this.destination) = (transporter, destination);

    protected override void Arrive(Part part)
    {
        var unit = part.Carrier(transporter)
            ?? throw new FormatException($"{Key}: part {part.Id} has no unit of {transporter.Key}. Add a Request before the Transport.");
        var from = part.Station
            ?? throw new FormatException($"{Key}: part {part.Id} is at no location, so the distance is not known. Send it to a Location first.");
        var to = destination(part);
        part.Station = to;
        unit.Place = to;
        SetOff(part, to, transporter.Trip(from, to));
    }
}

/// Arena's Free: the part gives back its unit, which stays where it is until another part requests it.
public sealed class Free(Simulation sim, string key, Transporter transporter) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part)
    {
        var unit = part.Carrier(transporter) ?? throw new FormatException($"{Key}: part {part.Id} has no unit of {transporter.Key} to free.");
        part.Carriers!.Remove(unit);
        transporter.Free(unit);
    }
}
