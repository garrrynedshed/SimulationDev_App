using System.Collections.Immutable;
using System.Text.Json.Nodes;
using LineSimulator.Engine;

namespace LineSimulator.Model;

public sealed record ShiftMember(string Id, string Name, int StartMinute, int EndMinute);

public sealed record ShiftSet(string Id, string Name, ImmutableArray<ShiftMember> Members)
{
    internal ShiftMember[] Day()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name))
            throw new FormatException("Enter a name for the shift set.");
        if (Members.IsDefaultOrEmpty) throw new FormatException("Add at least one shift.");
        var day = new ShiftMember[1440];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in Members)
        {
            if (string.IsNullOrWhiteSpace(member.Id) || !ids.Add(member.Id) ||
                string.IsNullOrWhiteSpace(member.Name) || !names.Add(member.Name.Trim()))
                throw new FormatException("Each shift needs a distinct name and ID.");
            int start = member.StartMinute, end = member.EndMinute;
            if (start is < 0 or >= 1440 || end is < 0 or > 1440 || start == end)
                throw new FormatException($"Shift '{member.Name}' needs different start and end times. Use 00:00–24:00 for all day.");
            if (end < start) end += 1440;
            for (int minute = start; minute < end; minute++)
            {
                int slot = minute % 1440;
                if (day[slot] != null)
                    throw new FormatException($"Shifts '{day[slot].Name}' and '{member.Name}' overlap at {slot / 60:00}:{slot % 60:00}.");
                day[slot] = member;
            }
        }
        int gap = Array.FindIndex(day, member => member == null);
        if (gap >= 0) throw new FormatException($"The shift set must cover the full day. No shift covers {gap / 60:00}:{gap % 60:00}.");
        return day;
    }

    internal static ShiftSet? Active(ModelDoc doc) => doc.Elements.FirstOrDefault(e => e.Type == ElementTypes.ShiftClock) is { } clock
        ? doc.ShiftSets.Find(set => set.Id == clock.Choice("shiftSet")) : null;

    internal void SetClock(Simulation sim, int startMinute)
    {
        var day = Day();
        var readings = new ClockReading[day.Length];
        for (int minute = 0; minute < readings.Length; minute++)
            readings[minute] = new(minute / 60, day[minute].Id, day[minute].Name);
        sim.ConfigureShiftClock(readings, startMinute);
    }

    internal static bool InHourRange(int hour, int start, int end) =>
        start < end ? hour >= start && hour < end : hour >= start || hour < end;

    internal static JsonArray Write(IEnumerable<ShiftSet> sets) => new([.. sets.Select(set => new JsonObject
    {
        ["id"] = set.Id, ["name"] = set.Name,
        ["members"] = new JsonArray([.. set.Members.Select(member => new JsonObject
        {
            ["id"] = member.Id, ["name"] = member.Name, ["startMinute"] = member.StartMinute, ["endMinute"] = member.EndMinute
        })])
    })]);

    internal static ImmutableList<ShiftSet> Read(JsonNode? node)
    {
        var sets = ImmutableList.CreateBuilder<ShiftSet>();
        foreach (var setNode in node!.AsArray())
        {
            var set = Fields(setNode, "id", "name", "members");
            var members = set["members"]!.AsArray().Select(memberNode =>
            {
                var member = Fields(memberNode, "id", "name", "startMinute", "endMinute");
                return new ShiftMember((string)member["id"]!, (string)member["name"]!, (int)member["startMinute"]!, (int)member["endMinute"]!);
            });
            sets.Add(new((string)set["id"]!, (string)set["name"]!, [.. members]));
        }
        if (sets.DistinctBy(set => set.Id).Count() != sets.Count ||
            sets.Select(set => set.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != sets.Count)
            throw new FormatException("Duplicate shift set ID or name.");
        foreach (var set in sets) set.Day();
        return sets.ToImmutable();
    }

    private static JsonObject Fields(JsonNode? node, params string[] fields)
    {
        var obj = node!.AsObject();
        if (obj.Count != fields.Length || fields.Any(field => obj[field] == null))
            throw new FormatException("Invalid shift set fields.");
        return obj;
    }
}

public sealed partial class Editor
{
    public string? SaveShiftSet(ShiftSet set)
    {
        if (Locked) return "Stop the run before editing shift sets.";
        if (set.Members.IsDefault) return "Add at least one shift.";
        set = set with { Name = set.Name.Trim(), Members = [.. set.Members.Select(member => member with { Name = member.Name.Trim() })] };
        try { set.Day(); }
        catch (FormatException ex) { return ex.Message; }
        if (Doc.ShiftSets.Any(other => other.Id != set.Id && other.Name.Equals(set.Name, StringComparison.OrdinalIgnoreCase)))
            return "A shift set already has that name.";
        var existing = Doc.ShiftSets.Find(other => other.Id == set.Id);
        if (existing != null && ShiftSet.Active(Doc)?.Id == set.Id && Doc.Elements.Any(e => e.Type == ElementTypes.Decide &&
            e.Choice("decideMode") == "shift" && existing.Members.Any(member => member.Id == e.Choice("shiftMember")) &&
            !set.Members.Any(member => member.Id == e.Choice("shiftMember"))))
            return "A Decide block uses a shift you are removing. Change the block first.";
        if (existing != null && existing.Name == set.Name && existing.Members.SequenceEqual(set.Members)) return null;
        Set(Doc with { ShiftSets = existing == null ? Doc.ShiftSets.Add(set) : Doc.ShiftSets.Replace(existing, set) });
        return null;
    }

    public string? RemoveShiftSet(string id)
    {
        if (Locked) return "Stop the run before editing shift sets.";
        if (Doc.Elements.Any(e => e.Type == ElementTypes.ShiftClock && e.Choice("shiftSet") == id))
            return "The Shift Clock uses this set. Choose another set first.";
        if (Doc.ShiftSets.Find(set => set.Id == id) is { } existing)
            Set(Doc with { ShiftSets = Doc.ShiftSets.Remove(existing) });
        return null;
    }
}
