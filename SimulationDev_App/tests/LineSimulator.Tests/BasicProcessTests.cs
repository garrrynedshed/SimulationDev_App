using LineSimulator.Engine;
using LineSimulator.Model;
using Element = LineSimulator.Engine.Element;

namespace LineSimulator.Tests;

/// Arena's Basic Process modules and options beyond what the original elements offered.
internal static class BasicProcessTests
{
    internal static void Run()
    {
        Check.Title("Basic Process: N-way Decide");
        NWayDecide();
    }

    private static string Output(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "output", ""));
    private static string Neither(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "neither", ""));
    private static long Entered(Simulation sim, Structure s, string id) => ((Element)sim[s.KeyOf(id)]).Entered;
    private static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }

    private static void NWayDecide()
    {
        // By chance: 20%, 30% and the remaining 50% to Else.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 10, "s"));
        string decide = b.Add("decide", "Route");
        string a = Output(b, "A"), c = Neither(b, "C"), d = Neither(b, "D");
        b.Line(create, decide, a);
        b.Editor.Connect(decide, 1, d);
        b.Editor.SetValue(decide, "decideMode", Value.Choice("nchance"));
        var labels = b.Editor.Doc.Find(decide)!.ExitLabels;
        Check.That("Switching to N ways keeps Yes on the first branch and No on Else",
            labels.SequenceEqual(["Branch 1", "Else"]) && b.Editor.Doc.Find(decide)!.To.SequenceEqual([a, d]), string.Join(",", labels));
        b.Editor.SetValue(decide, "chances", Value.Choice("20\n30"));
        var route = b.Editor.Doc.Find(decide)!;
        Check.That("A second branch adds an exit before Else", route.ExitLabels.SequenceEqual(["20%", "30%", "Else"])
            && route.To.SequenceEqual([a, null, d]), string.Join(",", route.To.Select(t => t ?? "-")));
        Check.That("The new exit must be connected", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "to1" && f.Fix.Contains("\"30%\""))));
        b.Editor.Connect(decide, 1, c);
        var doc = b.Doc(200, 0, 1);
        Ready(doc, "N-way by chance is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("N-way Decide survives saving and opening", reopened.Find(decide)!.To.SequenceEqual(doc.Find(decide)!.To)
            && new Structure(reopened).Signature == new Structure(doc).Signature);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 200 * 3600);
        double total = sim.Created;
        double[] shares = [Entered(sim, structure, a) / total, Entered(sim, structure, c) / total, Entered(sim, structure, d) / total];
        Check.That("Parts split 20%, 30% and 50%", Math.Abs(shares[0] - .2) < .01 && Math.Abs(shares[1] - .3) < .01 && Math.Abs(shares[2] - .5) < .01,
            string.Join(", ", shares.Select(x => x.ToString("0.000"))));

        foreach (var (chances, says) in new[] { ("60\n50", "more than 100"), ("20\nlots", "Line 2"), ("-5", "Line 1") })
        {
            b.Editor.SetValue(decide, "chances", Value.Choice(chances));
            Check.That($"Percents \"{chances.Replace('\n', ',')}\" are refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "chances" && f.Fix.Contains(says))));
        }

        // By condition: the first true condition wins, Else takes the rest.
        b = new ModelTests.Builder();
        create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 10, "s"));
        string assign = b.Add("assign", "Kind");
        b.Editor.SetValue(assign, "lines", Value.Choice("K = MOD(Entity.SerialNumber, 4)"));
        decide = b.Add("decide", "Route", ("decideMode", "ncondition", ""));
        b.Editor.SetValue(decide, "conditions", Value.Choice("K == 0\nK <= 1"));
        a = Output(b, "Zero"); c = Neither(b, "One"); d = Neither(b, "Rest");
        b.Line(create, assign, decide, a);
        b.Editor.Connect(decide, 1, c);
        b.Editor.Connect(decide, 2, d);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute K number"));
        doc = b.Doc(10, 0, 1);
        Ready(doc, "N-way by condition is ready");
        Check.Same("Its exits are If 1, If 2 and Else", "If 1,If 2,Else", string.Join(",", doc.Find(decide)!.ExitLabels));
        structure = new Structure(doc);
        sim = Experiment.Build(doc, 0);
        sim.Run(0, 10 * 3600);
        long zero = Entered(sim, structure, a), one = Entered(sim, structure, c), rest = Entered(sim, structure, d);
        Check.That("Conditions are checked in order", zero > 0 && Math.Abs(zero - one) <= 1 && Math.Abs(rest - 2 * zero) <= 2, $"{zero}, {one}, {rest}");
        b.Editor.SetValue(decide, "conditions", Value.Choice("K == 0\nMissing > 1"));
        Check.That("An unknown name in a condition is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "conditions" && f.Fix.Contains("Missing"))));
        b.Editor.SetValue(decide, "conditions", Value.Blank);
        Check.That("A Decide without conditions asks for one", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Field == "conditions" && f.Missing)));
        b.Editor.SetValue(decide, "decideMode", Value.Choice("percent"));
        Check.That("Back to two ways keeps the first branch and Else", b.Editor.Doc.Find(decide)!.To.SequenceEqual([a, d]));

        var json = System.Text.Json.Nodes.JsonNode.Parse(ModelFile.Write(doc))!;
        json["simulation"]!["elements"]!.AsArray().First(e => (string?)e!["id"] == decide)!["to"]!.AsArray().RemoveAt(1);
        Check.That("A file whose connections do not match the branches is refused", Check.Throws<ModelFileException>(() => ModelFile.Read(json.ToJsonString())) != null);
        string twoWay = ModelFile.Write(doc with { Elements = [b.Editor.Doc.Find(decide)!] });
        Check.That("A two-way Decide still saves without the new fields", !twoWay.Contains("\"chances\"") && !twoWay.Contains("\"conditions\""));
    }
}
