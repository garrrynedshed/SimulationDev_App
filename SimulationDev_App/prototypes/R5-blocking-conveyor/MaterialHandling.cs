// R5 feasibility prototype: conveyors and forklifts. Not product code.
namespace Flow;

/// A straight conveyor that holds a fixed number of evenly sized parts, so each part needs length / holds of belt.
/// Position means the front of a part: 0 when it enters, the full length when it can leave. The next part can
/// enter once the last one has moved its own space along.
///
/// Parts close up: the belt keeps running and parts stop against the one in front. Nothing ever moves faster than
/// the belt, so a part reaches the end at the later of (its entry + full travel time) and (the part in front
/// leaving + one space of travel). That is exact, and needs one event per part.
/// Belt stops: when a finished part cannot leave, everything on the belt stops and nothing can enter. Movement is
/// measured on a belt clock that only advances while the belt runs.
public sealed class Conveyor(Simulation sim, string name, double lengthMetres, double metresPerSecond, int holds, bool partsCloseUp)
    : Element(sim, name)
{
    private readonly Queue<(Entity Part, long EnteredBelt)> parts = new();
    private readonly long travel = Simulation.ToMicroseconds(lengthMetres / metresPerSecond),
        space = Simulation.ToMicroseconds(lengthMetres / holds / metresPerSecond);
    private long lastEntered = long.MinValue / 2, stoppedTotal, stoppedSince, checkPlannedFor = -1;
    private bool stopped;
    public Action<Entity, double>? OnReachEnd;

    private long Belt => (stopped ? stoppedSince : Sim.Now) - stoppedTotal;
    public override long Inside => parts.Count;
    internal override bool HasRoom => !stopped && parts.Count < holds && Belt >= lastEntered + space;
    internal override bool RoomComesByItself => !stopped && parts.Count < holds;
    internal override void PushPartsInTheWay(Stack<Entity> list) => list.Push(parts.Peek().Part);

    protected override void Arrive(Entity part)
    {
        lastEntered = Belt;
        parts.Enqueue((part, Belt));
        if (parts.Count == 1) ScheduleFirst(0);
        if (SomeoneIsWaiting) Sim.Wake(this);
    }
    private void ScheduleFirst(long notBefore) => Sim.Schedule(Math.Max(parts.Peek().EnteredBelt + travel - Belt, notBefore), this, parts.Peek().Part);
    internal override void Timer(object? part)
    {
        if (part == null) { checkPlannedFor = -1; Sim.Wake(this); return; }
        OnReachEnd?.Invoke((Entity)part, Sim.Seconds);
        Offer((Entity)part);
    }
    protected override void Blocked(Entity part)
    {
        if (partsCloseUp) return;
        stoppedSince = Sim.Now;
        stopped = true;
    }
    protected override void Departed(Entity part)
    {
        parts.Dequeue();
        if (stopped) { stopped = false; stoppedTotal += Sim.Now - stoppedSince; }
        if (parts.Count > 0) ScheduleFirst(partsCloseUp ? space : 0);
        Sim.Wake(this);
    }
    protected override void PlanCheck()
    {
        long at = Sim.Now + lastEntered + space - Belt;
        if (!RoomComesByItself || at <= Sim.Now || checkPlannedFor == at) return;
        checkPlannedFor = at;
        Sim.Schedule(at - Sim.Now, this, null);
    }
}

/// Trucks shared by any number of routes. They stay where they last unloaded. The nearest free truck takes a new
/// job; a truck that becomes free takes the oldest waiting job. Trucks do not block each other.
public sealed class Forklifts(int count, string startPlace, double loadedMetresPerSecond, double emptyMetresPerSecond,
    Func<string, string, double> metresBetween)
{
    internal sealed class Truck { public required string Place; public Entity? Load; public bool Busy; }
    internal readonly Truck[] Trucks = [.. Enumerable.Range(0, count).Select(_ => new Truck { Place = startPlace })];
    private readonly Queue<Route> jobs = new();

    internal long LoadedTime(Route r) => Simulation.ToMicroseconds(metresBetween(r.From, r.Destination) / loadedMetresPerSecond);
    internal void Call(Route route)
    {
        var free = Trucks.Where(t => !t.Busy).MinBy(t => metresBetween(t.Place, route.From));
        if (free == null) jobs.Enqueue(route); else Send(free, route);
    }
    internal void Unloaded(Truck truck, Route route)
    {
        (truck.Load, truck.Busy, truck.Place) = (null, false, route.Destination);
        if (jobs.TryDequeue(out var next)) Send(truck, next);
    }
    private void Send(Truck truck, Route route)
    {
        truck.Busy = true;
        route.Sim.Schedule(Simulation.ToMicroseconds(metresBetween(truck.Place, route.From) / emptyMetresPerSecond), route, truck);
    }
}

/// Parts wait for a truck in a pickup area with a limited number of places. At the destination the truck keeps its
/// load until the next element has room.
public sealed class Route(Simulation sim, string name, Forklifts fleet, string from, string destination, int pickupPlaces) : Element(sim, name)
{
    private readonly Queue<Entity> pickup = new();
    private long onTrucks;
    internal string From => from;
    internal string Destination => destination;
    public override long Inside => pickup.Count + onTrucks;
    internal override bool HasRoom => pickup.Count < pickupPlaces;
    internal override bool RoomComesByItself => fleet.Trucks.Any(t => t.Load?.WaitingFor == null);
    internal override void PushPartsInTheWay(Stack<Entity> parts) { foreach (var t in fleet.Trucks) parts.Push(t.Load!); }

    protected override void Arrive(Entity part) { pickup.Enqueue(part); fleet.Call(this); }
    internal override void Timer(object? subject)
    {
        var truck = (Forklifts.Truck)subject!;
        if (truck.Load != null) { Offer(truck.Load); return; }
        truck.Load = pickup.Dequeue();
        onTrucks++;
        Sim.Wake(this);
        Sim.Schedule(fleet.LoadedTime(this), this, truck);
    }
    protected override void Departed(Entity part)
    {
        onTrucks--;
        fleet.Unloaded(fleet.Trucks.First(t => t.Load == part), this);
    }
}
