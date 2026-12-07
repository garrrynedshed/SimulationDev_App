namespace LineSimulator.Engine;

/// Units of people, equipment or space shared by activities and reservations.
public sealed class Resource
{
    internal Simulation Simulation { get; }
    public int Busy { get; private set; }
    internal int Available => Math.Max(0,StaffedCapacity-Busy);
    internal int StaffingBalance => StaffedCapacity-Busy;
    public string Key { get; }
    public int Capacity { get; }
    public int StaffedCapacity { get; private set; }
    private readonly DailyResourceSchedule? schedule;
    private readonly TimeAverage? staffed;
    private int shiftIndex;
    private long days;
    public bool IsScheduled => schedule != null;
    public double MeanStaffedCapacity => staffed?.Mean ?? Capacity;
    public long Seizures { get; private set; }
    public TimeAverage InUse { get; }
    private HourlyResourceUsage? hourly;
    public HourlyResourceUsage MeasureByClockHour(int clockStartMinute) =>
        hourly ??= new HourlyResourceUsage(clockStartMinute);

    private void SampleHour() => hourly?.Advance(Simulation.Now, Simulation.Warmup, Busy, StaffedCapacity);

    public (double BusyUnitHours, double StaffedUnitHours) MeasuredUnitHours(int? hour)
    {
        if (hour is < 0 or > 23) throw new ArgumentOutOfRangeException(nameof(hour));
        if (hourly == null) throw new InvalidOperationException("Enable clock-hour measurement before running.");
        return hourly.Read(Simulation.Now, Simulation.Warmup, Busy, StaffedCapacity, hour);
    }

    public Resource(Simulation sim, string key, int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        (Simulation, Key, Capacity, InUse) = (sim, key, capacity, new(sim));
        StaffedCapacity = capacity;
        sim.Add(this);
    }

    public Resource(Simulation sim, string key, DailyResourceSchedule schedule)
    {
        (Simulation, Key, Capacity, InUse) = (sim,key,schedule.MaximumUnits,new(sim));
        this.schedule = schedule;
        StaffedCapacity = schedule.AtTimeZero;
        staffed = new(sim);
        staffed.Add(StaffedCapacity);
        sim.Add(this);
    }

    internal long? NextShift => schedule is { Transitions.Length: > 0 }
        ? days*DailyResourceSchedule.DayTicks + schedule.Transitions[shiftIndex].Offset : null;

    internal bool ApplyShift()
    {
        SampleHour();
        var transitions = schedule!.Transitions;
        int next = transitions[shiftIndex].Units;
        int change = next-StaffedCapacity;
        StaffedCapacity = next;
        staffed!.Add(change);
        if (++shiftIndex == transitions.Length) { shiftIndex = 0; days++; }
        return change > 0;
    }

    internal void Finish()
    {
        SampleHour();
        InUse.Add(0);
        staffed?.Add(0);
    }

    internal void Seize(int units)
    {
        SampleHour();
        Busy += units;
        InUse.Add(units);
        if (Simulation.Measuring || Simulation.Warmup == 0) Seizures += units;
    }

    internal void Release(int units)
    {
        SampleHour();
        Busy -= units;
        InUse.Add(-units);
    }
}

public sealed record ResourceDemand(Resource Resource, int Units = 1)
{
    internal bool ValidFor(Simulation sim) => Resource.Simulation == sim && Units > 0 && Units <= Resource.Capacity;
}

internal sealed class ResourceRequest(
    Part part, double priority, Func<IEnumerable<ResourceDemand[]>> choices,
    Action<ResourceRequest> granted, bool canInterrupt = false, Action<ResourceRequest>? suspended = null)
{
    internal Part Part { get; } = part;
    internal double Priority { get; } = priority;
    internal Func<IEnumerable<ResourceDemand[]>> Choices { get; } = choices;
    internal bool CanInterrupt { get; } = canInterrupt;
    internal Action<ResourceRequest> Granted { get; } = granted;
    internal Action<ResourceRequest>? Suspended { get; } = suspended;
    internal long Sequence { get; set; }
    internal ResourceDemand[] Allocation { get; set; } = [];
}

/// Dispatch is priority, then FIFO among eligible requests. A bundle never holds a partial allocation.
internal sealed class ResourceScheduler
{
    private readonly SortedSet<ResourceRequest> pending = new(Comparer<ResourceRequest>.Create((a,b) =>
    {
        int byPriority = a.Priority.CompareTo(b.Priority);
        return byPriority != 0 ? byPriority : a.Sequence.CompareTo(b.Sequence);
    }));
    private readonly HashSet<ResourceRequest> interruptible = [];
    private long sequence;

    internal bool Request(ResourceRequest request)
    {
        request.Sequence = sequence++;
        if (!TryGrant(request, out bool interrupted)) { pending.Add(request); return false; }
        if (interrupted) Dispatch();
        return true;
    }

    internal void WorkFinished(ResourceRequest request) => interruptible.Remove(request);
    internal void CoverageIncreased() => Dispatch();

    internal void Release(ResourceRequest request)
    {
        var freed = request.Allocation;
        Free(request);
        Dispatch(freed);
    }

    internal void Release(Resource resource, int units)
    {
        resource.Release(units);
        Dispatch([new(resource, units)]);
    }

    private void Dispatch(ResourceDemand[]? freed = null)
    {
        // A grant only consumes capacity. Once each released pool is full, later queued
        // requests cannot become eligible until the next release.
        while (pending.Count > 0 && (freed == null || freed.Any(demand => demand.Resource.Available > 0)))
        {
            ResourceRequest? granted = null;
            foreach (var request in pending)
            {
                if (!TryGrant(request, out bool interrupted)) continue;
                // A bundle can release capacity in other pools when interrupted.
                if (interrupted) freed = null;
                granted = request;
                break;
            }
            if (granted == null) return;
            pending.Remove(granted);
        }
    }

    private bool TryGrant(ResourceRequest request, out bool interrupted)
    {
        interrupted = false;
        var held = request.Part.Reservations;
        var options = held == null ? request.Choices().ToArray() : request.Choices().Where(option =>
            option.All(demand => demand.Units <= demand.Resource.Capacity - held.GetValueOrDefault(demand.Resource))).ToArray();
        if (options.Length == 0)
            throw new FormatException($"{request.Part.At.Key}: part {request.Part.Id} already holds too many units to make this request. Release units first.");
        foreach (var option in options)
        {
            if (!option.All(demand => demand.Resource.Available >= demand.Units)) continue;
            Grant(request, option);
            return true;
        }
        if (!request.CanInterrupt) return false;
        var lower = interruptible.Where(job => job.Priority > request.Priority)
            .OrderByDescending(job => job.Priority).ThenByDescending(job => job.Sequence).ToArray();
        foreach (var option in options)
        {
            if (option.Any(demand => demand.Units > demand.Resource.StaffedCapacity)) continue;
            var deficit = option.Where(demand => demand.Units > demand.Resource.StaffingBalance)
                .ToDictionary(demand => demand.Resource, demand => demand.Units-demand.Resource.StaffingBalance);
            var victims = new List<ResourceRequest>();
            foreach (var job in lower)
            {
                if (!job.Allocation.Any(demand => deficit.GetValueOrDefault(demand.Resource) > 0)) continue;
                victims.Add(job);
                foreach (var heldDemand in job.Allocation)
                    if (deficit.TryGetValue(heldDemand.Resource, out int missing)) deficit[heldDemand.Resource] = missing-heldDemand.Units;
                if (deficit.Values.All(missing => missing <= 0)) break;
            }
            if (deficit.Values.Any(missing => missing > 0)) continue;
            foreach (var job in victims)
            {
                Free(job);
                job.Suspended!(job);
                pending.Add(job);
            }
            Grant(request, option);
            interrupted = true;
            return true;
        }
        return false;
    }

    private void Grant(ResourceRequest request, ResourceDemand[] demands)
    {
        request.Allocation = demands;
        foreach (var demand in demands) demand.Resource.Seize(demand.Units);
        if (request.Suspended != null) interruptible.Add(request);
        request.Granted(request);
    }

    private void Free(ResourceRequest request)
    {
        interruptible.Remove(request);
        foreach (var demand in request.Allocation) demand.Resource.Release(demand.Units);
        request.Allocation = [];
    }
}

public sealed record ProcessOptions(int Units = 1, IReadOnlyList<ResourceDemand>? Additional = null, Func<Part,double>? Priority = null,
    bool CanInterrupt = false, bool Interruptible = false, Action<Part>? FirstStart = null);

/// A timed activity acquires its resource requirements together, and releases them on departure.
public sealed class Process : Element
{
    private sealed class Job(Part part, long queuedAt)
    {
        internal Part Part { get; } = part;
        internal long QueuedAt { get; set; } = queuedAt;
        internal long? Remaining { get; set; }
        internal long Due { get; set; }
        internal TimerTicket? Ticket { get; set; }
        internal ResourceRequest Request { get; set; } = null!;
    }

    private sealed record TimerTicket(Job Job);
    private readonly Resource[] members;
    private readonly ResourceDemand[][] demands;
    private readonly RandomStream rng;
    private readonly Duration time;
    private readonly Func<Part,long>? formulaTime;
    private readonly ProcessOptions options;
    private readonly Dictionary<Part,Job> jobs = [];
    private int cursor;

    public Process(Simulation sim, string key, Resource resource, Duration time, Func<Part,long>? formulaTime = null, ProcessOptions? options = null)
        : this(sim, key, [resource], time, formulaTime, false, options ?? new()) { }

    public Process(Simulation sim, string key, IReadOnlyList<Resource> members, Duration time, Func<Part,long>? formulaTime = null, ProcessOptions? options = null)
        : this(sim, key, members, time, formulaTime, true, options ?? new()) { }

    private Process(Simulation sim, string key, IReadOnlyList<Resource> members, Duration time, Func<Part,long>? formulaTime, bool cyclic, ProcessOptions options)
        : base(sim,key)
    {
        this.members = members.ToArray();
        var additional = options.Additional ?? [];
        if (members.Count == 0 || members.Distinct().Count() != members.Count ||
            members.Any(r => r.Simulation != sim || options.Units < 1 || options.Units > r.Capacity || cyclic && r.Capacity != 1))
            throw new ArgumentException("A resource request needs available capacity; cyclic sets need distinct single-unit resources.");
        if (additional.Any(d => !d.ValidFor(sim) || members.Contains(d.Resource)) || additional.Select(d => d.Resource).Distinct().Count() != additional.Count)
            throw new ArgumentException("Additional resources must be distinct and have room for all requested units.");
        demands = this.members.Select(r => new[] { new ResourceDemand(r, options.Units) }.Concat(additional).ToArray()).ToArray();
        (this.time, this.formulaTime, this.options, rng) = (time, formulaTime, options, sim.Stream(key));
    }

    public Tally WaitSeconds { get; } = new();
    public long Queued { get; private set; }
    public override long Inside => jobs.Count;
    protected internal override bool HasRoom => true;

    private IEnumerable<ResourceDemand[]> Options()
    {
        for (int i = 0; i < members.Length; i++) yield return demands[(cursor+i)%members.Length];
    }

    protected override void Arrive(Part part)
    {
        var job = new Job(part, Sim.Now);
        jobs.Add(part, job);
        Queued++;
        job.Request = new(part, options.Priority?.Invoke(part) ?? 0, Options, _ => Begin(job), options.CanInterrupt,
            options.Interruptible ? _ => Suspend(job) : null);
        if (!Sim.ResourceRequests.Request(job.Request))
            Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    private void Begin(Job job)
    {
        var part = job.Part;
        Queued--;
        var member = job.Request.Allocation[0].Resource;
        cursor = (Array.IndexOf(members, member)+1)%members.Length;
        part.HeldResource = member;
        part.Waiting += Sim.Now-job.QueuedAt;
        bool first = job.Remaining == null;
        if (first)
        {
            if (Sim.Measuring || Sim.Warmup == 0) WaitSeconds.Add((Sim.Now-job.QueuedAt)/1e6);
            options.FirstStart?.Invoke(part);
        }
        Sim.Listener?.WorkStarted(part, this, Sim.Now);
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.WorkStarted, Key, member.Key);
        long delay = job.Remaining ?? formulaTime?.Invoke(part) ?? rng.NextMicroseconds(time);
        part.Working += delay;
        job.Due = Sim.Now+delay;
        job.Ticket = new(job);
        Sim.Schedule(delay, this, job.Ticket);
    }

    private void Suspend(Job job)
    {
        job.Remaining = job.Due-Sim.Now;
        job.Part.Working -= job.Remaining.Value;
        job.Part.HeldResource = null;
        job.Ticket = null;
        job.QueuedAt = Sim.Now;
        Queued++;
        Sim.MovementTrace?.Record(job.Part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    protected internal override void Timer(object? subject)
    {
        var ticket = (TimerTicket)subject!;
        var job = ticket.Job;
        if (!ReferenceEquals(job.Ticket, ticket)) return;
        job.Ticket = null;
        Sim.MovementTrace?.Record(job.Part, Sim.Now, AnimationMovementKind.WorkEnded, Key);
        Sim.ResourceRequests.WorkFinished(job.Request);
        Offer(job.Part);
    }

    protected override void Departed(Part part)
    {
        jobs.Remove(part, out var job);
        part.HeldResource = null;
        Sim.ResourceRequests.Release(job!.Request);
    }
}

/// Reserves units across activities until the same part reaches Release.
public sealed class Seize : Element
{
    private readonly ResourceDemand[][] options;
    private readonly Func<Part,double>? priority;
    private readonly Queue<Part> ready = new();
    private long inside;
    public long Queued { get; private set; }
    public Tally WaitSeconds { get; } = new();
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    public Seize(Simulation sim, string key, ResourceDemand demand, Func<Part,double>? priority = null) : base(sim,key)
    {
        if (!demand.ValidFor(sim)) throw new ArgumentException("The resource does not have the requested capacity.");
        (options, this.priority) = ([[demand]], priority);
    }

    protected override void Arrive(Part part)
    {
        inside++;
        Queued++;
        var request = new ResourceRequest(part, priority?.Invoke(part) ?? 0, () => options, taken =>
        {
            Queued--;
            long waiting = Sim.Now-part.EnteredAt;
            part.Waiting += waiting;
            if (Sim.Measuring || Sim.Warmup == 0) WaitSeconds.Add(waiting/1e6);
            var demand = taken.Allocation[0];
            part.Reserve(demand);
            ready.Enqueue(part);
            Sim.Wake(this);
        });
        if (!Sim.ResourceRequests.Request(request)) Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var part)) Offer(part);
    }
    protected override void Departed(Part part) => inside--;
}

/// Reserves immediately when units are free. The other exit never holds or queues for this resource.
public sealed class TrySeize : Element
{
    private readonly ResourceDemand demand;
    private readonly Queue<(Part Part, int Exit)> ready = new();
    private long inside;
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    public TrySeize(Simulation sim, string key, ResourceDemand demand) : base(sim,key,2)
    {
        if (!demand.ValidFor(sim)) throw new ArgumentException("The resource does not have the requested capacity.");
        this.demand = demand;
    }

    protected override void Arrive(Part part)
    {
        inside++;
        bool assigned = demand.Resource.Available >= demand.Units;
        if (assigned)
        {
            demand.Resource.Seize(demand.Units);
            part.Reserve(demand);
        }
        ready.Enqueue((part,assigned ? 0 : 1));
        Sim.Wake(this);
    }

    protected override void OfferNext()
    {
        while (ready.TryDequeue(out var entry)) Offer(entry.Part,entry.Exit);
    }

    protected override void Departed(Part part) => inside--;
}

public sealed class Release : PartBuffer
{
    private readonly ResourceDemand demand;

    public Release(Simulation sim, string key, ResourceDemand demand) : base(sim, key, int.MaxValue)
    {
        if (!demand.ValidFor(sim)) throw new ArgumentException("The resource does not have the requested capacity.");
        this.demand = demand;
    }

    protected override void Arrive(Part part)
    {
        if (part.Reservations is not {} held || !held.TryGetValue(demand.Resource, out int units) || units < demand.Units)
            throw new FormatException($"{Key}: part {part.Id} cannot release {demand.Units} units of {demand.Resource.Key}; it does not hold them.");
        if (units == demand.Units) held.Remove(demand.Resource);
        else held[demand.Resource] = units-demand.Units;
        Sim.ResourceRequests.Release(demand.Resource, demand.Units);
        base.Arrive(part);
    }
}
