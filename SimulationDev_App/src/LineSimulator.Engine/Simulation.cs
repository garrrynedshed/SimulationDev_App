// The simulation engine. No user interface, files or plant connections.
//
// Time: inputs are in SECONDS. The clock is a whole number of MICROSECONDS, so ties are exact.
// Order: earliest event first. At the same time, publish shift clock values, apply staffing changes, then run
// element events in the order they were scheduled. Each event's resulting element work settles before the next event.
//
// Blocking rules:
// - A part stays in its element until the next element that can hold parts has room.
// - Pass-through elements (Decide) hold no parts. When a part is ready to leave, its way is chosen once and kept.
//   Choosing again on every attempt would favour the exit with more space and bias the results.
// - Parts waiting for the same element enter in the order they became ready.
namespace LineSimulator.Engine;

/// Parts wait for each other in a circle, so none of them can ever move.
public sealed class DeadlockException(double seconds, IReadOnlyList<(string Element, string WaitsFor)> waits)
    : Exception($"Deadlock at {seconds} s: " + string.Join("; ", waits.Select(w => $"{w.Element} waits for space in {w.WaitsFor}")))
{
    public double Seconds => seconds;
    public IReadOnlyList<(string Element, string WaitsFor)> Waits => waits;
}

/// Parts keep moving without any simulated time passing.
public sealed class EndlessLoopException(double seconds, string element)
    : Exception($"Parts keep moving through {element} without time passing, at {seconds} s.")
{
    public double Seconds => seconds;
    public string Element => element;
}

/// Told about everything that happens, in the order it happens. For animation and tracing. It must not change the model.
public interface ISimulationListener
{
    void PartCreated(Part part, Element at, long microseconds) { }
    /// "through" lists the pass-through elements, such as Decide, between the two.
    void PartMoved(Part part, Element from, IReadOnlyList<PassThrough> through, Element to, long microseconds) { }
    /// The part is ready to leave, but the next element has no room.
    void PartBlocked(Part part, Element at, Element waitingFor, long microseconds) { }
    /// A Process has its resource and starts on the part.
    void WorkStarted(Part part, Process at, long microseconds) { }
    void StateChanged(Station station, StationState state, long microseconds) { }
}

public sealed class Part
{
    internal readonly List<PassThrough> Passing = [];
    public Resource? HeldResource { get; internal set; }
    internal Dictionary<Resource,int>? Reservations { get; set; }
    internal void Reserve(ResourceDemand demand)
    {
        var held = Reservations ??= [];
        held[demand.Resource] = held.GetValueOrDefault(demand.Resource)+demand.Units;
    }
    internal long EnteredAt, Mark, ReadyAt;
    public long LineEntry { get; internal set; }
    public long Waiting { get; internal set; }
    /// Time worked on: value added and non-value added.
    public long Working { get; internal set; }
    public long BlockedTime { get; internal set; }
    /// The part of Working allocated as non-value added, as Arena's NVA time.
    public long NonValueAdded { get; internal set; }
    /// Travel, and work allocated as transfer, as Arena's transfer time.
    public long Transfer { get; internal set; }
    /// Adds the time of a delay to the part's times, as Arena allocates it. Other adds to none of them.
    internal void AddTime(TimeAllocation allocation, long microseconds)
    {
        switch (allocation)
        {
            case TimeAllocation.ValueAdded: Working += microseconds; break;
            case TimeAllocation.NonValueAdded: Working += microseconds; NonValueAdded += microseconds; break;
            case TimeAllocation.Transfer: Transfer += microseconds; break;
            case TimeAllocation.Wait: Waiting += microseconds; break;
        }
    }
    private Dictionary<string, object>? attributes;
    public object? Attribute(string name) => attributes?.GetValueOrDefault(name);
    public void SetAttribute(string name, object value) => (attributes ??= new())[name] = value;
    public long Id { get; internal init; }
    /// Arena's Entity.SerialNumber: the Id of the part it was copied from, for a copy made by a Separate.
    public long SerialNumber { get; internal set; }
    public string CreateKey { get; internal init; } = "";
    public long CreatedAt { get; internal init; }
    /// The parts a temporary batch holds, for a Separate to take out again.
    internal List<Part>? Members { get; set; }
    /// Arena's Entity.Sequence: the name of the Sequence the part follows when it is routed by sequence.
    public string Sequence { get; set; } = "";
    /// Arena's Entity.Jobstep: the step of its sequence the part was last routed to, 0 before the first.
    public double Jobstep { get; set; }
    /// Arena's Entity.Station: the location the part reached last or, while a route takes it somewhere, the location it is on its way to.
    public Location? Station { get; internal set; }
    /// The location the part is on its way to, while a route takes it there.
    internal Location? HeadingTo { get; set; }
    /// The transporter units the part holds, from its Request until its Free. They stay with this part, not its copies.
    internal List<Transporter.Unit>? Carriers { get; set; }
    internal Transporter.Unit? Carrier(Transporter transporter) => Carriers?.Find(unit => unit.Owner == transporter);
    /// The part's place on a conveyor, from its Access until its Exit. It stays with this part, not its copies.
    internal Conveyor.Ride? Ride { get; set; }
    /// Arena's storages the part is in, in the order it entered them. Null when it is in none.
    internal List<string>? Storages { get; set; }

    /// A new part with the same entity values, attributes and times. Reservations stay with this part.
    internal Part Clone(long id) => new()
    {
        Id = id, SerialNumber = SerialNumber, CreateKey = CreateKey, CreatedAt = CreatedAt, EntityType = EntityType,
        LineEntry = LineEntry, Waiting = Waiting, Working = Working, BlockedTime = BlockedTime, NonValueAdded = NonValueAdded, Transfer = Transfer,
        attributes = attributes == null ? null : new(attributes), Sequence = Sequence, Jobstep = Jobstep, Station = Station
    };

    /// Arena's Sum and Product save criteria: each numeric attribute becomes the sum or product over the parts that
    /// have it. Text attributes keep this part's value.
    internal void Combine(IReadOnlyList<Part> parts, bool sum)
    {
        foreach (string name in parts.SelectMany(p => p.attributes?.Keys ?? Enumerable.Empty<string>()).Distinct().ToList())
        {
            var numbers = parts.Select(p => p.Attribute(name)).OfType<double>().ToList();
            if (numbers.Count > 0) SetAttribute(name, sum ? numbers.Sum() : numbers.Aggregate(1.0, (a, b) => a * b));
        }
    }

    /// Arena's "Take All Representative Values": a part leaving a split batch takes the batch's values.
    internal void TakeValuesOf(Part batch)
    {
        attributes = batch.attributes == null ? null : new(batch.attributes);
        EntityType = batch.EntityType;
        (Sequence, Jobstep, Station) = (batch.Sequence, batch.Jobstep, batch.Station);
    }

    /// Parts held in this batch and, in turn, in the batches it holds.
    internal long MemberCount => Members?.Sum(m => 1 + m.MemberCount) ?? 0;
    private string entityType = "";
    /// Arena's Entity.Type: set by the Create, changed by Assign, read by formulas and entity statistics.
    public string EntityType
    {
        get => entityType;
        set
        {
            if (value == entityType) return;
            CountedBy?.Retyped(entityType, value);
            entityType = value;
        }
    }
    /// The statistics that count this part as work in process, under its entity type. Null while it is not a part of
    /// the model: before it starts, while a temporary batch holds it, and after it ends.
    internal EntityStatistics? CountedBy { get; set; }
    public Element At { get; internal set; } = null!;
    /// Set while the part is ready to leave but the next element has no room.
    public Element? WaitingFor { get; internal set; }
}

/// Arena's allocation of a delay: which of a part's times it adds to, for entity statistics.
public enum TimeAllocation { ValueAdded, NonValueAdded, Transfer, Wait, Other }

public sealed class Tally
{
    public long Count { get; private set; }
    public double Sum { get; private set; }
    /// Null if nothing was measured.
    public double? Mean => Count == 0 ? null : Sum / Count;
    public void Add(double value) { Count++; Sum += value; }
}

/// Observations with their spread and extremes, as Arena reports a tally.
public sealed class Observations
{
    public long Count { get; private set; }
    public double Sum { get; private set; }
    public double SumOfSquares { get; private set; }
    public double Minimum { get; private set; } = double.PositiveInfinity;
    public double Maximum { get; private set; } = double.NegativeInfinity;
    /// Null if nothing was observed.
    public double? Mean => Count == 0 ? null : Sum / Count;
    public void Add(double value)
    {
        Count++;
        Sum += value;
        SumOfSquares += value * value;
        Minimum = Math.Min(Minimum, value);
        Maximum = Math.Max(Maximum, value);
    }
}

/// Named counters and tallies that Record elements collect. Names ignore letter case. As in Arena, they count from
/// the start and are cleared when the warm-up ends, so a formula can read them during the warm-up too.
public sealed class UserStatistics(Simulation sim)
{
    private readonly Dictionary<string, double> counters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Observations> tallies = new(StringComparer.OrdinalIgnoreCase);
    private bool cleared;
    public IReadOnlyDictionary<string, double> Counters { get { ClearAfterWarmup(); return counters; } }
    public IReadOnlyDictionary<string, Observations> Tallies { get { ClearAfterWarmup(); return tallies; } }
    /// Makes the statistic exist from the start, so a run in which it never changes still reports it.
    public void DefineCounter(string name) => counters.TryAdd(name, 0);
    public void DefineTally(string name) => tallies.TryAdd(name, new());
    public void Count(string name, double value)
    {
        ClearAfterWarmup();
        counters[name] = counters.GetValueOrDefault(name) + value;
    }
    public void Observe(string name, double value)
    {
        ClearAfterWarmup();
        if (!tallies.TryGetValue(name, out var tally)) tallies[name] = tally = new();
        tally.Add(value);
    }
    public double CounterValue(string name) { ClearAfterWarmup(); return counters.GetValueOrDefault(name); }
    public Observations? Tally(string name) { ClearAfterWarmup(); return tallies.GetValueOrDefault(name); }

    // Arena's Statistic module: time-persistent statistics, and outputs worked out at the end of each repeat.
    private readonly Dictionary<string, Level> levels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Frequency> frequencies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<double>> outputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> outputValues = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, Level> Levels => levels;
    /// Known once the run has ended.
    public IReadOnlyDictionary<string, double> Outputs => outputValues;
    public Level DefineLevel(string name, Func<double> value) => levels[name] = new(sim, name, value);
    public IReadOnlyDictionary<string, Frequency> Frequencies => frequencies;
    public Frequency DefineFrequency(string name, Func<double> value) => frequencies[name] = new(sim, name, value);
    public void DefineOutput(string name, Func<double> value) => outputs[name] = value;
    public Level? LevelOf(string name) => levels.GetValueOrDefault(name);
    internal void ObserveLevels()
    {
        foreach (var level in levels.Values) level.Observe();
        foreach (var frequency in frequencies.Values) frequency.Observe();
    }
    internal void Finish()
    {
        foreach (var level in levels.Values) level.Close();
        foreach (var frequency in frequencies.Values) frequency.Close();
        foreach (var (name, value) in outputs)
        {
            double v = value();
            outputValues[name] = double.IsFinite(v) ? v : throw new FormatException($"The statistic {name} came out as {Show(v)} at the end of the run.");
        }
    }
    internal static string Show(double notFinite) => double.IsNaN(notFinite) ? "not a number" : notFinite > 0 ? "infinitely large" : "infinitely small";

    /// Done on first use after the warm-up, which gives the same values as clearing at the moment it ends.
    private void ClearAfterWarmup()
    {
        if (cleared || sim.Warmup == 0 || !sim.Measuring) return;
        cleared = true;
        foreach (string name in counters.Keys.ToList()) counters[name] = 0;
        foreach (string name in tallies.Keys.ToList()) tallies[name] = new();
    }
}

/// Arena's entity statistics for one entity type, or for all parts. Counts and observations are after the warm-up.
public sealed class EntityTypeStatistics(Simulation sim)
{
    /// Parts that came into the model: made by a Create, or as a batch or a copy.
    public long In { get; internal set; }
    /// Parts that left the model at a Dispose.
    public long Out { get; internal set; }
    /// Parts in the model at any moment, on average over the measured time.
    public TimeAverage WorkInProcess { get; } = new(sim);
    /// For each part that left: seconds from when it was made, as Arena's total time.
    public Observations TotalSeconds { get; } = new();
    /// The part of that time spent working, as Arena's value-added time.
    public Observations WorkingSeconds { get; } = new();
    /// Spent waiting for a resource or in a buffer, as Arena's wait time.
    public Observations WaitingSeconds { get; } = new();
    /// Spent finished but unable to move on, because the next element had no room.
    public Observations BlockedSeconds { get; } = new();
    /// The part of the working time allocated as non-value added.
    public Observations NonValueAddedSeconds { get; } = new();
    /// Travel, and work allocated as transfer.
    public Observations TransferSeconds { get; } = new();
}

/// Arena's entity statistics, for all parts and by entity type. A part counts under the type it has at that moment:
/// work in process moves with it when Assign changes its type, and the times count under its type when it leaves.
public sealed class EntityStatistics(Simulation sim)
{
    private readonly Dictionary<string, EntityTypeStatistics> types = new(StringComparer.Ordinal);
    public EntityTypeStatistics All { get; } = new(sim);
    /// "" for parts without an entity type.
    public IReadOnlyDictionary<string, EntityTypeStatistics> Types => types;
    private EntityTypeStatistics Of(string type) => types.TryGetValue(type, out var statistics) ? statistics : types[type] = new(sim);

    /// <param name="isNew">False for a part that a split batch gives back, which came into the model before.</param>
    internal void Entered(Part part, bool isNew)
    {
        part.CountedBy = this;
        Count(All);
        Count(Of(part.EntityType));
        void Count(EntityTypeStatistics s)
        {
            s.WorkInProcess.Add(1);
            if (isNew && sim.Recording) s.In++;
        }
    }

    /// <param name="disposed">At a Dispose. Otherwise it ends in a batch, or a temporary batch holds it.</param>
    internal void Left(Part part, bool disposed)
    {
        part.CountedBy = null;
        Count(All);
        Count(Of(part.EntityType));
        void Count(EntityTypeStatistics s)
        {
            s.WorkInProcess.Add(-1);
            if (!disposed || !sim.Recording) return;
            s.Out++;
            s.TotalSeconds.Add((sim.Now - part.CreatedAt) / 1e6);
            s.WorkingSeconds.Add(part.Working / 1e6);
            s.WaitingSeconds.Add(part.Waiting / 1e6);
            s.BlockedSeconds.Add(part.BlockedTime / 1e6);
            s.NonValueAddedSeconds.Add(part.NonValueAdded / 1e6);
            s.TransferSeconds.Add(part.Transfer / 1e6);
        }
    }

    internal void Retyped(string from, string to)
    {
        Of(from).WorkInProcess.Add(-1);
        Of(to).WorkInProcess.Add(1);
    }

    internal void Finish()
    {
        All.WorkInProcess.Add(0);
        foreach (var s in types.Values) s.WorkInProcess.Add(0);
    }
}

/// Average of a level over the measured time, such as the number of parts waiting.
public sealed class TimeAverage(Simulation sim)
{
    private double area;
    private long level, since;
    public double Mean => area / (sim.Now - sim.Warmup);
    /// The level now.
    public long Level => level;
    public void Add(long change)
    {
        area += (double)level * Math.Max(0, sim.Now - Math.Max(since, sim.Warmup));
        level += change;
        since = sim.Now;
    }
}

/// How a run ended. As in Arena, a run ends at its full time, when its stop condition is true, or when nothing is left
/// to happen: no event is due, so nothing in the model can change any more.
public enum RunEnding { FullTime, StopCondition, NothingLeft }

public sealed class Simulation(int seed, int replication, ISimulationListener? listener = null, CancellationToken stop = default)
{
    private const int MaxStepsAtOneTime = 1_000_000;
    private enum EventKind { Element, Staffing, ShiftClock, Failure, Action }
    private readonly PriorityQueue<(EventKind Kind, Element? Element, object? Subject), (long Time, int Phase, long Sequence)> events = new();
    private PriorityQueue<Resource,long>? staffingShifts;
    private ShiftClock? shiftClock;
    private readonly Queue<Element> work = new();
    private readonly Stack<Part> toVisit = new();
    private readonly Dictionary<string, Node> nodes = [];
    private readonly List<Node> inOrder = [];
    private readonly List<Resource> resources = [];
    private readonly List<Transporter> transporters = [];
    private readonly List<Conveyor> conveyors = [];
    internal ResourceScheduler ResourceRequests { get; } = new();
    private long sequence, mark;
    private int stepsAtThisTime;

    internal readonly ISimulationListener? Listener = listener;
    internal AnimationTraceRecorder? MovementTrace { get; private set; }
    /// The element whose completions the animation charts, and the value to chart for each part.
    public (string Source, Func<Part, double> Value)? AnimationInspection { private get; set; }

    internal void InspectionCompleted(string source, Part part)
    {
        if (MovementTrace != null && AnimationInspection is { } inspection && inspection.Source == source)
            MovementTrace.CompleteInspection(part, inspection.Value);
    }
    public long Now { get; private set; }
    public long Warmup { get; private set; }
    public double Seconds => Now / 1e6;
    public bool Measuring => Now > Warmup;
    public IReadOnlyList<Node> Nodes => inOrder;
    public IReadOnlyList<Resource> Resources => resources;
    public IReadOnlyList<Transporter> Transporters => transporters;
    public IReadOnlyList<Conveyor> Conveyors => conveyors;
    /// Arena's storages, which Store and Unstore keep, for NSTO.
    public Storages Storages { get; } = new();
    public Node this[string key] => nodes[key];
    public long Created { get; internal set; }
    public Dictionary<string,object> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
    private UserStatistics? statistics;
    public UserStatistics Statistics => statistics ??= new(this);
    private EntityStatistics? entities;
    public EntityStatistics Entities => entities ??= new(this);
    /// True once warm-up is over, or from the start when there is no warm-up. Statistics count only then.
    public bool Recording => Measuring || Warmup == 0;
    public ClockReading? Clock { get; private set; }
    public int Repeat => replication + 1;
    public long InLine { get; internal set; }
    public long Disposed { get; internal set; }
    /// Parts that ended without reaching a Dispose: those batched permanently, and batches that were split.
    public long Consumed { get; internal set; }
    /// Parts held in temporary batches, waiting for a Separate.
    public long Stored { get; internal set; }
    public long Inside => inOrder.OfType<Element>().Sum(e => e.Inside);
    public long EventCount { get; private set; }
    /// Arena's terminating condition: asked after each event, and true ends the run there.
    public Func<bool>? StopWhen { get; set; }
    public RunEnding Ending { get; private set; }
    /// The run ended before its full time, and results are measured up to the moment it ended.
    public bool EndedEarly => Ending != RunEnding.FullTime;

    public static long ToMicroseconds(double seconds) => (long)Math.Round(seconds * 1e6);
    public RandomStream Stream(string source) => new(seed, replication, source);
    /// Calls element.Timer(subject) after the delay.
    public void Schedule(long delayMicroseconds, Element element, object? subject)
    {
        if (delayMicroseconds < 0) throw new ArgumentException($"{element.Key} scheduled an event in the past.");
        events.Enqueue((EventKind.Element, element, subject), (Now + delayMicroseconds, 0, sequence++));
    }
    internal void ScheduleBatchDeadline(long delayMicroseconds, Element batch, object group)
    {
        if (delayMicroseconds > long.MaxValue - Now) throw new FormatException($"{batch.Key}: maximum wait exceeds the simulation clock.");
        // Let normal events and their transfers settle before flushing partial batches at the same clock.
        events.Enqueue((EventKind.Element, batch, group), (Now + delayMicroseconds, 1, sequence++));
    }
    internal void CancelBatchDeadline(Element batch, object group) =>
        events.Remove((EventKind.Element, batch, group), out _, out _);

    /// A failure or a repair of the resource, after the delay.
    internal void ScheduleFailure(long delayMicroseconds, string resourceKey, Action fire)
    {
        if (delayMicroseconds < 0) throw new ArgumentException($"{resourceKey} scheduled a failure in the past.");
        events.Enqueue((EventKind.Failure, null, (resourceKey, fire)), (Now + delayMicroseconds, 0, sequence++));
    }

    /// A planned action that can be called off before it happens.
    internal sealed class Ticket { internal bool Canceled; }

    /// An action of something that is not an element, such as a conveyor, after the delay. Called off, it does not
    /// happen and does not keep the run going.
    internal Ticket ScheduleAction(long delayMicroseconds, string key, Action act)
    {
        if (delayMicroseconds < 0) throw new ArgumentException($"{key} scheduled an event in the past.");
        var ticket = new Ticket();
        events.Enqueue((EventKind.Action, null, (key, act, ticket)), (Now + delayMicroseconds, 0, sequence++));
        return ticket;
    }

    /// The next event that has not been called off.
    private bool NextEvent(out (EventKind Kind, Element? Element, object? Subject) next, out (long Time, int Phase, long Sequence) key)
    {
        while (events.TryPeek(out next, out key))
        {
            if (next.Kind == EventKind.Action && ((string, Action, Ticket))next.Subject! is (_, _, { Canceled: true }))
            {
                events.Dequeue();
                continue;
            }
            return true;
        }
        return false;
    }

    public void ConfigureShiftClock(IReadOnlyList<ClockReading> dailyReadings, int startMinute)
    {
        if (shiftClock != null || Now != 0 || EventCount != 0)
            throw new InvalidOperationException("Configure the shift clock once, before starting the simulation.");
        if (dailyReadings.Count != DailyResourceSchedule.DayMinutes)
            throw new ArgumentException("Supply one clock reading per minute of the day.", nameof(dailyReadings));
        if (startMinute is < 0 or >= DailyResourceSchedule.DayMinutes) throw new ArgumentOutOfRangeException(nameof(startMinute));
        shiftClock = new([.. dailyReadings], startMinute);
    }
    /// Looks at the element again before the next event, because something in it changed.
    public void Wake(Element element)
    {
        if (element.WakePending) return;
        element.WakePending = true;
        work.Enqueue(element);
    }

    internal void Add(Node node) { nodes.Add(node.Key, node); inOrder.Add(node); }

    /// A batch ended or left the model: the parts it held end with it.
    internal void EndMembers(Part batch)
    {
        long members = batch.MemberCount;
        Stored -= members;
        Consumed += members;
        batch.Members = null;
    }
    internal void Add(Transporter transporter) => transporters.Add(transporter);
    internal void Add(Conveyor conveyor) => conveyors.Add(conveyor);
    internal void Add(Resource resource)
    {
        resources.Add(resource);
        if (resource.NextShift is {} next) (staffingShifts ??= new()).Enqueue(resource,next);
    }

    public void Run(double warmupSeconds, double measuredSeconds) => RunCore(warmupSeconds, measuredSeconds, null);

    /// Records baseline repeat one, including warm-up. Later repeats run normally and return null.
    /// Set stopWhenFull only on a disposable preview simulation. Its result tallies may be incomplete.
    public AnimationTrace? RunWithAnimationTrace(double warmupSeconds, double measuredSeconds, bool stopWhenFull = false)
    {
        var trace = replication == 0 ? new AnimationTraceRecorder() : null;
        MovementTrace = trace;
        try
        {
            RunCore(warmupSeconds, measuredSeconds, trace, stopWhenFull);
            return trace?.Finish(this);
        }
        finally { MovementTrace = null; }
    }

    private void RunCore(double warmupSeconds, double measuredSeconds, AnimationTraceRecorder? trace, bool stopWhenFull = false)
    {
        if (Now != 0 || EventCount != 0) throw new InvalidOperationException("A simulation can only run once.");
        Warmup = ToMicroseconds(warmupSeconds);
        long end = Warmup + ToMicroseconds(measuredSeconds);
        var elements = inOrder.OfType<Element>().ToList();
        foreach (var node in inOrder) node.CheckConnected();
        if (shiftClock != null) PublishClock();
        ScheduleStaffingChange();
        foreach (var resource in resources) resource.StartFailures();
        foreach (var element in elements) element.Start();
        Settle();
        statistics?.ObserveLevels();
        long lastFlowTime = Now;
        bool stopped = StopWhen?.Invoke() == true;
        while (!stopped && NextEvent(out var next, out var key) && key.Time <= end)
        {
            events.Dequeue();
            if (next.Kind != EventKind.ShiftClock && key.Time != lastFlowTime)
            {
                trace?.Capture(this, lastFlowTime, anotherClockPending: true);
                if (stopWhenFull && trace is { Truncated: true }) return;
                lastFlowTime = key.Time;
            }
            if (key.Time != Now)
            {
                Now = key.Time;
                stepsAtThisTime = 0;
            }
            if (next.Kind == EventKind.ShiftClock)
            {
                stop.ThrowIfCancellationRequested();
                PublishClock();
                statistics?.ObserveLevels();
                continue;
            }
            EventCount++;
            if (next.Element is {} activity)
            {
                CountStep(activity);
                activity.Timer(next.Subject);
            }
            else if (next.Kind == EventKind.Failure)
            {
                var (resourceKey, fire) = ((string, Action))next.Subject!;
                CountStep(resourceKey);
                fire();
            }
            else if (next.Kind == EventKind.Action)
            {
                var (actor, act, _) = ((string, Action, Ticket))next.Subject!;
                CountStep(actor);
                act();
            }
            else ApplyStaffingChanges();
            Settle();
            statistics?.ObserveLevels();
            stopped = StopWhen?.Invoke() == true;
        }
        trace?.Capture(this, lastFlowTime);
        // Safety net: every deadlock should already have been reported when it happened.
        foreach (var element in elements) element.CheckWaiting();
        Ending = Now >= end ? RunEnding.FullTime : stopped ? RunEnding.StopCondition : events.Count == 0 ? RunEnding.NothingLeft : RunEnding.FullTime;
        if (Ending == RunEnding.FullTime) Now = end;
        foreach (var element in elements) element.Finish();
        foreach (var resource in resources) resource.Finish();
        foreach (var transporter in transporters) transporter.Finish();
        foreach (var conveyor in conveyors) conveyor.Finish();
        Entities.Finish();
        statistics?.Finish();
        foreach (var e in elements.Where(e => e is not Dispose && e.Inside != e.Entered + e.Produced - e.Left - e.Consumed))
            throw new InvalidOperationException($"{e.Key} holds {e.Inside} parts, but {e.Entered} entered, {e.Produced} were made there, {e.Left} left and {e.Consumed} ended there.");
        if (Created != Disposed + Consumed + Stored + Inside)
            throw new InvalidOperationException($"Parts lost: {Created} in, {Disposed} out, {Consumed} ended in batches, {Stored} in batches, {Inside} inside.");
        if (Entities.All.WorkInProcess.Level != Inside || Entities.Types.Values.Sum(t => t.WorkInProcess.Level) != Inside)
            throw new InvalidOperationException($"Work in process counts {Entities.All.WorkInProcess.Level} parts, by type {Entities.Types.Values.Sum(t => t.WorkInProcess.Level)}, but {Inside} are inside.");
    }

    private void PublishClock()
    {
        var reading = shiftClock!.At(Now);
        Clock = reading;
        Variables["Clock.Hour"] = (double)reading.Hour;
        Variables["Clock.Shift"] = reading.Shift;
        // Publish before staffing, which can immediately wake and settle parts at this time.
        if (shiftClock.Next(Now) is long next) events.Enqueue((EventKind.ShiftClock, null, null), (next, -2, 0));
    }

    private void ScheduleStaffingChange()
    {
        // Staffing boundaries precede ordinary events at the same clock.
        if (staffingShifts?.TryPeek(out _,out long time) == true) events.Enqueue((EventKind.Staffing,null,null),(time,-1,0));
    }

    private void ApplyStaffingChanges()
    {
        stop.ThrowIfCancellationRequested();
        bool increased = false;
        while (staffingShifts!.TryPeek(out var resource,out long time) && time == Now)
        {
            staffingShifts.Dequeue();
            increased |= resource.ApplyShift();
            staffingShifts.Enqueue(resource,resource.NextShift!.Value);
        }
        if (increased) ResourceRequests.CoverageIncreased();
        ScheduleStaffingChange();
    }

    /// Settles the elements woken, then lets Holds that wait for a condition check it, until nothing more moves.
    private void Settle()
    {
        do
            while (work.TryDequeue(out var element)) { CountStep(element); element.Settle(); }
        while (watching != null && ScanHolds());
    }

    private bool ScanHolds()
    {
        bool released = false;
        foreach (var hold in watching!) released |= hold.Scan();
        return released;
    }

    /// Holds that wait for a signal, and for a condition, in the order of the model.
    private List<Hold>? listening, watching;
    internal void Listen(Hold hold) => (listening ??= []).Add(hold);
    internal void Watch(Hold hold) => (watching ??= []).Add(hold);
    /// The Hold that a Search or Remove named.
    internal Hold HoldOf(string key, string user) => nodes.GetValueOrDefault(key) as Hold
        ?? throw new InvalidOperationException($"{user} names {key}, which is not a Hold.");

    /// Arena's Signal: releases parts that wait for this value, Hold by Hold in the order of the model, up to "most" in
    /// all. Returns how many it released. A signal that no part waits for is lost.
    public long SendSignal(long code, long most = long.MaxValue)
    {
        long released = 0;
        foreach (var hold in listening ?? [])
        {
            if (released >= most) break;
            released += hold.Signal(code, most - released);
        }
        return released;
    }

    private void CountStep(Element element) => CountStep(element.Key);
    private void CountStep(string key)
    {
        stop.ThrowIfCancellationRequested();
        if (++stepsAtThisTime > MaxStepsAtOneTime) throw new EndlessLoopException(Seconds, key);
    }

    /// A waiting part can move one day if, following who waits for whom, we reach something still in progress.
    /// If not, nothing can ever free it: a deadlock, even if the rest of the model is still running.
    internal void CheckDeadlock(Part start)
    {
        mark++;
        toVisit.Clear();
        toVisit.Push(start);
        List<Part>? seen = null;
        while (toVisit.TryPop(out var part))
        {
            if (part.Mark == mark) continue; // already followed
            part.Mark = mark;
            if (part.WaitingFor is not { } target || target.HasRoom || target.RoomComesByItself) return;
            (seen ??= []).Add(part);
            target.PushPartsInTheWay(toVisit);
        }
        throw new DeadlockException(Seconds, [.. seen!.Select(p => (p.At.Key, p.WaitingFor!.Key)).Distinct()]);
    }

    /// Every result at full precision, to compare runs.
    public string Fingerprint() => $"{Created}|{Disposed}|{EventCount}|"
        + string.Join("|", inOrder.OfType<Element>().Select(e => $"{e.Key},{e.Entered},{e.Inside},{e.Content.Mean:R}"));
}

/// Anything parts flow through. Keys must be unique in a simulation.
public abstract class Node
{
    private readonly Node?[] next;
    protected internal Simulation Sim { get; }
    public string Key { get; }

    protected Node(Simulation sim, string key, int exits = 1)
    {
        (Sim, Key, next) = (sim, key, new Node?[exits]);
        sim.Add(this);
    }
    internal Node Next(int exit) => next[exit]!;
    public T To<T>(T target, int exit = 0) where T : Node
    {
        if (next[exit] != null) throw new ArgumentException($"{Key}: exit {exit} is already connected.");
        next[exit] = target;
        return target;
    }
    /// Inserts a zero-time element on an existing connection during model construction.
    public void InsertAfter(PassThrough step, int exit = 0)
    {
        if (step.Sim != Sim || next[exit] == null) throw new ArgumentException("Expected a connected exit in this simulation.");
        step.To(next[exit]!);
        next[exit] = step;
    }
    internal void CheckConnected()
    {
        if (next.Contains(null)) throw new ArgumentException($"{Key} has an exit that is not connected.");
    }
}

/// Takes no time and holds no parts. A part waits in the element before it until the next one has room.
public abstract class PassThrough(Simulation sim, string key, int exits = 1) : Node(sim, key, exits)
{
    /// Which exit the part takes. Called once, when the part is ready to leave the element before.
    protected internal abstract int Choose(Part part);
    /// The part really passes.
    protected internal virtual void Passed(Part part) { }
}

/// Holds parts. Conveyors, forklift routes and Python elements are built by deriving from this class:
/// say when there is room, take parts in Arrive, and call Offer when a part is ready to leave.
public abstract class Element : Node
{
    private const int MaxPassThroughs = 10_000;
    private readonly Queue<Part> waiting = new(); // ready parts in other elements, in the order they became ready
    internal bool WakePending;

    protected Element(Simulation sim, string key, int exits = 1) : base(sim, key, exits) => Content = new(sim);

    public TimeAverage Content { get; }
    public long Entered { get; private set; }
    public long Left { get; private set; }
    /// Parts made here other than by a Create: batches, copies, and parts taken out of a batch.
    public long Produced { get; private set; }
    /// Parts that ended here: those put into a batch, and batches that were split.
    public long Consumed { get; private set; }
    /// Counted from what the element really stores, so that it can be compared with Entered and Left.
    public abstract long Inside { get; }

    protected internal abstract bool HasRoom { get; }
    /// No room now, but there will be without any waiting part having to move first.
    protected internal virtual bool RoomComesByItself => false;
    /// Parts of which at least one must leave before there is room.
    protected internal virtual void PushPartsInTheWay(Stack<Part> parts) { }
    protected internal virtual void Start() { }
    protected internal virtual void Timer(object? subject) => throw new InvalidOperationException($"{Key} has no timed events.");
    protected internal virtual void Finish() => Content.Add(0);
    protected abstract void Arrive(Part part);
    protected virtual void Departed(Part part) { }
    protected virtual void Blocked(Part part) { }
    /// Called after Wake: offer the next part, if one is ready.
    protected virtual void OfferNext() { }
    /// Parts are waiting and there is no room: an element whose room depends on time plans its next check here.
    protected virtual void PlanCheck() { }
    protected bool SomeoneIsWaiting => waiting.Count > 0;

    /// The part is ready to leave: choose its way, then move it or leave it waiting here.
    protected void Offer(Part part, int exit = 0) => OfferAlong(part, Next(exit));

    /// As Offer, along a way that starts at another element's exit, such as a Remove's for a part it takes out of a Hold.
    protected void OfferAlong(Part part, Node next)
    {
        part.ReadyAt = Sim.Now;
        part.Passing.Clear();
        while (next is PassThrough p)
        {
            if (part.Passing.Count == MaxPassThroughs) throw new EndlessLoopException(Sim.Seconds, p.Key);
            part.Passing.Add(p);
            next = p.Next(p.Choose(part));
        }
        var target = (Element)next;
        if (target.waiting.Count == 0 && target.HasRoom) { MoveTo(target, part); return; }
        part.WaitingFor = target;
        target.waiting.Enqueue(part);
        Blocked(part);
        Sim.Listener?.PartBlocked(part, this, target, Sim.Now);
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Blocked, Key, target.Key);
        if (!target.HasRoom) target.PlanCheck();
        Sim.CheckDeadlock(part);
    }

    private void MoveTo(Element target, Part part)
    {
        part.WaitingFor = null;
        Left++;
        Content.Add(-1);
        Sim.Listener?.PartMoved(part, this, part.Passing, target, Sim.Now);
        Sim.MovementTrace?.Move(part, this, target, Sim.Now);
        if (this is Create) { part.LineEntry = Sim.Now; Sim.InLine++; }
        else if (this is PartBuffer) part.Waiting += Sim.Now - part.EnteredAt;
        else part.BlockedTime += Sim.Now - part.ReadyAt;
        Departed(part);
        foreach (var p in part.Passing) p.Passed(part);
        target.Receive(part);
    }

    private void Receive(Part part)
    {
        part.At = this;
        part.EnteredAt = Sim.Now;
        Entered++;
        Content.Add(1);
        Arrive(part);
    }

    /// For elements that bring new parts into the model.
    protected Part MakePart(string entityType = "")
    {
        long id = ++Sim.Created;
        var part = new Part { Id = id, SerialNumber = id, CreateKey = Key, CreatedAt = Sim.Now, EntityType = entityType };
        Sim.Entities.Entered(part, isNew: true);
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Created, Key);
        Sim.Listener?.PartCreated(part, this, Sim.Now);
        Receive(part);
        return part;
    }

    /// For elements that combine parts. The part stops being one here. Into a batch, it waits there until a
    /// Separate takes it out again; otherwise it ends.
    protected void Absorb(Part part, Part? into)
    {
        if (into == null && part.Reservations is { Count: > 0 })
            throw new FormatException($"{Key}: part {part.Id} would end here while still holding a resource. Add a Release before it.");
        if (into == null && part.Carriers is [var unit, ..])
            throw new FormatException($"{Key}: part {part.Id} would end here while still holding a unit of {unit.Owner.Key}. Add a Free before it.");
        if (part.Ride is { } ride)
            throw new FormatException($"{Key}: part {part.Id} would end here while still on {ride.Owner.Key}. Add an Exit before it.");
        if (part.Storages is [var storage, ..])
            throw new FormatException($"{Key}: part {part.Id} would end here while still in the storage {storage}. Add an Unstore before it.");
        Consumed++;
        Content.Add(-1);
        Sim.InLine--;
        Sim.Entities.Left(part, disposed: false);
        if (into == null)
        {
            Sim.Consumed++;
            Sim.EndMembers(part);
        }
        else
        {
            (into.Members ??= []).Add(part);
            Sim.Stored++;
        }
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Disposed, Key);
    }

    /// For elements that combine or copy parts: a new part here, with the values of "like". A copy keeps its
    /// Entity.SerialNumber, as in Arena; a batch is a new entity and gets its own.
    /// <param name="entityType">The new part's Entity.Type, if not that of "like".</param>
    protected Part Produce(Part like, bool copy, string? entityType = null)
    {
        var part = like.Clone(++Sim.Created);
        if (!copy) part.SerialNumber = part.Id;
        if (entityType != null) part.EntityType = entityType;
        Begin(part, isNew: true);
        Sim.Listener?.PartCreated(part, this, Sim.Now);
        return part;
    }

    /// For elements that split batches: a part held in a batch is one again, here.
    protected void Restore(Part member)
    {
        Sim.Stored--;
        Begin(member, isNew: false);
    }

    private void Begin(Part part, bool isNew)
    {
        part.At = this;
        part.EnteredAt = Sim.Now;
        Produced++;
        Sim.InLine++;
        Content.Add(1);
        Sim.Entities.Entered(part, isNew);
        Sim.MovementTrace?.Record(part, Sim.Now, AnimationMovementKind.Created, Key);
    }

    internal void Settle()
    {
        WakePending = false;
        OfferNext();
        while (waiting.Count > 0 && HasRoom)
        {
            var part = waiting.Dequeue();
            part.At.MoveTo(this, part);
        }
        if (waiting.Count == 0) return;
        PlanCheck();
        CheckWaiting();
    }

    internal void CheckWaiting() { if (waiting.Count > 0) Sim.CheckDeadlock(waiting.Peek()); }
}
