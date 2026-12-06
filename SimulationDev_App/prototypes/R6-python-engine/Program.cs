// Runs every R6 feasibility check. Exit code 0 = all passed, 1 = at least one failed.
// Optional argument: the random seed (default 1).
// Environment variable SIM_PYTHON_HOME: folder holding python314.dll, if it is not the default below.
using System.Diagnostics;
using System.Globalization;
using Sim;
using OsProcess = System.Diagnostics.Process;
using Process = Sim.Process;

const int Replications = 32, Workers = 8;
const double T95 = 2.040; // Student t, two-sided 95%, 31 degrees of freedom
string code = Path.Combine(AppContext.BaseDirectory, "python");
string home = Environment.GetEnvironmentVariable("SIM_PYTHON_HOME")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Python", "pythoncore-3.14-64");
string station = Path.Combine(code, "inspection_station.py"), hook = Path.Combine(code, "sort_by_weight.py");
int failures = 0;

// ---------------------------------------------------------------- models
// Each builds a model and returns the results to read after the run.
var models = new Dictionary<string, Func<Simulation, PythonSession?, Func<double[]>>>
{
    ["mm1"] = (sim, py) =>
    {
        var server = new Process(sim, "Server", new Resource(1), Dist.Exp(80));
        Source(sim, 100).Connect("Out", server);
        server.Connect("Out", new Dispose(sim, "Done"));
        return () => [server.WaitSeconds.Mean];
    },
    ["mm1-hook"] = (sim, py) =>
    {
        var server = new Process(sim, "Server", new Resource(1), Dist.Exp(80));
        var source = Source(sim, 100);
        source.OnExit = e => { e["weight"] = 55; e["checks"] = 0; return null; };
        source.Connect("Out", server);
        py!.Attach(server, hook);
        server.Connect("Accept", new Dispose(sim, "Accepted"));
        server.Connect("Reject", new Dispose(sim, "Rejected"));
        return () => [server.WaitSeconds.Mean];
    },
    ["mm1-station"] = (sim, py) =>
    {
        var s = Station(sim, py, new() { ["inspection_seconds"] = 80.0, ["time_varies"] = true, ["fail_chance"] = 0.0 });
        Source(sim, 100).Connect("Out", s);
        s.Connect("Pass", new Dispose(sim, "Done"));
        return () => [s.SecondsInside.Mean];
    },
    ["scrap"] = (sim, py) =>
    {
        var s = Station(sim, py, new() { ["inspection_seconds"] = 75.0, ["fail_chance"] = 0.1 });
        Dispose good = new(sim, "Good"), scrap = new(sim, "Scrap");
        Source(sim, 100).Connect("Out", s);
        s.Connect("Pass", good);
        s.Connect("Fail", scrap);
        return () => [s.SecondsInside.Mean, (double)scrap.Entered / (scrap.Entered + good.Entered)];
    },
    ["rework"] = (sim, py) =>
    {
        var machine = new Process(sim, "Machine", new Resource(1), Dist.Exp(56));
        var s = Station(sim, py, new() { ["inspectors"] = 2, ["inspection_seconds"] = 112.0, ["time_varies"] = true, ["fail_chance"] = 0.2 });
        var done = new Dispose(sim, "Done");
        var inspections = new Tally();
        done.OnEnter = e => inspections.Add(e["inspections"]);
        Source(sim, 100).Connect("Out", machine);
        machine.Connect("Out", s);
        s.Connect("Pass", done);
        s.Connect("Fail", machine);
        return () => [sim.SecondsInSystem.Mean, inspections.Mean];
    },
    ["unordered"] = (sim, py) =>
    {
        // Everything random in one model: C# streams, a Python station, and user code with shared random numbers.
        var machine = new Process(sim, "Machine", new Resource(1), Dist.Exp(40));
        var check = new Decide(sim, "Check", 0.9);
        var s = Station(sim, py, new() { ["inspection_seconds"] = 50.0, ["time_varies"] = true, ["fail_chance"] = 0.1 });
        py!.Attach(check, Path.Combine(code, "unordered_rework.py"));
        Source(sim, 100).Connect("Out", machine);
        machine.Connect("Out", check);
        check.Connect("Again", machine);
        check.Connect("True", s);
        check.Connect("False", new Dispose(sim, "Scrap"));
        py.Attach(s, Path.Combine(code, "unordered_rework.py")); // user code on a Python element: Python -> C# -> Python
        s.Connect("Again", machine);
        s.Connect("Pass", new Dispose(sim, "Done"));
        s.Connect("Fail", machine);
        return () => [sim.SecondsInSystem.Mean];
    },
};

Create Source(Simulation sim, double meanSeconds) => new(sim, "Arrivals", Dist.Exp(meanSeconds));
PythonElement Station(Simulation sim, PythonSession? py, Dictionary<string, object> values) =>
    new(py!, sim, "Inspection", station, "InspectionStation", values);

(double[] Results, Simulation Sim, double RunSeconds) Run(string model, int seed, int replication, double warmup, double measured)
{
    var sim = new Simulation(seed, replication);
    using var py = model == "mm1" ? null : new PythonSession(sim);
    var results = models[model](sim, py);
    var clock = Stopwatch.StartNew();
    sim.Run(warmup, measured);
    return (results(), sim, clock.Elapsed.TotalSeconds);
}

// ---------------------------------------------------------------- worker process
// --worker model seed firstReplication lastReplication warmupSeconds measuredSeconds   (one line of results each)
// --stubborn   runs user code that swallows every interrupt, while trying to stop it
if (args is ["--worker", var name, .. var rest])
{
    PythonHost.Start(home, code);
    var n = rest.Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
    for (int r = (int)n[1]; r <= (int)n[2]; r++)
    {
        var (results, sim, _) = Run(name, (int)n[0], r, n[3], n[4]);
        Console.WriteLine($"{r};{string.Join(',', results.Select(x => x.ToString("R")))};{sim.Fingerprint()}");
    }
    return 0;
}
if (args is ["--stubborn"])
{
    PythonHost.Start(home, code);
    Console.WriteLine(RunBroken("def on_exit(element, part):\n    while True:\n        try:\n            while True: pass\n        except:\n            pass\n", 0.5));
    return 0;
}

int seed = args.Length > 0 ? int.Parse(args[0]) : 1;
var total = Stopwatch.StartNew();
Console.WriteLine($"Seed {seed}, {Replications} replications per random case. [a, b] is a 95% confidence interval.");
Console.WriteLine("Random checks pass only if the whole interval is within tolerance of the expected value.");
PythonHost.Start(home, code);
Console.WriteLine($"Python {Python.Runtime.PythonEngine.Version.Split(' ')[0]} inside .NET {Environment.Version}, from {home}");

// ---------------------------------------------------------------- 1
Title("1. M/M/1 queue: arrivals every 100 s, service 80 s on average. Wait = 0.8 / (1/80 - 1/100) = 320 s");
{
    var waits = new double[Replications];
    Parallel.For(0, Replications, r => waits[r] = Run("mm1", seed, r, 1e6, 36e6).Results[0]);
    CheckInterval("C# engine: average queue wait (s)", 320, waits);
    var plain = Plain($"check {seed} {Replications} 1e6 36e6").Split(' ').Select(double.Parse).ToArray();
    CheckInterval("Plain Python: average queue wait (s)", 320, plain);
}

// ---------------------------------------------------------------- 2
Title("2. One Python file (inspection_station.py) in two models, answers from queueing formulas");
{
    // Model A: one inspector, constant 75 s, 10% scrap. M/D/1 (Pollaczek-Khinchine): wait = rho s / (2 (1 - rho)).
    double rho = 0.75, expected = rho * 75 / (2 * (1 - rho)) + 75;
    var a = Replicate("scrap", 1e6, 10e6);
    CheckInterval("A, scrap: time at inspection (s)", expected, Column(a, 0));
    CheckInterval("A, scrap: share scrapped", 0.1, Column(a, 1));

    // Model B: machine, then two inspectors; 20% go back to the machine. Jackson network: each step sees
    // 1 / 80 s arrivals. Machine M/M/1, inspection M/M/2 (Erlang C), each part makes 1 / 0.8 passes.
    double load = 112 / 80.0, busy = load / 2, tail = load * load / 2 / (1 - busy);
    double machine = 56 / (1 - 56 / 80.0), inspection = 112 + tail / (1 + load + tail) * 112 / (2 * (1 - busy));
    var b = Replicate("rework", 1e6, 10e6);
    CheckInterval("B, rework: time in system (s)", (machine + inspection) / 0.8, Column(b, 0));
    CheckInterval("B, rework: inspections per part", 1.25, Column(b, 1));
}

// ---------------------------------------------------------------- 3
Title("3. Same seed, same result (C# and Python random numbers, shared Python random, set order, module variable)");
{
    string one = Run("unordered", seed, 0, 0, 2e6).Sim.Fingerprint(), two = Run("unordered", seed, 0, 0, 2e6).Sim.Fingerprint();
    string other = Worker($"unordered {seed} 0 0 0 2e6").Split(';')[2], changed = Run("unordered", seed + 1, 0, 0, 2e6).Sim.Fingerprint();
    CheckExact("Two runs in this process identical (1 = yes)", 1, one == two ? 1 : 0);
    CheckExact("Run in another process identical (1 = yes)", 1, one == other ? 1 : 0);
    CheckExact("Different seed, different result (1 = yes)", 1, one != changed ? 1 : 0);
}

// ---------------------------------------------------------------- 4
Title("4. Mistakes in user code: element and line reported, then the next model still runs correctly");
{
    string reference = Run("rework", seed, 0, 0, 1e6).Sim.Fingerprint();
    const string Def = "def on_exit(element, part):\n";
    const string Class = "from simkit import Element\nclass Custom(Element):\n    def on_enter(self, part):\n";
    (string What, int Line, string Code)[] mistakes =
    [
        ("typing mistake (syntax)", 2, Def + "    return 'Out\n"),
        ("unknown name", 3, Def + "    x = 1\n    return wieght\n"),
        ("error inside a helper function", 2, "def rate(x):\n    return 1 / x\n" + Def + "    return rate(0)\n"),
        ("attribute that does not exist", 2, Def + "    return part['wieght']\n"),
        ("exit that does not exist", 1, Def + "    return 'Nowhere'\n"),
        ("function calls itself forever", 2, Def + "    return on_exit(element, part)\n"),
        ("wrong number of arguments", 2, "# comment\ndef on_exit(part):\n    return 'Out'\n"),
        ("user code calls exit()", 3, Def + "    import sys\n    sys.exit()\n"),
        ("custom element sends a part twice", 5, Class + "        self.send(part, 'Out')\n        self.send(part, 'Out')\n"),
        ("custom element, negative delay", 4, Class + "        self.after(-5, part)\n"),
        ("user code tries to move a part itself", 2, Def + "    element.send(part, 'Other')\n"),
    ];
    foreach (var m in mistakes)
    {
        string message = RunBroken(m.Code);
        Console.WriteLine($"    {m.What} -> {message}");
        CheckExact($"  Names element and line {m.Line} (1 = yes)", 1, message.StartsWith($"Press 4: user.py, line {m.Line}: ") ? 1 : 0);
        CheckExact("  Next model gives its usual result (1 = yes)", 1, Run("rework", seed, 0, 0, 1e6).Sim.Fingerprint() == reference ? 1 : 0);
    }
}

// ---------------------------------------------------------------- 5
Title("5. One million calls into user code that reads and sets attributes and chooses the exit");
{
    var sim = new Simulation(seed, 0);
    using var py = new PythonSession(sim);
    var source = new Create(sim, "Arrivals", Dist.Const(1));
    var sort = new Decide(sim, "Sort", 1);
    source.OnExit = e => { e["weight"] = 50 + e.Id % 11; e["checks"] = 0; return null; };
    source.Connect("Out", sort);
    py.Attach(sort, hook);
    Dispose accept = new(sim, "Accept"), reject = new(sim, "Reject");
    double checks = 0;
    accept.OnEnter = reject.OnEnter = e => checks += e["checks"];
    sort.Connect("Accept", accept);
    sort.Connect("Reject", reject);
    var clock = Stopwatch.StartNew();
    sim.Run(0, 1_000_000);
    double seconds = clock.Elapsed.TotalSeconds;
    CheckExact("Calls counted by the user code itself", 1_000_000, checks);
    CheckExact("Rejected (weights 59 and 60)", Enumerable.Range(1, 1_000_000).Count(i => i % 11 >= 9), reject.Entered);
    Print("Seconds for one million calls", "at most 60", $"{seconds:F2}", seconds <= 60);
}

// ---------------------------------------------------------------- 6
Title("6. Stopping user code that never ends");
{
    var clock = Stopwatch.StartNew();
    string message = RunBroken("def on_exit(element, part):\n    while True: pass\n", 0.5);
    Print("Endless loop, stopped after 0.5 s", "Run stopped.", $"{message} ({clock.Elapsed.TotalSeconds:F2} s)", message == "Run stopped.");
    CheckExact("Next model after the stop runs (1 = yes)", 1, Run("rework", seed, 0, 0, 1e6).Sim.Created > 0 ? 1 : 0);

    using var child = StartSelf("--stubborn");
    bool ended = child.WaitForExit(5000);
    Console.WriteLine($"    Loop that also swallows interrupts (bare except): {(ended ? "stopped" : "still running")} 5 s after start, with Stop requested after 0.5 s");
    if (!ended) child.Kill();
    Print("Ending the separate process stops it", "ended", child.WaitForExit(5000) ? "ended" : "running", child.HasExited);
}

// ---------------------------------------------------------------- 7
Title("7. Speed per million events (M/M/1, two events per part, one processor, middle of 3 runs)");
{
    const int Parts = 1_000_000;
    void Row(string what, Func<(long Events, double Seconds)> run)
    {
        run();
        var perMillion = Enumerable.Range(0, 3).Select(_ => { var (events, s) = run(); return s / events * 1e6; }).Order().ToArray();
        Console.WriteLine($"  {what,-66}{perMillion[1],7:F2} s   ({perMillion[0]:F2} to {perMillion[2]:F2})");
    }
    Func<(long, double)> InEngine(string model) => () => { var r = Run(model, seed, 0, 0, Parts * 100.0); return (r.Sim.EventCount, r.RunSeconds); };
    Func<(long, double)> InPlain(string options) => () =>
    {
        var p = Plain($"speed {seed} {Parts}{options}").Split(' ');
        return (long.Parse(p[0]), double.Parse(p[1]));
    };
    Row("C# only", InEngine("mm1"));
    Row("C# with Python user code on every part", InEngine("mm1-hook"));
    Row("C# with the Python inspection station as the server", InEngine("mm1-station"));
    Row("Plain Python", InPlain(""));
    Row("Plain Python with the same user code on every part", InPlain(" hook"));

    long before = Memory();
    for (int i = 0; i < 5; i++) Run("mm1-station", seed, i, 0, Parts * 100.0);
    Console.WriteLine($"  Memory held before and after 5 more runs (10 million calls): {before} MB, {Memory()} MB");
}

// ---------------------------------------------------------------- 8
Title($"8. {Workers} replications that use Python (rework model)");
{
    const double Measured = 30e6;
    var clock = Stopwatch.StartNew();
    string[] results = [.. Enumerable.Range(0, Workers).Select(r => Run("rework", seed, r, 0, Measured).Sim.Fingerprint())];
    double sequential = clock.Elapsed.TotalSeconds;
    clock.Restart();
    var threads = Enumerable.Range(0, Workers).Select(r => new Thread(() => Run("rework", seed, r, 0, Measured))).ToList();
    threads.ForEach(t => t.Start());
    threads.ForEach(t => t.Join());
    double threaded = clock.Elapsed.TotalSeconds;
    clock.Restart();
    var lines = new string[Workers];
    Parallel.For(0, Workers, new ParallelOptions { MaxDegreeOfParallelism = Workers }, r => lines[r] = Worker($"rework {seed} {r} {r} 0 {Measured}"));
    double separate = clock.Elapsed.TotalSeconds;
    Console.WriteLine($"  One after another: {sequential:F1} s");
    Console.WriteLine($"  {Workers} threads in one process: {threaded:F1} s ({sequential / threaded:F1} times as fast)");
    Console.WriteLine($"  {Workers} separate processes, start-up included: {separate:F1} s ({sequential / separate:F1} times as fast)");
    CheckExact("Separate processes give identical results (1 = yes)", 1, lines.Select(l => l.Split(';')[2]).SequenceEqual(results) ? 1 : 0);
}

Console.WriteLine($"\n{(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED")} in {total.Elapsed.TotalSeconds:F0} s");
return failures == 0 ? 0 : 1;

// ---------------------------------------------------------------- helpers
// Runs Create -> Press 4 (with the given user code, or a custom element) -> Dispose and returns the error message.
string RunBroken(string userCode, double stopAfterSeconds = 0)
{
    string folder = Directory.CreateTempSubdirectory("r6-").FullName, file = Path.Combine(folder, "user.py");
    try
    {
        File.WriteAllText(file, userCode);
        var sim = new Simulation(1, 0);
        using var py = new PythonSession(sim);
        bool custom = userCode.Contains("class Custom");
        Element press = custom ? new PythonElement(py, sim, "Press 4", file, "Custom", []) : new Decide(sim, "Press 4", 1);
        new Create(sim, "Arrivals", Dist.Const(1)).Connect("Out", press);
        if (!custom) py.Attach(press, file);
        press.Connect(custom ? "Out" : "True", new Dispose(sim, "Done"));
        if (!custom) press.Connect("Other", new Dispose(sim, "Other"));
        if (stopAfterSeconds > 0) Task.Delay(TimeSpan.FromSeconds(stopAfterSeconds)).ContinueWith(_ => py.Stop());
        sim.Run(0, 100);
        return "no error reported";
    }
    catch (Exception e) when (e is UserCodeException or OperationCanceledException) { return e.Message; }
    finally { Directory.Delete(folder, true); }
}

// Splits the replications over separate worker processes.
double[][] Replicate(string model, double warmup, double measured)
{
    var output = new string[Workers];
    const int Each = Replications / Workers;
    Parallel.For(0, Workers, new ParallelOptions { MaxDegreeOfParallelism = Workers },
        w => output[w] = Worker(FormattableString.Invariant($"{model} {seed} {w * Each} {(w + 1) * Each - 1} {warmup} {measured}")));
    return [.. output.SelectMany(o => o.Split('\n')).Select(l => l.Split(';')[1].Split(',').Select(double.Parse).ToArray())];
}
double[] Column(double[][] rows, int i) => [.. rows.Select(r => r[i])];

OsProcess StartSelf(string arguments) =>
    OsProcess.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments) { RedirectStandardOutput = true })!;
string Worker(string arguments) => Output(StartSelf("--worker " + arguments));
string Plain(string arguments) => Output(OsProcess.Start(new ProcessStartInfo(Path.Combine(home, "python.exe"),
    $"\"{Path.Combine(code, "plain_mm1.py")}\" {arguments}") { RedirectStandardOutput = true })!);
string Output(OsProcess process)
{
    using (process)
    {
        string text = process.StandardOutput.ReadToEnd().Trim().ReplaceLineEndings("\n");
        process.WaitForExit();
        return process.ExitCode == 0 ? text : throw new InvalidOperationException($"Process failed with exit code {process.ExitCode}.");
    }
}
long Memory()
{
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    using var me = OsProcess.GetCurrentProcess();
    return me.PrivateMemorySize64 / 1_000_000;
}

void Title(string text) => Console.WriteLine($"\n{text}");
void Print(string what, string expected, string actual, bool pass)
{
    if (!pass) failures++;
    Console.WriteLine($"  {what,-50} expected {expected,-12} actual {actual,-34} {(pass ? "PASS" : "FAIL")}");
}
void CheckExact(string what, double expected, double actual) => Print(what, $"{expected}", $"{actual}", expected == actual);
void CheckInterval(string what, double expected, double[] samples)
{
    double mean = samples.Average();
    double half = T95 * Math.Sqrt(samples.Sum(x => (x - mean) * (x - mean)) / (samples.Length - 1) / samples.Length);
    Print(what, $"{expected:G5}", $"{mean:G5} [{mean - half:G5}, {mean + half:G5}]", Math.Abs(mean - expected) + half <= 0.02 * expected);
}
