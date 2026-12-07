using LineSimulator.Engine;
using LineSimulator.Model;
using static LineSimulator.Tests.AdvancedTransferTests;

namespace LineSimulator.Tests;

/// Arena's Enter and Leave: a location with an unload time that gives back what brought the part, and a way out that
/// takes a resource, a transporter unit or space on a conveyor, waits a load time, and sends the part on.
internal static class EnterLeaveTests
{
    internal static void Run()
    {
        Check.Title("Advanced Transfer: Enter and Leave");
        Transporters();
        Porter();
        Conveyor();
        Connected();
        Places();
        Problems();
    }

    private static string Enter(ModelTests.Builder b, string name, string giveBack = EnterLeaveBlocks.None, string what = "", double unload = 0)
    {
        string id = b.Add(ElementTypes.Enter, name, (EnterLeaveBlocks.Unload, unload, "s"), (EnterLeaveBlocks.TransferIn, giveBack, ""));
        string field = giveBack switch { ElementTypes.Free => TransporterBlocks.Carrier, ElementTypes.Exit => ConveyorBlocks.Belt, _ => EnterLeaveBlocks.Resource };
        if (what != "") b.Editor.SetValue(id, field, Value.Choice(what));
        return id;
    }

    private static string Leave(ModelTests.Builder b, string name, string take, string what, string connect, string to = "", double load = 0)
    {
        string id = b.Add(ElementTypes.Leave, name, (EnterLeaveBlocks.TransferOut, take, ""), (EnterLeaveBlocks.ConnectType, connect, ""),
            (EnterLeaveBlocks.Load, load, "s"));
        string? field = take switch
        {
            ElementTypes.Seize => EnterLeaveBlocks.Resource,
            ElementTypes.Request => TransporterBlocks.Carrier,
            ElementTypes.Access => ConveyorBlocks.Belt,
            _ => connect switch { ElementTypes.Transport => TransporterBlocks.Carrier, ElementTypes.Convey => ConveyorBlocks.Belt, _ => null }
        };
        if (field != null && what != "") b.Editor.SetValue(id, field, Value.Choice(what));
        if (to != "") b.Editor.SetValue(id, TransferBlocks.Destination, Value.Choice(to));
        return id;
    }

    /// Two parts, at 0 s and after the gap.
    private static string TwoParts(ModelTests.Builder b, double gap)
    {
        string parts = b.Add("create", "Parts", ("arrivals", "distribution", ""), ("interval", gap, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(parts, CreateArrivals.Max, Value.Choice("2"));
        return parts;
    }

    private static double Measure(RunResult result, ModelDoc doc, MeasureKind kind, string id) =>
        result.Measures.FirstOrDefault(m => m.Kind == kind && m.Key == new Structure(doc).KeyOf(id))?.Value.Mean ?? double.NaN;

    private static void Transporters()
    {
        // A truck at 1 m/s waits at the dock, 60 m from the store. Parts come to the dock at 0 s and 20 s. The Leave asks for
        // the truck, loads the part for 10 s and takes it to the store, where the Enter unloads it for 5 s and frees the truck.
        var b = new ModelTests.Builder();
        string dock = b.Add(ElementTypes.Location, "Dock");
        string store = Enter(b, "Store", ElementTypes.Free, unload: 5);
        string truck = Truck(b, "Truck", 1, dock, "Dock | Store | 60");
        b.Editor.SetValue(store, TransporterBlocks.Carrier, Value.Choice(truck));
        string load = Leave(b, "Load it", ElementTypes.Request, truck, ElementTypes.Transport, store, 10);
        b.Line(TwoParts(b, 20), dock, load);
        b.Line(store, Tally(b, "Delivered", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Leave that requests a truck and an Enter that frees it are ready, with nothing connected after the Leave");
        var sim = Hour(doc);
        // The first part has the truck at once: loaded at 10 s, at the store at 70 s, unloaded at 75 s. The second waits for
        // the truck from 20 s until it is freed at the store at 75 s. It drives back empty, loads the part from 135 s, and
        // delivers it at 210 s.
        Check.That("The truck loads, carries and unloads each part, and comes back for the second: delivered at 75 s and 210 s",
            sim.Statistics.Tally("Delivered") is { Count: 2, Minimum: 75, Maximum: 210 }, Show(sim.Statistics.Tally("Delivered")));
        var fleet = sim.Transporters.Single();
        Check.That("The Enter freed the truck, which stays at the store", fleet.Busy == 0 && fleet.Units[0].Place?.Key == new Structure(doc).KeyOf(store),
            $"{fleet.Busy} busy, at {fleet.Units[0].Place?.Key}");

        var result = Experiment.Run(doc);
        Check.That("Loading and unloading count as transfer time, with the wait for the truck and the rides: 75 s and 190 s",
            result.Entities.FirstOrDefault()?.TransferSeconds?.Mean is { } transfer && Math.Abs(transfer - 132.5) < 1e-9,
            $"{result.Entities.FirstOrDefault()?.TransferSeconds?.Mean}");
        var structure = new Structure(doc);
        string wait = $"measure/{MeasureKind.UnitWaitSeconds}/{structure.KeyOf(load)}";
        Check.That("The wait for the truck is the Leave's, under its name: 0 s and 55 s, so 27.5 s",
            Measure(result, doc, MeasureKind.UnitWaitSeconds, load) == 27.5 && RunResponses.Name(structure, wait).StartsWith("Load it: "),
            $"{Measure(result, doc, MeasureKind.UnitWaitSeconds, load)} s, {RunResponses.Name(structure, wait)}");
        Check.That("Enter and Leave survive saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == structure.Signature);
        string enterSays = EnterLeaveBlocks.Summary(doc.Find(store)!), leaveSays = EnterLeaveBlocks.Summary(doc.Find(load)!);
        Check.That("The canvas sums each up", enterSays == "Unload 5 s, frees its unit" && leaveSays == "Requests, load 10 s, transport",
            $"{enterSays}; {leaveSays}");
    }

    private static void Porter()
    {
        // A porter carries each part from the gate to the shop, 30 s away, and is free again there. Parts come at 0 s and 10 s.
        var b = new ModelTests.Builder();
        string porter = b.Add("resource", "Porter", ("count", 1, ""));
        string gate = b.Add(ElementTypes.Location, "Gate");
        string shop = Enter(b, "Shop", ElementTypes.Release, porter);
        string carry = Leave(b, "Carry", ElementTypes.Seize, porter, ElementTypes.Route, shop);
        b.Editor.SetValue(carry, TransferBlocks.RouteTime, new(30, "", "s"));
        b.Line(TwoParts(b, 10), gate, carry);
        b.Line(shop, Tally(b, "Done", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Leave that seizes a porter and an Enter that releases it are ready");
        Check.That("The second part waits for the porter until the first is at the shop: done at 30 s and 60 s",
            Hour(doc).Statistics.Tally("Done") is { Count: 2, Minimum: 30, Maximum: 60 }, Show(Hour(doc).Statistics.Tally("Done")));
        var result = Experiment.Run(doc);
        Check.That("The wait for the porter is the Leave's: 0 s and 20 s, so 10 s; the porter is busy until the run ends at 60 s",
            Measure(result, doc, MeasureKind.WaitSeconds, carry) == 10 && Math.Abs(Measure(result, doc, MeasureKind.ResourceBusy, porter) - 1) < 1e-9,
            $"{Measure(result, doc, MeasureKind.WaitSeconds, carry)} s; {Measure(result, doc, MeasureKind.ResourceBusy, porter)} busy");
    }

    private static void Conveyor()
    {
        // As in the conveyor checks: a belt from Load to End, 10 m long, with a place on the way. Three parts, each 2 cells
        // long, come at once, and a machine at the end works 15 s on each. A Leave gets each part on and conveys it, and the
        // Enter at the end takes it off.
        var b = new ModelTests.Builder();
        string load = b.Add(ElementTypes.Location, "Load");
        b.Add(ElementTypes.Location, "Midway");
        string end = Enter(b, "End", ElementTypes.Exit);
        string belt = Belt(b, "Belt", "Load | Midway | 4\nMidway | End | 6");
        b.Editor.SetValue(end, ConveyorBlocks.Belt, Value.Choice(belt));
        string ride = Leave(b, "Get on and ride", ElementTypes.Access, belt, ElementTypes.Convey, end);
        b.Editor.SetValue(ride, ConveyorBlocks.Cells, Value.Choice("2"));
        b.Line(Parts(b, 3), load, ride);
        b.Line(end, b.Station("Machine", 15), Tally(b, "Done", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Leave that gets on a belt and an Enter at its end that gets off are ready");
        Check.That("Each part goes into the machine as it is free, as with Access, Convey and Exit: done at 25 s, 40 s and 55 s",
            Hour(doc).Statistics.Tally("Done") is { Count: 3, Minimum: 25, Maximum: 55, Mean: 40 }, Show(Hour(doc).Statistics.Tally("Done")));
        Check.That("Once all are off, the belt is empty", Hour(doc).Conveyors.Single() is { Conveying: 0, LengthTaken: 0 });
    }

    private static void Connected()
    {
        // A Leave that goes on by its connection, after a load time of 20 s.
        var b = new ModelTests.Builder();
        string pack = Leave(b, "Pack", EnterLeaveBlocks.None, "", EnterLeaveBlocks.Connect, load: 20);
        b.Line(Parts(b, 1), pack, Tally(b, "Done", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Leave that goes on by its connection is ready");
        Check.That("The part goes on after the load time: at 20 s", Hour(doc).Statistics.Tally("Done") is { Count: 1, Mean: 20 },
            Show(Hour(doc).Statistics.Tally("Done")));
        b.Editor.SetValue(pack, EnterLeaveBlocks.ConnectType, Value.Choice(ElementTypes.Route));
        Check.That("Sent by a route instead, it has no exit, and asks for a location",
            b.Editor.Doc.Find(pack)!.To.Length == 0 && Fault(b.Editor.Doc, pack, TransferBlocks.Destination) == "Add a Location to the canvas, then choose it here.",
            Fault(b.Editor.Doc, pack, TransferBlocks.Destination) ?? "no fault");
        b.Editor.Undo();
        Check.That("Undone, it is connected again", b.Editor.Doc.Find(pack)!.To is [{ }]);
    }

    private static void Places()
    {
        // Parts of the type Paint are routed by a formula, Entity.Type, to an Enter named Paint, which unloads them for 4 s.
        var b = new ModelTests.Builder();
        string parts = Parts(b, 2);
        b.Editor.SetValue(parts, CreateArrivals.EntityType, Value.Choice("Paint"));
        string send = b.Add(ElementTypes.Route, "Send", (TransferBlocks.RouteTime, 10, "s"), (TransferBlocks.SendTo, TransferBlocks.ByFormula, ""));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("Entity.Type"));
        string paint = Enter(b, "Paint", unload: 4);
        b.Line(parts, Tally(b, "On the way", "NE(Paint)"), send);
        b.Line(paint, Tally(b, "At paint", "IF(Entity.Station == \"Paint\", TNOW, -1)"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Route by formula to an Enter is ready: an Enter is a location");
        var sim = Hour(doc);
        Check.That("Both parts arrive after the route and are unloaded together, at the Enter's name: at 14 s",
            sim.Statistics.Tally("At paint") is { Count: 2, Minimum: 14, Maximum: 14 }, Show(sim.Statistics.Tally("At paint")));
        Check.That("NE counts the parts on their way to an Enter: 0 and 1", sim.Statistics.Tally("On the way") is { Count: 2, Minimum: 0, Maximum: 1 },
            Show(sim.Statistics.Tally("On the way")));
        b.Editor.SetValue(send, TransferBlocks.SendTo, Value.Choice(TransferBlocks.ToLocation));
        b.Editor.SetValue(send, TransferBlocks.Destination, Value.Choice(paint));
        Check.That("A Route can name an Enter as its location", Fault(b.Editor.Doc, send, TransferBlocks.Destination) == null,
            Fault(b.Editor.Doc, send, TransferBlocks.Destination) ?? "no fault");
    }

    private static void Problems()
    {
        // A part at the dock goes to the store, which frees a truck. Each step adds or takes away something.
        var b = new ModelTests.Builder();
        string dock = b.Add(ElementTypes.Location, "Dock");
        string store = Enter(b, "Store", ElementTypes.Free);
        string truck = Truck(b, "Truck", 1, dock, "Dock | Store | 60");
        b.Editor.SetValue(store, TransporterBlocks.Carrier, Value.Choice(truck));
        string carry = Leave(b, "Carry", EnterLeaveBlocks.None, "", ElementTypes.Route, store);
        b.Editor.SetValue(carry, TransferBlocks.RouteTime, new(60, "", "s"));
        b.Line(Parts(b, 1), dock, carry);
        b.Line(store, b.Add("dispose", "Out"));
        string problem = Problem(b.Doc(1, 0, 1));
        Check.That("A part that reaches an Enter without the unit it should free stops the run, and says why, by the Enter's name",
            problem.Contains("Store: part 1 has no unit of Truck to free."), problem);
        b.Editor.SetValue(carry, EnterLeaveBlocks.ConnectType, Value.Choice(ElementTypes.Transport));
        b.Editor.SetValue(carry, TransporterBlocks.Carrier, Value.Choice(truck));
        problem = Problem(b.Doc(1, 0, 1));
        Check.That("So does a Leave that transports a part that has no unit", problem.Contains("Carry: part 1 has no unit of Truck."), problem);
        b.Editor.SetValue(carry, EnterLeaveBlocks.TransferOut, Value.Choice(ElementTypes.Request));
        Check.That("With a request first, the truck carries the part: 60 s of transfer",
            Experiment.Run(b.Doc(1, 0, 1)).Entities.FirstOrDefault()?.TransferSeconds?.Mean == 60,
            $"{Experiment.Run(b.Doc(1, 0, 1)).Entities.FirstOrDefault()?.TransferSeconds?.Mean} s");

        (string What, string Id, string Field, Action Change, string Expected)[] faults = [
            ("A request for a specific unit needs its number", carry, TransporterBlocks.Member,
                () => b.Editor.SetValue(carry, TransporterBlocks.Selection, Value.Choice(TransporterBlocks.SpecificMember)),
                "Enter the unit's number, such as 1, or a formula that gives it."),
            ("A Leave that sends parts on asks for its location", carry, TransferBlocks.Destination,
                () => b.Editor.SetValue(carry, TransferBlocks.Destination, Value.Blank), "Choose a Location."),
            ("An unload time cannot be below 0", store, EnterLeaveBlocks.Unload,
                () => b.Editor.SetValue(store, EnterLeaveBlocks.Unload, new(-1, "", "s")), "\"unload time\": enter 0 or more.")];
        foreach (var (what, id, field, change, expected) in faults)
        {
            change();
            Check.That(what, Fault(b.Editor.Doc, id, field) == expected, Fault(b.Editor.Doc, id, field) ?? "no fault");
        }

        var c = new ModelTests.Builder();
        string load = c.Add(ElementTypes.Location, "Load");
        c.Add(ElementTypes.Location, "End");
        string yard = Enter(c, "Yard");
        string belt = Belt(c, "Belt", "Load | End | 10");
        string ride = Leave(c, "Ride", ElementTypes.Access, belt, ElementTypes.Convey, yard);
        c.Line(Parts(c, 1), load, ride);
        c.Line(yard, c.Add("dispose", "Out"));
        Check.That("A Leave that conveys a part to a location off its belt is refused before the run",
            Fault(c.Doc(1, 0, 1), ride, TransferBlocks.Destination) == "Belt does not pass Yard. Choose a location on its segments.",
            Fault(c.Doc(1, 0, 1), ride, TransferBlocks.Destination) ?? "no fault");
    }
}
