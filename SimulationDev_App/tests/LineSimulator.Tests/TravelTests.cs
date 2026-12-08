using LineSimulator.Engine;
using LineSimulator.Model;
using EngineElement = LineSimulator.Engine.Element;

namespace LineSimulator.Tests;

internal static class TravelTests
{
    private sealed class Listener : ISimulationListener
    {
        public readonly List<(long Entity, long Time)> Entries = [], Leaves = [], Blocks = [];
        public readonly List<(long Entity, long Working, long Blocked)> Finished = [];

        public void PartMoved(Part part, EngineElement from, IReadOnlyList<PassThrough> through, EngineElement to, long microseconds)
        {
            if (to is Travel) Entries.Add((part.Id,microseconds));
            if (from is Travel) Leaves.Add((part.Id,microseconds));
            if (to is Dispose) Finished.Add((part.Id,part.Working,part.BlockedTime));
        }

        public void PartBlocked(Part part, EngineElement at, EngineElement waitingFor, long microseconds)
        {
            if (at is Travel) Blocks.Add((part.Id,microseconds));
        }
    }

    private sealed class Pair(Simulation sim) : PartBuffer(sim,"Pair",2)
    {
        protected override void Start() { MakePart(); MakePart(); }
    }

    /// The acceptance cases of project/briefs/R5-programmer-route-block.md, and what stops a run.
    private static void Routes()
    {
        Check.Title("Route by time or by distance");
        var b = new ModelTests.Builder();
        string source = b.Add("create","In",("firstArrival","zero","")), route = b.Add(ElementTypes.Travel,"Aisle"), station = b.Station("Next",1);
        b.Editor.ApplyFit(source,"fixed",2);
        b.Line(source,route,station,b.Add("dispose","Out"));
        void Set(string field,double? number,string unit) => b.Editor.SetValue(route,field,new(number,"",unit));
        long Trip()
        {
            var doc = ModelFile.Read(ModelFile.Write(b.Doc(1,0,1)));
            return ((Travel)Experiment.Build(doc,0,null)[new Structure(doc).KeyOf(route)]).DurationMicroseconds;
        }
        // The run itself, not only the list of problems, has to refuse.
        void Stops(string what,string fix)
        {
            var refused = Check.Throws<RunProblemException>(()=>Experiment.Run(b.Doc(1,0,1)));
            Check.That(what,refused is RunProblemException r && r.Problem.Text.Contains("Aisle") && r.Problem.Text.Contains(fix),refused?.ToString().Split('\n')[0] ?? "it ran");
        }
        string saved = ModelFile.Write(b.Editor.Doc);
        Check.That("A Route by time is saved as older versions save it",!saved.Contains("moveBy") && !saved.Contains("\"distance\"") && !saved.Contains("\"speed\""));
        Stops("A new Route needs its time","\"time\"");
        Set("travelTime",0,"s");
        Stops("A time of 0 stops the run","\"time\": enter a number above 0");
        Set("travelTime",12,"s");
        Check.Same("Time, 12 s",12_000_000L,Trip());
        string byTime = new Structure(b.Editor.Doc).Signature;
        b.Editor.SetValue(route,RouteBlock.MoveBy,Value.Choice(RouteBlock.ByDistance));
        Stops("Distance is needed","\"distance\" in m");
        Set("distance",30,"m");
        Stops("Speed is needed","\"speed\" in m/s");
        foreach (var (distance,unit,speed,per,seconds) in new (double,string,double,string,double)[]{(30,"m",1.2,"m/s",25),(100,"ft",200,"ft/min",30),(0.5,"km",6,"km/h",300),(88,"ft",60,"mph",1),
            (10,"yd",30,"ft/s",1),(1,"mi",1609.344,"m/min",60d)})
        {
            Set("distance",distance,unit);
            Set("speed",speed,per);
            Check.Same($"{distance} {unit} at {speed} {per}",(long)(seconds*1_000_000),Trip());
        }
        foreach (double bad in new[]{0,-1,double.NaN,double.PositiveInfinity})
            foreach (string field in new[]{"distance","speed"})
            {
                var good = b.Editor.Doc.Find(route)![field];
                Set(field,bad,good.Unit);
                Stops($"A {field} of {bad} stops the run",$"\"{field}\": enter");
                b.Editor.SetValue(route,field,good);
            }
        Set("speed",1e-300,"m/s");
        Stops("A trip longer than the clock can hold stops the run","The trip must take");
        Check.That("Time and Distance models do not share results",new Structure(b.Editor.Doc).Signature != byTime);
        b.Editor.SetValue(route,RouteBlock.MoveBy,Value.Choice(RouteBlock.ByTime));
        Check.Same("Switching back to Time keeps the typed time",12_000_000L,Trip());
        Set("speed",1.2,"m/s");
        Set("distance",30,"m");
        b.Editor.SetValue(route,RouteBlock.MoveBy,Value.Choice(RouteBlock.ByDistance));
        var doc = b.Doc(1,0,1);
        var sheet = ResultsWorkbook.Sheets(doc,Experiment.Run(doc)).Single(s=>s.Name=="Routes");
        Check.That("The workbook gives the method, the units and the trip time",sheet.Rows.Single().SequenceEqual(new object?[]{"Aisle","Distance",$"30 m at {1.2} m/s",25d}));
    }

    internal static void Run()
    {
        Routes();
        Check.Title("Concurrent timed travel");
        var b = new ModelTests.Builder();
        var source = b.Add("create","In",("firstArrival","zero",""));
        b.Editor.ApplyFit(source,"fixed",2);
        var before = b.Station("First",1);
        var route = b.Add(ElementTypes.Travel,"Cross aisle",("travelTime",0.2,"min"));
        var after = b.Station("Second",5);
        b.Line(source,before,route,after,b.Add("dispose","Out"));
        var doc = ModelFile.Read(ModelFile.Write(b.Doc(1,0,1)));
        Check.Same("Travel model reopens with units and connections",0,Checker.Check(doc).Count);
        Check.Same("Persisted trip is 12 seconds",12d,doc.Find(route)!.Seconds("travelTime"));
        var events = new Listener();
        var sim = Experiment.Build(doc,0,events);
        sim.Run(0,23);
        var travel = (Travel)sim[new Structure(doc).KeyOf(route)];
        Check.Same("Scheduled duration in clock ticks",12_000_000L,travel.DurationMicroseconds);
        Check.That("Upstream admits twelve overlapping trips with stable identity",events.Entries.SequenceEqual(
            Enumerable.Range(1,12).Select(id=>((long)id,(2L*id-1)*1_000_000))));
        Check.That("Downstream releases the ready parts in order",events.Leaves.SequenceEqual(
            new (long,long)[]{(1,13_000_000),(2,18_000_000),(3,23_000_000)}));
        Check.That("Blocked callback occurs at physical arrival",events.Blocks.Take(4).SequenceEqual(
            new (long,long)[]{(2,15_000_000),(3,17_000_000),(4,19_000_000),(5,21_000_000)}));
        Check.That("Travel time is separate from working and downstream blocked time",events.Finished.SequenceEqual(
            new (long,long,long)[]{(1,6_000_000,0),(2,6_000_000,3_000_000)}));
        Check.Same("At cutoff nine entities remain in Travel and one at Second",(9L,10L,2L,12L),(travel.Inside,sim.Inside,sim.Disposed,sim.Created));
        var ties = new Listener();
        var paired = new Simulation(1,0,ties);
        new Pair(paired).To(new Travel(paired,"Together",1d)).To(new Dispose(paired,"Out"));
        paired.Run(0,1);
        Check.That("Same-clock entries have independent timers and stable release order",ties.Leaves.SequenceEqual(
            new (long,long)[]{(1,1_000_000),(2,1_000_000)}));

        foreach (double seconds in new[]{0,-1,0.1e-6,double.NaN,double.PositiveInfinity,double.MaxValue})
        {
            Check.That($"Engine refuses travel duration {seconds}",Check.Throws<ArgumentOutOfRangeException>(
                ()=>new Travel(new Simulation(1,0),"Invalid",seconds))!=null);
            b.Editor.SetValue(route,"travelTime",new(seconds,"","s"));
            Check.That("Checker flags the duration before Run",Checker.Check(b.Editor.Doc).Any(p=>p.Id==route && p.Faults.Any(f=>f.Field=="travelTime")));
        }
        b.Editor.SetValue(route,"travelTime",new(1e-6,"","s"));
        Check.That("One clock tick is valid",Checker.Check(b.Editor.Doc).Count==0);
        b.Editor.Connect(source,0,route);
        b.Editor.SetValue(source,"arrivals",Value.Choice("always"));
        Check.That("Unlimited travel cannot meter an always-available Create",Checker.Check(b.Editor.Doc).Any(p=>p.Id==source));
    }
}
