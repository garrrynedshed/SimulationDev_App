using LineSimulator.Model;
using static LineSimulator.Tests.AdvancedTransferTests;

namespace LineSimulator.Tests;

/// Arena's sets: lists of names that formulas read by place, with MEMBER, NUMMEMBERS and MEMIDX.
internal static class SetTests
{
    internal static void Run()
    {
        Check.Title("Sets: MEMBER, NUMMEMBERS and MEMIDX");
        Routing();
        Names();
        Problems();
    }

    private static string Set(ModelTests.Builder b, string name, string members, bool locations)
    {
        string id = b.Add(ElementTypes.Set, name);
        b.Editor.SetValue(id, SetBlock.Members, Value.Choice(members));
        if (locations) b.Editor.SetValue(id, SetBlock.Kind, Value.Choice(SetBlock.Locations));
        return id;
    }

    private static void Routing()
    {
        // Three parts set off at once. A Route sends part i to member i of a set of three cells, in 10 s.
        var b = new ModelTests.Builder();
        string cells = Set(b, "Cells", "Cell A\nCell B\n\nCell C", locations: true);
        string send = b.Add(ElementTypes.Route, "Send", (TransferBlocks.SendTo, TransferBlocks.ByFormula, ""), (TransferBlocks.RouteTime, 10, "s"));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("MEMBER(Cells, PartNumber)"));
        b.Line(Parts(b, 3), Tally(b, "Size", "NUMMEMBERS(Cells)"), send);
        foreach (string cell in new[] { "Cell A", "Cell B", "Cell C" })
            b.Line(b.Add(ElementTypes.Location, cell), Tally(b, "At " + cell, "100 * PartNumber + MEMIDX(Cells, Entity.Station)"), b.Add("dispose", "Out of " + cell));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Route to a member of a set of locations is ready");
        var sim = Hour(doc);
        string At(string cell) => Show(sim.Statistics.Tally("At " + cell));
        Check.That("Part i goes to member i, and a blank line does not count; there, MEMIDX(Cells, Entity.Station) gives its place: 101, 202 and 303",
            sim.Statistics.Tally("At Cell A") is { Count: 1, Mean: 101 } && sim.Statistics.Tally("At Cell B") is { Count: 1, Mean: 202 }
            && sim.Statistics.Tally("At Cell C") is { Count: 1, Mean: 303 }, $"{At("Cell A")}; {At("Cell B")}; {At("Cell C")}");
        Check.That("NUMMEMBERS gives the number of members: 3", sim.Statistics.Tally("Size") is { Count: 3, Minimum: 3, Maximum: 3 }, Show(sim.Statistics.Tally("Size")));
        Check.That("The canvas says what a set holds", SetBlock.Summary(doc.Find(cells)!) == "3 locations", SetBlock.Summary(doc.Find(cells)!));

        string signature = new Structure(doc).Signature;
        Check.That("A set survives saving and opening", new Structure(ModelFile.Read(ModelFile.Write(doc))).Signature == signature);
        b.Editor.SetValue(cells, SetBlock.Members, Value.Choice("Cell C\nCell B\nCell A"));
        var reversed = Hour(b.Doc(1, 0, 1));
        Check.That("The members and their order are part of the model: listed the other way round, part 1 goes to Cell C",
            new Structure(b.Doc(1, 0, 1)).Signature != signature && reversed.Statistics.Tally("At Cell C") is { Count: 1, Mean: 101 },
            Show(reversed.Statistics.Tally("At Cell C")));
        string before = new Structure(b.Doc(1, 0, 1)).Signature;
        b.Editor.Rename(cells, "Stations");
        Check.That("Formulas name a set, so its name is part of the model too",
            new Structure(b.Doc(1, 0, 1)).Signature != before
            && Fault(b.Doc(1, 0, 1), send, TransferBlocks.DestinationFormula)?.Contains("MEMBER: there is no Set named 'Cells'.") == true,
            Fault(b.Doc(1, 0, 1), send, TransferBlocks.DestinationFormula) ?? "no fault");
    }

    private static void Names()
    {
        // Each part takes as its entity type the member of Kinds that its part number picks, counting from the end.
        var b = new ModelTests.Builder();
        string kinds = Set(b, "Kinds", "Red\nBlue\nGreen", locations: false);
        string type = b.Add("assign", "Type", ("lines", "Entity.Type = MEMBER(Kinds, NUMMEMBERS(Kinds) + 1 - PartNumber)", ""));
        string place = Tally(b, "Place", "10 * PartNumber + MEMIDX(Kinds, Entity.Type)");
        b.Line(Parts(b, 3), type, place, Tally(b, "Not in", "MEMIDX(Kinds, \"Purple\")"), Tally(b, "Any case", "MEMIDX(Kinds, \" blue \")"),
            b.Station("Work", 10), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A set of names is ready");
        var sim = Hour(doc);
        Check.That("MEMBER gives a name, which an Assign can make the entity type: parts 1, 2 and 3 are Green, Blue and Red, members 3, 2 and 1",
            sim.Statistics.Tally("Place") is { Count: 3, Minimum: 13, Maximum: 31, Mean: 22 }
            && Experiment.Run(doc).Entities.Select(e => e.Type).Where(t => !string.IsNullOrEmpty(t)).Order().SequenceEqual(["Blue", "Green", "Red"]),
            $"{Show(sim.Statistics.Tally("Place"))}; {string.Join(", ", Experiment.Run(doc).Entities.Select(e => e.Type))}");
        Check.That("MEMIDX gives 0 for a name that is not in the set, and ignores case and spaces at the ends",
            sim.Statistics.Tally("Not in") is { Count: 3, Maximum: 0 } && sim.Statistics.Tally("Any case") is { Count: 3, Minimum: 2, Maximum: 2 },
            $"{Show(sim.Statistics.Tally("Not in"))}; {Show(sim.Statistics.Tally("Any case"))}");
        Check.That("A set of names may name things that are not on the canvas", SetBlock.Summary(doc.Find(kinds)!) == "3 names",
            SetBlock.Summary(doc.Find(kinds)!));

        (string Formula, string Fix)[] wrong =
        [
            ("MEMIDX(Kinds, Red)", "MEMIDX(Kinds, Red): write the member's name in quotes, as \"Red\"."),
            ("MEMIDX(Kinds, 2)", "MEMIDX(Kinds, ...) expects a name, as text, such as Entity.Station or \"Lathe\"."),
            ("NUMMEMBERS(2)", "NUMMEMBERS expects the name of a Set, such as NUMMEMBERS(Cells)."),
            ("NUMMEMBERS(Type)", "NUMMEMBERS: 'Type' is not a Set."),
            ("MEMBER(Kinds, 4) == \"Red\"", "MEMBER(Kinds, 4): Kinds has members 1 to 3."),
        ];
        foreach (var (formula, fix) in wrong)
        {
            b.Editor.SetValue(place, "expression", Value.Choice(formula));
            string? fault = Fault(b.Doc(1, 0, 1), place, "expression");
            Check.That($"{formula} is refused before the run: {fix}", fault?.Contains(fix) == true, fault ?? "no fault");
        }
    }

    private static void Problems()
    {
        // Two parts; a Route sends part i to member i + 1 of a set of two locations, so the second has nowhere to go.
        var b = new ModelTests.Builder();
        string cells = Set(b, "Cells", "Cell A\nCell B", locations: true);
        string send = b.Add(ElementTypes.Route, "Send", (TransferBlocks.SendTo, TransferBlocks.ByFormula, ""), (TransferBlocks.RouteTime, 10, "s"));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("MEMBER(Cells, PartNumber + 1)"));
        b.Line(Parts(b, 2), send);
        foreach (string cell in new[] { "Cell A", "Cell B" })
            b.Line(b.Add(ElementTypes.Location, cell), b.Add("dispose", "Out of " + cell));
        Check.That("A place past the end of the set stops the run, and says why",
            Problem(b.Doc(1, 0, 1)).Contains("Send: MEMBER(Cells, 3): Cells has members 1 to 2."), Problem(b.Doc(1, 0, 1)));

        b.Editor.SetValue(cells, SetBlock.Members, Value.Choice("Cell A\nCell X"));
        Check.That("Each member of a set of locations names a Location or an Enter",
            Fault(b.Doc(1, 0, 1), cells, SetBlock.Members) == "Line 2: there is no Location or Enter named Cell X.",
            Fault(b.Doc(1, 0, 1), cells, SetBlock.Members) ?? "no fault");
        b.Editor.SetValue(cells, SetBlock.Kind, Value.Choice(SetBlock.Names));
        Check.That("A set of names may hold any name", Fault(b.Doc(1, 0, 1), cells, SetBlock.Members) == null,
            Fault(b.Doc(1, 0, 1), cells, SetBlock.Members) ?? "no fault");
        b.Editor.SetValue(cells, SetBlock.Members, Value.Choice(" \n"));
        b.Editor.SetValue(send, TransferBlocks.DestinationFormula, Value.Choice("MEMBER(Cells, 1)"));
        Check.That("A set needs members, and MEMBER of a set with none is refused",
            Fault(b.Doc(1, 0, 1), cells, SetBlock.Members) == "Enter the members, one per line, such as Lathe."
            && Fault(b.Doc(1, 0, 1), send, TransferBlocks.DestinationFormula)?.Contains("MEMBER(Cells, 1): Cells has no members.") == true,
            $"{Fault(b.Doc(1, 0, 1), cells, SetBlock.Members)}; {Fault(b.Doc(1, 0, 1), send, TransferBlocks.DestinationFormula)}");
    }
}
