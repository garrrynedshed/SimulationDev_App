using System.Globalization;
using System.Text.RegularExpressions;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's Create options: arrivals by formula or by a daily schedule, parts per arrival, a limit on arrivals, and the
/// entity type of the parts.
public static class CreateArrivals
{
    public const string Formula = "formula", Schedule = "schedule";
    public const string ScheduleField = "arrivalSchedule", PerArrival = "perArrival", Max = "maxArrivals", EntityType = "entityType";
    private const int DayMinutes = 1440;
    private const long MinuteMicroseconds = 60_000_000, DayMicroseconds = DayMinutes * MinuteMicroseconds;
    private static readonly Regex Period = new(@"^([0-9]{2}:[0-9]{2})\s*-\s*([0-9]{2}:[0-9]{2})\s+([0-9]+(?:\.[0-9]+)?)$",
        RegexOptions.CultureInvariant);

    /// True if the Create has no limit on arrivals: Max Arrivals is blank, or Arena's "Infinite".
    public static bool Unlimited(Element create) =>
        create.Choice(Max).Trim() is var most && (most == "" || most.Equals("Infinite", StringComparison.OrdinalIgnoreCase));

    /// Arrivals per hour in each minute of the day, from midnight. Each line is a period, HH:mm-HH:mm, then the arrivals
    /// per hour. A period may cross midnight, and periods that overlap add up. A minute in no period has no arrivals.
    public static double[] PerHourByMinute(Element create)
    {
        var perHour = new double[DayMinutes];
        string[] lines = create.Choice(ScheduleField).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            try
            {
                var match = Period.Match(lines[i].Trim());
                if (!match.Success)
                    throw new FormatException("Enter a period as HH:mm-HH:mm then arrivals per hour, such as 08:00-12:00 30. Use a decimal point.");
                double rate = double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                if (rate > 1_000_000) throw new FormatException("Enter at most 1,000,000 arrivals per hour.");
                int start = Minute(match.Groups[1].Value, false), end = Minute(match.Groups[2].Value, true);
                if (start == end) throw new FormatException("The start and end must differ. Use 00:00-24:00 for the whole day.");
                int length = end > start ? end - start : end + DayMinutes - start;
                for (int m = 0; m < length; m++) perHour[(start + m) % DayMinutes] += rate;
            }
            catch (FormatException ex) { throw new FormatException($"Line {i + 1}: {ex.Message}"); }
        }
        if (perHour.All(rate => rate == 0)) throw new FormatException("Enter at least one period in which parts arrive, such as 08:00-17:00 20.");
        return perHour;
    }

    private static int Minute(string clock, bool end) =>
        end && clock == "24:00" ? DayMinutes
        : TimeOnly.TryParseExact(clock, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.Hour * 60 + time.Minute
        : throw new FormatException("Use 24-hour HH:mm times. Only the end of a period may be 24:00.");

    /// The time to each next arrival of random arrivals whose rate changes minute by minute (a nonstationary Poisson
    /// process). An exponential number of expected arrivals, with mean 1, is used up as the rates allow. This is exact,
    /// because the rate does not change within a minute.
    /// <param name="clockStart">The minute of the day at which the simulation starts.</param>
    /// <param name="factor">Shortens the time between arrivals: the rates are divided by it.</param>
    internal static Func<long> Gaps(Simulation sim, string key, double[] perHourByMinute, int clockStart, double factor)
    {
        var rng = sim.Stream(key);
        double[] perSecond = [.. perHourByMinute.Select(rate => rate / 3600 / factor)];
        double perDay = perSecond.Sum() * 60;
        return () =>
        {
            double need = -Math.Log(1 - rng.NextUnit()), elapsed = 0;
            long position = (clockStart * MinuteMicroseconds + sim.Now) % DayMicroseconds;
            int minute = (int)(position / MinuteMicroseconds);
            double left = (MinuteMicroseconds - position % MinuteMicroseconds) / 1e6;
            while (perSecond[minute] == 0 || perSecond[minute] * left < need)
            {
                need -= perSecond[minute] * left;
                elapsed += left;
                left = 60;
                if (++minute < DayMinutes) continue;
                // Whole days need not be walked minute by minute.
                minute = 0;
                double days = Math.Floor(need / perDay);
                need = Math.Max(0, need - days * perDay);
                elapsed += days * 86_400;
            }
            elapsed += need / perSecond[minute];
            // An arrival beyond the clock's range never comes.
            return elapsed < (long.MaxValue - sim.Now) / 1e6 ? Simulation.ToMicroseconds(elapsed) : long.MaxValue - sim.Now;
        };
    }
}
