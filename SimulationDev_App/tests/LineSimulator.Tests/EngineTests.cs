using LineSimulator.Engine;
using Process = LineSimulator.Engine.Process;
using Station = LineSimulator.Engine.Station;

namespace LineSimulator.Tests;

/// The engine alone, against hand-calculated seconds. Also proves that elements can be added from outside the engine.
internal static class EngineTests
{
    /// Rebuilds the state of the model from what the engine tells it, as an animation would.
    private sealed class Watcher : ISimulationListener
    {
        public readonly Dictionary<Engine.Element, long> Inside = [];
        public readonly Dictionary<Station, StationState> States = [];
        public readonly List<(string From, string To, double Seconds)> Moves = [];
        public long LastTime;
        public bool InOrder = true;
        private void At(long time) { InOrder &= time >= LastTime; LastTime = time; }
        private void Add(Engine.Element e, long n) => Inside[e] = Inside.GetValueOrDefault(e) + n;
        public void PartCreated(Part part, Engine.Element at, long time) { At(time); Add(at, 1); }
        public void PartMoved(Part part, Engine.Element from, IReadOnlyList<PassThrough> through, Engine.Element to, long time)
        {
            At(time);
            Add(from, -1);
            if (to is not Dispose) Add(to, 1);
            Moves.Add((from.Key, to.Key, time / 1e6));
        }
        public void StateChanged(Station station, StationState state, long time) { At(time); States[station] = state; }
        public List<double> Leaves(string key) => [.. Moves.Where(m => m.From == key).Select(m => m.Seconds)];
        public List<double> Enters(string key) => [.. Moves.Where(m => m.To == key).Select(m => m.Seconds)];
    }

    /// Odd parts to exit 0, even parts to exit 1.
    private sealed class OddOrEven(Simulation sim, string key) : PassThrough(sim, key, 2)
    {
        protected override int Choose(Part part) => part.Id % 2 == 1 ? 0 : 1;
    }

    /// Lets parts in at given seconds.
    private sealed class Arrivals(Simulation sim, string key, double[] seconds) : PartBuffer(sim, key, int.MaxValue)
    {
        protected override void Start() { foreach (double s in seconds) Sim.Schedule(Simulation.ToMicroseconds(s), this, null); }
        protected override void Timer(object? subject) => MakePart();
    }

    /// The close-up conveyor of the R5 prototype, written against the product engine's public members only.
    private sealed class Conveyor(Simulation sim, string key, double travelSeconds, int holds) : Engine.Element(sim, key)
    {
        private readonly Queue<(Part Part, long Entered)> parts = new();
        private readonly long travel = Simulation.ToMicroseconds(travelSeconds), space = Simulation.ToMicroseconds(travelSeconds / holds);
        private long lastEntered = long.MinValue / 2, plannedFor = -1;
        public override long Inside => parts.Count;
        protected override bool HasRoom => parts.Count < holds && Sim.Now >= lastEntered + space;
        protected override bool RoomComesByItself => parts.Count < holds;
        protected override void PushPartsInTheWay(Stack<Part> list) => list.Push(parts.Peek().Part);
        protected override void Arrive(Part part)
        {
            lastEntered = Sim.Now;
            parts.Enqueue((part, Sim.Now));
            if (parts.Count == 1) ScheduleFirst(0);
            if (SomeoneIsWaiting) Sim.Wake(this);
        }
        private void ScheduleFirst(long notBefore) => Sim.Schedule(Math.Max(parts.Peek().Entered + travel - Sim.Now, notBefore), this, parts.Peek().Part);
        protected override void Timer(object? part)
        {
            if (part != null) { Offer((Part)part); return; }
            plannedFor = -1;
            Sim.Wake(this);
        }
        protected override void Departed(Part part)
        {
            parts.Dequeue();
            if (parts.Count > 0) ScheduleFirst(space);
            Sim.Wake(this);
        }
        protected override void PlanCheck()
        {
            long at = lastEntered + space;
            if (!RoomComesByItself || at <= Sim.Now || plannedFor == at) return;
            plannedFor = at;
            Sim.Schedule(at - Sim.Now, this, null);
        }
    }

    public static void Run(int seed)
    {
        TravelTests.Run();
        Station Fixed(Simulation sim, string key, double seconds) => new(sim, key, new(Duration.Fixed(seconds)));

        Check.Title("Engine: blocking rules, hand-calculated seconds");
        {
            // Cut takes 10 s. Odd parts go to Slow (100 s, 1 place), even parts to Fast (5 s, 5 places). Part 5 is ready at 50
            // but waits in Cut until 110, although Fast has room. Part 7 is ready at 130 and waits until 210.
            var w = new Watcher();
            var sim = new Simulation(seed, 0, w);
            var choose = new Create(sim, "in", null).To(Fixed(sim, "cut", 10)).To(new OddOrEven(sim, "odd?"));
            var done = new Dispose(sim, "done");
            choose.To(new PartBuffer(sim, "slow buffer", 1)).To(Fixed(sim, "slow", 100)).To(done);
            choose.To(new PartBuffer(sim, "fast buffer", 5), 1).To(Fixed(sim, "fast", 5)).To(done);
            sim.Run(0, 225);
            Check.Times("A part whose exit is full waits and does not switch", [10, 20, 30, 40, 110, 120, 210, 220], w.Leaves("cut"));
        }
        {
            // Parts every 10 s, work 10 s by one worker, then a 30 s station without a buffer: leave at 20, 50, 80.
            // At 95 s, 9 have arrived: 3 left, 1 with the worker, 5 waiting.
            var w = new Watcher();
            var sim = new Simulation(seed, 0, w);
            var process = new Create(sim, "in", Duration.Fixed(10)).To(new Process(sim, "process", new Resource(sim, "worker", 1), Duration.Fixed(10)));
            process.To(Fixed(sim, "station", 30)).To(new Dispose(sim, "done"));
            sim.Run(0, 95);
            Check.Times("A worker stays with a finished part that cannot move on", [20, 50, 80], w.Leaves("process"));
            Check.Same("Parts waiting for the worker at 95 s", 5L, process.Queued);
        }
        {
            // First part leaves after 40+55+60+45+50 = 250 s, then one every 60 s.
            var sim = new Simulation(seed, 0);
            Engine.Element last = new Create(sim, "in", null);
            foreach (int s in new[] { 40, 55, 60, 45, 50 }) last = last.To(Fixed(sim, $"s{s}", s)).To(new PartBuffer(sim, $"b{s}", 2));
            var done = last.To(new Dispose(sim, "done"));
            sim.Run(0, 396000);
            Check.Same("Five fixed stations, parts out after 110 h", (396000 - 250) / 60 + 1L, done.Entered);
        }
        {
            // Parts 1 and 2 reach the end at 40 and 55. Part 4 enters 10 s after part 3, part 5 finds the belt full until 75.
            var w = new Watcher();
            var sim = new Simulation(seed, 0, w);
            new Arrivals(sim, "in", [10, 25, 50, 57, 70]).To(new Conveyor(sim, "belt", 30, 3)).To(Fixed(sim, "station", 35)).To(new Dispose(sim, "done"));
            sim.Run(0, 1000);
            Check.Times("A conveyor added from outside the engine: parts enter", [10, 25, 50, 60, 75], w.Enters("belt"));
            Check.Times("and leave", [40, 75, 110, 145, 180], w.Leaves("belt"));
        }

        Check.Title("Engine: what an animation is told matches the engine's own records");
        {
            (Simulation Sim, Watcher? Watcher) Big(bool watch, double end)
            {
                var w = watch ? new Watcher() : null;
                var sim = new Simulation(seed, 0, w);
                var press = new Create(sim, "in", Duration.Random(80)).To(new Process(sim, "prepare", new Resource(sim, "people", 2), Duration.Random(100)))
                    .To(new PartBuffer(sim, "buffer", 2)).To(new Station(sim, "press", new(Duration.Random(50), 3600, Duration.Random(300), 50, Duration.Fixed(200))));
                var decide = press.To(new Decide(sim, "ok?", 0.9));
                decide.To(Fixed(sim, "pack", 60)).To(new Dispose(sim, "done"));
                decide.To(new Dispose(sim, "scrap"), 1);
                sim.Run(0, end);
                return (sim, w);
            }
            int wrong = 0;
            for (int k = 1; k <= 10; k++)
            {
                var (sim, w) = Big(true, k * 12345.6);
                if (!w!.InOrder || sim.Nodes.OfType<Engine.Element>().Any(e => w.Inside.GetValueOrDefault(e) != e.Inside)
                    || sim.Nodes.OfType<Station>().Any(s => w.States.GetValueOrDefault(s) != s.State)) wrong++;
            }
            Check.Same("Moments, of 10, where part counts or station states differ", 0, wrong);
            Check.That("Results are identical with and without it", Big(true, 1e6).Sim.Fingerprint() == Big(false, 1e6).Sim.Fingerprint());
        }
    }
}
