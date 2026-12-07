using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

internal static class PriorityResourceTests
{
    private sealed class Trace : ISimulationListener
    {
        internal readonly List<(string Arrival, string Activity, long Seconds)> Starts = [];
        public void WorkStarted(Part part, Process at, long microseconds) =>
            Starts.Add((part.CreateKey, at.Key, microseconds/1_000_000));
    }

    private static Create Once(Simulation sim, string key, long seconds)
    {
        int scheduled = 0;
        return new(sim,key,null,seconds == 0,
            () => 1_000_000L*(seconds > 0 && scheduled++ == 0 ? seconds : 1000));
    }

    internal static void Run()
    {
        CheckRouting();
        CheckPriority();
        CheckInterruption();
        CheckReservationBundle();
    }

    private static void CheckRouting()
    {
        var model = new ModelTests.Builder();
        model.Editor.SetValue(Editor.SettingsId,"declarations",Value.Choice("attribute Acuity number"));
        string create = model.Add("create","Visits",("arrivals","distribution",""),("firstArrival","zero",""),("interval",1,"s"));
        string assign = model.Add("assign","Acuity",("lines","Acuity = IF(MOD(PartNumber,2)=0,2,4)",""));
        string decide = model.Add("decide","Urgent?",("decideMode","formula",""),("condition","Acuity <= 2",""));
        string yes = model.Add("dispose","Urgent"), no = model.Add("dispose","Routine");
        model.Line(create,assign,decide,yes);
        model.Editor.Connect(decide,1,no);
        var doc = ModelFile.Read(ModelFile.Write(model.Doc(.001,0,1)));
        Check.Same("Formula choice survives file round-trip",0,Checker.Check(doc).Count);
        var sim = Experiment.Build(doc,0);
        sim.Run(0,4);
        var structure = new Structure(doc);
        Check.Same("Decide sees the immediately prior assignment",(2L,3L),
            (((Dispose)sim[structure.KeyOf(yes)]).Entered,((Dispose)sim[structure.KeyOf(no)]).Entered));
    }

    private static void CheckPriority()
    {
        var trace = new Trace();
        var sim = new Simulation(1,0,trace);
        var pool = new Resource(sim,"Physicians",1);
        var work = new Process(sim,"Exam",pool,Duration.Fixed(10),
            options: new(Priority: p => p.CreateKey.StartsWith("Urgent",StringComparison.Ordinal) ? 2 : 4));
        foreach (var (name,arrival) in new[] { ("Busy",0L), ("Routine",1L), ("Urgent first",2L), ("Urgent next",3L) })
            Once(sim,name,arrival).To(work);
        work.To(new Dispose(sim,"Out"));
        sim.Run(0,45);
        Check.Same("Priority first; FIFO among equally urgent requests",
            "Busy@0,Urgent first@10,Urgent next@20,Routine@30",
            string.Join(",",trace.Starts.Select(s => $"{s.Arrival}@{s.Seconds}")));
        Check.Same("Resource queue preserves visits",(4L,4L,0L),(sim.Created,sim.Disposed,sim.Inside));
    }

    private static void CheckInterruption()
    {
        var trace = new Trace();
        var sim = new Simulation(1,0,trace);
        var pool = new Resource(sim,"Doctors",2);
        var completed = new List<(string Arrival,double At,double FirstStart,double Work,double Wait)>();
        int draws = 0;
        var exam = new Process(sim,"Exam",pool,default,_ => { draws++; return 10_000_000; },
            new(Priority: _=>3,Interruptible:true,FirstStart:p=>p.SetAttribute("FIRST",sim.Seconds)));
        var urgent = new Process(sim,"Stabilize",pool,Duration.Fixed(3),options:
            new(Units:2,Priority:_=>1,CanInterrupt:true,FirstStart:p=>p.SetAttribute("FIRST",sim.Seconds)));
        var record = new Assign(sim,"Record",p => completed.Add((p.CreateKey,sim.Seconds,(double)p.Attribute("FIRST")!,
            p.Working/1e6,p.Waiting/1e6)));
        record.To(new Dispose(sim,"Out"));
        Once(sim,"Routine",0).To(exam).To(record);
        Once(sim,"Urgent",4).To(urgent).To(record);
        var playback = sim.RunWithAnimationTrace(0,15)!;
        Check.Same("A two-doctor emergency interrupts the exam and the exam resumes",
            "Routine@0,Urgent@4,Routine@7",string.Join(",",trace.Starts.Select(s => $"{s.Arrival}@{s.Seconds}")));
        Check.Same("Interrupted exam duration is drawn once",1,draws);
        Check.That("Service stamps preserve first start and the stale completion has no effect",
            completed.SequenceEqual(new[] { ("Urgent",7d,4d,3d,0d), ("Routine",13d,0d,10d,3d) }));
        Check.That("Recorded state shows the interrupted exam in its queue with both doctors on stabilization",
            playback.Frames.Single(f=>f.Microseconds==4_000_000).Nodes.Any(n=>n.Key=="Exam" && n.Queued==1) &&
            playback.Frames.Single(f=>f.Microseconds==4_000_000).Nodes.Any(n=>n.Key=="Doctors" && n.Busy==2));
    }

    private static void CheckReservationBundle()
    {
        var trace = new Trace();
        var sim = new Simulation(1,0,trace);
        var room = new Resource(sim,"Room",1);
        var nurse = new Resource(sim,"Nurse",1);
        var outflow = new Dispose(sim,"Out");
        Once(sim,"Boarding",0).To(new Seize(sim,"Reserve",new(room))).To(new Travel(sim,"Bed stay",10))
            .To(new Release(sim,"Free",new(room))).To(outflow);
        Once(sim,"Bundled visit",1).To(new Process(sim,"Nurse and room",nurse,Duration.Fixed(1),
            options:new(Additional:[new(room)],Priority:_=>1))).To(outflow);
        Once(sim,"Nurse-only visit",2).To(new Process(sim,"Nurse only",nurse,Duration.Fixed(1))).To(outflow);
        sim.Run(0,20);
        Check.Same("A room reservation persists through travel and queued bundles leave the nurse free",
            "Nurse-only visit@2,Bundled visit@10",string.Join(",",trace.Starts.Select(s => $"{s.Arrival}@{s.Seconds}")));
        Check.Same("Reserved and bundled resource visits conserved",(3L,3L,0L),(sim.Created,sim.Disposed,sim.Inside));
    }
}
