namespace LineSimulator.Engine;

/// Units of people, equipment or space shared by activities and reservations.
public sealed class Resource
{
    internal Simulation Simulation { get; }
    public int Busy { get; private set; }
    internal int Available => Math.Max(0,UsableCapacity-Busy);
    internal int StaffingBalance => UsableCapacity-Busy;
    /// Staffed units, or none while the resource is down for a failure or about to be.
    internal int UsableCapacity => down > 0 || held > 0 ? 0 : StaffedCapacity;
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
    /// Arena's state from a state set that the resource is in while parts hold it, such as Setup: the state's place in
    /// the set, counting from 1, as the last part to take units named it. 0 while it is idle, or busy without a state.
    public int InUseState { get; private set; }
    private HourlyResourceUsage? hourly;
    public HourlyResourceUsage MeasureByClockHour(int clockStartMinute) =>
        hourly ??= new HourlyResourceUsage(clockStartMinute);

    private void SampleHour() => hourly?.Advance(Simulation.Now, Simulation.Warmup, Busy, StaffedCapacity);

    // Arena's failures. While one holds the resource down, or is about to, no part starts on it.
    private List<ResourceFailure>? failures;
    private int down, held;
    private TimeAverage? failed;
    public bool CanFail => failures != null;
    /// A failure holds the resource down now.
    public bool IsDown => down > 0;
    /// Arena's failed state: 1 while a failure holds the resource down, so that its average is the share of the time down.
    public TimeAverage Failed => failed ??= new(Simulation);
    /// Failures that started in the measured time.
    public long Failures { get; private set; }
    internal void Add(ResourceFailure failure) => (failures ??= []).Add(failure);
    internal void StartFailures() => failures?.ForEach(f => f.BeginUp());
    internal void Hold(int change) => held += change;
    internal void GoDown()
    {
        if (down++ == 0) Failed.Add(1);
        if (Simulation.Recording) Failures++;
    }
    internal void Repaired()
    {
        if (--down == 0) Failed.Add(-1);
        if (UsableCapacity > 0) Simulation.ResourceRequests.CoverageIncreased();
    }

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
        failed?.Add(0);
    }

    /// <param name="state">The state from the resource's set that it goes into, by its place in the set; 0 for busy.</param>
    internal void Seize(int units, int state = 0)
    {
        SampleHour();
        bool wasFree = Busy == 0;
        Busy += units;
        InUseState = state;
        InUse.Add(units);
        if (Simulation.Measuring || Simulation.Warmup == 0) Seizures += units;
        if (wasFree && failures != null) foreach (var failure in failures) failure.BusyChanged();
    }

    /// <param name="used">False when the units are taken from a part, which for a failure is not a use.</param>
    internal void Release(int units, bool used = true)
    {
        SampleHour();
        Busy -= units;
        if (Busy == 0) InUseState = 0;
        InUse.Add(-units);
        if (failures == null) return;
        if (Busy == 0) foreach (var failure in failures) failure.BusyChanged();
        foreach (var failure in failures) failure.Released(used);
    }
}

/// <param name="State">The state from the resource's set that it goes into while the units are held, by its place in the
/// set, counting from 1: Arena's Resource State. 0 for busy.</param>
public sealed record ResourceDemand(Resource Resource, int Units = 1, int State = 0)
{
    internal bool ValidFor(Simulation sim) => Resource.Simulation == sim && Units > 0 && Units <= Resource.Capacity && State >= 0;
}

/// <param name="lastInFirstOut">Among requests of equal priority, this one goes ahead of those made before it.</param>
/// <param name="suspended">Called when the work is stopped, by a preemptive failure or, if interruptible, by work of higher priority.
/// Null if it cannot be stopped.</param>
/// <param name="interruptible">Work of higher priority can stop it.</param>
internal sealed class ResourceRequest(
    Part part, double priority, Func<IEnumerable<ResourceDemand[]>> choices,
    Action<ResourceRequest> granted, bool canInterrupt = false, Action<ResourceRequest>? suspended = null, bool lastInFirstOut = false,
    bool interruptible = false)
{
    internal bool Interruptible { get; } = interruptible && suspended != null;
    internal Part Part { get; } = part;
    internal double Priority { get; } = priority;
    internal Func<IEnumerable<ResourceDemand[]>> Choices { get; } = choices;
    internal bool CanInterrupt { get; } = canInterrupt;
    internal Action<ResourceRequest> Granted { get; } = granted;
    internal Action<ResourceRequest>? Suspended { get; } = suspended;
    internal bool LastInFirstOut { get; } = lastInFirstOut;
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
    /// Work in progress that a preemptive failure can stop.
    private readonly HashSet<ResourceRequest> stoppable = [];
    private long sequence;

    internal bool Request(ResourceRequest request)
    {
        // Last in, first out: a later request sorts ahead of earlier ones, and of first-in-first-out requests, of equal priority.
        long next = sequence++;
        request.Sequence = request.LastInFirstOut ? -next - 1 : next;
        if (!TryGrant(request, out bool interrupted)) { pending.Add(request); return false; }
        if (interrupted) Dispatch();
        return true;
    }

    internal void WorkFinished(ResourceRequest request)
    {
        interruptible.Remove(request);
        stoppable.Remove(request);
    }
    internal void CoverageIncreased() => Dispatch();

    internal void Release(ResourceRequest request)
    {
        var freed = request.Allocation;
        Free(request, used: true);
        Dispatch(freed);
    }

    internal void Release(Resource resource, int units)
    {
        resource.Release(units);
        Dispatch([new(resource, units)]);
    }

    /// The part keeps the units it was granted, as reservations, for a Release to give back later.
    internal void Keep(ResourceRequest request)
    {
        interruptible.Remove(request);
        stoppable.Remove(request);
        foreach (var demand in request.Allocation) request.Part.Reserve(demand);
        request.Allocation = [];
    }

    /// A preemptive failure: the work in progress on the resource stops, and waits for it again with its remaining time,
    /// ahead of the requests made after it.
    internal void Preempt(Resource resource)
    {
        var stopped = stoppable.Where(request => request.Allocation.Any(demand => demand.Resource == resource)).OrderBy(request => request.Sequence).ToList();
        foreach (var job in stopped)
        {
            Free(job, used: false);
            job.Suspended!(job);
            pending.Add(job);
        }
        // Units of other resources that the stopped work held can go to other requests.
        if (stopped.Count > 0) Dispatch();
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
            if (option.Any(demand => demand.Units > demand.Resource.UsableCapacity)) continue;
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
                Free(job, used: false);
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
        foreach (var demand in demands) demand.Resource.Seize(demand.Units, demand.State);
        if (request.Interruptible) interruptible.Add(request);
        if (request.Suspended != null) stoppable.Add(request);
        request.Granted(request);
    }

    private void Free(ResourceRequest request, bool used)
    {
        interruptible.Remove(request);
        stoppable.Remove(request);
        foreach (var demand in request.Allocation) demand.Resource.Release(demand.Units, used);
        request.Allocation = [];
    }
}

/// Arena's rules for choosing a member of a resource set. Each chooses among the members with units free.
public enum SetRule
{
    /// The next member after the one used last, in the order listed.
    Cyclic,
    /// The first free member, in the order listed.
    Preferred,
    /// Any free member, at random.
    Random,
    /// Arena's Largest Remaining Capacity: the member with the most units free. Ties go to the first in the order listed.
    LargestRemainingCapacity,
    /// Arena's Smallest Number Busy: the member with the fewest units busy. Ties go to the first in the order listed.
    SmallestNumberBusy,
    /// Arena's Specific Member: the member that ProcessOptions.Member gives, by its place in the order listed. The part
    /// waits for it, even while others are free.
    SpecificMember
}

/// <param name="Keep">Arena's Seize Delay: the part keeps the units when it leaves, until a Release gives them back.</param>
/// <param name="LastInFirstOut">Among parts of equal priority, the one that came last goes first.</param>
/// <param name="State">The state from its set that each resource the Process can take goes into while a part works on it,
/// by its place in the set; 0, or null for all, for busy.</param>
/// <param name="Member">For the specific member rule: the place in the set of the member a part asks for, counting from 1,
/// worked out when the part arrives. Arena's Set Index.</param>
/// <param name="Chosen">Called with the place in the set, counting from 1, of the member each part is given: Arena's Save
/// Attribute.</param>
public sealed record ProcessOptions(int Units = 1, IReadOnlyList<ResourceDemand>? Additional = null, Func<Part,double>? Priority = null,
    bool CanInterrupt = false, bool Interruptible = false, Action<Part>? FirstStart = null, bool Keep = false, bool LastInFirstOut = false,
    SetRule Rule = SetRule.Cyclic, TimeAllocation Allocation = TimeAllocation.ValueAdded, Func<Resource, int>? State = null,
    Func<Part, double>? Member = null, Action<Part, int>? Chosen = null);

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
            members.Any(r => r.Simulation != sim || options.Units < 1 || options.Units > r.Capacity))
            throw new ArgumentException("A resource request needs available capacity; a set needs distinct resources.");
        if (options.Rule == SetRule.SpecificMember && (!cyclic || options.Member == null))
            throw new ArgumentException("The specific member rule needs a set, and the place of the member that each part asks for.");
        if (additional.Any(d => !d.ValidFor(sim) || members.Contains(d.Resource)) || additional.Select(d => d.Resource).Distinct().Count() != additional.Count)
            throw new ArgumentException("Additional resources must be distinct and have room for all requested units.");
        demands = this.members.Select(r => new[] { new ResourceDemand(r, options.Units, options.State?.Invoke(r) ?? 0) }.Concat(additional).ToArray()).ToArray();
        if (demands.Any(d => d[0].State < 0)) throw new ArgumentException("A resource's state is its place in its state set, counting from 1, or 0 for busy.");
        (this.time, this.formulaTime, this.options, rng) = (time, formulaTime, options, sim.Stream(key));
        if (options.Rule == SetRule.Random) setRng = sim.Stream(key + "/set");
    }

    private readonly RandomStream? setRng;
    public Tally WaitSeconds { get; } = new();
    public long Queued { get; private set; }
    private TimeAverage? partsWaiting;
    /// Arena's number waiting in the queue, on average over the measured time.
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    private void Queue(int change)
    {
        Queued += change;
        PartsWaiting.Add(change);
    }
    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
    public override long Inside => jobs.Count;
    protected internal override bool HasRoom => true;

    /// The members to try, in order. Sorting is stable, so ties keep the order listed.
    private IEnumerable<ResourceDemand[]> Options() => options.Rule switch
    {
        SetRule.Preferred => demands,
        SetRule.Random => Shuffled(),
        SetRule.LargestRemainingCapacity => demands.OrderByDescending(d => d[0].Resource.Available),
        SetRule.SmallestNumberBusy => demands.OrderBy(d => d[0].Resource.Busy),
        _ => InTurn()
    };

    /// The member a part asks for by the specific member rule: only that one.
    private Func<IEnumerable<ResourceDemand[]>> Specific(Part part)
    {
        double place = options.Member!(part);
        if (place != Math.Floor(place) || place < 1 || place > members.Length)
            throw new FormatException($"{Key}: part {part.Id} asks for member {place} of its set, which has members 1 to {members.Length}.");
        ResourceDemand[][] only = [demands[(int)place - 1]];
        return () => only;
    }
    private IEnumerable<ResourceDemand[]> InTurn()
    {
        for (int i = 0; i < members.Length; i++) yield return demands[(cursor+i)%members.Length];
    }
    private ResourceDemand[][] Shuffled()
    {
        var order = (ResourceDemand[][])demands.Clone();
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = (int)(setRng!.NextUnit() * (i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }

    protected override void Arrive(Part part)
    {
        var job = new Job(part, Sim.Now);
        jobs.Add(part, job);
        Queue(1);
        var choices = options.Rule == SetRule.SpecificMember ? Specific(part) : Options;
        job.Request = new(part, options.Priority?.Invoke(part) ?? 0, choices, _ => Begin(job), options.CanInterrupt,
            _ => Suspend(job), options.LastInFirstOut, options.Interruptible);
        if (!Sim.ResourceRequests.Request(job.Request))
            Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    private void Begin(Job job)
    {
        var part = job.Part;
        Queue(-1);
        var member = job.Request.Allocation[0].Resource;
        int place = Array.IndexOf(members, member);
        cursor = (place+1)%members.Length;
        part.HeldResource = member;
        options.Chosen?.Invoke(part, place + 1);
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
        part.AddTime(options.Allocation, delay);
        job.Due = Sim.Now+delay;
        job.Ticket = new(job);
        Sim.Schedule(delay, this, job.Ticket);
    }

    private void Suspend(Job job)
    {
        job.Remaining = job.Due-Sim.Now;
        job.Part.AddTime(options.Allocation, -job.Remaining.Value);
        job.Part.HeldResource = null;
        job.Ticket = null;
        job.QueuedAt = Sim.Now;
        Queue(1);
        Sim.MovementTrace?.Record(job.Part, Sim.Now, AnimationMovementKind.Queued, Key);
    }

    protected internal override void Timer(object? subject)
    {
        var ticket = (TimerTicket)subject!;
        var job = ticket.Job;
        if (!ReferenceEquals(job.Ticket, ticket)) return;
        job.Ticket = null;
        Sim.MovementTrace?.Record(job.Part, Sim.Now, AnimationMovementKind.WorkEnded, Key);
        Sim.InspectionCompleted(Key, job.Part);
        Sim.ResourceRequests.WorkFinished(job.Request);
        Offer(job.Part);
    }

    protected override void Departed(Part part)
    {
        jobs.Remove(part, out var job);
        part.HeldResource = null;
        if (options.Keep) Sim.ResourceRequests.Keep(job!.Request);
        else Sim.ResourceRequests.Release(job!.Request);
    }
}

/// Arena's Process with the action Delay or Delay Release: each part works for its own time at once, without waiting
/// for a resource. With Delay Release it then gives back units it holds, as it leaves.
public sealed class Delay : Element
{
    private readonly HashSet<Part> working = [];
    private readonly RandomStream rng;
    private readonly Duration time;
    private readonly Func<Part, long>? formulaTime;
    private readonly ResourceDemand[] giveBack;
    private readonly TimeAllocation allocation;
    public override long Inside => working.Count;
    protected internal override bool HasRoom => true;

    /// <param name="giveBack">Units that each part holds and gives back when it leaves. Empty for Delay alone.</param>
    public Delay(Simulation sim, string key, Duration time, Func<Part, long>? formulaTime = null, IReadOnlyList<ResourceDemand>? giveBack = null,
        TimeAllocation allocation = TimeAllocation.ValueAdded)
        : base(sim, key)
    {
        this.allocation = allocation;
        this.giveBack = [.. giveBack ?? []];
        if (this.giveBack.Any(d => !d.ValidFor(sim)) || this.giveBack.Select(d => d.Resource).Distinct().Count() != this.giveBack.Length)
            throw new ArgumentException("Each resource given back must be named once and have the units requested.");
        (this.time, this.formulaTime, rng) = (time, formulaTime, sim.Stream(key));
    }

    protected override void Arrive(Part part)
    {
        foreach (var demand in giveBack)
            if (part.Reservations?.GetValueOrDefault(demand.Resource) is not int units || units < demand.Units)
                throw new FormatException($"{Key}: part {part.Id} cannot give back {demand.Units} units of {demand.Resource.Key}; it does not hold them.");
        working.Add(part);
        long delay = formulaTime?.Invoke(part) ?? rng.NextMicroseconds(time);
        part.AddTime(allocation, delay);
        Sim.Schedule(delay, this, part);
    }

    protected internal override void Timer(object? subject)
    {
        var part = (Part)subject!;
        Sim.InspectionCompleted(Key, part);
        Offer(part);
    }

    protected override void Departed(Part part)
    {
        working.Remove(part);
        foreach (var demand in giveBack)
        {
            var held = part.Reservations!;
            int units = held[demand.Resource];
            if (units == demand.Units) held.Remove(demand.Resource);
            else held[demand.Resource] = units - demand.Units;
            Sim.ResourceRequests.Release(demand.Resource, demand.Units);
        }
    }
}

/// Reserves units across activities until the same part reaches Release.
public sealed class Seize : Element
{
    private readonly ResourceDemand[][] options;
    private readonly Func<Part,double>? priority;
    private readonly bool lastInFirstOut;
    private readonly Queue<Part> ready = new();
    private long inside;
    public long Queued { get; private set; }
    public Tally WaitSeconds { get; } = new();
    private TimeAverage? partsWaiting;
    /// Arena's number waiting in the queue, on average over the measured time.
    public TimeAverage PartsWaiting => partsWaiting ??= new(Sim);
    private void Queue(int change)
    {
        Queued += change;
        PartsWaiting.Add(change);
    }
    protected internal override void Finish()
    {
        PartsWaiting.Add(0);
        base.Finish();
    }
    public override long Inside => inside;
    protected internal override bool HasRoom => true;

    /// <param name="lastInFirstOut">Among parts of equal priority, the one that came last goes first.</param>
    public Seize(Simulation sim, string key, ResourceDemand demand, Func<Part,double>? priority = null, bool lastInFirstOut = false) : base(sim,key)
    {
        if (!demand.ValidFor(sim)) throw new ArgumentException("The resource does not have the requested capacity.");
        (options, this.priority, this.lastInFirstOut) = ([[demand]], priority, lastInFirstOut);
    }

    protected override void Arrive(Part part)
    {
        inside++;
        Queue(1);
        var request = new ResourceRequest(part, priority?.Invoke(part) ?? 0, () => options, taken =>
        {
            Queue(-1);
            long waiting = Sim.Now-part.EnteredAt;
            part.Waiting += waiting;
            if (Sim.Measuring || Sim.Warmup == 0) WaitSeconds.Add(waiting/1e6);
            var demand = taken.Allocation[0];
            part.Reserve(demand);
            ready.Enqueue(part);
            Sim.Wake(this);
        }, lastInFirstOut: lastInFirstOut);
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
            demand.Resource.Seize(demand.Units, demand.State);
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
