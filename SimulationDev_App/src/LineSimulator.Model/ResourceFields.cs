using System.Globalization;
using System.Text.RegularExpressions;
using LineSimulator.Engine;

namespace LineSimulator.Model;

internal static class ResourceFields
{
    private static readonly Regex Shift = new(@"^([0-9]{2}:[0-9]{2})\s*-\s*([0-9]{2}:[0-9]{2})\s+([0-9]+)$",
        RegexOptions.CultureInvariant);

    internal static int ClockStart(ModelDoc doc)
    {
        string clock = doc.Settings.GetValueOrDefault("scheduleClockStart",Value.Blank).Text.Trim();
        return clock == "" ? 0 : ClockMinute(clock,false);
    }

    private static int ClockMinute(string clock, bool allowEndOfDay) =>
        allowEndOfDay && clock == "24:00" ? 1440
        : TimeOnly.TryParseExact(clock,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time)
            ? time.Hour*60+time.Minute
            : throw new FormatException("Use a 24-hour HH:mm time. Only a shift end may be 24:00.");

    internal static DailyResourceSchedule? Staffing(Element element, int clockStart)
    {
        var lines = element.Choice("staffingSchedule").Split('\n');
        var shifts = new List<ResourceShift>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            try
            {
                var match = Shift.Match(lines[i].Trim());
                if (!match.Success || !int.TryParse(match.Groups[3].Value,NumberStyles.None,CultureInfo.InvariantCulture,out int units) ||
                    units is < 1 or > 1_000_000)
                    throw new FormatException("Enter a shift as HH:mm-HH:mm units, with 1 to 1,000,000 units.");
                int start = ClockMinute(match.Groups[1].Value,false), end = ClockMinute(match.Groups[2].Value,true);
                if (start == end) throw new FormatException("Shift start and end must differ. Use 00:00-24:00 for all day.");
                shifts.Add(new(start,end,units));
            }
            catch (FormatException ex) { throw new FormatException($"Shift line {i+1}: {ex.Message}"); }
        }
        if (shifts.Count == 0) return null;
        DailyResourceSchedule schedule;
        try { schedule = new((int)(element["count"].Number ?? 0),shifts,clockStart); }
        catch (ArgumentException ex) { throw new FormatException(ex.Message,ex); }
        if (schedule.MaximumUnits > 1_000_000) throw new FormatException("Overlapping shifts and base units must total 1,000,000 units or fewer.");
        return schedule;
    }

    // A Process that only works, without a resource, ignores resources entered for another action.
    private static string[][] Additional(Element element) => !ProcessActions.UsesResource(element) ? []
        : element.Choice("additionalResources").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2, StringSplitOptions.TrimEntries)).ToArray();

    internal static IEnumerable<string> AdditionalIds(Element element) => Additional(element).Select(parts => parts[0]);

    internal static string AdditionalUnitSignature(Element element) =>
        string.Join(",", Additional(element).Select(parts => parts.Length == 1 ? "1" : parts[1]));

    internal static (string Id, int Units)[] AdditionalRequests(Element element)
    {
        return Additional(element).Select(parts =>
        {
            if (parts.Length == 1) return (parts[0], 1);
            if (int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int units) && units > 0)
                return (parts[0], units);
            throw new FormatException($"For resource '{parts[0]}', enter a positive whole number after the colon.");
        }).ToArray();
    }

    internal static int Units(Element element) => (int)(element["units"].Number ?? 1);
}
