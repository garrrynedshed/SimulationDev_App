// Runs every R5 blocking and conveyor check. Exit code 0 = all passed, 1 = at least one failed.
// Optional argument: the random seed (default 1).
using System.Diagnostics;
using Flow;
using Buffer = Flow.Buffer;
using Process = Flow.Process;

const int Replications = 30;
const double T95 = 2.045, T99 = 2.756; // Student t, two-sided 95% and 99%, 29 degrees of freedom
const double Cut = 0.9;                // what-if: cycle time cut by 10%
int seed = args.Length > 0 ? int.Parse(args[0]) : 1;
int failures = 0;
var total = Stopwatch.StartNew();
Console.WriteLine($"Seed {seed}, {Replications} replications per random case. [a, b] is a 95% confidence interval.");
Console.WriteLine("Random checks pass only if the whole interval is within tolerance of the expected value.");
Console.WriteLine("Every run also fails if parts in do not equal parts out plus parts inside, for the model or any element.");

// ---------------------------------------------------------------- 1
Title("1. R1 line A from general elements: breakdowns, changeovers, buffers of 200, hand-calculated");
StationData[] lineA = [
    new("S1", Dist.Const(45), 3600, Dist.Exp(180), 50, Dist.Const(100)),
    new("S2", Dist.Const(52), 7200, Dist.Exp(144), 100, Dist.Const(100)),   // longest cycle time
    new("S3", Dist.Const(48), 2400, Dist.Exp(360), 40, Dist.Const(320)),    // true bottleneck
    new("S4", Dist.Const(50), 5400, Dist.Exp(270), 100, Dist.Const(100)),
    new("S5", Dist.Const(46), 3600, Dist.Exp(180), 50, Dist.Const(100))];
{
    double PerHour(StationData[] line) => 3600 / line.Max(s => s.Cycle.MeanSeconds * (1 + s.Repair.MeanSeconds / s.MeanOperatingSecondsToFailure)
                                                               + s.Changeover.MeanSeconds / s.ChangeoverEveryParts);
    CheckLine(lineA, 200, 200, 2000, PerHour(lineA), [.. Enumerable.Range(0, 5).Select(i => PerHour(Faster(lineA, i)))]);
}

Title("2. R1 line B from general elements: small buffers (2), solved exactly as a Markov chain by the R1 prototype");
StationData[] lineB = [
    new("S1", Dist.Exp(10), 200, Dist.Exp(20)),
    new("S2", Dist.Exp(12), 300, Dist.Exp(15), 3, Dist.Exp(3)),
    new("S3", Dist.Exp(11), 150, Dist.Exp(30), 4, Dist.Exp(14)),
    new("S4", Dist.Exp(12.5), 400, Dist.Exp(20)),                           // longest cycle time
    new("S5", Dist.Exp(10), 200, Dist.Exp(20))];
{
    var exact = new double[6];
    Parallel.For(0, 6, i => exact[i] = R1.MarkovLine.Solve(ToR1(i == 0 ? lineB : Faster(lineB, i - 1), 2)).PerHour);
    CheckLine(lineB, 2, 20, 500, exact[0], exact[1..]);
}

// ---------------------------------------------------------------- 3
Title("3. Part held before a Decide whose exits have different free space (hand-calculated seconds)");
{
    // Cut takes 10 s. Assign marks odd parts for Slow (100 s, 1 buffer place); even parts go to Fast (5 s, 5 places).
    // Part 1 starts on Slow at 10, part 3 fills the buffer at 30. Part 5 is ready at 50 but waits in Cut until 110,
    // although Fast has 5 free places. Part 7 is ready at 130 and waits until 210.
    var sim = new Simulation(seed, 0);
    var left = new List<double>();
    var counted = new List<double>();
    var cut = Create.AlwaysAvailable(sim, "Parts in").To(new Station(sim, "Cut", 10));
    cut.OnLeave = (_, t) => left.Add(t);
    var decide = cut.To(new Assign(sim, "Mark", p => p["slow"] = p.Id % 2)).To(new Decide(sim, "Slow?", p => p["slow"] == 1));
    var done = new Dispose(sim, "Done");
    decide.To(new Record(sim, "Count slow", (_, t) => counted.Add(t)), "True").To(new Buffer(sim, "Slow buffer", 1)).To(new Station(sim, "Slow", 100)).To(done);
    decide.To(new Buffer(sim, "Fast buffer", 5), "False").To(new Station(sim, "Fast", 5)).To(done);
    sim.Run(0, 225);
    CheckTimes("Parts leave Cut", [10, 20, 30, 40, 110, 120, 210, 220], left);
    CheckTimes("Record counts them when they really pass", [10, 30, 110, 210], counted);
}
{
    // A 50% Decide must stay at 50% even though one exit is usually full.
    var shares = Replicate(r =>
    {
        var sim = new Simulation(seed, r);
        var decide = Create.AlwaysAvailable(sim, "Parts in").To(new Station(sim, "Cut", 10)).To(Decide.ByChance(sim, "Half", 0.5));
        Record slow = new(sim, "Slow parts"), fast = new(sim, "Fast parts");
        var done = new Dispose(sim, "Done");
        decide.To(slow, "True").To(new Station(sim, "Slow", 100)).To(done);
        decide.To(fast, "False").To(new Station(sim, "Fast", 5)).To(done);
        sim.Run(0, 2e6);
        return (double)slow.Count / (slow.Count + fast.Count);
    });
    CheckInterval("Share sent to the exit that is usually full", 0.5, shares, 0.01);
}

// ---------------------------------------------------------------- 4
Title("4. Arena-style unlimited queue next to blocking");
{
    // Parts every 10 s, Process 10 s with one worker, then Assign, then a 30 s station without a buffer. The finished part
    // keeps the worker until the station is free: parts leave at 20, 50, 80. At 95 s, 9 have arrived: 3 left, 1 with the worker.
    var sim = new Simulation(seed, 0);
    var left = new List<double>();
    var process = Create.Every(sim, "Arrivals", Dist.Const(10)).To(new Process(sim, "Process", new Resource(1), Dist.Const(10)));
    process.OnLeave = (_, t) => left.Add(t);
    process.To(new Assign(sim, "Assign", p => p["x"] = 1)).To(new Station(sim, "Station", 30)).To(new Dispose(sim, "Done"));
    sim.Run(0, 95);
    CheckTimes("Parts leave the Process", [20, 50, 80], left);
    CheckExact("Parts in its unlimited queue at 95 s", 5, process.Queued);

    CheckInterval("M/M/1 average wait (s), as in R1 and R6", 320, Replicate(r => MM1(r, 1e6, 36e6).Wait), 0.02 * 320);
}

// ---------------------------------------------------------------- 5
Title("5. Conveyors: 6 m at 0.2 m/s (30 s), holds 3 (10 s each), into a 35 s station (hand-calculated seconds)");
double[] offeredAt = [10, 25, 50, 57, 70];
Console.WriteLine("  Parts offered at " + string.Join(", ", offeredAt));
{
    // Parts 1 and 2 reach the end at 40 and 55. The station takes part 1 at 40 and is busy until 75, 110, 145, 180.
    // Close up: part 4 enters 10 s after part 3. Part 5 finds 3 parts and waits for 75. Part 3 closes up behind part 2
    // and reaches the end 10 s after it leaves (85); parts 4 and 5 likewise (120, 155).
    CheckConveyor("parts close up", true, [10, 25, 50, 60, 75], [40, 55, 85, 120, 155]);
    // Belt stops 55-75, 100-110 and 120-145. Part 3 has moved 5 s at 55, so it reaches the end at 100. Part 4 enters
    // when part 3 has moved 10 s (80), part 5 when part 4 has (90).
    CheckConveyor("belt stops", false, [10, 25, 50, 80, 90], [40, 55, 100, 120, 155]);
    void CheckConveyor(string kind, bool closeUp, double[] enter, double[] end)
    {
        var r = RunConveyor(offeredAt, [35, 35, 35, 35, 35], 6, 0.2, 3, closeUp);
        CheckTimes($"{kind}: enter", enter, r.Enter);
        CheckTimes($"{kind}: reach the end", end, r.End);
        CheckTimes($"{kind}: leave", [40, 75, 110, 145, 180], r.Leave);
    }
}
foreach (bool closeUp in new[] { true, false })
{
    string kind = closeUp ? "parts close up" : "belt stops";
    // Parts every 16 s; the exit blocks for good when part 2 arrives at 62. Closing up, the belt fills to 3.
    // Stopping, it keeps the 2 parts already on it.
    var sim = new Simulation(seed, 0);
    var belt = Create.Every(sim, "Parts in", Dist.Const(16)).To(new Conveyor(sim, "Conveyor", 6, 0.2, 3, closeUp));
    belt.To(new Station(sim, "Station", 1e6)).To(new Dispose(sim, "Done"));
    sim.Run(0, 500);
    CheckExact($"{kind}: parts held behind a blocked exit", closeUp ? 3 : 2, belt.Inside);

    // Never blocked and always fed: first part out at 30 s, then one every 10 s.
    sim = new Simulation(seed, 0);
    var done = new Dispose(sim, "Done");
    Create.AlwaysAvailable(sim, "Parts in").To(new Conveyor(sim, "Conveyor", 6, 0.2, 3, closeUp)).To(done);
    sim.Run(0, 3600);
    CheckExact($"{kind}: parts out in one hour, always fed", (3600 - 30) / 10 + 1, done.Entered);

    // 2000 random conveyors against a separate program that moves every part one second at a time.
    var rng = new Random(seed);
    int different = 0;
    for (int k = 0; k < 2000; k++)
    {
        int holds = rng.Next(1, 8), space = rng.Next(1, 12), t = 0, gap = rng.Next(1, 40), slow = rng.Next(1, 60);
        int[] ready = [.. Enumerable.Range(0, 60).Select(_ => t += rng.Next(1, gap + 1))], station = [.. ready.Select(_ => rng.Next(1, slow + 1))];
        var e = ConveyorStepper.Run(ready, station, holds * space, space, holds, closeUp);
        var a = RunConveyor([.. ready.Select(x => (double)x)], [.. station.Select(x => (double)x)], holds * space, 1, holds, closeUp);
        bool same = Same(e.End, a.End) && Same(e.Leave, a.Leave);
        // If a belt stops in the same microsecond as a part is offered, either may come first. The part ends up in
        // the same place on the belt, so only its entry time is not compared.
        if (closeUp) same &= Same(e.Enter, a.Enter);
        if (!same) different++;
    }
    CheckExact($"{kind}: random cases that differ from the stepper, of 2000", 0, different);
    bool Same(int[] x, List<double> y) => x.Select(v => (double)v).SequenceEqual(y);
}

// ---------------------------------------------------------------- 6
Title("6. Forklifts: loaded 1 m/s, empty 2 m/s");
{
    // Places along a line: A 0 m, B 60, C 100, D 130. One truck, starting at A. Parts ready at A 10, C 20, A 30.
    // A-B 10 to 70; empty B-C to 90, C-D to 120; empty D-A to 185, A-B to 245.
    var sim = new Simulation(seed, 0);
    var at = new Dictionary<string, double> { ["A"] = 0, ["B"] = 60, ["C"] = 100, ["D"] = 130 };
    var fleet = new Forklifts(1, "A", 1, 2, (x, y) => Math.Abs(at[x] - at[y]));
    var done = new Dispose(sim, "Done");
    var delivered = new List<double>();
    done.OnEnter = (_, t) => delivered.Add(t);
    Create.At(sim, "Parts at A", 10, 30).To(new Route(sim, "A to B", fleet, "A", "B", 10)).To(done);
    Create.At(sim, "Parts at C", 20).To(new Route(sim, "C to D", fleet, "C", "D", 10)).To(done);
    sim.Run(0, 300);
    CheckTimes("One truck, two routes: delivered", [70, 120, 245], delivered);

    // Random arrivals every 50 s, two trucks, 60 m route: every job is 30 s empty + 60 s loaded, so this is an M/D/2 queue.
    double expected = MDcWait(1 / 50.0, 90, 2) + 90;
    var times = Replicate(r =>
    {
        var s = new Simulation(seed, r);
        var trucks = new Forklifts(2, "B", 1, 2, (x, y) => x == y ? 0 : 60);
        Create.Every(s, "Arrivals", Dist.Exp(50)).To(new Route(s, "A to B", trucks, "A", "B", int.MaxValue)).To(new Dispose(s, "Done"));
        s.Run(1e6, 30e6);
        return s.SecondsInSystem.Mean;
    });
    CheckInterval("Two trucks, random arrivals: time to delivery (s)", expected, times, 0.02 * expected);
}

// ---------------------------------------------------------------- 7
Title("7. Models that can never continue are reported");
{
    // Rework goes back into a full buffer. Arrivals at 1, 2, 3...: the station is ready at 11 and the buffer, full since 2, waits for it.
    Expect<DeadlockException>("Rework into its own full buffer (arrivals go on)", "at 11 s", sim =>
    {
        var station = Create.Every(sim, "Arrivals", Dist.Const(1)).To(new Buffer(sim, "Buffer", 1)).To(new Station(sim, "Station", 10));
        var decide = station.To(new Decide(sim, "OK?", _ => false));
        decide.To(new Dispose(sim, "Done"), "True");
        decide.To(sim.Nodes["Buffer"], "False");
    });
    // One truck brings parts to X and must also take them away. Deliveries at 61 and 151. Part 1 waits at the pickup, so
    // part 2 is stuck on X from 161. The truck returns with part 3 at 241 and cannot unload.
    Expect<DeadlockException>("Only truck loaded, destination needs that truck", "at 241 s", sim =>
    {
        var fleet = new Forklifts(1, "A", 1, 2, (x, y) => x == y ? 0 : 60);
        Create.At(sim, "Arrivals", 1, 1, 1, 1).To(new Route(sim, "To X", fleet, "A", "X", 10)).To(new Station(sim, "X", 10))
            .To(new Route(sim, "From X", fleet, "X", "A", 1)).To(new Dispose(sim, "Done"));
    });
    // Arrivals every 15 s. At 75 the belt holds 3, its first part waits for the station, and the station waits to put a part back.
    Expect<DeadlockException>("Full ring with a conveyor (arrivals go on)", "at 75 s", sim =>
    {
        var belt = Create.Every(sim, "Arrivals", Dist.Const(15)).To(new Conveyor(sim, "Conveyor", 6, 0.2, 3, true));
        belt.To(new Station(sim, "Station", 5)).To(belt);
    });
    Expect<EndlessLoopException>("Decide that leads back to itself", "never stop", sim =>
    {
        var decide = Create.Every(sim, "Arrivals", Dist.Const(1)).To(new Decide(sim, "Decide", _ => true));
        decide.To(decide, "True");
        decide.To(new Dispose(sim, "Done"), "False");
    });
    Expect<EndlessLoopException>("Two queues that feed each other", "without time passing", sim =>
    {
        var first = Create.Every(sim, "Arrivals", Dist.Const(1)).To(new Buffer(sim, "Queue 1", int.MaxValue));
        first.To(new Buffer(sim, "Queue 2", int.MaxValue)).To(first);
    });
}

// ---------------------------------------------------------------- 8
Title("8. Same seed, same result, with every element in one model");
{
    string Everything(int s)
    {
        var sim = new Simulation(s, 0);
        var fleet = new Forklifts(2, "B", 1, 2, (x, y) => x == y ? 0 : 60);
        var press = Create.Every(sim, "Arrivals", Dist.Exp(80)).To(new Process(sim, "Prepare", new Resource(2), Dist.Exp(100)))
            .To(new Conveyor(sim, "Belt 1", 6, 0.2, 6, true)).To(new Station(sim, new("Press", Dist.Exp(50), 3600, Dist.Exp(300), 50, Dist.Const(200))));
        var decide = press.To(new Assign(sim, "Assign", p => p["x"] = p.Id)).To(Decide.ByChance(sim, "OK?", 0.9));
        decide.To(new Conveyor(sim, "Belt 2", 6, 0.2, 6, false), "True").To(new Route(sim, "Route", fleet, "A", "B", 2))
            .To(new Buffer(sim, "Buffer", 2)).To(new Station(sim, new("Pack", Dist.Exp(60)))).To(new Record(sim, "Packed")).To(new Dispose(sim, "Done"));
        decide.To(new Dispose(sim, "Scrap"), "False");
        sim.Run(0, 1e7);
        Console.WriteLine($"    Seed {s}: in {sim.Created} = out {sim.Disposed} + inside {sim.Inside}");
        return sim.Fingerprint();
    }
    string a = Everything(seed), b = Everything(seed), c = Everything(seed + 1);
    CheckExact("Same seed, all results identical (1 = yes)", 1, a == b ? 1 : 0);
    CheckExact("Different seed, results differ (1 = yes)", 1, a != c ? 1 : 0);
}

// ---------------------------------------------------------------- 9
Title("9. Seconds per million events, one processor, middle of 5 runs");
{
    void Row(string what, Func<long> run)
    {
        run();
        var s = Enumerable.Range(0, 5).Select(_ => { var w = Stopwatch.StartNew(); long events = run(); return w.Elapsed.TotalSeconds / events * 1e6; }).Order().ToArray();
        Console.WriteLine($"  {what,-52}{s[2]:F3} s   ({s[0]:F3} to {s[4]:F3})");
    }
    Row("M/M/1, R6 engine (no blocking)", () =>
    {
        var sim = new Sim.Simulation(seed, 0);
        var server = new Sim.Process(sim, "Server", new Sim.Resource(1), Sim.Dist.Exp(80));
        new Sim.Create(sim, "Arrivals", Sim.Dist.Exp(100)).Connect("Out", server);
        server.Connect("Out", new Sim.Dispose(sim, "Done"));
        sim.Run(0, 2e8);
        return sim.EventCount;
    });
    Row("M/M/1, this engine", () => MM1(0, 0, 2e8).Events);
    Row("Line B, this engine (heavy blocking)", () => RunLine(lineB, 2, 0, 0, 10000).Sim.EventCount);
}

Console.WriteLine($"\n{(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED")} in {total.Elapsed.TotalSeconds:F0} s");
return failures == 0 ? 0 : 1;

// ================================================================ models
(Simulation Sim, Station[] Stations, double PerHour) RunLine(StationData[] line, int buffer, int replication, double warmupHours, double hours)
{
    var sim = new Simulation(seed, replication);
    Element last = Create.AlwaysAvailable(sim, "Parts in");
    var stations = new Station[line.Length];
    for (int i = 0; i < line.Length; i++)
    {
        if (i > 0) last = last.To(new Buffer(sim, $"Buffer {i}", buffer));
        last = stations[i] = last.To(new Station(sim, line[i]));
    }
    var done = last.To(new Dispose(sim, "Done"));
    sim.Run(warmupHours * 3600, hours * 3600);
    return (sim, stations, done.Counted / hours);
}

(double Wait, long Events) MM1(int replication, double warmup, double measured)
{
    var sim = new Simulation(seed, replication);
    var server = Create.Every(sim, "Arrivals", Dist.Exp(100)).To(new Process(sim, "Server", new Resource(1), Dist.Exp(80)));
    server.To(new Dispose(sim, "Done"));
    sim.Run(warmup, measured);
    return (server.WaitSeconds.Mean, sim.EventCount);
}

(List<double> Enter, List<double> End, List<double> Leave) RunConveyor(double[] ready, double[] stationSeconds, double metres, double speed, int holds, bool closeUp)
{
    List<double> enter = [], end = [], leave = [];
    var sim = new Simulation(seed, 0);
    var belt = Create.At(sim, "Parts in", ready).To(new Conveyor(sim, "Conveyor", metres, speed, holds, closeUp));
    belt.OnEnter = (_, t) => enter.Add(t);
    belt.OnReachEnd = (_, t) => end.Add(t);
    belt.OnLeave = (_, t) => leave.Add(t);
    belt.To(new Station(sim, new("Station", default)) { CycleFor = p => stationSeconds[p.Id - 1] }).To(new Dispose(sim, "Done"));
    sim.Run(0, 1e6);
    return (enter, end, leave);
}

// Exact mean wait with random arrivals, constant service and c servers: every service period, up to c leave and a Poisson number arrive.
double MDcWait(double perSecond, double serviceSeconds, int c)
{
    const int Max = 400;
    double mean = perSecond * serviceSeconds;
    var arrivals = new double[Max];
    arrivals[0] = Math.Exp(-mean);
    for (int k = 1; k < Max; k++) arrivals[k] = arrivals[k - 1] * mean / k;
    var p = new double[Max];
    p[0] = 1;
    for (double change = 1; change > 1e-13;)
    {
        var q = new double[Max];
        for (int n = 0; n < Max; n++)
            for (int k = 0; k + Math.Max(n - c, 0) < Max; k++) q[k + Math.Max(n - c, 0)] += p[n] * arrivals[k];
        change = q.Zip(p, (x, y) => Math.Abs(x - y)).Sum();
        p = q;
    }
    return p.Select((x, n) => x * Math.Max(n - c, 0)).Sum() / perSecond;
}

StationData[] Faster(StationData[] line, int i) => [.. line.Select((s, k) => k == i ? s with { Cycle = s.Cycle.Scale(Cut) } : s)];
R1.Line ToR1(StationData[] line, int buffer)
{
    R1.Dist D(Dist d) => new(d.MeanSeconds, d.IsExponential);
    return new([.. line.Select(s => new R1.Station(s.Name, D(s.Cycle), s.MeanOperatingSecondsToFailure, D(s.Repair), s.ChangeoverEveryParts, D(s.Changeover)))],
        [.. Enumerable.Repeat(buffer, line.Length - 1)]);
}

// ================================================================ checks
T[] Replicate<T>(Func<int, T> run)
{
    var results = new T[Replications];
    Parallel.For(0, Replications, r => results[r] = run(r));
    return results;
}

void CheckLine(StationData[] line, int buffer, double warmupHours, double hours, double expected, double[] expectedImproved)
{
    int n = line.Length;
    (double PerHour, double[] Active)[] Runs(StationData[] l) => Replicate(r =>
    {
        var x = RunLine(l, buffer, r, warmupHours, hours);
        return (x.PerHour, x.Stations.Select(s => s.ActiveShare).ToArray());
    });
    var runs = Runs(line);
    CheckInterval("Throughput (parts/h)", expected, [.. runs.Select(r => r.PerHour)], 0.02 * expected);

    // Same rule as R1: the station whose 10% faster cycle raises output most, if it beats every other at 99% confidence.
    var expectedGain = expectedImproved.Select(x => 100 * (x / expected - 1)).ToArray();
    var gain = Enumerable.Range(0, n).Select(i => Runs(Faster(line, i)).Select((r, k) => 100 * (r.PerHour / runs[k].PerHour - 1)).ToArray()).ToArray();
    Console.WriteLine("    Gain from a 10% faster cycle, expected / simulated (%): "
        + string.Join(", ", line.Select((s, i) => $"{s.Name} {expectedGain[i]:F2} / {gain[i].Average():F2}")));
    int best = Enumerable.Range(0, n).MaxBy(i => gain[i].Average()), trueBest = Enumerable.Range(0, n).MaxBy(i => expectedGain[i]);
    bool clear = Enumerable.Range(0, n).Where(i => i != best).All(i =>
    {
        var (mean, half) = Interval([.. gain[best].Zip(gain[i], (x, y) => x - y)], T99);
        return mean - half > 0;
    });
    CheckExact("Bottleneck station (what-if, 0 = not clear)", trueBest + 1, clear ? best + 1 : 0);
    CheckExact("Bottleneck station (active share)", trueBest + 1, Enumerable.Range(0, n).MaxBy(i => runs.Average(r => r.Active[i])) + 1);
    CheckInterval("Output gain, bottleneck 10% faster (%)", expectedGain[trueBest], gain[trueBest], 0.5);
}

void Expect<T>(string what, string text, Action<Simulation> build) where T : Exception
{
    var sim = new Simulation(seed, 0);
    string message = "no problem reported";
    bool pass = false;
    try { build(sim); sim.Run(0, 1e5); }
    catch (Exception e) { message = e.Message; pass = e is T && message.Contains(text); }
    Print(what, $"{typeof(T).Name.Replace("Exception", "")}, '{text}'", message, pass);
}

(double Mean, double Half) Interval(double[] x, double t)
{
    double mean = x.Average();
    return (mean, t * Math.Sqrt(x.Sum(v => (v - mean) * (v - mean)) / (x.Length - 1) / x.Length));
}
void CheckInterval(string what, double expected, double[] samples, double tolerance)
{
    var (mean, half) = Interval(samples, T95);
    Print(what, $"{expected:G5}", $"{mean:G5} [{mean - half:G5}, {mean + half:G5}]", Math.Abs(mean - expected) + half <= tolerance);
}
void CheckTimes(string what, double[] expected, List<double> actual) =>
    Print(what, string.Join(", ", expected), string.Join(", ", actual), expected.SequenceEqual(actual));
void CheckExact(string what, double expected, double actual) => Print(what, $"{expected}", $"{actual}", expected == actual);
void Print(string what, string expected, string actual, bool pass)
{
    if (!pass) failures++;
    Console.WriteLine($"  {(pass ? "PASS" : "FAIL")}  {what}: expected {expected}; actual {actual}");
}
void Title(string text) => Console.WriteLine($"\n{text}");
