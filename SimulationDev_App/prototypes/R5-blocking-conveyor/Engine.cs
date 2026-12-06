// R5 feasibility prototype: general engine with blocking. Not product code. Started from the R6 engine.
// All inputs are in SECONDS and METRES. The clock is an integer count of MICROSECONDS, so ties are exact.
//
// Blocking rules:
// - A part stays in its element until the next element that can hold parts has room.
// - Decide, Assign and Record hold no parts. When a part is ready to leave, Assign and Decide act once and the
//   choice is kept. Choosing again on every attempt would favour the exit with more space and bias the results.
//   Decide and Record count the part when it really passes.
// - Parts waiting for the same element enter in the order they became ready.
// - Earliest event first; simultaneous events run in the order they were scheduled. Everything an event sets off
//   at the same clock time is finished, through a work list, before the next event.
using System.Text;

namespace Flow;

public readonly record struct Dist(double MeanSeconds, bool IsExponential)
{
    public static Dist Const(double seconds) => new(seconds, false);
    public static Dist Exp(double meanSeconds) => new(meanSeconds, true);
    public Dist Scale(double factor) => this with { MeanSeconds = MeanSeconds * factor };
}

public sealed class DeadlockException(string message) : Exception(message);
public sealed class EndlessLoopException(string message) : Exception(message);

/// xoshiro256** generator (public domain algorithm), one stream per named source of variation.
public sealed class RandomStream
{
    private ulong a, b, c, d;

    public RandomStream(int seed, int replication, string source)
    {
        ulong x = (uint)seed;
        x = Mix(ref x) ^ (uint)replication;
        x = Mix(ref x);
        foreach (byte v in Encoding.UTF8.GetBytes(source)) { x ^= v; x = Mix(ref x); }
        a = Mix(ref x); b = Mix(ref x); c = Mix(ref x); d = Mix(ref x);
    }

    private static ulong Mix(ref ulong x)
    {
        ulong z = x += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    public double NextUnit() // in [0, 1)
    {
        ulong r = ulong.RotateLeft(b * 5, 7) * 9, t = b << 17;
        c ^= a; d ^= b; b ^= c; a ^= d; c ^= t; d = ulong.RotateLeft(d, 45);
        return (r >> 11) * (1.0 / (1UL << 53));
    }

    public long SampleMicroseconds(Dist dist) => Simulation.ToMicroseconds(
        dist.IsExponential ? -Math.Log(1 - NextUnit()) * dist.MeanSeconds : dist.MeanSeconds);
}

public sealed class Entity
{
    private Dictionary<string, double>? attributes;
    internal Element At = null!;
    /// Set while the part is ready to leave but the next element has no room.
    internal Element? WaitingFor;
    internal readonly List<PassThrough> Passing = [];
    internal long CreatedAt, EnteredAt, Mark;
    public required long Id { get; init; }
    public double this[string name]
    {
        get => attributes != null && attributes.TryGetValue(name, out double v) ? v
            : throw new KeyNotFoundException($"Part {Id} has no attribute '{name}'.");
        set => (attributes ??= [])[name] = value;
    }
}

public sealed class Tally
{
    public long Count { get; private set; }
    public double Sum { get; private set; }
    public double Mean => Sum / Count;
    public void Add(double value) { Count++; Sum += value; }
}

public sealed class Simulation(int seed, int replication)
{
    private const int MaxStepsAtOneTime = 1_000_000;
    private readonly PriorityQueue<(Element Element, object? Subject), (long Time, long Sequence)> events = new();
    private readonly Queue<Element> work = new();
    private readonly Stack<Entity> toVisit = new();
    private long sequence, mark;
    private int stepsAtThisTime;
    internal long Now, Warmup;
    public volatile bool StopRequested;
    public readonly Dictionary<string, Node> Nodes = [];
    public long Created { get; internal set; }
    public long Disposed { get; internal set; }
    public long Inside => Nodes.Values.OfType<Element>().Sum(e => e.Inside);
    public long EventCount { get; private set; }
    public double Seconds => Now / 1e6;
    public readonly Tally SecondsInSystem = new();
    internal bool Measuring => Now > Warmup;

    public static long ToMicroseconds(double seconds) => (long)Math.Round(seconds * 1e6);
    public RandomStream Stream(string source) => new(seed, replication, source);
    internal void Schedule(long delay, Element element, object? subject) => events.Enqueue((element, subject), (Now + delay, sequence++));
    internal void Wake(Element element)
    {
        if (element.WakePending) return;
        element.WakePending = true;
        work.Enqueue(element);
    }

    public void Run(double warmupSeconds, double measuredSeconds)
    {
        Warmup = ToMicroseconds(warmupSeconds);
        long end = Warmup + ToMicroseconds(measuredSeconds);
        var elements = Nodes.Values.OfType<Element>().ToList();
        foreach (var node in Nodes.Values) node.CheckConnected();
        foreach (var element in elements) element.Start();
        Settle();
        while (events.TryPeek(out var next, out var key) && key.Time <= end)
        {
            events.Dequeue();
            if (key.Time != Now) { Now = key.Time; stepsAtThisTime = 0; }
            EventCount++;
            CountStep();
            next.Element.Timer(next.Subject);
            Settle();
        }
        // Safety net: every deadlock should already have been reported when it happened.
        foreach (var element in elements) element.CheckWaiting();
        Now = end;
        foreach (var element in elements) element.Finish();
        foreach (var e in elements.Where(e => e is not Dispose && e.Inside != e.Entered - e.Left))
            throw new InvalidOperationException($"{e.Name} holds {e.Inside} parts, but {e.Entered} entered and {e.Left} left.");
        if (Created != Disposed + Inside) throw new InvalidOperationException($"Parts lost: {Created} in, {Disposed} out, {Inside} inside.");
    }

    private void Settle()
    {
        while (work.TryDequeue(out var element)) { CountStep(); element.Settle(); }
    }

    private void CountStep()
    {
        if (StopRequested) throw new OperationCanceledException("Run stopped.");
        if (++stepsAtThisTime > MaxStepsAtOneTime) throw new EndlessLoopException($"Parts keep moving without time passing, at {Seconds} s.");
    }

    /// A waiting part can move one day if, following who waits for whom, we reach something still in progress.
    /// If not, nothing can ever free it: a deadlock, even if the rest of the model is still running.
    internal void CheckDeadlock(Entity start)
    {
        mark++;
        toVisit.Clear();
        toVisit.Push(start);
        List<Entity>? seen = null;
        while (toVisit.TryPop(out var part))
        {
            if (part.Mark == mark) continue; // already followed
            part.Mark = mark;
            if (part.WaitingFor is not { } target || target.HasRoom || target.RoomComesByItself) return;
            (seen ??= []).Add(part);
            target.PushPartsInTheWay(toVisit);
        }
        throw new DeadlockException($"Deadlock at {Seconds} s: " + string.Join("; ", seen!.Select(p => $"{p.At.Name} waits for space in {p.WaitingFor!.Name}").Distinct()));
    }

    /// Every result at full precision, to compare runs.
    public string Fingerprint() => $"{Created}|{Disposed}|{EventCount}|{SecondsInSystem.Sum:R}|"
        + string.Join("|", Nodes.Values.OfType<Element>().Select(e => $"{e.Name},{e.Entered},{e.Inside},{e.SecondsInside.Sum:R}"));
}

/// Anything parts flow through.
public abstract class Node
{
    internal readonly Dictionary<string, Node> Next = [];
    internal readonly Simulation Sim;
    public readonly string Name;
    protected Node(Simulation sim, string name)
    {
        (Sim, Name) = (sim, name);
        sim.Nodes.Add(name, this); // a second element with the same name is refused
    }
    protected virtual string[] Ports => ["Out"];
    public T To<T>(T target, string port = "Out") where T : Node
    {
        if (!Ports.Contains(port)) throw new ArgumentException($"{Name} has no exit '{port}'.");
        Next.Add(port, target);
        return target;
    }
    internal void CheckConnected()
    {
        foreach (string port in Ports) if (!Next.ContainsKey(port)) throw new ArgumentException($"{Name}: exit '{port}' is not connected.");
    }
}

// ---------------------------------------------------------------- elements that hold no parts
public abstract class PassThrough(Simulation sim, string name) : Node(sim, name)
{
    /// Once, when the part is ready to leave the element before.
    internal virtual string Choose(Entity part) => "Out";
    /// When the part really passes.
    internal virtual void Pass(Entity part) { }
}

public sealed class Assign(Simulation sim, string name, Action<Entity> set) : PassThrough(sim, name)
{
    internal override string Choose(Entity part) { set(part); return "Out"; }
}

public sealed class Record(Simulation sim, string name, Action<Entity, double>? onPass = null) : PassThrough(sim, name)
{
    public long Count { get; private set; }
    internal override void Pass(Entity part) { Count++; onPass?.Invoke(part, Sim.Seconds); }
}

public sealed class Decide(Simulation sim, string name, Func<Entity, bool> rule) : PassThrough(sim, name)
{
    protected override string[] Ports => ["True", "False"];
    public static Decide ByChance(Simulation sim, string name, double chanceTrue)
    {
        var rng = sim.Stream(name);
        return new(sim, name, _ => rng.NextUnit() < chanceTrue);
    }
    internal override string Choose(Entity part) => rule(part) ? "True" : "False";
}

// ---------------------------------------------------------------- elements that hold parts
public abstract class Element(Simulation sim, string name) : Node(sim, name)
{
    private const int MaxPassThroughs = 10_000;
    private readonly Queue<Entity> waiting = new(); // ready parts in other elements, in the order they became ready
    internal bool WakePending;
    public readonly Tally SecondsInside = new();
    public Action<Entity, double>? OnEnter, OnLeave; // part and clock time in seconds
    public long Entered { get; internal set; }
    public long Left { get; private set; }
    /// Counted from what the element really stores.
    public abstract long Inside { get; }

    internal abstract bool HasRoom { get; }
    /// No room now, but there will be without any waiting part having to move first.
    internal virtual bool RoomComesByItself => false;
    /// Parts of which at least one must leave before there is room.
    internal virtual void PushPartsInTheWay(Stack<Entity> parts) { }
    internal virtual void Start() { }
    internal virtual void Finish() { }
    internal virtual void Timer(object? subject) => throw new InvalidOperationException($"{Name} has no timed events.");
    protected abstract void Arrive(Entity part);
    protected virtual void Departed(Entity part) { }
    protected virtual void Blocked(Entity part) { }
    protected virtual void OfferNext() { }
    /// Parts are waiting and there is no room: an element whose room depends on time plans its next check here.
    protected virtual void PlanCheck() { }
    protected bool SomeoneIsWaiting => waiting.Count > 0;

    /// The part is ready to leave: choose its way, then move it or leave it waiting here.
    protected void Offer(Entity part)
    {
        Node next = Next["Out"];
        part.Passing.Clear();
        while (next is PassThrough p)
        {
            if (part.Passing.Count == MaxPassThroughs) throw new EndlessLoopException($"{p.Name} is in a loop in which parts never stop, at {Sim.Seconds} s.");
            part.Passing.Add(p);
            next = p.Next[p.Choose(part)];
        }
        var target = (Element)next;
        if (target.waiting.Count == 0 && target.HasRoom) { MoveTo(target, part); return; }
        part.WaitingFor = target;
        target.waiting.Enqueue(part);
        Blocked(part);
        if (!target.HasRoom) target.PlanCheck();
        Sim.CheckDeadlock(part);
    }

    private void MoveTo(Element target, Entity part)
    {
        part.WaitingFor = null;
        Left++;
        if (Sim.Measuring) SecondsInside.Add((Sim.Now - part.EnteredAt) / 1e6);
        OnLeave?.Invoke(part, Sim.Seconds);
        Departed(part);
        foreach (var p in part.Passing) p.Pass(part);
        part.At = target;
        part.EnteredAt = Sim.Now;
        target.Entered++;
        target.OnEnter?.Invoke(part, Sim.Seconds);
        target.Arrive(part);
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

/// First in, first out. Capacity int.MaxValue makes it an unlimited Queue.
public class Buffer(Simulation sim, string name, int capacity) : Element(sim, name)
{
    private readonly Queue<Entity> parts = new();
    private bool offered;
    public override long Inside => parts.Count;
    internal override bool HasRoom => parts.Count < capacity;
    internal override void PushPartsInTheWay(Stack<Entity> list) => list.Push(parts.Peek());
    protected override void Arrive(Entity part) { parts.Enqueue(part); if (!offered) Sim.Wake(this); }
    protected override void Departed(Entity part) { parts.Dequeue(); offered = false; Sim.Wake(this); }
    protected override void OfferNext()
    {
        if (offered || parts.Count == 0) return;
        offered = true;
        Offer(parts.Peek());
    }
}

/// Parts that cannot enter the model yet wait here, without limit.
public sealed class Create : Buffer
{
    private readonly Func<long?>? nextInterval; // null: the next part is always available
    private Create(Simulation sim, string name, Func<long?>? nextInterval) : base(sim, name, int.MaxValue) => this.nextInterval = nextInterval;

    public static Create Every(Simulation sim, string name, Dist interval)
    {
        var rng = sim.Stream(name);
        return new(sim, name, () => rng.SampleMicroseconds(interval));
    }
    public static Create AlwaysAvailable(Simulation sim, string name) => new(sim, name, null);
    public static Create At(Simulation sim, string name, params double[] seconds)
    {
        int i = 0;
        return new(sim, name, () => i == seconds.Length ? null : Simulation.ToMicroseconds(seconds[i++]) - sim.Now);
    }

    internal override void Start() { if (nextInterval == null) Make(); else ScheduleNext(); }
    internal override void Timer(object? _) { Make(); ScheduleNext(); }
    private void ScheduleNext() { if (nextInterval!() is { } interval) Sim.Schedule(interval, this, null); }
    private void Make()
    {
        var part = new Entity { Id = ++Sim.Created, At = this, CreatedAt = Sim.Now, EnteredAt = Sim.Now };
        Entered++;
        Arrive(part);
    }
    protected override void Departed(Entity part)
    {
        base.Departed(part);
        if (nextInterval == null) Make();
    }
}

public sealed class Dispose(Simulation sim, string name) : Element(sim, name)
{
    protected override string[] Ports => [];
    public long Counted { get; private set; } // after warm-up
    public override long Inside => 0;
    internal override bool HasRoom => true;
    protected override void Arrive(Entity part)
    {
        Sim.Disposed++;
        if (!Sim.Measuring) return;
        Counted++;
        Sim.SecondsInSystem.Add((Sim.Now - part.CreatedAt) / 1e6);
    }
}

/// Units of capacity that one or more Process elements share, with one first-come, first-served queue.
public sealed class Resource(int capacity)
{
    private readonly Queue<(Process Process, Entity Part)> waiting = new();
    private int busy;
    internal int Waiting(Process process) => waiting.Count(w => w.Process == process);
    internal void Request(Process process, Entity part)
    {
        if (busy < capacity) { busy++; process.Begin(part); }
        else waiting.Enqueue((process, part));
    }
    internal void Release()
    {
        if (waiting.TryDequeue(out var w)) w.Process.Begin(w.Part);
        else busy--;
    }
}

/// Arena-style: unlimited queue in front. A finished part that cannot leave keeps its resource.
public sealed class Process(Simulation sim, string name, Resource resource, Dist time) : Element(sim, name)
{
    private readonly RandomStream rng = sim.Stream(name);
    private long inService;
    public readonly Tally WaitSeconds = new();
    public long Queued => resource.Waiting(this);
    public override long Inside => inService + Queued;
    internal override bool HasRoom => true;
    protected override void Arrive(Entity part) => resource.Request(this, part);
    internal void Begin(Entity part)
    {
        inService++;
        if (Sim.Measuring) WaitSeconds.Add((Sim.Now - part.EnteredAt) / 1e6);
        Sim.Schedule(rng.SampleMicroseconds(time), this, part);
    }
    internal override void Timer(object? part) => Offer((Entity)part!);
    protected override void Departed(Entity part) { inService--; resource.Release(); }
}

public enum State { Idle, Working, Down, Changeover, Blocked }

/// <param name="MeanOperatingSecondsToFailure">0 means the station never fails.</param>
/// <param name="ChangeoverEveryParts">0 means no changeovers.</param>
public sealed record StationData(string Name, Dist Cycle, double MeanOperatingSecondsToFailure = 0, Dist Repair = default,
    int ChangeoverEveryParts = 0, Dist Changeover = default);

/// One machine, one part at a time, same rules as R1: breakdowns use up operating time only, the interrupted part
/// continues after repair, and a changeover starts once the Nth part has left.
public sealed class Station(Simulation sim, StationData data) : Element(sim, data.Name)
{
    private readonly RandomStream cycleRng = sim.Stream(data.Name + "/cycle"), failureRng = sim.Stream(data.Name + "/failure"),
        repairRng = sim.Stream(data.Name + "/repair"), changeoverRng = sim.Stream(data.Name + "/changeover");
    private readonly long[] timeIn = new long[5];
    private State state = State.Idle;
    private Entity? held;
    private long workLeft, operatingTimeToFailure, workStarted, stateSince, completed;

    public Station(Simulation sim, string name, double seconds) : this(sim, new StationData(name, Dist.Const(seconds))) { }
    /// Seconds for a particular part, instead of the cycle time.
    public Func<Entity, double>? CycleFor;
    public override long Inside => held == null ? 0 : 1;
    internal override bool HasRoom => state == State.Idle;
    internal override bool RoomComesByItself => state != State.Blocked;
    internal override void PushPartsInTheWay(Stack<Entity> parts) => parts.Push(held!);
    public double Share(State s) => timeIn[(int)s] / (double)(Sim.Now - Sim.Warmup);
    /// Share of time occupied by its own work or stops, not waiting for a neighbour.
    public double ActiveShare => Share(State.Working) + Share(State.Down) + Share(State.Changeover);

    internal override void Start() => operatingTimeToFailure = DrawTimeToFailure();
    internal override void Finish() => Set(state);
    private long DrawTimeToFailure() => data.MeanOperatingSecondsToFailure > 0
        ? failureRng.SampleMicroseconds(Dist.Exp(data.MeanOperatingSecondsToFailure)) : long.MaxValue;

    private void Set(State next)
    {
        timeIn[(int)state] += Math.Max(0, Sim.Now - Math.Max(stateSince, Sim.Warmup));
        state = next;
        stateSince = Sim.Now;
    }
    private void Work()
    {
        Set(State.Working);
        workStarted = Sim.Now;
        Sim.Schedule(Math.Min(workLeft, operatingTimeToFailure), this, null);
    }
    protected override void Arrive(Entity part)
    {
        held = part;
        workLeft = CycleFor != null ? Simulation.ToMicroseconds(CycleFor(part)) : cycleRng.SampleMicroseconds(data.Cycle);
        Work();
    }
    internal override void Timer(object? _)
    {
        switch (state)
        {
            case State.Working:
                long worked = Sim.Now - workStarted;
                workLeft -= worked;
                if (operatingTimeToFailure != long.MaxValue) operatingTimeToFailure -= worked;
                if (workLeft > 0)
                {
                    Set(State.Down);
                    Sim.Schedule(repairRng.SampleMicroseconds(data.Repair), this, null);
                    return;
                }
                completed++;
                Offer(held!);
                break;
            case State.Down:
                operatingTimeToFailure = DrawTimeToFailure();
                Work();
                break;
            case State.Changeover:
                Set(State.Idle);
                Sim.Wake(this);
                break;
            default:
                throw new InvalidOperationException($"Event for {Name} in state {state}.");
        }
    }
    protected override void Blocked(Entity part) => Set(State.Blocked);
    protected override void Departed(Entity part)
    {
        held = null;
        if (data.ChangeoverEveryParts > 0 && completed % data.ChangeoverEveryParts == 0)
        {
            Set(State.Changeover);
            Sim.Schedule(changeoverRng.SampleMicroseconds(data.Changeover), this, null);
        }
        else { Set(State.Idle); Sim.Wake(this); }
    }
}
