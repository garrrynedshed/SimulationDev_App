namespace LineSimulator.Engine;

/// Arena's time-persistent statistic on a formula: its average over the measured time, and the smallest and largest
/// values it held for any time then. The formula is worked out at the start and after every event, which is when
/// anything in the model can change. As in Arena, during the warm-up the average counts from the start.
public sealed class Level(Simulation sim, string name, Func<double> value)
{
    private double warmupArea, area, level;
    private long since;
    private bool started;
    public double Minimum { get; private set; } = double.PositiveInfinity;
    public double Maximum { get; private set; } = double.NegativeInfinity;

    /// The average so far, as Arena's DAVG: over the measured time, or from the start during the warm-up.
    public double Mean
    {
        get
        {
            if (!started) return 0;
            long now = sim.Now, warmup = sim.Warmup;
            if (now <= warmup) return now == 0 ? level : (warmupArea + level * (now - since)) / now;
            return (area + level * (now - Math.Max(since, warmup))) / (now - warmup);
        }
    }

    internal void Observe()
    {
        double next = value();
        if (!double.IsFinite(next)) throw new FormatException($"The statistic {name} came out as {UserStatistics.Show(next)} at {sim.Seconds:0.###} s.");
        if (started && next == level) return;
        Close();
        (level, started) = (next, true);
    }

    /// Adds the time since the last change: the part before the end of the warm-up to one sum, the rest to another.
    internal void Close()
    {
        long now = sim.Now, warmup = sim.Warmup;
        if (started)
        {
            if (since < warmup) warmupArea += level * (Math.Min(now, warmup) - since);
            long from = Math.Max(since, warmup);
            if (now > from)
            {
                area += level * (now - from);
                Minimum = Math.Min(Minimum, level);
                Maximum = Math.Max(Maximum, level);
            }
        }
        since = now;
    }
}
