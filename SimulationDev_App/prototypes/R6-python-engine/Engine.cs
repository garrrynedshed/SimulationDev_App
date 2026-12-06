// R6 feasibility prototype: general discrete event engine. Not product code. Knows nothing about Python.
// All inputs are in SECONDS. The clock is an integer count of MICROSECONDS, so ties are exact.
//
// Order of work: earliest event first; simultaneous events run in the order they were scheduled.
// An entity sent to another element arrives at the same clock time, after the current step and
// before the next event, in the order sent. Elements never call each other directly, so a long
// chain or a loop cannot overflow the stack.
using System.Text;

namespace Sim;

public readonly record struct Dist(double MeanSeconds, bool IsExponential)
{
    public static Dist Const(double seconds) => new(seconds, false);
    public static Dist Exp(double meanSeconds) => new(meanSeconds, true);
}

/// xoshiro256** generator (public domain algorithm). Each named source of variation has its own stream,
/// so adding an element to a model does not change the random numbers of the others.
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

    public ulong Next()
    {
        ulong r = ulong.RotateLeft(b * 5, 7) * 9, t = b << 17;
        c ^= a; d ^= b; b ^= c; a ^= d; c ^= t; d = ulong.RotateLeft(d, 45);
        return r;
    }

    public double NextUnit() => (Next() >> 11) * (1.0 / (1UL << 53)); // in [0, 1)

    public long SampleMicroseconds(Dist dist) => Simulation.ToMicroseconds(
        dist.IsExponential ? -Math.Log(1 - NextUnit()) * dist.MeanSeconds : dist.MeanSeconds);
}

public sealed class Entity
{
    private Dictionary<string, double>? attributes;
    internal Element? At;
    internal long CreatedAt, EnteredAt;
    public required long Id { get; init; }

    public double this[string name]
    {
        get => attributes != null && attributes.TryGetValue(name, out double v) ? v
            : throw new KeyNotFoundException($"Entity {Id} has no attribute '{name}'.");
        set => (attributes ??= [])[name] = value;
    }
    public bool Has(string name) => attributes != null && attributes.ContainsKey(name);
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
    private readonly PriorityQueue<(Element Element, Entity? Entity), (long Time, long Sequence)> events = new();
    private readonly Queue<(Element Target, Entity Entity)> moves = new();
    private long sequence;
    internal long Now, Warmup;
    /// Set from any thread to end the run. A stopped run throws, so a partial result is never mistaken for a full one.
    public volatile bool StopRequested;
    public readonly Dictionary<string, Element> Elements = [];
    public long Created { get; internal set; }
    public long Disposed { get; internal set; }
    public long EventCount { get; private set; }
    public readonly Tally SecondsInSystem = new();
    internal bool Measuring => Now > Warmup;

    public static long ToMicroseconds(double seconds) => (long)Math.Round(seconds * 1e6);
    public RandomStream Stream(string source) => new(seed, replication, source);
    internal void Schedule(long delay, Element element, Entity? entity) => events.Enqueue((element, entity), (Now + delay, sequence++));
    internal void Move(Element target, Entity entity) => moves.Enqueue((target, entity));

    public void Run(double warmupSeconds, double measuredSeconds)
    {
        Warmup = ToMicroseconds(warmupSeconds);
        long end = Warmup + ToMicroseconds(measuredSeconds);
        foreach (var element in Elements.Values) element.Start();
        while (events.TryPeek(out var next, out var key) && key.Time <= end)
        {
            events.Dequeue();
            Now = key.Time;
            EventCount++;
            next.Element.Timer(next.Entity);
            while (moves.TryDequeue(out var move))
            {
                if (StopRequested) throw new OperationCanceledException("Run stopped.");
                move.Target.Enter(move.Entity);
            }
            if (StopRequested) throw new OperationCanceledException("Run stopped.");
        }
        Now = end;
        long inside = Elements.Values.Sum(e => e.Inside);
        if (Created != Disposed + inside) throw new InvalidOperationException($"Entities lost: {Created} in, {Disposed} out, {inside} inside.");
    }

    /// Every result at full precision, to compare runs.
    public string Fingerprint() => $"{Created}|{Disposed}|{EventCount}|{SecondsInSystem.Sum:R}|"
        + string.Join("|", Elements.Values.Select(e => $"{e.Name},{e.Entered},{e.Inside},{e.SecondsInside.Sum:R}"));
}

public abstract class Element
{
    private readonly Dictionary<string, Element> next = [];
    internal readonly Simulation Sim;
    public readonly string Name;
    public readonly Tally SecondsInside = new();
    /// User code. OnExit may return the name of the port to leave by, or null to keep the element's own choice.
    public Action<Entity>? OnEnter;
    public Func<Entity, string?>? OnExit;
    public long Entered { get; private set; }
    protected long Left { get; private set; }
    /// Entities held now. Elements with their own storage count what is really there.
    public virtual long Inside => Entered - Left;

    protected Element(Simulation sim, string name)
    {
        (Sim, Name) = (sim, name);
        sim.Elements.Add(name, this); // a second element with the same name is refused
    }

    public virtual IReadOnlyCollection<string> Ports => ["Out"];

    /// User code in OnExit may use extra ports of its own, so set OnExit before connecting them.
    public void Connect(string port, Element target)
    {
        if (!Ports.Contains(port) && OnExit == null) throw new ArgumentException($"{Name} has no port '{port}'.");
        next.Add(port, target);
    }
    public bool IsConnected(string port) => next.ContainsKey(port);

    internal virtual void Start() { }
    internal virtual void Timer(Entity? entity) => throw new InvalidOperationException($"{Name} has no timed events.");
    protected abstract void Arrive(Entity entity);

    internal void Enter(Entity entity)
    {
        Entered++;
        entity.EnteredAt = Sim.Now;
        OnEnter?.Invoke(entity);
        Arrive(entity);
    }

    internal void Send(Entity entity, string port)
    {
        // Catches custom elements that send an entity twice, or one that has already left.
        if (entity.At != this) throw new InvalidOperationException($"Entity {entity.Id} is not in {Name}.");
        entity.At = null; // so that code in OnExit cannot send it again
        if (OnExit != null) port = OnExit(entity) ?? port;
        if (!next.TryGetValue(port, out var target)) throw new ArgumentException($"{Name} has no connected port '{port}'.");
        Left++;
        if (Sim.Measuring) SecondsInside.Add((Sim.Now - entity.EnteredAt) / 1e6);
        entity.At = target;
        Sim.Move(target, entity);
    }
}

public sealed class Create(Simulation sim, string name, Dist interval) : Element(sim, name)
{
    private readonly RandomStream rng = sim.Stream(name);
    public override long Inside => 0;
    internal override void Start() => Sim.Schedule(rng.SampleMicroseconds(interval), this, null);
    protected override void Arrive(Entity entity) => throw new InvalidOperationException("Entities cannot enter a Create element.");
    internal override void Timer(Entity? _)
    {
        var entity = new Entity { Id = ++Sim.Created, At = this, CreatedAt = Sim.Now, EnteredAt = Sim.Now };
        Start();
        Send(entity, "Out");
    }
}

/// Units of capacity that one or more Process elements share, with one first-come, first-served queue.
public sealed class Resource(int capacity)
{
    private readonly Queue<(Process Process, Entity Entity)> waiting = new();
    private int busy;
    internal int Waiting(Process process) => waiting.Count(w => w.Process == process);

    internal void Request(Process process, Entity entity)
    {
        if (busy < capacity) { busy++; process.Begin(entity); }
        else waiting.Enqueue((process, entity));
    }
    internal void Release()
    {
        if (waiting.TryDequeue(out var w)) w.Process.Begin(w.Entity);
        else busy--;
    }
}

public sealed class Process(Simulation sim, string name, Resource resource, Dist time) : Element(sim, name)
{
    private readonly RandomStream rng = sim.Stream(name);
    private long inService;
    public readonly Tally WaitSeconds = new();
    public override long Inside => inService + resource.Waiting(this);
    protected override void Arrive(Entity entity) => resource.Request(this, entity);
    internal void Begin(Entity entity)
    {
        inService++;
        if (Sim.Measuring) WaitSeconds.Add((Sim.Now - entity.EnteredAt) / 1e6);
        Sim.Schedule(rng.SampleMicroseconds(time), this, entity);
    }
    internal override void Timer(Entity? entity)
    {
        inService--;
        resource.Release();
        Send(entity!, "Out");
    }
}

/// Sends an entity to "True" with the given chance, otherwise to "False".
public sealed class Decide(Simulation sim, string name, double chanceTrue) : Element(sim, name)
{
    private readonly RandomStream rng = sim.Stream(name);
    public override IReadOnlyCollection<string> Ports => ["True", "False"];
    protected override void Arrive(Entity entity) => Send(entity, rng.NextUnit() < chanceTrue ? "True" : "False");
}

public sealed class Dispose(Simulation sim, string name) : Element(sim, name)
{
    public override IReadOnlyCollection<string> Ports => [];
    public override long Inside => 0;
    protected override void Arrive(Entity entity)
    {
        entity.At = null;
        Sim.Disposed++;
        if (Sim.Measuring) Sim.SecondsInSystem.Add((Sim.Now - entity.CreatedAt) / 1e6);
    }
}
