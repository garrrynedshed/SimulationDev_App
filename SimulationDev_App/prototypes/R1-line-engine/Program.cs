// Runs every R1 feasibility check. Exit code 0 = all passed, 1 = at least one failed.
// Optional argument: the random seed (default 1).
using System.Diagnostics;
using R1;

const int Replications = 30;
const double T95 = 2.045, T99 = 2.756; // Student t, two-sided 95% and 99%, 29 degrees of freedom
const double Cut = 0.9;                // what-if: cycle time cut by 10%
int seed = args.Length > 0 ? int.Parse(args[0]) : 1;
int failures = 0, runsDone = 0, unbalanced = 0;
string example = "";
var clock = Stopwatch.StartNew();
Console.WriteLine($"Seed {seed}, {Replications} replications per random case. [a, b] is a 95% confidence interval.");
Console.WriteLine("Random checks pass only if the whole interval is within tolerance of the expected value.");

// ---------------------------------------------------------------- 1
Title("1. M/M/1 queue: arrivals every 100 s, service 80 s on average");
{
    // Wq = rho / (mu - lambda) = 0.8 / (1/80 - 1/100) = 320 s. Station 1 acts as the arrival process.
    var queue = new Line([new("Arrivals", Dist.Exp(100)), new("Server", Dist.Exp(80))], [int.MaxValue]);
    var waits = Replicate(queue, 100, 10000).Select(r => r.MeanWaitSeconds[1]).ToArray();
    CheckInterval("Average queue wait (s)", 320, waits, 0.02 * 320);
}

// ---------------------------------------------------------------- 2
Title("2. Deterministic line: 40, 55, 60, 45, 50 s, buffers of 2");
{
    var line = new Line([.. new double[] { 40, 55, 60, 45, 50 }.Select((c, i) => new Station($"S{i + 1}", Dist.Const(c)))], [2, 2, 2, 2]);
    var r = Simulation.Run(line, seed, 0, 10, 100);
    CheckExact("Throughput (parts/h)", 60, r.ThroughputPerHour);
    // First part leaves after 40+55+60+45+50 = 250 s, then one every 60 s.
    CheckExact("Parts out after 110 h", (110 * 3600 - 250) / 60 + 1, r.PartsOut);
    CheckExact("Bottleneck station (active share)", 3, MostActive([r]) + 1);
}

// ---------------------------------------------------------------- 3
Title("3. Five-station line with breakdowns and changeovers, hand-calculated (buffers of 200)");
var big = new Line([
    new("S1", Dist.Const(45), 3600, Dist.Exp(180), 50, Dist.Const(100)),
    new("S2", Dist.Const(52), 7200, Dist.Exp(144), 100, Dist.Const(100)),   // longest cycle time
    new("S3", Dist.Const(48), 2400, Dist.Exp(360), 40, Dist.Const(320)),    // true bottleneck
    new("S4", Dist.Const(50), 5400, Dist.Exp(270), 100, Dist.Const(100)),
    new("S5", Dist.Const(46), 3600, Dist.Exp(180), 50, Dist.Const(100))], [200, 200, 200, 200]);
{
    // Large buffers decouple the stations, so the line runs at the rate of its slowest station:
    // seconds per part = cycle x (1 + repair / time to failure) + changeover / parts between changeovers
    double SecondsPerPart(Station s) => s.Cycle.MeanSeconds * (1 + s.Repair.MeanSeconds / s.MeanOperatingSecondsToFailure)
                                        + s.Changeover.MeanSeconds / s.ChangeoverEveryParts;
    double Formula(Line l) => 3600 / l.Stations.Max(SecondsPerPart);
    Console.WriteLine("  Calculated seconds per part: " + string.Join(", ", big.Stations.Select(s => $"{s.Name} {SecondsPerPart(s):F2}")));
    CheckLine(big, 200, 2000, Formula(big), [.. Enumerable.Range(0, 5).Select(i => Formula(big.WithCycleScaled(i, Cut)))]);
}

// ---------------------------------------------------------------- 4
Title("4. Five-station line with breakdowns and changeovers, small buffers (2), solved exactly as a Markov chain");
{
    // Check the solver itself first: three equal exponential stations without buffers run at 22/39 (Hunt, 1956).
    var hunt = new Line([.. Enumerable.Range(1, 3).Select(i => new Station($"S{i}", Dist.Exp(3600)))], [0, 0]);
    Check("Solver against published 22/39", 22.0 / 39, MarkovLine.Solve(hunt).PerHour, 1e-6);

    var small = new Line([
        new("S1", Dist.Exp(10), 200, Dist.Exp(20)),
        new("S2", Dist.Exp(12), 300, Dist.Exp(15), 3, Dist.Exp(3)),
        new("S3", Dist.Exp(11), 150, Dist.Exp(30), 4, Dist.Exp(14)),
        new("S4", Dist.Exp(12.5), 400, Dist.Exp(20)),                        // longest cycle time
        new("S5", Dist.Exp(10), 200, Dist.Exp(20))], [2, 2, 2, 2]);
    var exact = new MarkovLine.Solution[6];
    Parallel.For(0, 6, i => exact[i] = MarkovLine.Solve(i == 0 ? small : small.WithCycleScaled(i - 1, Cut)));
    Console.WriteLine($"  Solver: {exact[0].States} states, {exact.Max(e => e.Sweeps)} sweeps, worst flow mismatch between stations {exact.Max(e => e.FlowMismatch):E1}");
    Check("Solver flow mismatch", 0, exact.Max(e => e.FlowMismatch), 1e-5);
    CheckLine(small, 20, 500, exact[0].PerHour, [.. exact.Skip(1).Select(e => e.PerHour)]);
}

// ---------------------------------------------------------------- 5
Title("5. Conservation and repeatability");
{
    CheckExact($"Runs losing parts, order or time, of {runsDone} ({example})", 0, unbalanced);
    string Fingerprint(Result r) => System.Text.Json.JsonSerializer.Serialize(r);
    string a = Fingerprint(Simulation.Run(big, seed, 0, 200, 2000)), b = Fingerprint(Simulation.Run(big, seed, 0, 200, 2000));
    CheckExact("Same seed, all results identical (1 = yes)", 1, a == b ? 1 : 0);
    CheckExact("Different seed, results differ (1 = yes)", 1, a != Fingerprint(Simulation.Run(big, seed + 1, 0, 200, 2000)) ? 1 : 0);
}

Console.WriteLine($"\n{(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED")} in {clock.Elapsed.TotalSeconds:F1} s");
return failures == 0 ? 0 : 1;

// ================================================================ helpers
void CheckLine(Line line, double warmupHours, double hours, double expected, double[] expectedImproved)
{
    int n = line.Stations.Length;
    var runs = Replicate(line, warmupHours, hours);
    var baseline = runs.Select(r => r.ThroughputPerHour).ToArray();
    CheckInterval("Throughput (parts/h)", expected, baseline, 0.02 * expected);

    // Bottleneck = the station whose 10% faster cycle raises line output most. The same random streams
    // are used with and without the change, so each gain is a like-for-like (paired) comparison.
    var expectedGain = expectedImproved.Select(x => 100 * (x / expected - 1)).ToArray();
    var gain = new double[n][];
    Console.WriteLine("  Station   gain from 10% faster cycle: expected, simulated     active share");
    for (int i = 0; i < n; i++)
    {
        var improved = Replicate(line.WithCycleScaled(i, Cut), warmupHours, hours);
        gain[i] = [.. improved.Select((r, k) => 100 * (r.ThroughputPerHour / baseline[k] - 1))];
        Console.WriteLine($"  {line.Stations[i].Name,-9} {expectedGain[i],33:F2}%, {gain[i].Average(),8:F2}% {runs.Average(r => r.ActiveShare(i)),15:P1}");
    }
    int best = Enumerable.Range(0, n).MaxBy(i => gain[i].Average());
    int trueBest = Enumerable.Range(0, n).MaxBy(i => expectedGain[i]);
    // Name it only if it beats every other station at 99% confidence; otherwise report 0 = "not clear".
    bool clear = Enumerable.Range(0, n).Where(i => i != best).All(i =>
    {
        var (mean, half) = Interval([.. gain[best].Zip(gain[i], (x, y) => x - y)], T99);
        return mean - half > 0;
    });
    CheckExact("Bottleneck station (what-if, 0 = not clear)", trueBest + 1, clear ? best + 1 : 0);
    CheckExact("Bottleneck station (active share)", trueBest + 1, MostActive(runs) + 1);
    CheckInterval("Output gain, bottleneck 10% faster (%)", expectedGain[trueBest], gain[trueBest], 0.5);
}

int MostActive(Result[] runs) => Enumerable.Range(0, runs[0].StateShare.Length).MaxBy(i => runs.Average(r => r.ActiveShare(i)));

Result[] Replicate(Line line, double warmupHours, double hours)
{
    var results = new Result[Replications];
    Parallel.For(0, Replications, k => results[k] = Simulation.Run(line, seed, k, warmupHours, hours));
    int bad = results.Count(r => r.PartsIn != r.PartsOut + r.PartsInside || !r.ExitOrderCorrect
                                 || r.StateShare.Any(x => Math.Abs(x.Sum() - 1) > 1e-9));
    var f = results[0];
    unbalanced += bad;
    runsDone += Replications;
    example = $"last case, run 1: in {f.PartsIn} = out {f.PartsOut} + inside {f.PartsInside}";
    return results;
}

(double Mean, double Half) Interval(double[] x, double t)
{
    double mean = x.Average();
    return (mean, t * Math.Sqrt(x.Sum(v => (v - mean) * (v - mean)) / (x.Length - 1) / x.Length));
}

void CheckInterval(string name, double expected, double[] samples, double tolerance)
{
    var (mean, half) = Interval(samples, T95);
    Report(name, expected, mean, Math.Abs(mean - expected) + half <= tolerance, $"[{mean - half:F3}, {mean + half:F3}] tolerance +/-{tolerance:F3}");
}

void Check(string name, double expected, double actual, double tolerance) =>
    Report(name, expected, actual, Math.Abs(actual - expected) <= tolerance, $"tolerance +/-{tolerance:G2}");

void CheckExact(string name, double expected, double actual) => Report(name, expected, actual, expected == actual, "exact");

void Report(string name, double expected, double actual, bool pass, string note)
{
    if (!pass) failures++;
    Console.WriteLine($"  {(pass ? "PASS" : "FAIL")}  {name}: expected {expected:0.#####}, actual {actual:0.#####}  {note}");
}

void Title(string text) => Console.WriteLine($"\n{text}");
