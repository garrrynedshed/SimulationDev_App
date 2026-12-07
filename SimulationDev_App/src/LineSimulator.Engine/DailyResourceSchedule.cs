namespace LineSimulator.Engine;

/// A daily staffing assignment in wall-clock minutes. An end before the start wraps overnight.
public readonly record struct ResourceShift(int StartMinute, int EndMinute, int Units);

/// Computes additive coverage once. The same midnight-anchored timetable repeats each simulation day.
public sealed class DailyResourceSchedule
{
    internal const int DayMinutes = 24*60;
    internal const long MinuteTicks = 60_000_000;
    internal const long DayTicks = DayMinutes*MinuteTicks;
    internal readonly (long Offset, int Units)[] Transitions;
    public int AtTimeZero { get; }
    public int MaximumUnits { get; }

    public DailyResourceSchedule(int baseUnits, IEnumerable<ResourceShift> shifts, int clockStartMinute = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(baseUnits);
        if (clockStartMinute is < 0 or >= DayMinutes) throw new ArgumentOutOfRangeException(nameof(clockStartMinute));
        var changes = new SortedDictionary<int,long> { [0] = baseUnits };
        void Add(int minute, long units) => changes[minute] = changes.GetValueOrDefault(minute)+units;
        foreach (var shift in shifts)
        {
            if (shift.StartMinute is < 0 or >= DayMinutes || shift.EndMinute is < 0 or > DayMinutes ||
                shift.StartMinute == shift.EndMinute || shift.Units <= 0)
                throw new ArgumentException("Each shift must have a valid start, a different end and positive units.",nameof(shifts));
            Add(shift.StartMinute,shift.Units);
            Add(shift.EndMinute,-shift.Units);
            if (shift.EndMinute < shift.StartMinute) Add(0,shift.Units);
        }
        var levels = new List<(int At, int Units)>();
        long units = 0;
        foreach (var (minute, difference) in changes)
        {
            if (minute == DayMinutes) break;
            units += difference;
            if (units > int.MaxValue) throw new ArgumentException("Overlapping shifts exceed the maximum resource capacity.",nameof(shifts));
            levels.Add((minute,(int)units));
        }
        AtTimeZero = levels.Last(level => level.At <= clockStartMinute).Units;
        MaximumUnits = levels.Max(level => level.Units);
        if (MaximumUnits < 1) throw new ArgumentException("At least one resource unit must be available during the day.",nameof(shifts));
        Transitions = [..levels.Where((level,index) => level.Units != levels[(index+levels.Count-1)%levels.Count].Units)
            .Select(level =>
            {
                int elapsed = (level.At-clockStartMinute+DayMinutes)%DayMinutes;
                return ((elapsed == 0 ? DayMinutes : elapsed)*MinuteTicks,level.Units);
            }).OrderBy(level => level.Item1)];
    }
}
