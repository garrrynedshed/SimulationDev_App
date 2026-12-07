namespace LineSimulator.Engine;

/// Integrates the pre-event resource state over the measured portion of each clock hour.
public sealed class HourlyResourceUsage(int clockStartMinute)
{
    private const long HourTicks = 3_600_000_000;
    private readonly long offset = clockStartMinute * DailyResourceSchedule.MinuteTicks;
    private long last;
    public double[] ObservedHours { get; } = new double[24];
    public double[] BusyUnitHours { get; } = new double[24];
    public double[] StaffedUnitHours { get; } = new double[24];

    internal (double BusyUnitHours, double StaffedUnitHours) Read(long now, long warmup, int busy, int staffed, int? hour)
    {
        // Include the open interval in a read without splitting it. Turning on CSV collection
        // must not change the accumulated sums or their rounding at later state changes.
        long start = Math.Min(now, Math.Max(last, warmup));
        double duration;
        if (hour is int h)
        {
            long TicksBefore(long time)
            {
                long clock = time + offset;
                return clock / DailyResourceSchedule.DayTicks * HourTicks +
                    Math.Clamp(clock % DailyResourceSchedule.DayTicks - h * HourTicks, 0, HourTicks);
            }
            duration = (double)(TicksBefore(now) - TicksBefore(start)) / HourTicks;
            return (BusyUnitHours[h] + busy * duration, StaffedUnitHours[h] + staffed * duration);
        }
        duration = (double)(now - start) / HourTicks;
        return (BusyUnitHours.Sum() + busy * duration, StaffedUnitHours.Sum() + staffed * duration);
    }

    internal void Advance(long now, long warmup, int busy, int staffed)
    {
        long start = Math.Max(last, warmup) + offset;
        long end = now + offset;
        last = now;
        while (start < end)
        {
            int hour = (int)(start / HourTicks % 24);
            long next = Math.Min(end, start - start % HourTicks + HourTicks);
            double duration = (double)(next - start) / HourTicks;
            ObservedHours[hour] += duration;
            BusyUnitHours[hour] += busy * duration;
            StaffedUnitHours[hour] += staffed * duration;
            start = next;
        }
    }
}
