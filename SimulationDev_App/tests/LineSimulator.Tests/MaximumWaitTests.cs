using LineSimulator.Engine;
using LineSimulator.Model;
using Element = LineSimulator.Engine.Element;

namespace LineSimulator.Tests;

internal static class MaximumWaitTests
{
    private sealed class Departures : ISimulationListener
    {
        internal readonly List<(double Time, string Type)> Batches = [];
        internal readonly List<(double Time, string Type)> Formed = [];
        internal readonly List<double> Parts = [];
        public void PartCreated(Part part, Element at, long microseconds)
        {
            if (at is Batch) Formed.Add((microseconds / 1e6, part.EntityType));
        }
        public void PartMoved(Part part, Element from, IReadOnlyList<PassThrough> through, Element to, long microseconds)
        {
            double time = microseconds / 1e6;
            if (from is Batch) Batches.Add((time, part.EntityType));
            if (to is Dispose) Parts.Add(time);
        }
    }

    internal static void Run()
    {
        Check.Title("Batch maximum wait");
        var (timeout, timed, _) = RunCase(10, 2);
        Check.That("Two parts at 0 and 10 s form a partial batch at 30 s", timed.Parts.SequenceEqual([30d, 30d]) && timeout.ReleasedByMaximumWait == 1);
        var (full, filled, earlier) = RunCase(10, 3);
        Check.That("A full batch leaves at 20 s and its cancelled deadline cannot extend the run",
            filled.Parts.SequenceEqual([20d, 20d, 20d]) && full.ReleasedBySize == 1 && full.ReleasedByMaximumWait == 0 && earlier.Seconds == 20);
        var (tie, tied, simTie) = RunCase(15, 3);
        Check.That("The third part at the exact deadline fills the batch before timeout",
            tied.Parts.SequenceEqual([30d, 30d, 30d]) && tie.ReleasedBySize == 1 && tie.ReleasedByMaximumWait == 0 && simTie.Seconds == 30);

        var (permanent, ended, simPermanent) = RunCase(10, 2, permanent: true);
        Check.That("A timed-out permanent batch absorbs members without holding them",
            ended.Parts.SequenceEqual([30d]) && simPermanent.Consumed == 2 && simPermanent.Stored == 0 && permanent.ReleasedByMaximumWait == 1);
        var (disabled, noTimeout, simDisabled) = RunCase(10, 2, wait: null);
        Check.That("No configured wait keeps an incomplete group waiting",
            noTimeout.Parts.Count == 0 && disabled.Waiting == 2 && simDisabled.Seconds == 10);

        var observed = new Departures();
        var sim = new Simulation(1, 0, observed);
        var batch = new Batch(sim, "Batch", new(3, false, GroupOf: part => part.EntityType, MaximumWaitMicroseconds: 30_000_000));
        new Create(sim, "Red", Duration.Fixed(10), true, options: new("red", MaxArrivals: () => 2)).To(batch);
        new Create(sim, "Blue", Duration.Fixed(5), options: new("blue", MaxArrivals: () => 2)).To(batch);
        batch.To(new Station(sim, "Oven", new(Duration.Fixed(20)))).To(new Separate(sim, "Split")).To(new Dispose(sim, "Out"));
        sim.Run(0, 120);
        Check.That("Independent groups time out at 30 and 35 s; blocked second batch waits until the station frees at 50 s",
            observed.Formed.SequenceEqual([(30d, "red"), (35d, "blue")]) &&
            observed.Batches.SequenceEqual([(30d, "red"), (50d, "blue")]) && observed.Parts.SequenceEqual([50d, 50d, 70d, 70d]) &&
            batch.ReleasedByMaximumWait == 2 && batch.ReleasedBySize == 0);

        var (_, rewarmed, repeatTwo) = RunCase(10, 2, repeat: 1);
        Check.That("Timers and batch groups do not leak across replications",
            repeatTwo.Repeat == 2 && rewarmed.Parts.SequenceEqual(timed.Parts));
    }

    private static (Batch Batch, Departures Departures, Simulation Simulation) RunCase(double gap, int arrivals,
        long? wait = 30_000_000, bool permanent = false, int repeat = 0)
    {
        var departures = new Departures();
        var sim = new Simulation(1, repeat, departures);
        var source = new Create(sim, "In", Duration.Fixed(gap), true, options: new(MaxArrivals: () => arrivals));
        var batch = source.To(new Batch(sim, "Batch", new(3, permanent, MaximumWaitMicroseconds: wait)));
        Node output = permanent ? batch : batch.To(new Separate(sim, "Split"));
        output.To(new Dispose(sim, "Out"));
        sim.Run(0, 120);
        return (batch, departures, sim);
    }
}
