namespace LineSimulator.Engine;

/// Sends each part to exit 0 (Yes) or exit 1 (No), by chance.
public sealed class Decide(Simulation sim, string key, double chanceYes) : PassThrough(sim, key, 2)
{
    private readonly RandomStream rng = sim.Stream(key);
    protected internal override int Choose(Part part) => rng.NextUnit() < chanceYes ? 0 : 1;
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

/// Parts enter the model here. Parts that cannot move on yet wait here, without limit.
/// <param name="interval">Time between parts, or null if the next part is always available.</param>
public sealed class Create(Simulation sim, string key, Duration? interval, bool firstAtZero = false, Func<long>? drawInterval = null) : PartBuffer(sim, key, int.MaxValue)
{
    private readonly RandomStream rng = sim.Stream(key);
    private bool AlwaysAvailable => interval == null && drawInterval == null;
    protected internal override void Start()
    {
        if (AlwaysAvailable || firstAtZero) MakePart();
        if (!AlwaysAvailable) ScheduleNext();
    }
    protected internal override void Timer(object? _) { MakePart(); ScheduleNext(); }
    private void ScheduleNext() => Sim.Schedule(drawInterval?.Invoke() ?? rng.NextMicroseconds(interval!.Value), this, null);
    protected override void Departed(Part part)
    {
        base.Departed(part);
        if (AlwaysAvailable) MakePart();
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
        Sim.InLine--;
        Sim.Disposed++;
        if (Sim.Measuring) Counted++;
    }
}

/// People or tools that one or more Process elements share, with one first-come, first-served queue.
public sealed class Resource
{
    internal Simulation Simulation { get; }
    private int busy;
    internal int Busy => busy;
    internal bool Available => busy < Capacity;
    public string Key { get; }
    public int Capacity { get; }
    public long Seizures { get; private set; }
    public TimeAverage InUse { get; }

    public Resource(Simulation sim, string key, int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        (Simulation, Key, Capacity, InUse) = (sim, key, capacity, new(sim));
        sim.Add(this);
    }

    internal void Seize()
    {
        busy++;
        InUse.Add(1);
        if (Simulation.Measuring || Simulation.Warmup == 0) Seizures++;
    }

    internal void Release()
    {
        busy--;
        InUse.Add(-1);
        // Oldest eligible request wins, including requests from overlapping sets.
        var queue = Simulation.ResourceRequests;
        for (var node = queue.First; node != null; node = node.Next)
        {
            var (process, part) = node.Value;
            if (!process.Accepts(this)) continue;
            queue.Remove(node);
            process.Resume(part);
            break;
        }
    }
}

/// Each process remembers its next starting position and holds the selected member through downstream blocking.
public sealed class Process : Element
{
    private readonly Resource[] members;
    private readonly RandomStream rng;
    private readonly Duration time;
    private readonly Func<Part,long>? formulaTime;
    private int cursor;
    private long withResource;

    public Process(Simulation sim, string key, Resource resource, Duration time, Func<Part,long>? formulaTime = null)
        : this(sim, key, new[]{resource}, time, formulaTime, false) { }

    public Process(Simulation sim, string key, IReadOnlyList<Resource> members, Duration time, Func<Part,long>? formulaTime = null)
        : this(sim, key, members, time, formulaTime, true) { }

    private Process(Simulation sim, string key, IReadOnlyList<Resource> members, Duration time, Func<Part,long>? formulaTime, bool cyclic)
        : base(sim,key)
    {
        this.members = members.ToArray();
        if (members.Count == 0 || members.Distinct().Count() != members.Count ||
            members.Any(r => r.Simulation != sim || cyclic && r.Capacity != 1))
            throw new ArgumentException("A cyclic set needs distinct single-unit resources from this simulation.");
        this.time = time;
        this.formulaTime = formulaTime;
        rng = sim.Stream(key);
    }

    /// Time each part waited before its work started.
    public Tally WaitSeconds { get; } = new();
    public long Queued { get; private set; }
    public override long Inside => withResource + Queued;
    protected internal override bool HasRoom => true;
    internal bool Accepts(Resource member) => Array.IndexOf(members, member) >= 0;

    protected override void Arrive(Part part)
    {
        for (int i = 0; i < members.Length; i++)
        {
            int position = (cursor + i) % members.Length;
            var member = members[position];
            if (!member.Available) continue;
            cursor = (position + 1) % members.Length;
            member.Seize();
            part.HeldResource = member;
            Begin(part);
            return;
        }
        Queued++;
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
        Sim.ResourceRequests.AddLast((this,part));
    }

    internal void Resume(Part part)
    {
        Queued--;
        Arrive(part);
    }

    private void Begin(Part part)
    {
        withResource++;
        part.Waiting += Sim.Now - part.EnteredAt;
        if (Sim.Measuring || Sim.Warmup == 0) WaitSeconds.Add((Sim.Now - part.EnteredAt) / 1e6);
        Sim.Listener?.WorkStarted(part, this, Sim.Now);
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.WorkStarted, Key, part.HeldResource?.Key);
        long delay = formulaTime?.Invoke(part) ?? rng.NextMicroseconds(time);
        part.Working += delay;
        Sim.Schedule(delay, this, part);
    }
    protected internal override void Timer(object? part) => Offer((Part)part!);
    protected override void Departed(Part part) {
        withResource--;
        var member = part.HeldResource!;
        part.HeldResource = null;
        member.Release();
    }
}

public enum StationState { Waiting, Working, Down, Changeover, Blocked }

/// <param name="MeanWorkingSecondsToBreakdown">0 means it never breaks down.</param>
/// <param name="ChangeoverEveryParts">0 means no changeovers.</param>
public sealed record StationData(Duration Cycle, double MeanWorkingSecondsToBreakdown = 0, Duration Repair = default,
    int ChangeoverEveryParts = 0, Duration Changeover = default);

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
    private long DrawTimeToBreakdown() => data.MeanWorkingSecondsToBreakdown > 0
        ? breakdownRng.NextMicroseconds(Duration.Random(data.MeanWorkingSecondsToBreakdown)) : long.MaxValue;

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
                held!.Working += worked;
                workLeft -= worked;
                if (workingTimeToBreakdown != long.MaxValue) workingTimeToBreakdown -= worked;
                if (workLeft > 0)
                {
                    Set(StationState.Down);
                    Sim.Schedule(repairRng.NextMicroseconds(data.Repair), this, null);
                    return;
                }
                completed++;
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
            Sim.Schedule(changeoverRng.NextMicroseconds(data.Changeover), this, null);
        }
        else { Set(StationState.Waiting); Sim.Wake(this); }
    }
}
