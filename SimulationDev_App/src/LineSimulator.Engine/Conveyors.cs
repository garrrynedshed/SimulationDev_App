namespace LineSimulator.Engine;

/// Arena's conveyor: a belt along a path of locations, measured in cells of one size. A part takes a number of cells
/// from its Access until its Exit, with its front at the location where it got on, and rides from location to location
/// along the path, one way, at the conveyor's speed. A path that ends where it starts is a loop.
///
/// Non-accumulating: everything on the belt moves together. The belt stops while any part on it stands at a location:
/// from its Access until it rides, and from its arrival until it gets off or rides on.
/// Accumulating: the belt keeps running. A part that catches up with one that stands still, or is held up, stops nose
/// to tail behind it, and goes on when that one does.
///
/// Positions are in microseconds of belt travel from the start of the path, so the belt moves one microsecond of travel
/// in each microsecond that it runs. Parts move continuously, not one cell at a time.
public sealed class Conveyor
{
    /// A part on the conveyor, from its Access until its Exit.
    public sealed class Ride
    {
        internal Ride(Conveyor owner, Part part, int cells, long front) => (Owner, Part, Cells, Front) = (owner, part, cells, front);
        public Conveyor Owner { get; }
        public Part Part { get; }
        public int Cells { get; }
        /// The belt its cells take, in microseconds of travel.
        internal long Length => Cells * Owner.cell;
        /// Where the part's front is, in microseconds of belt travel from the start of the path.
        internal long Front { get; set; }
        internal long Tail => Front - Length;
        /// Riding to a location, rather than standing at one.
        internal bool Riding { get; set; }
        /// Riding and on the move: not stopped with the belt, nor held up behind another part.
        internal bool Moving { get; set; }
        /// Belt travel left to the location it rides to.
        internal long Remaining { get; set; }
        internal Convey? By { get; set; }
        internal long RideStart { get; set; }
    }

    /// A part waiting for space, at the position of its location.
    internal sealed class Claim(Part part, int cells, long at, Access by)
    {
        public Part Part => part;
        public int Cells => cells;
        public long At => at;
        public Access By => by;
    }

    private readonly Simulation sim;
    /// Microseconds of belt travel in one cell.
    private readonly long cell;
    /// Microseconds of belt travel along the whole path.
    private readonly long length;
    private readonly bool loop;
    private readonly Dictionary<string, long> positions = [];
    /// In the order the parts got on.
    private readonly List<Ride> rides = [];
    /// In the order the parts asked.
    private readonly List<Claim> waiting = [];
    private long updated;
    private int held;
    private Simulation.Ticket? next;
    private long nextAt;

    public string Key { get; }
    public bool Accumulating { get; }
    /// Arena's inactive conveyor: nothing on it moves until a Start. Parts can still get on and off.
    public bool Stopped { get; private set; }
    public double MetresPerSecond { get; }
    public double CellMetres { get; }
    public int TotalCells { get; }
    /// Parts on the conveyor, from their Access until their Exit, on average over the measured time.
    public TimeAverage PartsOn { get; }
    /// Cells that parts take, on average over the measured time.
    public TimeAverage CellsTaken { get; }
    /// Arena's NEC: parts riding to a location.
    public int Conveying => rides.Count(r => r.Riding);
    /// Arena's NEA: parts held up behind another, on an accumulating conveyor.
    public int Accumulated => held;
    /// Arena's LEC: the length that the parts on the conveyor take, in metres.
    public double LengthTaken => rides.Sum(r => r.Cells) * CellMetres;
    /// Parts waiting for space.
    public int Waiting => waiting.Count;

    /// <param name="path">The locations along the conveyor, in order, each with its distance from the first in cells. A
    /// path that ends at the location where it starts is a loop.</param>
    /// <param name="stopped">The conveyor starts stopped, until a Start.</param>
    public Conveyor(Simulation sim, string key, IReadOnlyList<(string Location, int Cell)> path, double cellMetres, double metresPerSecond,
        bool accumulating, bool stopped = false)
    {
        Stopped = stopped;
        if (path.Count < 2 || path[0].Cell != 0) throw new ArgumentException("A conveyor needs at least two locations, the first at cell 0.", nameof(path));
        for (int i = 1; i < path.Count; i++)
            if (path[i].Cell <= path[i - 1].Cell) throw new ArgumentException("Each location must be farther along the conveyor than the one before.", nameof(path));
        if (!double.IsFinite(cellMetres) || cellMetres <= 0) throw new ArgumentOutOfRangeException(nameof(cellMetres), "A cell must be longer than 0.");
        if (!double.IsFinite(metresPerSecond) || metresPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(metresPerSecond), "A conveyor's speed must be above 0.");
        double cellSeconds = cellMetres / metresPerSecond;
        if (cellSeconds >= long.MaxValue / 1e6 / 4 / path[^1].Cell)
            throw new ArgumentOutOfRangeException(nameof(cellMetres), "The conveyor takes too long to travel, beyond the simulation clock range.");
        (this.sim, Key, CellMetres, MetresPerSecond, Accumulating) = (sim, key, cellMetres, metresPerSecond, accumulating);
        cell = Simulation.ToMicroseconds(cellSeconds);
        if (cell < 1) throw new ArgumentOutOfRangeException(nameof(cellMetres), "A cell must take at least a microsecond to pass.");
        TotalCells = path[^1].Cell;
        length = TotalCells * cell;
        loop = path[^1].Location == path[0].Location;
        foreach (var (location, at) in loop ? path.Take(path.Count - 1) : path)
            if (!positions.TryAdd(location, at * cell))
                throw new ArgumentException($"{key}: {location} is on the conveyor twice. Only a loop may end where it starts.", nameof(path));
        PartsOn = new(sim);
        CellsTaken = new(sim);
        sim.Add(this);
    }

    /// The location is on the conveyor's path.
    public bool Passes(Location location) => positions.ContainsKey(location.Key);

    private long Mod(long x) => (x % length + length) % length;

    // ---------------------------------------------------------------- what parts do
    /// The part waits for space, from now on, at its location.
    internal void Ask(Part part, int cells, Location at, Access by)
    {
        Advance();
        waiting.Add(new(part, cells, positions[at.Key], by));
        Changed();
    }

    /// The part, on the conveyor, rides to a location. It arrives at once at the location where it stands, except on a
    /// loop, where it goes once round.
    internal void StartRide(Part part, Location to, Convey by)
    {
        var ride = part.Ride is { } r && r.Owner == this ? r
            : throw new FormatException($"{by.Key}: part {part.Id} is not on {Key}. Add an Access before the Convey.");
        if (!positions.TryGetValue(to.Key, out long target)) throw new FormatException($"{by.Key}: part {part.Id} is sent to {to.Key}, which {Key} does not pass.");
        Advance();
        long distance = target - ride.Front;
        if (loop)
        {
            distance = Mod(distance);
            if (distance == 0) distance = length;
        }
        else if (distance < 0)
            throw new FormatException($"{by.Key}: {Key} runs one way, so part {part.Id} cannot ride back from {part.Station?.Key} to {to.Key}.");
        ride.By = by;
        if (distance == 0)
        {
            by.Arrived(part);
            return;
        }
        (ride.Riding, ride.Remaining, ride.RideStart) = (true, distance, sim.Now);
        Changed();
    }

    /// The part gets off and gives back its cells.
    internal void Exit(Part part, string by)
    {
        var ride = part.Ride is { } r && r.Owner == this ? r
            : throw new FormatException($"{by}: part {part.Id} is not on {Key}, so it has no cells to give back.");
        Advance();
        rides.Remove(ride);
        part.Ride = null;
        PartsOn.Add(-1);
        CellsTaken.Add(-ride.Cells);
        Changed();
    }

    /// Arena's Stop: the belt stands still, with every part on it, until a Start.
    public void Stop()
    {
        if (Stopped) return;
        Advance();
        Stopped = true;
        Changed();
    }

    /// Arena's Start: the belt runs again, and the parts on it go on as before.
    public void Start()
    {
        if (!Stopped) return;
        Advance();
        Stopped = false;
        Changed();
    }

    // ---------------------------------------------------------------- how the belt moves
    /// Brings the parts that move to where they are now.
    private void Advance()
    {
        long elapsed = sim.Now - updated;
        updated = sim.Now;
        if (elapsed == 0) return;
        foreach (var ride in rides.Where(r => r.Moving))
        {
            ride.Front = loop ? Mod(ride.Front + elapsed) : ride.Front + elapsed;
            ride.Remaining -= elapsed;
            if (ride.Remaining < 0) throw new InvalidOperationException($"{Key}: part {ride.Part.Id} rode past its location.");
        }
    }

    private void Changed()
    {
        Grant();
        SetMoving();
        Plan();
    }

    /// Gives space to the parts that wait for it, in the order they asked, where it is free. A part asking at an Access
    /// waits behind the one that asked there before it.
    private void Grant()
    {
        HashSet<Access>? stuck = null;
        for (int i = 0; i < waiting.Count;)
        {
            var claim = waiting[i];
            if (stuck?.Contains(claim.By) == true || rides.Any(r => Overlaps(r, claim.At - claim.Cells * cell, claim.Cells * cell)))
            {
                (stuck ??= []).Add(claim.By);
                i++;
                continue;
            }
            waiting.RemoveAt(i);
            var ride = new Ride(this, claim.Part, claim.Cells, claim.At);
            rides.Add(ride);
            claim.Part.Ride = ride;
            PartsOn.Add(1);
            CellsTaken.Add(claim.Cells);
            claim.By.Granted(claim.Part);
        }
    }

    /// The part takes some of the belt from this position, for this length.
    private bool Overlaps(Ride ride, long start, long span) => loop
        ? Mod(ride.Tail - start) < span || Mod(start - ride.Tail) < ride.Length
        : ride.Tail < start + span && start < ride.Front;

    /// The parts, from the start of the path to its end.
    private List<Ride> InOrder() => [.. rides.OrderBy(r => r.Front)];
    /// Belt between the part behind and the part ahead.
    private long Gap(Ride behind, Ride ahead) => loop ? Mod(ahead.Tail - behind.Front) : ahead.Tail - behind.Front;
    /// The part ahead stands still or is held up, and the part behind is nose to tail against it.
    private bool Holds(Ride ahead, Ride behind) => !ahead.Moving && Gap(behind, ahead) == 0;

    private void SetMoving()
    {
        SetRunning();
        // On a stopped belt every part stands, but only those nose to tail behind a part that stands for its own reason
        // count as held up.
        held = Accumulating ? rides.Count(r => r.Riding && !r.Moving) : 0;
        if (Stopped)
            foreach (var ride in rides) ride.Moving = false;
    }

    /// Which parts would move if the belt ran.
    private void SetRunning()
    {
        if (!Accumulating)
        {
            bool runs = rides.All(r => r.Riding);
            foreach (var ride in rides) ride.Moving = ride.Riding && runs;
            return;
        }
        // From the front of each line of parts back: a part rides on unless the part just ahead holds it.
        var order = InOrder();
        int n = order.Count;
        if (!loop)
        {
            for (int i = n - 1; i >= 0; i--) order[i].Moving = order[i].Riding && !(i + 1 < n && Holds(order[i + 1], order[i]));
            return;
        }
        int anchor = order.FindIndex(r => !r.Riding);
        if (anchor < 0)
        {
            // Round a loop, nothing holds up a part unless something stands still.
            foreach (var ride in order) ride.Moving = true;
            return;
        }
        order[anchor].Moving = false;
        for (int k = 1; k < n; k++)
        {
            int i = ((anchor - k) % n + n) % n;
            order[i].Moving = order[i].Riding && !Holds(order[(i + 1) % n], order[i]);
        }
    }

    /// Plans the next moment that something happens on the conveyor: a part arrives, a part catches up with one ahead
    /// that stands still, or the space a waiting part needs may be free.
    private void Plan()
    {
        long soonest = long.MaxValue;
        foreach (var ride in rides.Where(r => r.Moving)) soonest = Math.Min(soonest, ride.Remaining);
        if (Accumulating)
        {
            var order = InOrder();
            for (int i = 0; i < order.Count; i++)
            {
                if (!order[i].Moving || (!loop && i == order.Count - 1) || order.Count == 1) continue;
                var ahead = order[(i + 1) % order.Count];
                if (!ahead.Moving) soonest = Math.Min(soonest, Gap(order[i], ahead));
            }
        }
        foreach (var claim in waiting)
        {
            long span = claim.Cells * cell, start = claim.At - span, clears = 0;
            bool moves = true;
            foreach (var ride in rides.Where(r => Overlaps(r, start, span)))
            {
                // A part standing in the way, or held up, moves only when something else happens.
                if (!ride.Moving) { moves = false; break; }
                clears = Math.Max(clears, loop ? Mod(claim.At - ride.Tail) : claim.At - ride.Tail);
            }
            if (moves && clears > 0) soonest = Math.Min(soonest, clears);
        }
        long at = soonest == long.MaxValue ? -1 : sim.Now + soonest;
        if (next != null)
        {
            if (nextAt == at) return;
            next.Canceled = true;
            next = null;
        }
        if (at < 0) return;
        nextAt = at;
        next = sim.ScheduleAction(soonest, Key, Happen);
    }

    private void Happen()
    {
        next = null;
        Advance();
        List<Ride>? arrived = null;
        foreach (var ride in rides.Where(r => r.Moving && r.Remaining == 0))
        {
            ride.Riding = false;
            ride.Part.Transfer += sim.Now - ride.RideStart;
            (arrived ??= []).Add(ride);
        }
        Changed();
        foreach (var ride in arrived ?? []) ride.By!.Arrived(ride.Part);
    }

    internal void Finish()
    {
        PartsOn.Add(0);
        CellsTaken.Add(0);
    }
}

/// Arena's Access: a part waits until the cells it needs are free on the conveyor, just behind its location, and takes
/// them. The wait counts as transfer time. The part stays on the conveyor until it passes an Exit.
public sealed class Access : Element
{
    private readonly Conveyor conveyor;
    private readonly Func<Part, double>? cells;
    private readonly Queue<Part> ready = new();
    private long inside;
    private TimeAverage? partsWaiting;

    /// Parts waiting for space.
    public long Queued { get; private set; }
    public Tally WaitSeconds { get; } = new();
    /// Arena's number waiting in the queue, on average over the measured time.
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    /// <param name="cells">The cells each part takes. Null for one.</param>
    public Access(Simulation sim, string key, Conveyor conveyor, Func<Part, double>? cells = null) : base(sim, key) =>
        (this.conveyor, this.cells) = (conveyor, cells);

    protected override void Arrive(Part part)
    {
        inside++;
        if (part.Ride is { } ride)
            throw new FormatException(ride.Owner == conveyor
                ? $"{Key}: part {part.Id} is already on {conveyor.Key}. Add an Exit before it gets on again."
                : $"{Key}: part {part.Id} is still on {ride.Owner.Key}. Add an Exit before it gets on {conveyor.Key}.");
        var at = part.Station
            ?? throw new FormatException($"{Key}: part {part.Id} is at no location, so it cannot get on {conveyor.Key}. Send it to a Location before the Access.");
        if (!conveyor.Passes(at)) throw new FormatException($"{Key}: part {part.Id} is at {at.Key}, which {conveyor.Key} does not pass.");
        double n = cells?.Invoke(part) ?? 1;
        if (n != Math.Floor(n) || n < 1 || n > conveyor.TotalCells)
            throw new FormatException($"{Key}: part {part.Id} asks for {n} cells of {conveyor.Key}, which has {conveyor.TotalCells}. "
                + $"Ask for a whole number from 1 to {conveyor.TotalCells}.");
        Queued++;
        PartsWaiting.Add(1);
        conveyor.Ask(part, (int)n, at, this);
        if (part.Ride == null) Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    internal void Granted(Part part)
    {
        Queued--;
        PartsWaiting.Add(-1);
        long waited = Sim.Now - part.EnteredAt;
        if (Sim.Recording) WaitSeconds.Add(waited / 1e6);
        part.Transfer += waited;
        ready.Enqueue(part);
        Sim.Wake(this);
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var part)) Offer(part);
    }
    protected override void Departed(Part part) => inside--;
    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
}

/// Arena's Convey: the part rides its conveyor to a location along it. The ride counts as transfer time. At the end, the
/// part stands at the location, still on the conveyor, until the element after the location has room. It is not
/// connected onward: the location leads on.
public sealed class Convey : Element
{
    private readonly Conveyor conveyor;
    private readonly Func<Part, Location> destination;
    private readonly Dictionary<Part, Location> rides = [];
    private readonly Queue<Part> arrived = new();

    /// <param name="destination">Where each part goes, chosen as it sets off.</param>
    public Convey(Simulation sim, string key, Conveyor conveyor, Func<Part, Location> destination) : base(sim, key, 0) =>
        (this.conveyor, this.destination) = (conveyor, destination);

    public override long Inside => rides.Count;
    protected internal override bool HasRoom => true;

    protected override void Arrive(Part part)
    {
        var to = destination(part);
        conveyor.StartRide(part, to, this);
        rides[part] = to;
        to.EnRoute++;
        part.HeadingTo = to;
        // As Arena's Entity.Station, the destination is known from the start.
        part.Station = to;
    }

    internal void Arrived(Part part)
    {
        arrived.Enqueue(part);
        Sim.Wake(this);
    }
    protected override void OfferNext()
    {
        while (arrived.TryDequeue(out var part)) OfferAlong(part, rides[part]);
    }
    protected override void Departed(Part part) => rides.Remove(part);
}

/// Arena's Start and Stop: a part that passes sets its conveyor running again, or stops it with every part on it.
public sealed class ConveyorSwitch(Simulation sim, string key, Conveyor conveyor, bool start) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part)
    {
        if (start) conveyor.Start();
        else conveyor.Stop();
    }
}

/// Arena's Exit: the part gets off its conveyor and gives back its cells.
public sealed class Exit(Simulation sim, string key, Conveyor conveyor) : PassThrough(sim, key)
{
    protected internal override int Choose(Part part) => 0;
    protected internal override void Passed(Part part) => conveyor.Exit(part, Key);
}
