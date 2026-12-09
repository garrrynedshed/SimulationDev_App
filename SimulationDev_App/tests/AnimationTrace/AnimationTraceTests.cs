#:project ../../src/LineSimulator.Model/LineSimulator.Model.csproj
#:property PublishAot=false
using System.Text.Json;
using LineSimulator.Engine;
using LineSimulator.Model;

// dotnet run --file tests/AnimationTrace/AnimationTraceTests.cs
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static Simulation Line(int replication = 0)
{
    var sim = new Simulation(7, replication);
    var resource = new Resource(sim, "operator", 1);
    var source = new Create(sim, "source", Duration.Fixed(1), firstAtZero: true);
    source.To(new Process(sim, "load", resource, Duration.Fixed(2)))
        .To(new Station(sim, "press", new(Duration.Fixed(3))))
        .To(new Dispose(sim, "exit"));
    return sim;
}

var sim = Line();
var trace = sim.RunWithAnimationTrace(1, 6.5)!;
Require(!trace.Truncated && trace.Frames.Select(f => f.Microseconds)
    .SequenceEqual(Enumerable.Range(0, 8).Select(i => i * 1_000_000L)), "Recorded clocks, including warmup and tied events");
foreach (var f in trace.Frames)
    Require(f.Created == f.Disposed + f.Nodes.Sum(n => n.Inside), "Every settled frame conserves parts");
var atTwo = trace.Frames[2];
Require(atTwo.Nodes.Single(n => n.Key == "press").State == StationState.Working &&
    atTwo.Nodes.Single(n => n.Key == "load").Queued == 1 &&
    atTwo.Nodes.Single(n => n.Key == "operator").Busy == 1, "State after simultaneous release and arrival");
Require(trace.Frames[5].Disposed == 1, "Dispose event captured");
Require(Line(1).RunWithAnimationTrace(0, 2) == null, "Only first repeat records frames");

var traced = Line();
var full = traced.RunWithAnimationTrace(0, 1250)!;
var plain = Line();
plain.Run(0, 1250);
Require(full.Truncated && full.Frames.Length == 1024 && full.Frames[^1].Microseconds == 1023000000,
    "Bounded prefix stops at recorded event");
Require(plain.Fingerprint() == traced.Fingerprint(), "Capping leaves results and event count unchanged");
var isolated = Line();
var prefix = isolated.RunWithAnimationTrace(0, 1250, stopWhenFull: true);
Require(JsonSerializer.Serialize(prefix) == JsonSerializer.Serialize(full) && isolated.EventCount < traced.EventCount,
    "Detached preview stops event processing exactly at the trace boundary");
var wide = Line();
for (int i = 0; i < 100; i++) _ = new Resource(wide, $"extra{i}", 1);
var limited = wide.RunWithAnimationTrace(0, 200)!;
Require(!limited.Truncated && limited.Frames.Length == 201 &&
    limited.Frames.Sum(f => f.RecordedNodes.Length) <= 16384 &&
    limited.Frames.All(f => f.Nodes.Length == limited.Frames[0].Nodes.Length),
    "Changing nodes on a wide model share complete snapshots within the sample budget");
var reloaded = JsonSerializer.Deserialize<AnimationTrace>(JsonSerializer.Serialize(limited))!;
Require(limited.Frames.Zip(reloaded.Frames).All(pair => pair.First.Nodes.SequenceEqual(pair.Second.Nodes)),
    "Wide-model worker roundtrip reconstructs every settled node, including unchanged resources");
var blockedProcess = new Simulation(7,0);
blockedProcess.AnimationInspection = ("draw", part => part.Working / 1e6);
var drawNurse = new Resource(blockedProcess,"nurse",1);
new Create(blockedProcess,"patients",Duration.Fixed(2),firstAtZero:true)
    .To(new Process(blockedProcess,"draw",drawNurse,Duration.Fixed(1)))
    .To(new Station(blockedProcess,"slow destination",new(Duration.Fixed(10))))
    .To(new Dispose(blockedProcess,"exit"));
var clinical = blockedProcess.RunWithAnimationTrace(0,8)!;
var atThree = clinical.Frames.Single(f => f.Microseconds == 3_000_000);
Require(atThree.Movements.Any(m => m.Key == "draw" && m.Kind == AnimationMovementKind.WorkEnded && m.EntityId == 2) &&
    atThree.Nodes.Any(n => n.Key == "draw" && n.Inside == 1) && atThree.InspectionValues is [1],
    "Process service completion is recorded while the patient is still blocked at the destination");

var stationInspection = Line();
stationInspection.AnimationInspection = ("press", part => part.Working / 1e6);
var stationTrace = stationInspection.RunWithAnimationTrace(0, 6)!;
Require(stationTrace.Frames.Where(f => f.InspectionValues != null)
    .Select(f => (f.Microseconds, f.InspectionValues!.Single())).SequenceEqual([(5_000_000L, 5d)]),
    "Station observation is emitted after its working time is accounted for");

var doc = ModelFile.OpenSample();
doc = doc with { Settings = doc.Settings.SetItem("hours", new(1)).SetItem("warmup", new(0)).SetItem("repeats", new(3)) };
var result = Experiment.Run(doc);
var expected = Experiment.Build(doc, 0).RunWithAnimationTrace(0, 3600);
var worker = WorkerMessage.FromLine(new WorkerMessage(Result: result).ToLine()).Result!;
Require(JsonSerializer.Serialize(worker.AnimationTrace) == JsonSerializer.Serialize(expected),
    "Worker transports the unchanged first repeat even when alternative cases run");
Require(JsonSerializer.Serialize(AnimationPreview.Capture(doc)) == JsonSerializer.Serialize(expected),
    "Isolated preview and experiment record the same baseline clocks and states");
try
{
    AnimationPreview.Capture(doc, new CancellationToken(true));
    throw new InvalidOperationException("Cancelled preview ran");
}
catch (OperationCanceledException) { }
Console.WriteLine("Animation trace checks passed.");

static Simulation TransferLine()
{
    var sim = new Simulation(42, 0);
    var route = new Travel(sim, "aisle", 2);
    foreach (string key in new[] { "east", "west" })
        new Create(sim, key, Duration.Fixed(30), firstAtZero: true).To(route);
    route.To(new Assign(sim, "scan", _ => { }))
        .To(new Station(sim, "press", new(Duration.Fixed(3))))
        .To(new Dispose(sim, "exit"));
    return sim;
}

var tripSim = TransferLine();
var trips = tripSim.RunWithAnimationTrace(3, 6.5)!;
var tripPlain = TransferLine();
tripPlain.Run(3, 6.5);
Require(tripSim.Fingerprint() == tripPlain.Fingerprint(), "Transfers have identical simulation results");
Require(trips.WarmupMicroseconds == 3000000 && trips.PlaybackEndMicroseconds == 9500000 &&
    trips.Frames[^1].Microseconds == 8000000, "Playback horizon includes idle tail without inventing an event");
var moves = trips.Frames.SelectMany(f => f.Movements).ToArray();
var west = moves.Where(m => m.CreateKey == "west").ToArray();
Require(west.Select(m => m.EntityId).Distinct().Count() == 1 &&
    moves.Where(m => m.CreateKey == "east").All(m => m.EntityId != west[0].EntityId), "Persistent identity and origin");
Require(west.Select(m => (m.Kind, m.Key, m.Microseconds)).SequenceEqual(new[]
{
    (AnimationMovementKind.Created, "west", 0L),
    (AnimationMovementKind.Entered, "aisle", 0L),
    (AnimationMovementKind.Blocked, "aisle", 2000000L),
    (AnimationMovementKind.Entered, "scan", 5000000L),
    (AnimationMovementKind.Entered, "press", 5000000L),
    (AnimationMovementKind.Disposed, "exit", 8000000L)
}), "Blocked trip waits for release before the instantaneous transfer and station entry");
Require(west[1].TransitEndMicroseconds == 2000000 && west[2].RelatedKey == "press" &&
    west[4].RelatedKey == "scan", "Physical arrival, blocking destination and pass-through chain");
Require(trace.Frames.SelectMany(f => f.Movements).Where(m => m.EntityId == 2).Any(m =>
    m.Kind == AnimationMovementKind.Queued && m.Key == "load" && m.Microseconds == 1000000) &&
    trace.Frames[2].Movements.Any(m => m.EntityId == 2 && m.Kind == AnimationMovementKind.WorkStarted &&
        m.RelatedKey == "operator"), "Process resource queue and acquisition");

static Dictionary<long, string> Replay(AnimationTrace trace, long pauseAt)
{
    var present = new Dictionary<long, string>();
    foreach (var f in trace.Frames.TakeWhile(f => f.Microseconds <= pauseAt))
    {
        foreach (var move in f.Movements)
        {
            Require(move.Microseconds == f.Microseconds, "Movement belongs to recorded clock");
            if (move.Kind == AnimationMovementKind.Disposed) present.Remove(move.EntityId);
            else present[move.EntityId] = move.Key;
        }
        foreach (var node in f.Nodes)
            Require(node.Inside == present.Values.Count(key => key == node.Key), "Entity replay matches node occupancy");
    }
    return present;
}
Replay(trips, 9500000);
Replay(trace, 7500000);
Require(Replay(trips, 4200000)[west[0].EntityId] == "aisle" &&
    Replay(trips, 5000000)[west[0].EntityId] == "press" &&
    Replay(trips, 4200000)[west[0].EntityId] == "aisle", "Pause and reverse seek across the warmup boundary");

// Each source sends a part at the same time. One clock exceeds the otherwise available movement budget.
var burst = new Simulation(1, 0);
LineSimulator.Engine.Node next = new Dispose(burst, "sink");
for (int i = 0; i < 60; i++)
{
    var pass = new Assign(burst, $"pass{i}", _ => { });
    pass.To(next);
    next = pass;
}
for (int i = 0; i < 150; i++) new Create(burst, $"in{i}", Duration.Fixed(1)).To(next);
var burstTrace = burst.RunWithAnimationTrace(0, 1)!;
Require(burstTrace.Truncated && burstTrace.Frames.Length == 1 && burstTrace.PlaybackEndMicroseconds == 0 &&
    burstTrace.Frames[0].Movements.Length == 0 && burst.Disposed == 150, "Overflow drops the entire clock and keeps all simulation results");
Console.WriteLine("Entity movement checks passed.");
