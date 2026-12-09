namespace LineSimulator.Engine;

/// Sends each part to exit 0 (Yes) or exit 1 (No), by chance.
public sealed class Decide(Simulation sim, string key, double chanceYes) : PassThrough(sim, key, 2)
{
    private readonly RandomStream rng = sim.Stream(key);
    protected internal override int Choose(Part part) => rng.NextUnit() < chanceYes ? 0 : 1;
}

/// Arena's N-way Decide by chance: exit i with chance i, and the last exit (Else) with what is left.
public sealed class ChanceDecide(Simulation sim, string key, IReadOnlyList<double> chances) : PassThrough(sim, key, chances.Count + 1)
{
    private readonly RandomStream rng = sim.Stream(key);
    private readonly double[] chances = [.. chances];
    protected internal override int Choose(Part part)
    {
        double u = rng.NextUnit(), below = 0;
        for (int i = 0; i < chances.Length; i++) if (u < (below += chances[i])) return i;
        return chances.Length;
    }
}

/// Reads the part at entry so upstream Assigns have committed, then fixes the choice while blocked.
public sealed class FormulaDecide : Element
{
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private readonly Func<Part, int> choose;
    private long inside;

    /// Exit 0 (Yes) if the condition is nonzero, exit 1 (No) if not.
    public FormulaDecide(Simulation sim, string key, Func<Part, double> condition) : this(sim, key, 2, part => condition(part) != 0 ? 0 : 1) { }

    /// Arena's N-way Decide by condition: the first nonzero condition chooses its exit; if none is, the last exit (Else).
    public FormulaDecide(Simulation sim, string key, IReadOnlyList<Func<Part, double>> conditions) : this(sim, key, conditions.Count + 1, part =>
    {
        for (int i = 0; i < conditions.Count; i++) if (conditions[i](part) != 0) return i;
        return conditions.Count;
    }) { }

    private FormulaDecide(Simulation sim, string key, int exits, Func<Part, int> choose) : base(sim, key, exits) => this.choose = choose;

    public override long Inside => inside;
    protected internal override bool HasRoom => true;
    protected override void Arrive(Part part)
    {
        inside++;
        ready.Enqueue((part, choose(part)));
        Sim.Wake(this);
    }
    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var entry)) Offer(entry.Part, entry.Exit);
    }
    protected override void Departed(Part part) => inside--;
}

/// First in, first out. int.MaxValue places means no limit.
public class PartBuffer(Simulation sim, string key, int places) : Element(sim, key)
{
    private readonly Queue<Part> parts = new();
    private bool offered;
    public override long Inside => parts.Count;
    protected internal override bool HasRoom => parts.Count < places;
    protected internal override void PushPartsInTheWay(Stack<Part> list) => list.Push(parts.Peek());
    protected override void Arrive(Part part) { parts.Enqueue(part); if (!offered) Sim.Wake(this); }
    protected override void Departed(Part part) { parts.Dequeue(); offered = false; Sim.Wake(this); }
    protected override void OfferNext()
    {
        if (offered || parts.Count == 0) return;
        offered = true;
        Offer(parts.Peek());
    }
}

/// Arena's Create options.
/// <param name="EntityType">Entity.Type of the parts made here.</param>
/// <param name="PerArrival">How many parts come at each arrival, worked out each time. Null for one.</param>
/// <param name="MaxArrivals">No arrival comes once this many have, worked out before each one, so that a variable can end
/// them. Null for no limit.</param>
public sealed record CreateOptions(string EntityType = "", Func<int>? PerArrival = null, Func<long>? MaxArrivals = null);

/// Parts enter the model here. Parts that cannot move on yet wait here, without limit.
/// <param name="interval">Time between parts, or null if the next part is always available.</param>
public sealed class Create(Simulation sim, string key, Duration? interval, bool firstAtZero = false, Func<long>? drawInterval = null,
    CreateOptions? options = null) : PartBuffer(sim, key, int.MaxValue)
{
    private readonly RandomStream rng = sim.Stream(key);
    private readonly CreateOptions options = options ?? new();
    private bool AlwaysAvailable => interval == null && drawInterval == null;
    private bool MayArrive => options.MaxArrivals is not { } most || Arrivals < most();
    /// Arrivals so far. Each brings PerArrival parts; for an always-available Create, each is one part.
    public long Arrivals { get; private set; }
    protected internal override void Start()
    {
        if ((AlwaysAvailable || firstAtZero) && MayArrive) Arrival();
        if (!AlwaysAvailable) ScheduleNext();
    }
    protected internal override void Timer(object? _) { Arrival(); ScheduleNext(); }
    private void ScheduleNext()
    {
        if (MayArrive) Sim.Schedule(drawInterval?.Invoke() ?? rng.NextMicroseconds(interval!.Value), this, null);
    }
    private void Arrival()
    {
        Arrivals++;
        for (int parts = options.PerArrival?.Invoke() ?? 1; parts > 0; parts--) MakePart(options.EntityType);
    }
    protected override void Departed(Part part)
    {
        base.Departed(part);
        if (AlwaysAvailable && MayArrive) Arrival();
    }
}

/// Parts leave the model here.
public sealed class Dispose(Simulation sim, string key) : Element(sim, key, 0)
{
    /// After warm-up.
    public long Counted { get; private set; }
    public override long Inside => 0;
    protected internal override bool HasRoom => true;
    protected override void Arrive(Part part)
    {
        if (part.Reservations is { Count: > 0 })
            throw new FormatException($"{Key}: part {part.Id} left while still holding a resource. Add a Release on this route.");
        if (part.Carriers is [var unit, ..])
            throw new FormatException($"{Key}: part {part.Id} left while still holding a unit of {unit.Owner.Key}. Add a Free on this route.");
        if (part.Ride is { } ride)
            throw new FormatException($"{Key}: part {part.Id} left while still on {ride.Owner.Key}. Add an Exit on this route.");
        if (part.Storages is [var storage, ..])
            throw new FormatException($"{Key}: part {part.Id} left while still in the storage {storage}. Add an Unstore on this route.");
        Sim.InLine--;
        Sim.Disposed++;
        Sim.Entities.Left(part, disposed: true);
        // A temporary batch that leaves the model takes the parts it holds with it.
        if (part.Members != null) Sim.EndMembers(part);
        if (Sim.Measuring) Counted++;
    }
}

public enum StationState { Waiting, Working, Down, Changeover, Blocked }

/// <param name="MeanWorkingSecondsToBreakdown">0 means it never breaks down.</param>
/// <param name="ChangeoverEveryParts">0 means no changeovers.</param>
/// <param name="Allocation">Which of a part's times its cycle time adds to, as Arena's allocation.</param>
public sealed record StationData(Duration Cycle, double MeanWorkingSecondsToBreakdown = 0, Duration Repair = default,
    int ChangeoverEveryParts = 0, Duration Changeover = default, TimeAllocation Allocation = TimeAllocation.ValueAdded)
{
    /// The working time to each breakdown is always the mean, instead of varying at random around it.
    public bool RegularBreakdowns { get; init; }
    /// A formula for the working time to each breakdown, in microseconds, in place of the mean. It breaks down only with
    /// one or the other.
    public Func<long>? TimeToBreakdown { get; init; }
    /// A formula for each repair time, in microseconds, in place of Repair.
    public Func<long>? RepairTime { get; init; }
    /// A formula for each changeover time, in microseconds, in place of Changeover. It gets the part that just left.
    public Func<Part, long>? ChangeoverTime { get; init; }
}

/// One machine, one part at a time. Breakdowns use up working time only, and the interrupted part continues after
/// the repair. A changeover starts once the Nth part has left.
public sealed class Station(Simulation sim, string key, StationData data, Func<Part, long>? formulaTime = null) : Element(sim, key)
{
    private readonly RandomStream cycleRng = sim.Stream(key + "/cycle"), breakdownRng = sim.Stream(key + "/breakdown"),
        repairRng = sim.Stream(key + "/repair"), changeoverRng = sim.Stream(key + "/changeover");
    private readonly long[] timeIn = new long[5];
    private Part? held;
    private long workLeft, workingTimeToBreakdown, workStarted, stateSince, completed;

    public StationState State { get; private set; } = StationState.Waiting;
    public override long Inside => held == null ? 0 : 1;
    protected internal override bool HasRoom => State == StationState.Waiting;
    protected internal override bool RoomComesByItself => State != StationState.Blocked;
    protected internal override void PushPartsInTheWay(Stack<Part> parts) => parts.Push(held!);
    /// Share of the measured time, 0 to 1.
    public double Share(StationState s) => timeIn[(int)s] / (double)(Sim.Now - Sim.Warmup);

    protected internal override void Start() => workingTimeToBreakdown = DrawTimeToBreakdown();
    protected internal override void Finish() { AddTime(); base.Finish(); }
    private long DrawTimeToBreakdown()
    {
        if (data.TimeToBreakdown is { } formula)
        {
            long time = formula();
            return time > 0 ? time : throw new FormatException($"{Key}: the working time to a breakdown came out as {time / 1e6:0.###} s. It must be more than 0.");
        }
        return data.MeanWorkingSecondsToBreakdown > 0
            ? breakdownRng.NextMicroseconds(new Duration(data.MeanWorkingSecondsToBreakdown, !data.RegularBreakdowns)) : long.MaxValue;
    }

    private void AddTime()
    {
        timeIn[(int)State] += Math.Max(0, Sim.Now - Math.Max(stateSince, Sim.Warmup));
        stateSince = Sim.Now;
    }
    private void Set(StationState next)
    {
        AddTime();
        State = next;
        Sim.Listener?.StateChanged(this, next, Sim.Now);
    }
    private void Work()
    {
        Set(StationState.Working);
        workStarted = Sim.Now;
        Sim.Schedule(Math.Min(workLeft, workingTimeToBreakdown), this, null);
    }
    protected override void Arrive(Part part)
    {
        held = part;
        workLeft = formulaTime?.Invoke(part) ?? cycleRng.NextMicroseconds(data.Cycle);
        Work();
    }
    protected internal override void Timer(object? _)
    {
        switch (State)
        {
            case StationState.Working:
                long worked = Sim.Now - workStarted;
                held!.AddTime(data.Allocation, worked);
                workLeft -= worked;
                if (workingTimeToBreakdown != long.MaxValue) workingTimeToBreakdown -= worked;
                if (workLeft > 0)
                {
                    Set(StationState.Down);
                    Sim.Schedule(data.RepairTime?.Invoke() ?? repairRng.NextMicroseconds(data.Repair), this, null);
                    return;
                }
                completed++;
                Sim.InspectionCompleted(Key, held!);
                Offer(held!);
                break;
            case StationState.Down:
                workingTimeToBreakdown = DrawTimeToBreakdown();
                Work();
                break;
            case StationState.Changeover:
                Set(StationState.Waiting);
                Sim.Wake(this);
                break;
            default:
                throw new InvalidOperationException($"Event for {Key} in state {State}.");
        }
    }
    protected override void Blocked(Part part) => Set(StationState.Blocked);
    protected override void Departed(Part part)
    {
        held = null;
        if (data.ChangeoverEveryParts > 0 && completed % data.ChangeoverEveryParts == 0)
        {
            Set(StationState.Changeover);
            Sim.Schedule(data.ChangeoverTime?.Invoke(part) ?? changeoverRng.NextMicroseconds(data.Changeover), this, null);
        }
        else { Set(StationState.Waiting); Sim.Wake(this); }
    }
}
