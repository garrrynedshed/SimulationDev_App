using LineSimulator.Engine;
using LineSimulator.Model;
using System.IO;

namespace LineSimulator.Tests;

internal static class ResourceShiftTests
{
    private sealed class Work : ISimulationListener
    {
        internal readonly List<(string Source,long Second)> Starts = [];
        public void WorkStarted(Part part,Process at,long microseconds) => Starts.Add((part.CreateKey,microseconds/1_000_000));
    }

    private static Create Arrival(Simulation sim,string key,long second)
    {
        bool scheduled = false;
        return new(sim,key,null,second == 0,() =>
        {
            if (scheduled || second == 0) return 7*24*3600*1_000_000L;
            scheduled = true;
            return second*1_000_000L;
        });
    }

    internal static void Run()
    {
        CheckOvernight();
        CheckCarryover();
        CheckSharedClockBoundary();
        CheckChairOverflow();
        CheckModel();
        CheckHourlyResults();
        CheckUtilizationFormula();
    }

    private static void CheckUtilizationFormula()
    {
        var model = new ModelTests.Builder();
        model.Editor.SetValue(Editor.SettingsId,"scheduleClockStart",Value.Choice("23:00"));
        model.Editor.SetValue(Editor.SettingsId,"declarations",Value.Choice("attribute Used number"));
        var arrival = model.Add("create","Patients",("arrivals","distribution",""),("firstArrival","zero",""),("interval",10800,"s"));
        var staff = model.Add("resource","Shared | staff",("count",1,""),("staffingSchedule","23:00-00:00 1",""));
        model.Add("resource", "Unused", ("count", 2, ""));
        var care = model.Add("process","Care",("resource",staff,""),("work",5400,"s"));
        var assign = model.Add("assign", "Capture", ("lines","Used = ROUND(ResourceUtilization(\"Shared | staff\"), 2)",""));
        var observe = model.Add("collection","Measurements",("csvFile","usage.csv",""),("csvRepeats","all",""),("csvStyle","standard",""),
            ("columns","Used\nResourceUtilization(\"Shared | staff\",23) | Before midnight | %\nResourceUtilization(\"Shared | staff\",0) | After midnight | %\nResourceUtilization(\"Unused\") | Unused | %\nResourceUtilization(\"Unused\",13) | Unobserved | %",""));
        model.Line(arrival,care,assign,observe,model.Add("dispose","Exit"));
        var sampler = model.Add("create", "Sample clock", ("arrivals","distribution",""), ("interval",4500,"s"), ("firstArrival","interval",""));
        var active = model.Add("collection", "In-service sample", ("csvFile","active.csv",""), ("csvRepeats","all",""),
            ("csvStyle","standard",""), ("columns",$"ResourceUtilization(\"{staff}\") | Current | % | 2",""));
        model.Line(sampler,active,model.Add("dispose","Sampled"));
        var doc = model.Doc(1.5, .5, 1);
        var temp = Directory.CreateTempSubdirectory("resource-utilization-");
        try
        {
            var result = Experiment.Run(doc, csvStaging: temp.FullName, csvDirectory: temp.FullName);
            var rows = File.ReadAllLines(Path.Combine(temp.FullName,$"{observe}-1.rows"));
            Check.Same("Collection and Assign read scheduled utilization at observation time including blank vs zero", "1,5400,1,66.67,50,100,0,",rows[1]);
            var ongoing = File.ReadAllLines(Path.Combine(temp.FullName,$"{active}-1.rows"));
            Check.That("Resource ID lookup includes the open interval while work is underway", ongoing[1].EndsWith(",60.00"));
            Check.That("Sampling has no effect on final hourly accumulator values",
                result.HourlyResources.SequenceEqual(Experiment.Run(doc).HourlyResources));
            var summary = ResourceUtilization.Summarize(result.HourlyResources);
            var r = summary.Single(x => x.Key == new Structure(doc).KeyOf(staff));
            Check.That("Whole-run utilization uses hours through horizon and includes idle standalone resources",
                summary.Length == 2 && Math.Abs(ResourceUtilization.Percent(r.BusyUnitHours,r.StaffedUnitHours)!.Value-50)<1e-8);
            Check.That("Overtime and zero capacity have distinct percentages",
                ResourceUtilization.Percent(3,2) == 150 && ResourceUtilization.Percent(1,0) == null);
            model.Editor.SetValue(observe,"columns",Value.Choice("ResourceUtilization(\"Missing staff\")"));
            Check.That("Unknown utilization resource is rejected in Data collection",
                Checker.Check(model.Editor.Doc).Any(p=>p.Id==observe && p.Faults.Any(f=>f.Field=="columns")));
        }
        finally { temp.Delete(true); }
    }

    private static void CheckHourlyResults()
    {
        var sim = new Simulation(1,0);
        var staff = new Resource(sim,"Staff",new DailyResourceSchedule(0,[new(23*60,0,2)],23*60+15));
        var usage = staff.MeasureByClockHour(23*60+15);
        Arrival(sim,"Single visit",0).To(new Process(sim,"Care",staff,Duration.Fixed(3600))).To(new Dispose(sim,"Out"));
        sim.Run(1800,3600);
        Check.That("Clock-hour occupancy splits midnight, excludes warm-up and retains overtime",
            usage.ObservedHours[23]==0.25 && usage.ObservedHours[0]==0.75 &&
            usage.BusyUnitHours[23]==0.25 && usage.BusyUnitHours[0]==0.25 &&
            usage.StaffedUnitHours[23]==0.5 && usage.StaffedUnitHours[0]==0);

        var m = new ModelTests.Builder();
        m.Editor.SetValue(Editor.SettingsId,"scheduleClockStart",Value.Choice("23:30"));
        m.Editor.SetValue(Editor.SettingsId,"declarations",Value.Choice("attribute Arrival number\nattribute Waited number"));
        var source = m.Add("create","Intake",("arrivals","distribution",""),("firstArrival","zero",""),("interval",3600,"s"));
        var entry = m.Add("assign","Record entry",("lines","Arrival = TimeNow\nWaited = IF(PartNumber=1,0,120)",""));
        var service = m.Add("station","Service",("cycle",3000,"s"));
        var observation = m.Add("collection","Visit recorded",("csvFile","test.csv",""),("columns","Arrival\nWaited",""),
            ("hourlyArrival","Arrival",""),("hourlyWait","Waited",""));
        m.Line(source,entry,service,observation,m.Add("dispose","Out"));
        var hourly = Experiment.Run(m.Doc(2,0,2)).HourlyWaits.ToDictionary(x=>x.Hour);
        Check.That("Wait result pools both repeats at original arrival hour and distinguishes zero from missing",
            hourly[23].Count==2 && hourly[23].TotalWaitSeconds==0 &&
            hourly[0].Count==2 && hourly[0].TotalWaitSeconds==240 && hourly[1].Count==0);
        m.Editor.SetValue(observation,"hourlyArrival",Value.Blank);
        Check.That("Incomplete hourly mappings point to the missing field",Checker.Check(m.Editor.Doc)
            .SelectMany(p=>p.Faults).Any(f=>f.Field=="hourlyArrival"));
    }

    private static void CheckOvernight()
    {
        var sim = new Simulation(1,0);
        var nurses = new Resource(sim,"Nurses",new DailyResourceSchedule(1,[new(23*60,7*60,2),new(6*60,9*60,1)],23*60+30));
        var trace = sim.RunWithAnimationTrace(0,24*3600)!;
        string coverage = string.Join(",",trace.Frames.Select(f=>$"{f.Microseconds/3_600_000_000d:0.#}:{f.Nodes[0].Staffed}"));
        Check.Same("Daily capacity wraps midnight and overlaps add to base staffing","0:3,6.5:4,7.5:2,9.5:1,23.5:3",coverage);
        Check.That("Roster average integrates scheduled capacity over the day",Math.Abs(nurses.MeanStaffedCapacity-43d/24)<1e-12);
        Check.Same("Peak validation is separate from current roster",4,nurses.Capacity);
    }

    private static void CheckCarryover()
    {
        var work = new Work();
        var sim = new Simulation(1,0,work);
        var doctors = new Resource(sim,"Doctors",new DailyResourceSchedule(0,[new(7*60,8*60,1)],6*60));
        var clinic = new Process(sim,"Clinic",doctors,Duration.Fixed(2*3600),
            options:new(Priority:p=>p.CreateKey=="Urgent" ? 2 : 3));
        Arrival(sim,"Routine",0).To(clinic);
        Arrival(sim,"Urgent",1).To(clinic);
        clinic.To(new Dispose(sim,"Out"));
        var trace = sim.RunWithAnimationTrace(0,28*3600)!;
        Check.That("Queued work starts when coverage returns, with acuity precedence",
            work.Starts.SequenceEqual(new[] { ("Urgent",3600L),("Routine",25*3600L) }));
        Check.That("Shift end keeps unfinished work active despite zero scheduled units",
            trace.Frames.Single(f=>f.Microseconds==2*3_600_000_000L).Nodes.Any(n=>n.Key=="Doctors" && n.Staffed==0 && n.Busy==1));
        Check.That("A completed overtime activity does not restart the queue while coverage is zero",
            trace.Frames.Single(f=>f.Microseconds==3*3_600_000_000L).Nodes.Any(n=>n.Key=="Doctors" && n.Staffed==0 && n.Busy==0));
        Check.Same("Both carryover visits finish",(2L,2L,0L),(sim.Created,sim.Disposed,sim.Inside));
    }

    private static void CheckSharedClockBoundary()
    {
        var work = new Work();
        var sim = new Simulation(1,0,work);
        var doctor = new Resource(sim,"Doctors",new DailyResourceSchedule(0,[new(7*60,15*60,1)],14*60));
        var nurse = new Resource(sim,"Nurses",new DailyResourceSchedule(0,[new(15*60,23*60,1)],14*60));
        Arrival(sim,"Visit",0).To(new Process(sim,"Co-treatment",doctor,Duration.Fixed(10),
            options:new(Additional:[new(nurse)]))).To(new Dispose(sim,"Out"));
        sim.Run(0,2*3600);
        Check.Same("Simultaneous staffing boundaries never expose a fictitious overlapping bundle",(0,1L),(work.Starts.Count,sim.Inside));
    }

    private static void CheckChairOverflow()
    {
        var sim = new Simulation(1,0);
        var chair = new Resource(sim,"Chair",1);
        var seat = new TrySeize(sim,"Find seat",new(chair));
        var outflow = new Dispose(sim,"Finished");
        Arrival(sim,"Walk-in A",0).To(seat);
        Arrival(sim,"Walk-in B",0).To(seat);
        Arrival(sim,"Walk-in C",11).To(seat);
        seat.To(new Travel(sim,"Seated wait",10)).To(new Release(sim,"Leave chair",new(chair))).To(outflow);
        var standing = seat.To(new Travel(sim,"Standing wait",10),1);
        standing.To(outflow);
        var trace = sim.RunWithAnimationTrace(0,25)!;
        Check.Same("Two patients can use one chair in succession, and the simultaneous overflow does not block",
            (2L,1L,3L),(chair.Seizures,standing.Entered,sim.Disposed));
        Check.That("Simultaneous seat requests never exceed the physical chair count",
            trace.Frames.All(f=>f.Nodes.Single(n=>n.Key=="Chair").Busy<=1));
    }

    private static void CheckModel()
    {
        var model = new ModelTests.Builder();
        model.Editor.SetValue(Editor.SettingsId,"scheduleClockStart",Value.Choice("06:00"));
        string input = model.Add("create","Arrivals",("arrivals","distribution",""),("firstArrival","zero",""),("interval",8*3600,"s"));
        string staff = model.Add("resource","Staff",("count",0,""),("staffingSchedule","07:00-15:00 2",""));
        string process = model.Add("process","Care",("resource",staff,""),("units",2,""),("work",30,"s"));
        model.Line(input,process,model.Add("dispose","Departures"));
        var doc = ModelFile.Read(ModelFile.Write(model.Doc(2,0,1)));
        Check.Same("Saved daily roster and clock validate when the peak covers demand",0,Checker.Check(doc).Count);
        Check.Same("Clock setting survives the native model round-trip","06:00",doc.Settings["scheduleClockStart"].Text);
        var result = Experiment.Run(doc);
        Check.That("Measured roster capacity is time-weighted from the anchored clock",
            result.Measures.Any(m=>m.Kind==MeasureKind.ScheduledCapacity && m.Value.Mean==1));
        model.Editor.SetValue(process,"units",new(3));
        Check.That("A request above peak scheduled capacity is checked before Run",
            Checker.Check(model.Editor.Doc).Any(p=>p.Faults.Any(f=>f.Field=="units")));
        model.Editor.SetValue(staff,"staffingSchedule",Value.Choice("07:00-07:00 2"));
        model.Editor.SetValue(Editor.SettingsId,"scheduleClockStart",Value.Choice("25:00"));
        var invalid = Checker.Check(model.Editor.Doc).SelectMany(p=>p.Faults).ToArray();
        Check.That("Invalid shift and wall-clock times produce field errors",
            invalid.Any(f=>f.Field=="staffingSchedule") && invalid.Any(f=>f.Field=="scheduleClockStart"));
    }
}
