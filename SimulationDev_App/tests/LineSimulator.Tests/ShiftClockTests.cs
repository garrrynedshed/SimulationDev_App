using LineSimulator.Engine;
using LineSimulator.Model;
using System.Collections.Immutable;
using System.Text.Json;

namespace LineSimulator.Tests;

internal static class ShiftClockTests
{
    private static readonly ShiftSet Roster = new("roster", "Daily shifts",
        [new("day", "Day", 360, 840), new("evening", "Evening", 840, 1320), new("night", "Night", 1320, 360)]);

    private sealed class Trace : ISimulationListener
    {
        internal Simulation Simulation { private get; set; } = null!;
        internal readonly List<(string Event, long Time, ClockReading? Clock)> Events = [];
        internal readonly List<(string Source, long Created, string Exit)> Exits = [];

        public void WorkStarted(Part part, Process at, long microseconds) => Events.Add(("Work started", microseconds, Simulation.Clock));
        public void PartCreated(Part part, LineSimulator.Engine.Element at, long microseconds) => Events.Add(("Created", microseconds, Simulation.Clock));
        public void PartMoved(Part part, LineSimulator.Engine.Element from, IReadOnlyList<PassThrough> through,
            LineSimulator.Engine.Element to, long microseconds)
        {
            if (to is Dispose) Exits.Add((part.CreateKey, part.CreatedAt, to.Key));
        }
    }

    private static ModelTests.Builder Model(string clockStart, out string clock)
    {
        var model = new ModelTests.Builder();
        Check.Same("Save a full-day shift set including an overnight shift", (string?)null, model.Editor.SaveShiftSet(Roster));
        model.Editor.SetValue(Editor.SettingsId, "scheduleClockStart", Value.Choice(clockStart));
        clock = model.Add("shiftClock", "Routing clock", ("shiftSet", Roster.Id, ""));
        return model;
    }

    internal static void Run()
    {
        Check.Title("Shift sets and clock routing");
        ClockBoundaries();
        RoutingAndStaffing();
        BlockedChoice();
        TraceParity();
        PersistenceAndValidation();
    }

    private static string Arrival(ModelTests.Builder model, string name, double seconds, bool firstAtZero = true) =>
        model.Add("create", name, ("arrivals", "distribution", ""), ("firstArrival", firstAtZero ? "zero" : "interval", ""), ("interval", seconds, "s"));

    private static void ClockBoundaries()
    {
        var model = Model("21:59", out _);
        model.Line(Arrival(model, "No arrivals", 172800, false), model.Add("dispose", "Unused exit"));
        var doc = model.Doc(48, 0, 2);
        Check.Same("Valid shift control path needs no entity wires", 0, Checker.Check(doc).Count);
        var starts = new[] { (0L, 21, "Evening"), (59_999_999L, 21, "Evening"), (60_000_000L, 22, "Night"),
            (7_259_999_999L, 23, "Night"), (7_260_000_000L, 0, "Night"),
            (28_859_999_999L, 5, "Night"), (28_860_000_000L, 6, "Day"), (86_460_000_000L, 22, "Night") };
        foreach (var (tick, hour, shift) in starts)
        {
            var sim = Experiment.Build(doc, 0);
            sim.Run(0, tick / 1e6);
            Check.That($"Clock at {tick} µs with no arrivals is hour {hour}, {shift}",
                Equals(sim.Variables["Clock.Hour"], (double)hour) && Equals(sim.Variables["Clock.Shift"], shift) && sim.Created == 0 && sim.Disposed == 0);
        }
        var nextRepeat = Experiment.Build(doc, 1);
        nextRepeat.Run(0, 0);
        Check.Same("Each replication initializes its shift at time zero", (ClockReading?)new ClockReading(21, "evening", "Evening"), nextRepeat.Clock);
    }

    private static void RoutingAndStaffing()
    {
        var model = Model("21:59", out _);
        var arrivals = Arrival(model, "Every minute", 60);
        var byDay = model.Add("decide", "Day shift", ("decideMode", "shift", ""), ("shiftMember", "day", ""));
        var byShift = model.Add("decide", "Night shift", ("decideMode", "shift", ""), ("shiftMember", "night", ""));
        var byHour = model.Add("decide", "Midnight hours", ("decideMode", "hour", ""), ("hourStart", 23, ""), ("hourEnd", 1, ""));
        var byFormula = model.Add("decide", "Confirm globals", ("decideMode", "formula", ""),
            ("condition", "Clock.Hour = 0 AND Clock.Shift = \"Night\"", ""));
        var evening = model.Add("dispose", "Evening exit");
        var day = model.Add("dispose", "Day exit");
        var night = model.Add("dispose", "Early night exit");
        var notMidnight = model.Add("dispose", "Before midnight exit");
        var midnight = model.Add("dispose", "Midnight exit");
        model.Line(arrivals, byDay, day);
        model.Editor.Connect(byDay, 1, byShift);
        model.Line(byShift, byHour, byFormula, midnight);
        model.Editor.Connect(byShift, 1, evening);
        model.Editor.Connect(byHour, 1, night);
        model.Editor.Connect(byFormula, 1, notMidnight);

        var staffArrival = Arrival(model, "Waits for staff", 86400);
        var staff = model.Add("resource", "Independent staff", ("count", 0, ""), ("staffingSchedule", "22:00-23:00 1", ""));
        var work = model.Add("process", "Work when staffed", ("resource", staff, ""), ("work", 1, "s"));
        model.Line(staffArrival, work, model.Add("dispose", "Work exit"));
        var morningArrival = Arrival(model, "Waits for morning staff", 86400);
        var morningStaff = model.Add("resource", "Morning staff", ("count", 0, ""), ("staffingSchedule", "06:00-07:00 1", ""));
        var morningWork = model.Add("process", "Morning work", ("resource", morningStaff, ""), ("work", 1, "s"));
        model.Line(morningArrival, morningWork, model.Add("dispose", "Morning work exit"));
        var doc = model.Doc(9, 0, 1);
        Check.Same("Shift, hour and formula Decide routes all validate", 0, Checker.Check(doc).Count);
        var trace = new Trace();
        var sim = Experiment.Build(doc, 0, trace);
        trace.Simulation = sim;
        sim.Run(0, 28_860);
        var shape = new Structure(doc);
        var tied = trace.Events.Where(item => item.Time == 60_000_000).ToArray();
        Check.That("Clock publishes before staffing-triggered work and the ordinary arrival at the same tick",
            tied.Select(item => item.Event).SequenceEqual(["Work started", "Created"]) &&
            tied.All(item => item.Clock == new ClockReading(22, "night", "Night")));
        bool RoutedAt(long tick, string exit) => trace.Exits.Contains((shape.KeyOf(arrivals), tick, shape.KeyOf(exit)));
        Check.That("Exact shift transition goes to the newly active shift", RoutedAt(0, evening) && RoutedAt(60_000_000, night));
        Check.That("Hour range wraps midnight and excludes its end", RoutedAt(3_660_000_000, notMidnight) &&
            RoutedAt(7_260_000_000, midnight) && RoutedAt(10_860_000_000, night));
        var morning = trace.Events.Where(item => item.Time == 28_860_000_000).ToArray();
        Check.That("At exactly 06:00, publish Day, start queued work, then route the arrival through the Day branch",
            morning.Select(item => item.Event).SequenceEqual(["Work started", "Created"]) &&
            morning.All(item => item.Clock == new ClockReading(6, "day", "Day")) && RoutedAt(28_860_000_000, day));
        Check.That("Clock adds no entities and leaves staffing independent", sim.Created == 484 && sim.Disposed == 483 && sim.Inside == 1 &&
            sim.Resources.Count(resource => resource.StaffedCapacity == 1) == 1);
    }

    private static void BlockedChoice()
    {
        var model = Model("21:58", out _);
        var arrival = Arrival(model, "Parts", 60);
        var decide = model.Add("decide", "Evening work", ("decideMode", "shift", ""), ("shiftMember", "evening", ""));
        var slow = model.Station("Slow station", 120);
        var yes = model.Add("dispose", "Chosen Yes exit");
        var no = model.Add("dispose", "Chosen No exit");
        model.Line(arrival, decide, slow, yes);
        model.Editor.Connect(decide, 1, no);
        var doc = model.Doc(1, 0, 1);
        var trace = new Trace();
        var sim = Experiment.Build(doc, 0, trace);
        trace.Simulation = sim;
        sim.Run(0, 240);
        var shape = new Structure(doc);
        Check.That("An already blocked Yes choice is kept through the shift change", trace.Exits.Contains((shape.KeyOf(arrival), 60_000_000, shape.KeyOf(yes))) &&
            trace.Exits.Contains((shape.KeyOf(arrival), 120_000_000, shape.KeyOf(no))));
    }

    private static void TraceParity()
    {
        var model = Model("21:59", out string clock);
        var arrival = Arrival(model, "Sparse arrivals", 7200);
        var staff = model.Add("resource", "Staffing changes at the shift boundary", ("count", 0, ""), ("staffingSchedule", "22:00-23:00 1", ""));
        var work = model.Add("process", "Work", ("resource", staff, ""), ("work", 1, "s"));
        model.Line(arrival, work, model.Add("dispose", "Exit"));
        var active = model.Doc(3, 0, 1);
        var inactive = active with { Elements = active.Elements.Remove(active.Find(clock)!) };
        var withClock = Experiment.Build(active, 0);
        var withoutClock = Experiment.Build(inactive, 0);
        var withTrace = withClock.RunWithAnimationTrace(0, 10_800);
        var withoutTrace = withoutClock.RunWithAnimationTrace(0, 10_800);
        Check.That("Staffing frames survive coincident clock updates", withTrace!.Frames.Any(frame => frame.Microseconds == 60_000_000));
        Check.That("Unused clock preserves the exact flow and staffing trace",
            JsonSerializer.Serialize(withoutTrace) == JsonSerializer.Serialize(withTrace));
        Check.Same("Unused clock preserves event count and simulation fingerprint", withoutClock.Fingerprint(), withClock.Fingerprint());
    }

    private static void PersistenceAndValidation()
    {
        var model = Model("21:59", out string clock);
        var arrival = Arrival(model, "Parts", 60);
        model.Line(arrival, model.Add("dispose", "Exit"));
        var doc = model.Doc(1, 0, 1);
        var original = new Structure(doc);
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Shift sets round trip with stable member IDs and clock association", reopened.ShiftSets.Single().Members.SequenceEqual(Roster.Members) &&
            reopened.Find(clock)?.Choice("shiftSet") == Roster.Id && new Structure(reopened).Signature == original.Signature);
        Check.That("Old model defaults to no shift catalog or clock", ModelFile.OpenSample() is { ShiftSets.Count: 0 } old &&
            !ModelFile.Write(old).Contains("shiftSets", StringComparison.Ordinal));
        Check.Same("Shift Clock is unique", clock, model.Editor.Add("shiftClock", 10, 10));
        Check.That("An overlapping shift set is rejected", model.Editor.SaveShiftSet(Roster with
            { Members = Roster.Members.SetItem(1, Roster.Members[1] with { StartMinute = 839 }) })?.Contains("overlap") == true);
        Check.That("A coverage gap is rejected", model.Editor.SaveShiftSet(Roster with
            { Members = Roster.Members.SetItem(1, Roster.Members[1] with { StartMinute = 841 }) })?.Contains("cover") == true);
        Check.That("A referenced set cannot be deleted", model.Editor.RemoveShiftSet(Roster.Id) != null);
        model.Editor.SaveShiftSet(Roster with { Name = "Display name", Members = Roster.Members.Reverse().ToImmutableArray() });
        Check.Same("Display-only set rename and row order preserve run signature", original.Signature, new Structure(model.Editor.Doc).Signature);
        model.Editor.SaveShiftSet(Roster with { Members = Roster.Members.SetItem(1, Roster.Members[1] with { Name = "Swing" }) });
        var changed = new Structure(model.Editor.Doc);
        Check.That("A shift state edit invalidates results while preserving flow RNG keys", original.Signature != changed.Signature &&
            original.KeyOf(arrival) == changed.KeyOf(arrival));
        model.Editor.Undo();
        Check.Same("Undo restores the clock behavior", original.Signature, new Structure(model.Editor.Doc).Signature);
        model.Editor.Locked = true;
        Check.That("Shift set edits respect the run lock", model.Editor.SaveShiftSet(Roster with { Name = "Locked" }) != null);
    }
}
