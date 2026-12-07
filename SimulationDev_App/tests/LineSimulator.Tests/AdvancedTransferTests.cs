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
}
