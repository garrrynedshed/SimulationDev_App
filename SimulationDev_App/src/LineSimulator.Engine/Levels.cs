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

/// Arena's frequency statistic on a formula: the measured time it spent at each of its values, and how many times it
/// came to each and stayed for some time. Worked out when a Level is. Only the time after the warm-up counts.
public sealed class Frequency(Simulation sim, string name, Func<double> value)
{
    /// More values than this stop the run: a frequency is for states and counts.
    public const int MostValues = 100;
    private readonly SortedDictionary<double, (long Time, long Stays)> values = [];
    private double level, lastValue;
    private long since, lastEnd = -1;
    private bool started;

    /// Each value held for some measured time, from the smallest: the time at it in microseconds, and the stays.
    public IReadOnlyDictionary<double, (long Time, long Stays)> Values => values;

    internal void Observe()
    {
        double next = value();
        if (!double.IsFinite(next)) throw new FormatException($"The statistic {name} came out as {UserStatistics.Show(next)} at {sim.Seconds:0.###} s.");
        if (next == 0) next = 0; // -0 is 0.
        if (started && next == level) return;
        Close();
        (level, started) = (next, true);
    }

    internal void Close()
    {
        long now = sim.Now, from = Math.Max(since, sim.Warmup);
        if (started && now > from)
        {
            if (!values.TryGetValue(level, out var at))
            {
                if (values.Count == MostValues)
                    throw new FormatException($"The statistic {name} took more than {MostValues} values by {sim.Seconds:0.###} s. A frequency is for states and counts, "
                        + "such as STATE(Machine) or NQ(Paint). Round other values, or collect the average over time.");
                at = (0, 0);
            }
            // A stay that values held for no time interrupted goes on.
            bool goesOn = level == lastValue && lastEnd == from;
            values[level] = (at.Time + now - from, at.Stays + (goesOn ? 0 : 1));
            (lastValue, lastEnd) = (level, now);
        }
        since = now;
    }
}
