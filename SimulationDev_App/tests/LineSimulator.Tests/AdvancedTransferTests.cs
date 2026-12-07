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
    }

    private static Simulation Hour(ModelDoc doc)
    {
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 3600);
        return sim;
    }
    private static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }
    private static string? Fault(ModelDoc doc, string id, string field) =>
        Checker.Check(doc).FirstOrDefault(p => p.Id == id)?.Faults.FirstOrDefault(f => f.Field == field)?.Fix;
    private static string Show(Observations? o) => o == null ? "nothing" : $"{o.Count} values, {o.Minimum} to {o.Maximum}, {o.Mean} on average";
    private static string Problem(ModelDoc doc) =>
        Check.Throws<RunProblemException>(() => Experiment.Run(doc))?.Problem.Text ?? "no problem";

    /// Parts that all arrive at time zero.
    private static string Parts(ModelTests.Builder b, int count, string name = "Parts")
    {
        string parts = b.Add("create", name, ("arrivals", "distribution", ""), ("interval", 3600, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(parts, CreateArrivals.PerArrival, Value.Choice(count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        b.Editor.SetValue(parts, CreateArrivals.Max, Value.Choice("1"));
        return parts;
    }
    private static string Tally(ModelTests.Builder b, string name, string expression) =>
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
    private static string Truck(ModelTests.Builder b, string name, int units, string home, string distances)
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
    private static string OnePart(ModelTests.Builder b, string name, double at, string type = "")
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
}
