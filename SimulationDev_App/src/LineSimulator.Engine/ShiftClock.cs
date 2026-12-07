namespace LineSimulator.Engine;

public readonly record struct ClockReading(int Hour, string ShiftId, string Shift);

internal sealed class ShiftClock(ClockReading[] readings, int startMinute)
{
    internal ClockReading At(long now) => readings[MinuteAt(now)];

    internal long? Next(long now)
    {
        int minute = MinuteAt(now);
        var current = readings[minute];
        for (int offset = 1; offset < readings.Length; offset++)
        {
            if (readings[(minute + offset) % readings.Length] == current) continue;
            long delay = offset * DailyResourceSchedule.MinuteTicks - now % DailyResourceSchedule.MinuteTicks;
            return now <= long.MaxValue - delay ? now + delay : null;
        }
        return null;
    }

    private int MinuteAt(long now) => (int)((now / DailyResourceSchedule.MinuteTicks + startMinute) % readings.Length);
}
