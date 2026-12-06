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
        Check.That("Capacity above one rejected",Checker.Check(model.Editor.Doc).Any(p=>p.Faults.Any(f=>f.Field=="resourceMembers")));
    }
}
