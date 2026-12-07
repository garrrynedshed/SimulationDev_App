using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

internal static class ResourceSetTests
{
    private sealed class Trace : ISimulationListener
    {
        public readonly List<(long Id,long Time,string Member)> Starts = [];
        public readonly List<long> Arrivals = [];
        public void WorkStarted(Part p,Process at,long microseconds) =>
            Starts.Add((p.Id,microseconds,p.HeldResource!.Key));
        public void PartCreated(Part p,LineSimulator.Engine.Element at,long microseconds) => Arrivals.Add(microseconds);
    }

    internal static ModelTests.Builder SourceModel(out string[] people,out string[] ids,out string process)
    {
        var model = new ModelTests.Builder();
        people = ["Jane","Sam","Pete","Mary","Joe"];
        ids = people.Select(n=>model.Add("resource",n,("count",1,""))).ToArray();
        string input=model.Add("create","Orders are received",("arrivals","random",""),("firstArrival","zero",""),("interval",1,"min"));
        process=model.Add("process","Orders are processed by operators",("resourceMode","cyclic",""),("resourceMembers",string.Join("\n",ids),""),
            ("workVaries","formula",""));
        model.Editor.SetValue(process,"work",new(null,"TRIANGULAR(30,60,90)","s"));
        model.Line(input,process,model.Add("dispose","Orders are Finished"));
        return model;
    }

    internal static void Run()
    {
        foreach (double warmup in new[]{0d,4d})
        {
            var trace = new Trace();
            var sim = new Simulation(1,0,trace);
            var a = new Resource(sim,"A",1);
            var b = new Resource(sim,"B",1);
            var source = new Create(sim,"Source",Duration.Fixed(1),true);
            var work = new Process(sim,"Work",[a,b],default,p=>1_000_000L*(p.Id switch {1=>6,3=>5,_=>1}));
            source.To(work).To(new Dispose(sim,"Out"));
            sim.Run(warmup,7-warmup);
            string actual = string.Join(" ",trace.Starts.Select(s=>$"{s.Id}@{s.Time/1_000_000}{s.Member}"));
            Check.Same("Skip busy A, release the actual B, serve oldest queued part at simultaneous releases",
                "1@0A 2@1B 3@2B 4@6A 5@7B 6@7A",actual);
            Check.Same("Queued parts and conservation",(2L,8L,4L,4L),(work.Queued,sim.Created,sim.Disposed,sim.Inside));
            Check.Same("Every measured acquisition tallies its wait",a.Seizures+b.Seizures,work.WaitSeconds.Count);
            Check.Same("Seizures in measured window",warmup==0 ? (3L,3L) : (2L,1L),(a.Seizures,b.Seizures));
        }
        // Two finished parts hold their actual servers while waiting for downstream room.
        {
            var trace = new Trace();
            var sim = new Simulation(1,0,trace);
            var a = new Resource(sim,"A",1);
            var b = new Resource(sim,"B",1);
            new Create(sim,"Source",Duration.Fixed(1),true)
                .To(new Process(sim,"Work",[a,b],Duration.Fixed(1)))
                .To(new Station(sim,"Downstream",new(Duration.Fixed(5))))
                .To(new Dispose(sim,"Out"));
            sim.Run(0,6);
            Check.Same("Blocked part retains B until it can enter downstream at 6 s",
                "1@0A 2@1B 3@2A 4@6B",string.Join(" ",trace.Starts.Select(s=>$"{s.Id}@{s.Time/1_000_000}{s.Member}")));
        }
        var oldTrace = new Trace();
        var old = new Simulation(1,0,oldTrace);
        new Create(old,"In",Duration.Fixed(2)).To(new Dispose(old,"Out"));
        old.Run(0,4);
        Check.Same("Default arrival follows first interval","2000000,4000000",string.Join(",",oldTrace.Arrivals));

        // Values from the executed Using Resource Sets test.mod/test.exp, not the unrelated preferred-order example.
        var model = SourceModel(out var people,out var ids,out string process);
        var doc=ModelFile.Read(ModelFile.Write(model.Doc(8,0,1)));
        Check.Same("Imported schema survives native file round trip",0,Checker.Check(doc).Count);
        var direct=Experiment.Build(doc,0);
        direct.Run(0,8*3600);
        var result=Experiment.Run(doc);
        var structure=new Structure(doc);
        var counts=ids.Select(id=>result.Measures.Single(m=>m.Key==structure.KeyOf(id)&&m.Kind==MeasureKind.ResourceSeizures).Value).ToArray();
        Check.That("One baseline repeat, finite output and unavailable interval",!result.Output.HasInterval && double.IsFinite(result.Output.Mean)
            && !result.IsClear && result.Limiting.Count==0 && result.Candidates.Count==0 && counts.All(v=>!v.HasInterval));
        Check.That("Actual counts by member from Run match engine acquisitions",direct.Resources.Select(r=>(double)r.Seizures).SequenceEqual(counts.Select(v=>v.Mean))
            && direct.Resources.All(r=>result.ResourceSeizures[r.Key].SequenceEqual(new[]{r.Seizures}))
            && counts.Sum(v=>v.Mean)==direct.Created-((Process)direct[structure.KeyOf(process)]).Queued,
            $"in={result.PartsIn}, out={result.PartsOut}, "+string.Join(", ",people.Zip(counts,(n,v)=>$"{n}={v.Mean}")));
        var pair = Experiment.Run(model.Doc(8,0,2));
        var second = Experiment.Build(doc,1);
        second.Run(0,8*3600);
        Check.That("Baseline counts retain both repeats in order",direct.Resources.Zip(second.Resources).All(r=>
            pair.ResourceSeizures[r.First.Key].SequenceEqual(new[]{r.First.Seizures,r.Second.Seizures})));
        try { Estimate.StudentT(.95,0); Check.That("Reject zero degrees of freedom",false); }
        catch (ArgumentOutOfRangeException) { Check.That("Reject zero degrees of freedom",true); }
        model.Editor.SetValue(process,"resourceMembers",Value.Choice(ids[0]+"\n"+ids[0]));
        Check.That("Duplicate members rejected",Checker.Check(model.Editor.Doc).Any(p=>p.Faults.Any(f=>f.Field=="resourceMembers")));
        model.Editor.SetValue(process,"resourceMembers",Value.Choice(ids[0]));
        model.Editor.SetValue(ids[0],"count",new(2));
        Check.That("A member with more than one unit is accepted",!Checker.Check(model.Editor.Doc).Any(p=>p.Faults.Any(f=>f.Field=="resourceMembers")));
        model.Editor.SetValue(process,"resourceMembers",Value.Choice(ids[0]+"\n"+process));
        Check.That("A member that is not a Resource is rejected",
            AdvancedTransferTests.Fault(model.Editor.Doc,process,"resourceMembers")==$"Member '{process}' must reference a Resource.",
            AdvancedTransferTests.Fault(model.Editor.Doc,process,"resourceMembers") ?? "no fault");
        Rules();
        RulesInModels();
    }

    /// Four parts arrive at once, and each works 10 s on one unit of a member of the set: Small, with one unit, or Big,
    /// with three. Returns each part's start, time and member, and the members' places as the Process saves them.
    private static (string Starts, string Saved) Members(SetRule rule, bool bigFirst, Func<Part, double>? member = null)
    {
        var trace = new Trace();
        var sim = new Simulation(1, 0, trace);
        var small = new Resource(sim, "Small", 1);
        var big = new Resource(sim, "Big", 3);
        var saved = new List<string>();
        var work = new Process(sim, "Work", bigFirst ? [big, small] : [small, big], Duration.Fixed(10), null,
            new ProcessOptions(Rule: rule, Member: member, Chosen: (p, place) => saved.Add($"{p.Id}:{place}")));
        new Create(sim, "Parts", Duration.Fixed(1000), true, null, new CreateOptions(PerArrival: () => 4)).To(work).To(new Dispose(sim, "Out"));
        sim.Run(0, 30);
        return (string.Join(" ", trace.Starts.Select(s => $"{s.Id}@{s.Time / 1_000_000}{s.Member}")), string.Join(" ", saved));
    }

    private static void Rules()
    {
        Check.Title("Resource sets: Arena's selection rules, worked out by hand");
        Check.Same("The first free one in the list: Small, then Big three times", "1@0Small 2@0Big 3@0Big 4@0Big", Members(SetRule.Preferred, false).Starts);
        var most = Members(SetRule.LargestRemainingCapacity, false);
        Check.Same("The most units free: Big (3 free, against 1), Big (2), then a tie at 1 each, which goes to Small, first in the list, then Big",
            "1@0Big 2@0Big 3@0Small 4@0Big", most.Starts);
        Check.Same("Save Attribute gives each part the place in the list of the member it was given", "1:2 2:2 3:1 4:2", most.Saved);
        Check.Same("With Big listed first, the tie goes to Big", "1@0Big 2@0Big 3@0Big 4@0Small", Members(SetRule.LargestRemainingCapacity, true).Starts);
        Check.Same("The fewest units busy, Big listed first: a tie at none goes to Big; then Small (none busy); a tie at one each goes to Big; "
            + "then Big, as Small has no unit free", "1@0Big 2@0Small 3@0Big 4@0Big", Members(SetRule.SmallestNumberBusy, true).Starts);
        Check.Same("The fewest units busy, Small listed first", "1@0Small 2@0Big 3@0Big 4@0Big", Members(SetRule.SmallestNumberBusy, false).Starts);
        Check.Same("A specific member: odd parts ask for Small and even ones for Big, so part 3 waits for Small though Big has a unit free",
            "1@0Small 2@0Big 4@0Big 3@10Small", Members(SetRule.SpecificMember, false, p => p.Id % 2 == 1 ? 1 : 2).Starts);
        foreach (double place in new[] { 3, 1.5, 0 })
            Check.That($"A part that asks for member {place} of a set of 2 stops the run, and says why",
                Check.Throws<FormatException>(() => Members(SetRule.SpecificMember, false, _ => place))?.Message
                    == $"Work: part 1 asks for member {place} of its set, which has members 1 to 2.",
                Check.Throws<FormatException>(() => Members(SetRule.SpecificMember, false, _ => place))?.Message ?? "no error");
        var sim = new Simulation(1, 0);
        var one = new Resource(sim, "One", 1);
        Check.That("The specific member rule needs a set, and a formula for the place",
            Check.Throws<ArgumentException>(() => new Process(sim, "A", one, Duration.Fixed(1), null, new(Rule: SetRule.SpecificMember, Member: _ => 1))) != null
            && Check.Throws<ArgumentException>(() => new Process(sim, "B", [one], Duration.Fixed(1), null, new(Rule: SetRule.SpecificMember))) != null);
    }

    private static void RulesInModels()
    {
        // The same four parts, in a model: Who keeps each part's member, and a tally records 10 * PartNumber + Who.
        var b = new ModelTests.Builder();
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Who number"));
        string small = b.Add("resource", "Small", ("count", 1, "")), big = b.Add("resource", "Big", ("count", 3, ""));
        string work = b.Add("process", "Work", ("resourceMode", "cyclic", ""), ("resourceMembers", small + "\n" + big, ""),
            (ProcessActions.SetRule, ProcessActions.MostFree, ""), (ProcessActions.SaveAttribute, "Who", ""), ("work", 10, "s"));
        b.Line(AdvancedTransferTests.Parts(b, 4), work, AdvancedTransferTests.Tally(b, "Member", "10 * PartNumber + Who"),
            AdvancedTransferTests.Tally(b, "Done", "TNOW"), b.Add("dispose", "Out"));
        var doc = b.Doc(1, 0, 1);
        AdvancedTransferTests.Ready(doc, "A Process that takes the member with the most units free, from members of 1 and 3 units, is ready");
        string Member() => AdvancedTransferTests.Show(AdvancedTransferTests.Hour(b.Doc(1, 0, 1)).Statistics.Tally("Member"));
        Check.That("Its parts get Big, Big, Small and Big, members 2, 2, 1 and 2, as worked out by hand",
            AdvancedTransferTests.Hour(doc).Statistics.Tally("Member") is { Count: 4, Minimum: 12, Maximum: 42, Mean: 26.75 }, Member());
        b.Editor.SetValue(work, "resourceMembers", Value.Choice(big + "\n" + small));
        b.Editor.SetValue(work, ProcessActions.SetRule, Value.Choice(ProcessActions.FewestBusy));
        Check.That("The fewest units busy, Big listed first: Big, Small, Big and Big, members 1, 2, 1 and 1",
            AdvancedTransferTests.Hour(b.Doc(1, 0, 1)).Statistics.Tally("Member") is { Count: 4, Minimum: 11, Maximum: 41, Mean: 26.25 }, Member());

        b.Editor.SetValue(work, ProcessActions.SetRule, Value.Choice(ProcessActions.Specific));
        Check.That("The specific member rule asks for the member's place",
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SetIndex)?.StartsWith("Enter the member's place in the list") == true,
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SetIndex) ?? "no fault");
        b.Editor.SetValue(work, ProcessActions.SetIndex, Value.Choice("3"));
        Check.That("A place written as a number is checked before the run",
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SetIndex) == "The set has members 1 to 2.",
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SetIndex) ?? "no fault");
        b.Editor.SetValue(work, ProcessActions.SetIndex, Value.Choice("IF(MOD(PartNumber, 2) == 1, 2, 1)"));
        var sim = AdvancedTransferTests.Hour(b.Doc(1, 0, 1));
        Check.That("Odd parts ask for Small, the second member, and wait for it: part 3 finishes at 20 s, the others at 10 s",
            sim.Statistics.Tally("Done") is { Count: 4, Minimum: 10, Maximum: 20, Mean: 12.5 }
            && sim.Statistics.Tally("Member") is { Count: 4, Mean: 26.5 },
            $"{AdvancedTransferTests.Show(sim.Statistics.Tally("Done"))}; {Member()}");
        b.Editor.SetValue(work, ProcessActions.SetIndex, Value.Choice("PartNumber"));
        Check.That("A place past the end of the set stops the run, and says why",
            AdvancedTransferTests.Problem(b.Doc(1, 0, 1)).Contains("Work: part 3 asks for member 3 of its set, which has members 1 to 2."),
            AdvancedTransferTests.Problem(b.Doc(1, 0, 1)));

        b.Editor.SetValue(work, ProcessActions.SaveAttribute, Value.Choice("Whom"));
        Check.That("Save Attribute names a declared numeric attribute",
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SaveAttribute) == "Work: 'Whom' must be a declared numeric attribute.",
            AdvancedTransferTests.Fault(b.Doc(1, 0, 1), work, ProcessActions.SaveAttribute) ?? "no fault");
        b.Editor.SetValue(work, ProcessActions.SaveAttribute, Value.Blank);
        b.Editor.SetValue(work, ProcessActions.SetIndex, Value.Blank);
        b.Editor.SetValue(work, ProcessActions.SetRule, Value.Choice(ProcessActions.Cyclic));
        string file = ModelFile.Write(b.Doc(1, 0, 1));
        Check.That("A Process that uses neither writes neither, so that earlier versions still open the file",
            !file.Contains(ProcessActions.SetIndex) && !file.Contains(ProcessActions.SaveAttribute) && !file.Contains(ProcessActions.SetRule));
    }
}
