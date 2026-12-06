// R1 feasibility prototype: serial-line discrete event engine. Not product code.
// All inputs are in SECONDS. The clock is an integer count of MICROSECONDS, so ties are exact.
//
// Rules of the modelled line:
// - Station 1 never lacks material and the last station can always unload.
// - A finished part that finds the next buffer full stays on its station (blocked).
// - Breakdowns use up operating time only: an idle, blocked or changing-over station cannot fail.
//   After repair, the interrupted part continues where it stopped.
// - A changeover happens after every N parts, once the Nth part has left the station.
namespace R1;

public enum State { Idle, Working, Down, Changeover, Blocked }

public readonly record struct Dist(double MeanSeconds, bool IsExponential)
{
    public static Dist Const(double seconds) => new(seconds, false);
    public static Dist Exp(double meanSeconds) => new(meanSeconds, true);
    public Dist Scale(double factor) => this with { MeanSeconds = MeanSeconds * factor };
}

/// <param name="MeanOperatingSecondsToFailure">0 means the station never fails.</param>
/// <param name="ChangeoverEveryParts">0 means no changeovers.</param>
public sealed record Station(string Name, Dist Cycle, double MeanOperatingSecondsToFailure = 0, Dist Repair = default,
    int ChangeoverEveryParts = 0, Dist Changeover = default);

/// <param name="Buffers">Buffers[i] is the number of places between station i and station i+1.</param>
public sealed record Line(Station[] Stations, int[] Buffers)
{
    public Line WithCycleScaled(int station, double factor)
    {
        var copy = (Station[])Stations.Clone();
        copy[station] = copy[station] with { Cycle = copy[station].Cycle.Scale(factor) };
        return this with { Stations = copy };
    }
}

public sealed record Result(long PartsIn, long PartsOut, long PartsInside, bool ExitOrderCorrect,
    double ThroughputPerHour, double[] MeanWaitSeconds, double[][] StateShare)
{
    /// Share of time a station is occupied by its own work or stops, not waiting for a neighbour.
    public double ActiveShare(int i) =>
        StateShare[i][(int)State.Working] + StateShare[i][(int)State.Down] + StateShare[i][(int)State.Changeover];
}

/// xoshiro256** generator (public domain algorithm), one independent stream per source of variation.
public sealed class RandomStream
{
    private ulong a, b, c, d;

    public RandomStream(int seed, int replication, int station, int purpose)
    {
        ulong x = 0;
        foreach (int v in new[] { seed, replication, station, purpose }) { x ^= (uint)v; x = Mix(ref x); }
        a = Mix(ref x); b = Mix(ref x); c = Mix(ref x); d = Mix(ref x);
    }

    private static ulong Mix(ref ulong x)
    {
        ulong z = x += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    private double NextUnit() // in [0, 1)
    {
        ulong r = ulong.RotateLeft(b * 5, 7) * 9, t = b << 17;
        c ^= a; d ^= b; b ^= c; a ^= d; c ^= t; d = ulong.RotateLeft(d, 45);
        return (r >> 11) * (1.0 / (1UL << 53));
    }

    public long SampleMicroseconds(Dist dist) => Simulation.ToMicroseconds(
        dist.IsExponential ? -Math.Log(1 - NextUnit()) * dist.MeanSeconds : dist.MeanSeconds);
}

public sealed class Simulation
{
    private readonly record struct Part(long Id, long QueuedAt);

    private sealed class Live
    {
        public required Station Config;
        public required RandomStream CycleRng, FailureRng, RepairRng, ChangeoverRng;
        public State State = State.Idle;
        public Part? Held;
        public long WorkLeft, OperatingTimeToFailure, WorkStarted, StateSince, Completed, Waits;
        public double WaitSum;
        public readonly long[] TimeIn = new long[5];
    }

    private readonly Live[] st;
    private readonly int[] capacity;
    private readonly Queue<Part>[] buffer;
    // Earliest time first; simultaneous events run in the order they were scheduled.
    // Each station has at most one pending event, so nothing ever needs cancelling.
    private readonly PriorityQueue<int, (long Time, long Sequence)> events = new();
    private long now, sequence, warmup, partsIn, partsOut, countedOut;
    private bool exitOrderCorrect = true;

    private Simulation(Line line, int seed, int replication)
    {
        if (line.Buffers.Length != line.Stations.Length - 1) throw new ArgumentException("Need one buffer between each pair of stations.");
        capacity = line.Buffers;
        buffer = line.Buffers.Select(_ => new Queue<Part>()).ToArray();
        st = line.Stations.Select((s, i) => new Live
        {
            Config = s,
            CycleRng = new(seed, replication, i, 0), FailureRng = new(seed, replication, i, 1),
            RepairRng = new(seed, replication, i, 2), ChangeoverRng = new(seed, replication, i, 3)
        }).ToArray();
        foreach (var s in st) s.OperatingTimeToFailure = DrawTimeToFailure(s);
    }

    public static long ToMicroseconds(double seconds) => (long)Math.Round(seconds * 1e6);

    public static Result Run(Line line, int seed, int replication, double warmupHours, double measuredHours) =>
        new Simulation(line, seed, replication).Execute(ToMicroseconds(warmupHours * 3600), ToMicroseconds(measuredHours * 3600));

    private static long DrawTimeToFailure(Live s) => s.Config.MeanOperatingSecondsToFailure > 0
        ? s.FailureRng.SampleMicroseconds(Dist.Exp(s.Config.MeanOperatingSecondsToFailure)) : long.MaxValue;

    private Result Execute(long warmupTime, long measuredTime)
    {
        warmup = warmupTime;
        long end = warmupTime + measuredTime;
        TakeNext(0);
        while (events.TryPeek(out int i, out var key) && key.Time <= end)
        {
            events.Dequeue();
            now = key.Time;
            Handle(i);
        }
        now = end;
        foreach (var s in st) SetState(s, s.State); // close the books at the end time
        long inside = buffer.Sum(q => (long)q.Count) + st.Count(s => s.Held != null);
        return new Result(partsIn, partsOut, inside, exitOrderCorrect, countedOut / (measuredTime / 3.6e9),
            st.Select(s => s.Waits == 0 ? 0 : s.WaitSum / s.Waits / 1e6).ToArray(),
            st.Select(s => s.TimeIn.Select(t => (double)t / measuredTime).ToArray()).ToArray());
    }

    private void SetState(Live s, State next)
    {
        s.TimeIn[(int)s.State] += Math.Max(0, now - Math.Max(s.StateSince, warmup));
        s.State = next;
        s.StateSince = now;
    }

    private void Schedule(int i, long delay) => events.Enqueue(i, (now + delay, sequence++));

    private void Work(int i)
    {
        var s = st[i];
        SetState(s, State.Working);
        s.WorkStarted = now;
        Schedule(i, Math.Min(s.WorkLeft, s.OperatingTimeToFailure));
    }

    private void Handle(int i)
    {
        var s = st[i];
        switch (s.State)
        {
            case State.Working:
                long worked = now - s.WorkStarted;
                s.WorkLeft -= worked;
                if (s.OperatingTimeToFailure != long.MaxValue) s.OperatingTimeToFailure -= worked;
                if (s.WorkLeft > 0)
                {
                    SetState(s, State.Down);
                    Schedule(i, s.RepairRng.SampleMicroseconds(s.Config.Repair));
                    return;
                }
                s.Completed++;
                if (i == st.Length - 1 || st[i + 1].State == State.Idle || buffer[i].Count < capacity[i]) Unload(i);
                else SetState(s, State.Blocked);
                break;
            case State.Down:
                s.OperatingTimeToFailure = DrawTimeToFailure(s);
                Work(i);
                break;
            case State.Changeover:
                TakeNext(i);
                break;
            default:
                throw new InvalidOperationException($"Event for station {i + 1} in state {s.State}.");
        }
    }

    private void Unload(int i)
    {
        var s = st[i];
        var part = s.Held!.Value with { QueuedAt = now };
        s.Held = null;
        if (i == st.Length - 1)
        {
            exitOrderCorrect &= part.Id == ++partsOut;
            if (now > warmup) countedOut++;
        }
        else if (st[i + 1].State == State.Idle) Load(i + 1, part);
        else buffer[i].Enqueue(part);

        if (s.Config.ChangeoverEveryParts > 0 && s.Completed % s.Config.ChangeoverEveryParts == 0)
        {
            SetState(s, State.Changeover);
            Schedule(i, s.ChangeoverRng.SampleMicroseconds(s.Config.Changeover));
        }
        else TakeNext(i);
    }

    private void TakeNext(int i)
    {
        if (i == 0) { Load(0, new Part(++partsIn, now)); return; }
        if (buffer[i - 1].TryDequeue(out var part)) Load(i, part);
        else SetState(st[i], State.Idle);
        if (st[i - 1].State == State.Blocked) Unload(i - 1); // a place has just become free
    }

    private void Load(int i, Part part)
    {
        var s = st[i];
        if (now > warmup) { s.WaitSum += now - part.QueuedAt; s.Waits++; }
        s.Held = part;
        s.WorkLeft = s.CycleRng.SampleMicroseconds(s.Config.Cycle);
        Work(i);
    }
}
