using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Advanced Transfer: parts routed to locations (Arena's stations), by a Route or a PickStation, and by sequence.
internal static class AdvancedTransferTests
{
    internal static void Run()
    {
        Check.Title("Advanced Transfer: Route and Location");
        Routes();
        RouteWaitsForRoom();
        Check.Title("Advanced Transfer: Sequence");
        Sequences();
        Check.Title("Advanced Transfer: PickStation, and a location a formula names");
        PickStation();
        FormulaDestination();
        Check.Title("Advanced Transfer: transporters");
        Transporters();
        UnitRules();
        TransporterProblems();
        Check.Title("Advanced Transfer: conveyors");
        Conveyors();
        Accumulation();
        Loops();
        AgainstStepper();
        ConveyorProblems();
        StartAndStop();
    }

    internal static Simulation Hour(ModelDoc doc)
    {
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 3600);
        return sim;
    }
    internal static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }
    internal static string? Fault(ModelDoc doc, string id, string field) =>
        Checker.Check(doc).FirstOrDefault(p => p.Id == id)?.Faults.FirstOrDefault(f => f.Field == field)?.Fix;
    internal static string Show(Observations? o) => o == null ? "nothing" : $"{o.Count} values, {o.Minimum} to {o.Maximum}, {o.Mean} on average";
    internal static string Problem(ModelDoc doc) =>
        Check.Throws<RunProblemException>(() => Experiment.Run(doc))?.Problem.Text ?? "no problem";

    /// Parts that all arrive at time zero.
    internal static string Parts(ModelTests.Builder b, int count, string name = "Parts")
    {
        string parts = b.Add("create", name, ("arrivals", "distribution", ""), ("interval", 3600, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(parts, CreateArrivals.PerArrival, Value.Choice(count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        b.Editor.SetValue(parts, CreateArrivals.Max, Value.Choice("1"));
        return parts;
    }
    internal static string Tally(ModelTests.Builder b, string name, string expression) =>
        b.Add("record", name, ("recordType", RecordBlock.Expression, ""), ("expression", expression, ""));

    private static void Routes()
    {
        // Three parts set off at once, on a route of 10 s, to Paint.
        var b = new ModelTests.Builder();
        string parts = Parts(b, 3);
        string before = Tally(b, "On the way", "NE(Paint)");
        string route = b.Add(ElementTypes.Route, "To paint", (TransferBlocks.RouteTime, 10, "s"));
        string paint = b.Add(ElementTypes.Location, "Paint");
        b.Editor.SetValue(route, TransferBlocks.Destination, Value.Choice(paint));
        b.Line(parts, before, route);
        b.Line(paint, Tally(b, "Arrived", "TNOW"), Tally(b, "At paint", "IF(Entity.Station == \"Paint\", 1, 0)"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Route to a Location is ready, with nothing connected after the Route");
        var sim = Hour(doc);
        Check.That("Each part arrives after the route time: 10 s", sim.Statistics.Tally("Arrived") is { Count: 3, Minimum: 10, Maximum: 10 },
            Show(sim.Statistics.Tally("Arrived")));
        Check.That("NE counts the parts on their way to a location: 0, 1 and 2, as the three set off",
            sim.Statistics.Tally("On the way") is { Count: 3, Minimum: 0, Maximum: 2, Mean: 1 }, Show(sim.Statistics.Tally("On the way")));
        Check.That("Entity.Station names the location a part has reached", sim.Statistics.Tally("At paint") is { Count: 3, Mean: 1 },
            Show(sim.Statistics.Tally("At paint")));
        var location = (Location)sim[new Structure(doc).KeyOf(paint)];
        Check.That("Once they have all arrived, none is on its way", location is { EnRoute: 0, Arrivals: 3 }, $"{location.EnRoute} on the way, {location.Arrivals} arrived");

        var result = Experiment.Run(doc);
        Check.That("Route time counts as transfer time", result.Entities.FirstOrDefault()?.TransferSeconds?.Mean is { } transfer && Math.Abs(transfer - 10) < 1e-9,
            $"{result.Entities.FirstOrDefault()?.TransferSeconds?.Mean}");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Routes and locations survive saving and opening", new Structure(reopened).Signature == new Structure(doc).Signature
            && reopened.Find(route)!.Choice(TransferBlocks.Destination) == paint);
        Check.That("A location's name is part of the model, since formulas and routes can name it",
            new Structure(doc with { Elements = [.. doc.Elements.Select(e => e.Id == paint ? e with { Name = "Dry" } : e)] }).Signature != new Structure(doc).Signature);

        b.Editor.SetValue(route, TransferBlocks.RouteTime, new(0, "", "s"));
        Check.That("A route can take no time, as Arena's Connect", Fault(b.Editor.Doc, route, TransferBlocks.RouteTime) == null
            && Hour(b.Doc(1, 0, 1)).Statistics.Tally("Arrived") is { Count: 3, Maximum: 0 });
        b.Editor.SetValue(route, TransferBlocks.Destination, Value.Blank);
        Check.That("A Route asks for its location", Fault(b.Editor.Doc, route, TransferBlocks.Destination) == "Choose a Location.",
            Fault(b.Editor.Doc, route, TransferBlocks.Destination) ?? "no fault");
        Check.That("A location that nothing sends parts to asks for one", Fault(b.Editor.Doc, paint, "in") == "Connect an element to it.",
            Fault(b.Editor.Doc, paint, "in") ?? "no fault");
    }

    private static void RouteWaitsForRoom()
    {
        // Two parts arrive at 10 s, before a machine that works 100 s on each.
        var b = new ModelTests.Builder();
        string parts = Parts(b, 2);
        string route = b.Add(ElementTypes.Route, "Aisle", (TransferBlocks.RouteTime, 10, "s"));
        string mill = b.Add(ElementTypes.Location, "Mill area");
        b.Editor.SetValue(route, TransferBlocks.Destination, Value.Choice(mill));
        b.Line(parts, route);
        b.Line(mill, b.Station("Mill", 100), Tally(b, "Done", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A route to a machine is ready");
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 50);
        var structure = new Structure(doc);
        var aisle = (Engine.Route)sim[structure.KeyOf(route)];
        var area = (Location)sim[structure.KeyOf(mill)];
        Check.That("At 50 s, the second part waits at the end of the route, still on its way, while the first is milled",
            aisle.Inside == 1 && area.EnRoute == 1, $"{aisle.Inside} in the route, {area.EnRoute} on the way");
        var done = Hour(doc).Statistics.Tally("Done");
        Check.That("It goes on when the machine is free: done at 110 s and 210 s", done is { Count: 2, Minimum: 110, Maximum: 210 }, Show(done));
    }

    private static void Sequences()
    {
        // Job A: the lathe for 5 s, the mill for 7 s, then out. Each step sets the work time; each route takes 1 s, then 2 s.
        var b = new ModelTests.Builder();
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Work number"));
        string parts = Parts(b, 1);
        string start = b.Add("assign", "Start", ("lines", "Entity.Sequence = \"Job A\"", ""));
        string go = b.Add(ElementTypes.Route, "Go", (TransferBlocks.SendTo, TransferBlocks.BySequence, ""), (TransferBlocks.RouteTime, 1, "s"));
        string next = b.Add(ElementTypes.Route, "Next", (TransferBlocks.SendTo, TransferBlocks.BySequence, ""), (TransferBlocks.RouteTime, 2, "s"));
        string job = b.Add(ElementTypes.Sequence, "Job A", (TransferBlocks.Steps, "Lathe | Work = 5\nMill | Work = 7\nExit", ""));
        string lathe = b.Add(ElementTypes.Location, "Lathe"), mill = b.Add(ElementTypes.Location, "Mill"), exit = b.Add(ElementTypes.Location, "Exit");
        string Machine(string name)
        {
            string id = b.Station(name, 1);
            b.Editor.SetValue(id, "cycleVaries", Value.Choice("formula"));
            b.Editor.SetValue(id, "cycle", new(null, "Work", "s"));
            return id;
        }
        b.Line(parts, start, go);
        b.Line(lathe, Machine("Turn"), next);
        b.Line(mill, Machine("Cut"), next);
        b.Line(exit, Tally(b, "Done", "TNOW"), Tally(b, "Steps", "Entity.Jobstep"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A part that follows a sequence is ready");
        var sim = Hour(doc);
        Check.That("The part follows Job A, with its work times: 1 + 5 + 2 + 7 + 2, so done at 17 s",
            sim.Statistics.Tally("Done") is { Count: 1, Mean: 17 }, Show(sim.Statistics.Tally("Done")));
        Check.That("Entity.Jobstep is 3 at the third step", sim.Statistics.Tally("Steps") is { Count: 1, Mean: 3 }, Show(sim.Statistics.Tally("Steps")));
        Check.That("Sequences survive saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == new Structure(doc).Signature);

        // Job A now ends at the mill; Job B is there so that a route by sequence can still reach the exit.
        b.Editor.SetValue(job, TransferBlocks.Steps, Value.Choice("Lathe | Work = 5\nMill | Work = 7"));
        string other = b.Add(ElementTypes.Sequence, "Job B", (TransferBlocks.Steps, "Exit", ""));
        Check.That("A part routed past the end of its sequence stops the run, and says why",
            Problem(b.Doc(1, 0, 1)).Contains("Next: part 1 has finished its sequence, Job A, which has 2 steps."), Problem(b.Doc(1, 0, 1)));
        b.Editor.SetValue(start, "lines", Value.Choice("Entity.Jobstep = 0"));
        Check.That("So does a part with no sequence", Problem(b.Doc(1, 0, 1)).Contains("Go: part 1 follows no sequence."), Problem(b.Doc(1, 0, 1)));
        b.Editor.SetValue(start, "lines", Value.Choice("Entity.Sequence = \"Job C\""));
        Check.That("And one whose sequence does not exist", Problem(b.Doc(1, 0, 1)).Contains("follows the sequence 'Job C', but no Sequence is named that."),
            Problem(b.Doc(1, 0, 1)));
        b.Editor.SetValue(start, "lines", Value.Choice("Entity.Sequence = 3"));
        Check.That("Entity.Sequence takes a name", Fault(b.Editor.Doc, start, "lines")?.Contains("Entity.Sequence takes the name of a Sequence") == true,
            Fault(b.Editor.Doc, start, "lines") ?? "no fault");
        b.Editor.SetValue(job, TransferBlocks.Steps, Value.Choice("Lathe\nDrill | Work = 2"));
        Check.That("A step at a location that does not exist is refused", Fault(b.Editor.Doc, job, TransferBlocks.Steps) == "Step 2: there is no location named 'Drill'.",
            Fault(b.Editor.Doc, job, TransferBlocks.Steps) ?? "no fault");
        b.Editor.SetValue(job, TransferBlocks.Steps, Value.Choice("Lathe | Weight = 2"));
        Check.That("So is an assignment to a name that is not declared", Fault(b.Editor.Doc, job, TransferBlocks.Steps)?.Contains("Unknown target 'WEIGHT'") == true,
            Fault(b.Editor.Doc, job, TransferBlocks.Steps) ?? "no fault");
        b.Editor.Remove(job);
        b.Editor.Remove(other);
        Check.That("A Route by sequence asks for a Sequence when there is none",
            Fault(b.Editor.Doc, go, TransferBlocks.SendTo)?.StartsWith("Add a Sequence") == true, Fault(b.Editor.Doc, go, TransferBlocks.SendTo) ?? "no fault");
    }

    private static void PickStation()
    {
        // Four parts at once, each to the side with fewer parts on their way: a tie goes to the first listed.
        var b = new ModelTests.Builder();
        string parts = Parts(b, 4);
        string pick = b.Add(ElementTypes.PickStation, "Choose", (TransferBlocks.Choices, "Left | NE(Left)\nRight | NE(Right)", ""), (TransferBlocks.RouteTime, 10, "s"));
        string left = b.Add(ElementTypes.Location, "Left"), right = b.Add(ElementTypes.Location, "Right");
        b.Line(parts, pick);
        string binLeft = b.Buffer("BinL", 10), binRight = b.Buffer("BinR", 10);
        b.Line(left, Tally(b, "Lefts", "TNOW"), binLeft, b.Add("dispose", "Out left"));
        b.Line(right, Tally(b, "Rights", "TNOW"), binRight, b.Add("dispose", "Out right"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A PickStation is ready");
        var sim = Hour(doc);
        Check.That("The smallest NE: left, right, left, right, each after the route time",
            sim.Statistics.Tally("Lefts") is { Count: 2, Minimum: 10 } && sim.Statistics.Tally("Rights") is { Count: 2, Maximum: 10 },
            $"{Show(sim.Statistics.Tally("Lefts"))}; {Show(sim.Statistics.Tally("Rights"))}");
        // A formula that reads an element by name, such as BinL.Count, reads whichever element has the name.
        b.Editor.SetValue(pick, TransferBlocks.Choices, Value.Choice("Left | NE(Left) + BinL.Count\nRight | NE(Right)"));
        Ready(b.Doc(1, 0, 1), "A PickStation formula can read an element by name");
        string before = new Structure(b.Doc(1, 0, 1)).Signature;
        b.Editor.Rename(binLeft, "Bin");
        b.Editor.Rename(binRight, "BinL");
        Check.That("When another element takes the name a PickStation formula reads, the results no longer match the model",
            new Structure(b.Doc(1, 0, 1)).Signature != before);
        b.Editor.Rename(binRight, "BinR");
        b.Editor.Rename(binLeft, "BinL");
        b.Editor.SetValue(pick, TransferBlocks.Choices, Value.Choice("Left | NE(Left)\nRight | NE(Right)"));
        b.Editor.SetValue(pick, TransferBlocks.PickRule, Value.Choice(TransferBlocks.Largest));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("The largest: all go left", sim.Statistics.Tally("Lefts")?.Count == 4 && sim.Statistics.Tally("Rights") is not { Count: > 0 },
            $"{Show(sim.Statistics.Tally("Lefts"))}; {Show(sim.Statistics.Tally("Rights"))}");
        b.Editor.SetValue(pick, TransferBlocks.Choices, Value.Choice("Left | NE(Left)\nMiddle | 0"));
        Check.That("A location that does not exist is refused", Fault(b.Editor.Doc, pick, TransferBlocks.Choices) == "Line 2: there is no location named 'Middle'.",
            Fault(b.Editor.Doc, pick, TransferBlocks.Choices) ?? "no fault");
        b.Editor.SetValue(pick, TransferBlocks.Choices, Value.Choice("Left | NE(Choose)"));
        Check.That("NE reads only a location", Fault(b.Editor.Doc, pick, TransferBlocks.Choices)?.Contains("NE(Choose): 'Choose' is not a Location.") == true,
            Fault(b.Editor.Doc, pick, TransferBlocks.Choices) ?? "no fault");
    }

    private static void FormulaDestination()
    {
        // Part 1 is for painting and part 2 for polishing; a Route sends each to the location named by its entity type.
        var b = new ModelTests.Builder();
        string parts = Parts(b, 2);
        string type = b.Add("assign", "Type", ("lines", "Entity.Type = IF(PartNumber == 1, \"Paint\", \"Polish\")", ""));
        string send = b.Add(ElementTypes.Route, "Send", (TransferBlocks.SendTo, TransferBlocks.ByFormula, ""));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("Entity.Type"));
        // As in Arena, Entity.Station is the destination from the moment a part sets off, so the route time can depend on it.
        b.Editor.SetValue(send, TransferBlocks.RouteTimeVaries, Value.Choice("formula"));
        b.Editor.SetValue(send, TransferBlocks.RouteTime, new(null, "IF(Entity.Station == \"Paint\", 5, 8)", "s"));
        string paint = b.Add(ElementTypes.Location, "Paint"), polish = b.Add(ElementTypes.Location, "Polish");
        b.Line(parts, type, send);
        b.Line(paint, Tally(b, "Painted", "TNOW"), b.Add("dispose", "Out painted"));
        b.Line(polish, Tally(b, "Polished", "TNOW"), b.Add("dispose", "Out polished"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Route to the location a formula names is ready");
        var sim = Hour(doc);
        Check.That("Each part goes to the location its entity type names, with a route time that depends on it: 5 s to Paint and 8 s to Polish",
            sim.Statistics.Tally("Painted") is { Count: 1, Mean: 5 } && sim.Statistics.Tally("Polished") is { Count: 1, Mean: 8 },
            $"{Show(sim.Statistics.Tally("Painted"))}; {Show(sim.Statistics.Tally("Polished"))}");
        b.Editor.SetValue(type, "lines", Value.Choice("Entity.Type = \"Sand\""));
        Check.That("A location name that does not exist stops the run, and says why",
            Problem(b.Doc(1, 0, 1)).Contains("Send: part 1 is sent to 'Sand', but no location is named that."), Problem(b.Doc(1, 0, 1)));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("PartNumber"));
        Check.That("The formula must give a name", Fault(b.Editor.Doc, send, TransferBlocks.DestinationFormula)?.Contains("Expected a text formula") == true,
            Fault(b.Editor.Doc, send, TransferBlocks.DestinationFormula) ?? "no fault");
    }

    // ---------------------------------------------------------------- transporters
    internal static string Truck(ModelTests.Builder b, string name, int units, string home, string distances)
    {
        string id = b.Add(ElementTypes.Transporter, name, (TransporterBlocks.Units, units, ""), (TransporterBlocks.Speed, 1, ""));
        b.Editor.SetValue(id, TransporterBlocks.Home, Value.Choice(home));
        b.Editor.SetValue(id, TransporterBlocks.Distances, Value.Choice(distances));
        return id;
    }
    private static string Ask(ModelTests.Builder b, string name, string truck, string rule = TransporterBlocks.Cyclical)
    {
        string id = b.Add(ElementTypes.Request, name, (TransporterBlocks.Selection, rule, ""));
        b.Editor.SetValue(id, TransporterBlocks.Carrier, Value.Choice(truck));
        return id;
    }
    private static string Carry(ModelTests.Builder b, string name, string truck, string to)
    {
        string id = b.Add(ElementTypes.Transport, name);
        b.Editor.SetValue(id, TransporterBlocks.Carrier, Value.Choice(truck));
        b.Editor.SetValue(id, TransferBlocks.Destination, Value.Choice(to));
        return id;
    }
    private static string Drop(ModelTests.Builder b, string name, string truck)
    {
        string id = b.Add(ElementTypes.Free, name);
        b.Editor.SetValue(id, TransporterBlocks.Carrier, Value.Choice(truck));
        return id;
    }
    /// One part, at the given time, of the given entity type.
    internal static string OnePart(ModelTests.Builder b, string name, double at, string type = "")
    {
        string id = at == 0 ? Parts(b, 1, name) : b.Add("create", name, ("arrivals", "distribution", ""), ("interval", at, "s"));
        b.Editor.SetValue(id, CreateArrivals.Max, Value.Choice("1"));
        if (type != "") b.Editor.SetValue(id, CreateArrivals.EntityType, Value.Choice(type));
        return id;
    }

    private static void Transporters()
    {
        // Places along a line: A at 0 m, B at 60, C at 100 and D at 130. One truck at 1 m/s, which starts at A.
        // Parts at A at 20 s and 40 s go to B. A part at C at 30 s goes to D.
        var b = new ModelTests.Builder();
        string a = b.Add(ElementTypes.Location, "A"), toB = b.Add(ElementTypes.Location, "B"), c = b.Add(ElementTypes.Location, "C"), d = b.Add(ElementTypes.Location, "D");
        string truck = Truck(b, "Truck", 1, a, "A | B | 60\nB | C | 40\nC | D | 30\nD | A | 130");
        string atA = b.Add("create", "Parts at A", ("arrivals", "distribution", ""), ("interval", 20, "s"));
        b.Editor.SetValue(atA, CreateArrivals.Max, Value.Choice("2"));
        string askA = Ask(b, "Ask at A", truck), askC = Ask(b, "Ask at C", truck), drop = Drop(b, "Drop", truck);
        b.Line(atA, a, Tally(b, "Busy", "NT(Truck) / MT(Truck)"), askA, Carry(b, "To B", truck, toB));
        b.Line(OnePart(b, "Part at C", 30), c, askC, Carry(b, "To D", truck, d));
        b.Line(toB, drop);
        b.Line(d, drop, Tally(b, "Delivered", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A truck that fetches and carries parts is ready");
        var sim = Hour(doc);
        // The truck takes the first part at once: at B at 80 s. Then it drives empty from B to C for the part that has waited
        // there since 30 s, and takes it to D: at 150 s. Then empty from D to A for the second part at A: at B at 340 s.
        Check.That("A truck fetches each part, waiting parts in turn, and carries it: delivered at 80 s, 150 s and 340 s",
            sim.Statistics.Tally("Delivered") is { Count: 3, Minimum: 80, Maximum: 340, Mean: 190 }, Show(sim.Statistics.Tally("Delivered")));
        Check.That("NT counts the busy trucks and MT all of them: as the parts at A ask, none is busy, then the only one is",
            sim.Statistics.Tally("Busy") is { Count: 2, Mean: 0.5 }, Show(sim.Statistics.Tally("Busy")));
        var fleet = sim.Transporters.Single();
        Check.That("Once every part is delivered, the truck is free where it dropped the last one: at B", fleet.Busy == 0 && fleet.Units[0].Place?.Key == new Structure(doc).KeyOf(toB),
            $"{fleet.Busy} busy, at {fleet.Units[0].Place?.Key}");
        var result = Experiment.Run(doc);
        Check.That("Waiting for the truck, its trip to the part and the ride count as transfer time: 60 s, 120 s and 300 s, so 160 s on average",
            result.Entities.FirstOrDefault()?.TransferSeconds?.Mean is { } transfer && Math.Abs(transfer - 160) < 1e-9, $"{result.Entities.FirstOrDefault()?.TransferSeconds?.Mean}");
        var structure = new Structure(doc);
        double Measure(MeasureKind kind, string id) => result.Measures.FirstOrDefault(m => m.Kind == kind && m.Key == structure.KeyOf(id))?.Value.Mean ?? double.NaN;
        // Nothing is left to happen once the last part is delivered, so the run ends there, at 340 s.
        Check.That("The results give the truck's use: busy from 20 s until the run ends at 340 s",
            Math.Abs(Measure(MeasureKind.TransporterBusy, truck) - 320.0 / 340) < 1e-9 && Math.Abs(Measure(MeasureKind.TransporterInUse, truck) - 320.0 / 340) < 1e-9,
            $"{Measure(MeasureKind.TransporterBusy, truck)} units busy, {Measure(MeasureKind.TransporterInUse, truck)} of its units");
        Check.That("And the wait at each Request: 0 s and 110 s at A, so 55 s, and 50 s at C, with a part waiting at A for 110 s of the 340 s",
            Measure(MeasureKind.UnitWaitSeconds, askA) == 55 && Measure(MeasureKind.UnitWaitSeconds, askC) == 50
            && Math.Abs(Measure(MeasureKind.PartsWaiting, askA) - 110.0 / 340) < 1e-9,
            $"{Measure(MeasureKind.UnitWaitSeconds, askA)} s and {Measure(MeasureKind.UnitWaitSeconds, askC)} s; {Measure(MeasureKind.PartsWaiting, askA)} waiting");
        Check.That("Transporters survive saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == new Structure(doc).Signature);

        // The second part at A goes first now: from B empty to A, then to B at 200 s. The part at C follows, at D at 270 s.
        b.Editor.SetValue(askA, TransporterBlocks.Priority, Value.Choice("1"));
        b.Editor.SetValue(askC, TransporterBlocks.Priority, Value.Choice("2"));
        var delivered = Hour(b.Doc(1, 0, 1)).Statistics.Tally("Delivered");
        Check.That("A lower priority goes first among waiting parts: delivered at 80 s, 200 s and 270 s",
            delivered is { Count: 3, Minimum: 80, Maximum: 270 } && Math.Abs(delivered.Mean!.Value - 550.0 / 3) < 1e-9, Show(delivered));
    }

    private static void UnitRules()
    {
        // Two trucks start at the dock. The first part takes truck 1 to the far end, 100 m away, and frees it there at 100 s.
        // At 200 s a part at the far end asks for a truck: truck 1 is there, and truck 2 is 100 m away at the dock.
        var b = new ModelTests.Builder();
        string dock = b.Add(ElementTypes.Location, "Dock"), far = b.Add(ElementTypes.Location, "Far"), gate = b.Add(ElementTypes.Location, "Gate");
        string trucks = Truck(b, "Trucks", 2, dock, "Dock | Far | 100\nFar | Gate | 100");
        string returning = b.Add("decide", "Returning?", ("decideMode", "formula", ""), ("condition", "Entity.Type == \"Return\"", ""));
        string call = Ask(b, "Call", trucks), drop = Drop(b, "Drop", trucks);
        b.Line(OnePart(b, "Load", 0, "Delivery"), dock, Ask(b, "Fetch", trucks, TransporterBlocks.PreferredOrder), Carry(b, "To far", trucks, far));
        b.Line(OnePart(b, "Return", 200, "Return"), far, returning, call, Carry(b, "To gate", trucks, gate));
        b.Editor.Connect(returning, 1, drop);
        b.Line(gate, Tally(b, "Back", "TNOW"), drop, b.Add("dispose", "Out"));
        Ready(b.Doc(1, 0, 1), "Two trucks for parts at two places are ready");
        double Back() => Hour(b.Doc(1, 0, 1)).Statistics.Tally("Back") is { Count: 1, Mean: { } at } ? at : double.NaN;
        foreach (var (rule, unit, expected, what) in new[] {
            (TransporterBlocks.Nearest, "", 300.0, "The nearest truck: the one already there, so the part is at the gate at 300 s"),
            (TransporterBlocks.Farthest, "", 400.0, "The farthest: the one at the dock, which first drives 100 m, so at the gate at 400 s"),
            (TransporterBlocks.Cyclical, "", 400.0, "The next in turn after truck 1: truck 2, so at 400 s"),
            (TransporterBlocks.PreferredOrder, "", 300.0, "The lowest-numbered free truck: truck 1, so at 300 s"),
            (TransporterBlocks.SpecificMember, "2", 400.0, "Truck 2, by number: at 400 s"),
            (TransporterBlocks.SpecificMember, "3 - 2", 300.0, "Truck 1, by a formula: at 300 s") })
        {
            b.Editor.SetValue(call, TransporterBlocks.Selection, Value.Choice(rule));
            b.Editor.SetValue(call, TransporterBlocks.Member, unit == "" ? Value.Blank : Value.Choice(unit));
            Check.That(what, Back() == expected, $"{Back()} s");
        }
        b.Editor.SetValue(call, TransporterBlocks.Selection, Value.Choice(TransporterBlocks.AtRandom));
        Check.That("Any free truck, at random: one of the two", Back() is 300 or 400, $"{Back()} s");

        b.Editor.SetValue(call, TransporterBlocks.Selection, Value.Choice(TransporterBlocks.SpecificMember));
        b.Editor.SetValue(call, TransporterBlocks.Member, Value.Blank);
        Check.That("A specific truck needs its number", Fault(b.Editor.Doc, call, TransporterBlocks.Member)?.StartsWith("Enter the unit's number") == true,
            Fault(b.Editor.Doc, call, TransporterBlocks.Member) ?? "no fault");
        b.Editor.SetValue(call, TransporterBlocks.Member, Value.Choice("3"));
        Check.That("A truck that does not exist stops the run, and says why", Problem(b.Doc(1, 0, 1)).Contains("Call: part 2 asks for unit 3 of Trucks, which has units 1 to 2."),
            Problem(b.Doc(1, 0, 1)));
        b.Editor.SetValue(call, TransporterBlocks.Selection, Value.Choice(TransporterBlocks.Nearest));
        b.Editor.SetValue(trucks, TransporterBlocks.Distances, Value.Choice("Dock | Far | 100"));
        Check.That("So does a trip with no distance", Problem(b.Doc(1, 0, 1)).Contains("Trucks: no distance is given between Far and Gate."), Problem(b.Doc(1, 0, 1)));
        foreach (var (lines, fix) in new[] {
            ("Dock | Yard | 5", "Line 1: there is no location named 'Yard'."),
            ("Dock | Dock | 5", "Line 1: give the distance between two different locations."),
            ("Dock | Far | -3", "Line 1: the distance must be a number of metres above 0."),
            ("Dock, Far, 100", "Line 1: enter two locations and the metres between them, such as Dock | Store | 40."),
            ("Dock | Far | 100\nFar | Dock | 90", "Line 2: line 1 already gives the distance between Far and Dock.") })
        {
            b.Editor.SetValue(trucks, TransporterBlocks.Distances, Value.Choice(lines));
            Check.That($"Distances \"{lines.Replace("\n", "; ")}\" are refused", Fault(b.Editor.Doc, trucks, TransporterBlocks.Distances) == fix,
                Fault(b.Editor.Doc, trucks, TransporterBlocks.Distances) ?? "no fault");
        }
    }

    private static void TransporterProblems()
    {
        // A part at A is carried to B. Each model leaves out one step.
        ModelDoc Model(bool location, bool request, bool free)
        {
            var b = new ModelTests.Builder();
            string a = b.Add(ElementTypes.Location, "A"), depot = b.Add(ElementTypes.Location, "Depot"), to = b.Add(ElementTypes.Location, "B");
            string truck = Truck(b, "Truck", 1, depot, "Depot | A | 10\nA | B | 60\nDepot | B | 50");
            var way = new List<string> { OnePart(b, "Part", 0) };
            if (location) way.Add(a);
            if (request) way.Add(Ask(b, "Ask", truck));
            way.Add(Carry(b, "Carry", truck, to));
            b.Line([.. way]);
            b.Line(free ? [to, Drop(b, "Drop", truck), b.Add("dispose", "Out")] : [to, b.Add("dispose", "Out")]);
            return b.Doc(1, 0, 1);
        }
        var whole = Model(true, true, true);
        Ready(whole, "A depot where the truck waits needs no connections, as no part goes there");
        Check.That("The truck drives from the depot to the part, then carries it", Experiment.Run(whole).Entities.FirstOrDefault()?.TransferSeconds?.Mean == 70,
            $"{Experiment.Run(whole).Entities.FirstOrDefault()?.TransferSeconds?.Mean} s of transfer");
        Check.That("A Transport without a Request stops the run, and says why",
            Problem(Model(true, false, true)).Contains("Carry: part 1 has no unit of Truck. Add a Request before the Transport."), Problem(Model(true, false, true)));
        Check.That("So does a part that leaves with its truck",
            Problem(Model(true, true, false)).Contains("Out: part 1 left while still holding a unit of Truck. Add a Free on this route."), Problem(Model(true, true, false)));
        string withoutPlace = Problem(Model(false, true, true));
        Check.That("And a part at no location that asks for a truck", withoutPlace.Contains("Ask: part 1 is at no location, so no unit can come to it."), withoutPlace);
    }

    // ---------------------------------------------------------------- conveyors
    /// A belt at 1 m/s in cells of 1 m, so each cell takes a second to pass.
    internal static string Belt(ModelTests.Builder b, string name, string segments, bool accumulating = false)
    {
        string id = b.Add(ElementTypes.Conveyor, name, (ConveyorBlocks.Speed, 1, ""), (ConveyorBlocks.CellSize, 1, ""));
        b.Editor.SetValue(id, ConveyorBlocks.Segments, Value.Choice(segments));
        if (accumulating) b.Editor.SetValue(id, ConveyorBlocks.Kind, Value.Choice(ConveyorBlocks.Accumulating));
        return id;
    }
    private static string GetOn(ModelTests.Builder b, string name, string belt, int cells = 1)
    {
        string id = b.Add(ElementTypes.Access, name);
        b.Editor.SetValue(id, ConveyorBlocks.Belt, Value.Choice(belt));
        if (cells != 1) b.Editor.SetValue(id, ConveyorBlocks.Cells, Value.Choice(cells.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return id;
    }
    private static string Ride(ModelTests.Builder b, string name, string belt, string to)
    {
        string id = b.Add(ElementTypes.Convey, name);
        b.Editor.SetValue(id, ConveyorBlocks.Belt, Value.Choice(belt));
        b.Editor.SetValue(id, TransferBlocks.Destination, Value.Choice(to));
        return id;
    }
    private static string GetOff(ModelTests.Builder b, string name, string belt)
    {
        string id = b.Add(ElementTypes.Exit, name);
        b.Editor.SetValue(id, ConveyorBlocks.Belt, Value.Choice(belt));
        return id;
    }

    private static void Conveyors()
    {
        // A belt from Load to End, 10 m long, with a place on the way, Midway, where no part stops. Three parts, each 2 cells
        // long, come at once. At the end each gets off into a machine that works 15 s on it.
        var b = new ModelTests.Builder();
        string load = b.Add(ElementTypes.Location, "Load"), midway = b.Add(ElementTypes.Location, "Midway"), end = b.Add(ElementTypes.Location, "End");
        string belt = Belt(b, "Belt", "Load | Midway | 4\nMidway | End | 6");
        string getOn = GetOn(b, "Get on", belt, 2);
        b.Line(Parts(b, 3), load, getOn, Ride(b, "Ride", belt, end));
        b.Line(end, GetOff(b, "Get off", belt), b.Station("Machine", 15),
            Tally(b, "Done", "TNOW"), Tally(b, "Riding", "NEC(Belt)"), Tally(b, "Length", "LEC(Belt)"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A belt with a place on the way where no part stops is ready: that place needs no connections");
        var sim = Hour(doc);
        // Each part gets on once the one before has moved its own 2 cells: at 0 s, 2 s and 4 s. The first is at the end at
        // 10 s and goes into the machine. The second is at the end at 12 s and waits for the machine, and the whole belt stops
        // with it until 25 s. The third, stopped 2 m short of the end, gets there at 27 s and waits until 40 s.
        Check.That("Each part goes into the machine as it is free: done at 25 s, 40 s and 55 s",
            sim.Statistics.Tally("Done") is { Count: 3, Minimum: 25, Maximum: 55, Mean: 40 }, Show(sim.Statistics.Tally("Done")));
        Check.That("NEC counts the parts riding, stopped or not: 1, 0 and 0 as the parts are done",
            sim.Statistics.Tally("Riding") is { Count: 3, Minimum: 0, Maximum: 1 } riding && Math.Abs(riding.Mean!.Value - 1.0 / 3) < 1e-9,
            Show(sim.Statistics.Tally("Riding")));
        Check.That("LEC gives the length the parts on the belt take: 4 m, 2 m and none",
            sim.Statistics.Tally("Length") is { Count: 3, Minimum: 0, Maximum: 4, Mean: 2 }, Show(sim.Statistics.Tally("Length")));
        var location = (Location)sim[new Structure(doc).KeyOf(end)];
        Check.That("NE counts the parts riding to a location until they get there", location is { EnRoute: 0, Arrivals: 3 },
            $"{location.EnRoute} on the way, {location.Arrivals} arrived");

        var result = Experiment.Run(doc);
        var structure = new Structure(doc);
        double Measure(MeasureKind kind, string id) => result.Measures.FirstOrDefault(m => m.Kind == kind && m.Key == structure.KeyOf(id))?.Value.Mean ?? double.NaN;
        Check.That("The wait to get on and the ride, stopped or not, count as transfer time: 10 s, 12 s and 27 s",
            result.Entities.FirstOrDefault()?.TransferSeconds?.Mean is { } transfer && Math.Abs(transfer - 49.0 / 3) < 1e-9,
            $"{result.Entities.FirstOrDefault()?.TransferSeconds?.Mean}");
        Check.That("The wait at the end for the machine is blocked time: 0 s, 13 s and 13 s",
            result.Entities.FirstOrDefault()?.BlockedSeconds?.Mean is { } blocked && Math.Abs(blocked - 26.0 / 3) < 1e-9,
            $"{result.Entities.FirstOrDefault()?.BlockedSeconds?.Mean}");
        // Nothing is left to happen once the last part is done, so the run ends at 55 s. The parts are on the belt from 0 s
        // to 10 s, 2 s to 25 s and 4 s to 40 s: 69 s in all, each taking 2 of the 10 cells.
        Check.That("The results give the parts on the belt and its use: 69 s of parts over 55 s, each taking a fifth of its cells",
            Math.Abs(Measure(MeasureKind.ConveyorParts, belt) - 69.0 / 55) < 1e-9 && Math.Abs(Measure(MeasureKind.ConveyorUse, belt) - 138.0 / 550) < 1e-9,
            $"{Measure(MeasureKind.ConveyorParts, belt)} parts on it, {Measure(MeasureKind.ConveyorUse, belt)} of its cells");
        Check.That("And the wait to get on: 0 s, 2 s and 4 s, so 2 s, with two parts waiting for 2 s and one for 2 s more",
            Measure(MeasureKind.SpaceWaitSeconds, getOn) == 2 && Math.Abs(Measure(MeasureKind.PartsWaiting, getOn) - 6.0 / 55) < 1e-9,
            $"{Measure(MeasureKind.SpaceWaitSeconds, getOn)} s; {Measure(MeasureKind.PartsWaiting, getOn)} waiting");
        Check.That("Conveyors survive saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == structure.Signature);
        Check.That("A place on the belt where no part stops has nothing connected", doc.Find(midway)!.To.All(to => to == null));
    }

    private static void Accumulation()
    {
        // The same belt and machine, with parts that get on at 0 s, 4 s and 8 s.
        ModelDoc Model(bool accumulating, double unload, double stopAt = 0)
        {
            var b = new ModelTests.Builder();
            string load = b.Add(ElementTypes.Location, "Load"), end = b.Add(ElementTypes.Location, "End");
            string belt = Belt(b, "Belt", "Load | End | 10", accumulating);
            string getOn = GetOn(b, "Get on", belt, 2), ride = Ride(b, "Ride", belt, end);
            b.Line(OnePart(b, "First", 0), load, getOn, ride);
            b.Line(OnePart(b, "Second", 4), load);
            b.Line(OnePart(b, "Third", 8), load);
            // An unload time: the part stands on the belt for it, before it gets off.
            var way = new List<string> { end };
            if (unload > 0) way.Add(b.Station("Unload", unload));
            way.AddRange([GetOff(b, "Get off", belt), b.Station("Machine", 15), Tally(b, "Done", "TNOW"), Tally(b, "Held", "NEA(Belt)"), b.Add("dispose", "Out")]);
            b.Line([.. way]);
            if (stopAt > 0)
            {
                // A Stop that another part passes, and the belt does not start again.
                string stop = b.Add(ElementTypes.StopConveyor, "Stop");
                b.Editor.SetValue(stop, ConveyorBlocks.Belt, Value.Choice(belt));
                b.Line(OnePart(b, "Signal", stopAt), stop, Tally(b, "Held when stopped", "NEA(Belt)"), Tally(b, "Riding when stopped", "NEC(Belt)"),
                    b.Add("dispose", "Signal done", ("countAs", ElementTypes.Neither, "")));
            }
            return b.Doc(1, 0, 1);
        }
        static double Transfer(ModelDoc doc) => Experiment.Run(doc).Entities.FirstOrDefault()?.TransferSeconds?.Mean ?? double.NaN;
        // The second part is at the end at 14 s and waits for the machine until 25 s. The third is then 4 m short of the end.
        var stops = Hour(Model(false, 0));
        Check.That("When the belt stops for a part at the end, the parts behind stop where they are: the third is there at 29 s, not 27 s",
            Math.Abs(Transfer(Model(false, 0)) - 41.0 / 3) < 1e-9, $"{Transfer(Model(false, 0))} s of transfer on average");
        Check.That("NEA is 0 on a belt that stops", stops.Statistics.Tally("Held") is { Count: 3, Maximum: 0 }, Show(stops.Statistics.Tally("Held")));
        var bunches = Hour(Model(true, 0));
        Check.That("On an accumulating belt, the third part rides on until it is nose to tail with the second, at 16 s, and is at the end at 27 s",
            Math.Abs(Transfer(Model(true, 0)) - 13) < 1e-9, $"{Transfer(Model(true, 0))} s of transfer on average");
        Check.That("NEA counts the parts held up behind another: 1 as the first part is done, then 0 and 0",
            bunches.Statistics.Tally("Held") is { Count: 3, Maximum: 1 } held && Math.Abs(held.Mean!.Value - 1.0 / 3) < 1e-9, Show(bunches.Statistics.Tally("Held")));
        Check.That("The machine sets the pace either way: done at 25 s, 40 s and 55 s",
            stops.Statistics.Tally("Done") is { Count: 3, Minimum: 25, Maximum: 55 } && bunches.Statistics.Tally("Done") is { Count: 3, Minimum: 25, Maximum: 55 });

        // With an unload time of 3 s at the end, before the Exit, each part stands on the belt for it, and the machine waits for
        // it. The first is at the end at 10 s and gets off at 13 s.
        Check.That("An unload time stops a belt that does not accumulate: the other parts are at the end at 17 s and 32 s, not 15 s and 30 s",
            Math.Abs(Transfer(Model(false, 3)) - 47.0 / 3) < 1e-9, $"{Transfer(Model(false, 3))} s of transfer on average");
        Check.That("An accumulating belt runs on while a part unloads: the others are at the end at 15 s and 30 s",
            Math.Abs(Transfer(Model(true, 3)) - 43.0 / 3) < 1e-9, $"{Transfer(Model(true, 3))} s of transfer on average");

        // Stopped at 20 s, the third part is still held up behind the second, which waits at the end for the machine.
        var stopped = Hour(Model(true, 0, stopAt: 20));
        Check.That("A part held up behind another still counts in NEA when the belt stops",
            stopped.Statistics.Tally("Held when stopped") is { Count: 1, Maximum: 1 } && stopped.Statistics.Tally("Riding when stopped") is { Count: 1, Maximum: 1 },
            $"{Show(stopped.Statistics.Tally("Held when stopped"))}; {Show(stopped.Statistics.Tally("Riding when stopped"))}");
    }

    private static void Loops()
    {
        // A loop: A at 0 m, B at 10 m, C at 20 m, and back to A at 30 m. A part of type C gets on at A at 0 s and rides to C.
        // A part of type A gets on at A at 5 s and rides to A: once round. No part stops at B.
        var b = new ModelTests.Builder();
        string a = b.Add(ElementTypes.Location, "A"), c = b.Add(ElementTypes.Location, "C");
        b.Add(ElementTypes.Location, "B");
        string loop = Belt(b, "Loop", "A | B | 10\nB | C | 10\nC | A | 10");
        string back = b.Add("decide", "Been round?", ("decideMode", "formula", ""), ("condition", "TNOW > Entity.CreateTime", ""));
        string which = b.Add("decide", "To C?", ("decideMode", "formula", ""), ("condition", "Entity.Type == \"C\"", ""));
        string getOn = GetOn(b, "Get on", loop);
        b.Line(OnePart(b, "Part for C", 0, "C"), a, back, GetOff(b, "Off at A", loop), Tally(b, "Back at A", "TNOW"), b.Add("dispose", "Out"));
        b.Editor.Connect(back, 1, getOn);
        b.Line(getOn, which, Ride(b, "To C", loop, c));
        b.Editor.Connect(which, 1, Ride(b, "Round", loop, a));
        b.Line(OnePart(b, "Part for A", 5, "A"), a);
        b.Line(c, GetOff(b, "Off at C", loop), Tally(b, "At C", "TNOW"), b.Add("dispose", "Out at C"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A loop, with a place on it where no part stops, is ready");
        var sim = Hour(doc);
        Check.That("Along a loop a part rides forward to its location: at C at 20 s", sim.Statistics.Tally("At C") is { Count: 1, Mean: 20 },
            Show(sim.Statistics.Tally("At C")));
        Check.That("Sent to where it got on, it goes once round, past the end of the loop: back at A at 35 s",
            sim.Statistics.Tally("Back at A") is { Count: 1, Mean: 35 }, Show(sim.Statistics.Tally("Back at A")));

        // A loop A to B and back, 10 m each way. Two parts get on at A, at 0 s and 3 s, and ride to B, where each stands on the
        // loop for 10 s before it gets off.
        ModelDoc Bunching(bool accumulating)
        {
            var m = new ModelTests.Builder();
            string start = m.Add(ElementTypes.Location, "A"), stop = m.Add(ElementTypes.Location, "B");
            string belt = Belt(m, "Loop", "A | B | 10\nB | A | 10", accumulating);
            string on = GetOn(m, "Get on", belt);
            m.Line(OnePart(m, "First", 0), start, on, Ride(m, "Ride", belt, stop));
            m.Line(OnePart(m, "Second", 3), start);
            m.Line(stop, m.Station("Unload", 10), GetOff(m, "Get off", belt), Tally(m, "Done", "TNOW"), m.Add("dispose", "Out"));
            return m.Doc(1, 0, 1);
        }
        var stops = Hour(Bunching(false)).Statistics.Tally("Done");
        Check.That("A loop that does not accumulate stops while the first part unloads: the second is there at 23 s and done at 33 s",
            stops is { Count: 2, Minimum: 20, Maximum: 33 }, Show(stops));
        var bunches = Hour(Bunching(true)).Statistics.Tally("Done");
        Check.That("An accumulating loop runs on: the second part waits nose to tail from 12 s, is there at 21 s and done at 31 s",
            bunches is { Count: 2, Minimum: 20, Maximum: 31 }, Show(bunches));
    }

    // ---------------------------------------------------------------- an independent answer
    private sealed class BeltTrace : ISimulationListener
    {
        public readonly Dictionary<long, long> On = [], End = [], Off = [];
        public void PartMoved(Part part, LineSimulator.Engine.Element from, IReadOnlyList<PassThrough> through, LineSimulator.Engine.Element to, long microseconds)
        {
            if (to is Convey) On[part.Id] = microseconds;
            if (from is Convey)
            {
                End.TryAdd(part.Id, microseconds);
                Off[part.Id] = microseconds;
            }
        }
        public void PartBlocked(Part part, LineSimulator.Engine.Element at, LineSimulator.Engine.Element waitingFor, long microseconds)
        {
            if (at is Convey) End.TryAdd(part.Id, microseconds);
        }
    }

    /// One belt that feeds a machine, without events: moves every part one second, one cell, at a time. From the
    /// blocking-conveyor prototype's stepper, which shares no code with the engine. A part gets on once the part before it
    /// has moved its own length along, whether or not the belt runs. Times each part gets on, is at the end, and gets off.
    private static (int[] On, int[] End, int[] Off) Step(int[] ready, int[] work, int travel, int space, bool accumulating)
    {
        int n = ready.Length, on = 0, off = 0, freeAt = 0;
        int[] onAt = new int[n], endAt = new int[n], offAt = new int[n], position = new int[n];
        var there = new bool[n];
        for (int t = 0; off < n; t++)
        {
            if (off < on && position[off] == travel)
            {
                if (!there[off]) (there[off], endAt[off]) = (true, t);
                if (t >= freeAt)
                {
                    offAt[off] = t;
                    freeAt = t + work[off];
                    off++;
                }
            }
            bool stopped = !accumulating && off < on && position[off] == travel;
            if (on < n && ready[on] <= t && (on == off || position[on - 1] >= space)) onAt[on++] = t;
            if (stopped) continue;
            for (int i = off; i < on; i++) position[i] = Math.Min(position[i] + 1, i == off ? travel : position[i - 1] - space);
        }
        return (onAt, endAt, offAt);
    }

    private static void AgainstStepper()
    {
        var random = new Random(5);
        int cases = 0, agree = 0;
        string first = "";
        for (int run = 0; run < 24; run++)
        {
            bool accumulating = run % 2 == 1;
            int travel = random.Next(3, 16), space = random.Next(1, Math.Min(4, travel) + 1), n = 30;
            var ready = new int[n];
            var work = new int[n];
            for (int i = 0; i < n; i++)
            {
                ready[i] = (i == 0 ? 0 : ready[i - 1]) + random.Next(0, 6);
                work[i] = random.Next(1, 9);
            }
            var expected = Step(ready, work, travel, space, accumulating);

            var trace = new BeltTrace();
            var sim = new Simulation(1, 0, trace);
            var belt = new Conveyor(sim, "belt", [("start", 0), ("end", travel)], 1, 1, accumulating);
            int drawn = 0;
            var feed = new Create(sim, "feed", null, drawInterval: () =>
            {
                int k = drawn++;
                return Simulation.ToMicroseconds(ready[k] - (k == 0 ? 0 : ready[k - 1]));
            }, options: new CreateOptions(MaxArrivals: () => n));
            var start = new Location(sim, "start");
            var end = new Location(sim, "end");
            feed.To(start).To(new Access(sim, "get on", belt, _ => space)).To(new Convey(sim, "ride", belt, _ => end));
            end.To(new Exit(sim, "get off", belt)).To(new Station(sim, "machine", new(Duration.Fixed(1)), part => Simulation.ToMicroseconds(work[part.Id - 1])))
                .To(new Dispose(sim, "out"));
            sim.Run(0, 1e6);

            cases++;
            bool same = sim.Disposed == n && Enumerable.Range(0, n).All(i =>
                trace.On[i + 1] == expected.On[i] * 1_000_000L && trace.End[i + 1] == expected.End[i] * 1_000_000L && trace.Off[i + 1] == expected.Off[i] * 1_000_000L);
            if (same) agree++;
            else if (first == "")
            {
                int i = Enumerable.Range(0, n).FirstOrDefault(i => trace.On.GetValueOrDefault(i + 1) != expected.On[i] * 1_000_000L
                    || trace.End.GetValueOrDefault(i + 1) != expected.End[i] * 1_000_000L || trace.Off.GetValueOrDefault(i + 1) != expected.Off[i] * 1_000_000L);
                first = $"run {run} ({(accumulating ? "accumulating" : "stops")}, {travel} cells, parts of {space}): part {i + 1} on, at the end and off at "
                    + $"{trace.On.GetValueOrDefault(i + 1) / 1e6}, {trace.End.GetValueOrDefault(i + 1) / 1e6}, {trace.Off.GetValueOrDefault(i + 1) / 1e6} s; "
                    + $"expected {expected.On[i]}, {expected.End[i]}, {expected.Off[i]} s";
            }
        }
        Check.That("A belt that feeds a machine agrees with a second-by-second stepper, to the microsecond, for 24 random cases of 30 parts, half of them accumulating",
            agree == cases, $"{agree} of {cases} agree; {first}");
    }

    private static void ConveyorProblems()
    {
        // A part at Load rides to End and leaves. Each model leaves out one step, or asks for something the belt cannot do.
        ModelDoc Model(bool location = true, bool access = true, bool exit = true, int cells = 1, bool backward = false, bool offBelt = false)
        {
            var b = new ModelTests.Builder();
            string load = b.Add(ElementTypes.Location, "Load"), end = b.Add(ElementTypes.Location, "End");
            string belt = Belt(b, "Belt", "Load | End | 10");
            string to = offBelt ? b.Add(ElementTypes.Location, "Yard") : backward ? load : end;
            var way = new List<string> { OnePart(b, "Part", 0) };
            if (location) way.Add(backward ? end : load);
            if (access) way.Add(GetOn(b, "Get on", belt, cells));
            way.Add(Ride(b, "Ride", belt, to));
            b.Line([.. way]);
            b.Line(exit ? [to, GetOff(b, "Get off", belt), b.Add("dispose", "Out")] : [to, b.Add("dispose", "Out")]);
            return b.Doc(1, 0, 1);
        }
        Ready(Model(), "A part that gets on, rides and gets off is ready");
        foreach (var (model, message, what) in new[] {
            (Model(location: false), "Get on: part 1 is at no location, so it cannot get on Belt. Send it to a Location before the Access.",
                "A part at no location that asks for space stops the run, and says why"),
            (Model(access: false), "Ride: part 1 is not on Belt. Add an Access before the Convey.", "So does a Convey without an Access"),
            (Model(exit: false), "Out: part 1 left while still on Belt. Add an Exit on this route.", "And a part that leaves on the belt"),
            (Model(cells: 11), "Get on: part 1 asks for 11 cells of Belt, which has 10. Ask for a whole number from 1 to 10.", "And a part longer than the belt"),
            (Model(backward: true), "Ride: Belt runs one way, so part 1 cannot ride back from End to Load.", "And a ride against the belt") })
        {
            string problem = Problem(model);
            Check.That(what, problem.Contains(message), problem);
        }
        var offBelt = Model(offBelt: true);
        string ride = offBelt.Elements.Single(x => x.Type == ElementTypes.Convey).Id;
        Check.That("A Convey to a location off its belt is refused before the run",
            Fault(offBelt, ride, TransferBlocks.Destination) == "Belt does not pass Yard. Choose a location on its segments.",
            Fault(offBelt, ride, TransferBlocks.Destination) ?? "no fault");

        var s = new ModelTests.Builder();
        s.Add(ElementTypes.Location, "Load");
        s.Add(ElementTypes.Location, "End");
        string belt = Belt(s, "Belt", "Load | End | 10");
        foreach (var (segments, fix) in new[] {
            ("", "Enter the conveyor's segments in order, one per line, such as Dock | Paint | 20."),
            ("Load | Yard | 10", "Line 1: there is no location named 'Yard'."),
            ("Load | Load | 10", "Line 1: a segment joins two different locations."),
            ("Load | End | 0", "Line 1: the length must be a number of metres above 0."),
            ("Load | End | 10.5", "Line 1: 10.5 m is not a whole number of cells of 1 m. Make each length a multiple of the cell size."),
            ("Load, End, 10", "Line 1: enter two locations and the metres between them, such as Dock | Paint | 20."),
            ("Load | End | 10\nLoad | End | 4", "Line 2: start where line 1 ends, at End. The segments run in order along the conveyor."),
            ("Load | End | 4\nEnd | Load | 4\nLoad | End | 4",
                "Line 2: Load is already on the conveyor. Only the last segment may lead back to the first location, to make a loop.") })
        {
            s.Editor.SetValue(belt, ConveyorBlocks.Segments, segments == "" ? Value.Blank : Value.Choice(segments));
            string seen = Fault(s.Editor.Doc, belt, ConveyorBlocks.Segments) ?? "no fault";
            Check.That($"Segments \"{segments.Replace("\n", "; ")}\" are refused", seen == fix, seen);
        }
        s.Editor.SetValue(belt, ConveyorBlocks.Segments, Value.Choice("Load | End | 4\nEnd | Load | 6"));
        Check.That("The last segment may lead back to the first location: a loop", Fault(s.Editor.Doc, belt, ConveyorBlocks.Segments) == null,
            Fault(s.Editor.Doc, belt, ConveyorBlocks.Segments) ?? "no fault");

        var w = new ModelTests.Builder();
        string place = w.Add(ElementTypes.Location, "Load");
        w.Line(OnePart(w, "Part", 0), place, Tally(w, "Wrong", "NEC(Load)"), w.Add("dispose", "Out"));
        string wrong = string.Join("; ", Checker.Check(w.Doc(1, 0, 1)).SelectMany(p => p.Faults.Select(f => f.Fix)));
        Check.That("NEC, NEA and LEC name a conveyor", wrong.Contains("NEC(Load): 'Load' is not a Conveyor."), wrong);
    }

    private static void StartAndStop()
    {
        // A belt from Load to End, 10 m long. A part gets on at 0 s and rides to End. Other parts can pass a Stop at 4 s
        // and a Start at 10 s.
        (ModelDoc Doc, string Belt) Model(bool stopped, bool stop, bool start, bool accumulating = false)
        {
            var b = new ModelTests.Builder();
            string load = b.Add(ElementTypes.Location, "Load"), end = b.Add(ElementTypes.Location, "End");
            string belt = Belt(b, "Belt", "Load | End | 10", accumulating);
            if (stopped) b.Editor.SetValue(belt, ConveyorBlocks.Status, Value.Choice(ConveyorBlocks.Stopped));
            b.Line(OnePart(b, "Part", 0, "Ride"), load, GetOn(b, "Get on", belt), Ride(b, "Ride", belt, end));
            b.Line(end, GetOff(b, "Get off", belt), Tally(b, "Arrived", "TNOW"), Tally(b, "Riding", "NEC(Belt)"), b.Add("dispose", "Out"));
            void Switch(string type, string name, double at)
            {
                string id = b.Add(type, name);
                b.Editor.SetValue(id, ConveyorBlocks.Belt, Value.Choice(belt));
                b.Line(OnePart(b, name + " signal", at), id, Tally(b, name + " riding", "NEC(Belt)"), Tally(b, name + " held", "NEA(Belt)"),
                    b.Add("dispose", name + " done", ("countAs", ElementTypes.Neither, "")));
            }
            if (stop) Switch(ElementTypes.StopConveyor, "Stop", 4);
            if (start) Switch(ElementTypes.StartConveyor, "Start", 10);
            return (b.Doc(1, 0, 1), belt);
        }
        double Arrived(ModelDoc doc) => Hour(doc).Statistics.Tally("Arrived") is { Count: 1, Mean: { } at } ? at : double.NaN;
        var (whole, _) = Model(false, true, true);
        Ready(whole, "A belt with a Stop and a Start is ready");
        Check.That("Stopped at 4 s with the part 4 m along, and started again at 10 s, the part arrives at 16 s; without them, at 10 s",
            Arrived(whole) == 16 && Arrived(Model(false, false, false).Doc) == 10, $"{Arrived(whole)} s and {Arrived(Model(false, false, false).Doc)} s");
        var sim = Hour(whole);
        Check.That("NEC still counts the part while the belt stands", sim.Statistics.Tally("Start riding") is { Count: 1, Mean: 1 } && !sim.Conveyors.Single().Stopped,
            Show(sim.Statistics.Tally("Start riding")));
        double? Transfer(ModelDoc doc) => Experiment.Run(doc).Entities.FirstOrDefault(e => e.Type == "Ride")?.TransferSeconds?.Mean;
        Check.That("The ride counts as transfer time, stopped or not: 16 s", Transfer(whole) is { } transfer && Math.Abs(transfer - 16) < 1e-9,
            $"{Transfer(whole)} s");
        var bunches = Hour(Model(false, true, true, accumulating: true).Doc);
        Check.That("An accumulating belt stops too: at 16 s", bunches.Statistics.Tally("Arrived") is { Count: 1, Mean: 16 },
            Show(bunches.Statistics.Tally("Arrived")));
        Check.That("A part that stands only because the belt is stopped is not held up behind another: NEA is 0",
            bunches.Statistics.Tally("Stop held") is { Count: 1, Maximum: 0 }, Show(bunches.Statistics.Tally("Stop held")));

        var (waits, _) = Model(true, false, true);
        Check.That("A belt that starts stopped takes the part on at once, and carries it from the Start at 10 s: at End at 20 s", Arrived(waits) == 20,
            $"{Arrived(waits)} s");
        Check.That("Starting stopped is part of the model, and survives saving and opening",
            new Structure(waits).Signature != new Structure(Model(false, false, true).Doc).Signature
            && new Structure(ModelFile.Read(ModelFile.Write(waits))).Signature == new Structure(waits).Signature);
        var (never, belt) = Model(true, false, false);
        Check.That("A belt that starts stopped needs a Start", Fault(never, belt, ConveyorBlocks.Status)
            == "No Start names this conveyor, so it never runs. Add a Start, or let it run from the start.", Fault(never, belt, ConveyorBlocks.Status) ?? "no fault");
    }
}
