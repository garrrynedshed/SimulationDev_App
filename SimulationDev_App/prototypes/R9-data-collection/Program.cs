using Stopwatch = System.Diagnostics.Stopwatch;
using System.Globalization;
using DataCollection;
using LineSimulator.Engine;
using LineSimulator.Model;
using LineSimulator.Tests;

var pcCulture = CultureInfo.CurrentCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string evidence = Path.GetFullPath(args.FirstOrDefault() ?? "build-evidence/slice2");
Directory.CreateDirectory(evidence);
string scratch = Directory.CreateTempSubdirectory("r9-csv-").FullName;
try
{
    Acceptance();
    QueueCheck();
    Benchmark();
    Console.WriteLine("All CSV checks passed.");
}
finally { Directory.Delete(scratch,true); }

void Require(bool condition,string message)
{
    if (!condition) throw new Exception(message);
}
Column[] Columns(params string[] names) => names.Select(n=>new Column(n,n)).ToArray();
void Acceptance()
{
    var b = AssignModels.Build(true);
    var one = new Output("assign 2",Path.Combine(scratch,"one.csv"),Columns("Serial"));
    var two = new Output("assign 4",Path.Combine(evidence,"test-b-file-2.csv"),Columns("Serial","Count","EnterTime","Blocked","BufferWait","TimeInLine"));
    var files = new CsvCollection([one,two]);
    var sim = Experiment.Build(b,0);
    files.Attach(b,sim);
    sim.Run(0,432);
    var baseline = Experiment.Build(b,0);
    baseline.Run(0,432);
    Require(baseline.Fingerprint()==sim.Fingerprint(),"Test B simulation changed.");
    files.Save();
    var first = File.ReadLines(one.Path).Skip(1).Select(s=>s.Split(',')[1]);
    Require(string.Join(",",first)=="30,60,90,130,180,230,280,330,380,430","File 1 times");
    var second = File.ReadLines(two.Path).Skip(1).Select(s=>s.Split(',')).ToArray();
    Require(second.Select((v,i)=>v[0]=="1" && int.Parse(v[2])==i+1 && string.Join(",",v.Skip(3).Prepend(v[1]))==AssignModels.B[i]).All(x=>x)&&second.Length==8,"File 2 values");
    Console.WriteLine("Test B matched both files (10 and 8 rows) and the baseline fingerprint.");
    var a = AssignModels.Build(false);
    var output = new Output("assign 2",one.Path,Columns("Serial","PartType","NewType","TotalWeight","TimeInLine"));
    foreach (var (all,warmup,improvement) in new[]{(true,0,false),(false,144,false),(true,0,true)})
    {
        var collection = new CsvCollection([output],all);
        Parallel.For(0,2,r=>{
            var run=Experiment.Build(a,r);
            collection.Attach(a,run,improvement);
            run.Run(warmup,396-warmup);
        });
        var expected = Enumerable.Range(1,all?2:1).SelectMany(r=>AssignModels.A.Skip(warmup>0?2:0).Select(s=>{
            var fields=s.Split(',');
            return $"{r},{fields[0]},{fields[1]},"+string.Join(",",fields.Skip(1));
        }));
        Require(collection.Lines(output).SequenceEqual(improvement?[]:expected),"Repeat or warm-up filter.");
    }
    Console.WriteLine("Test A matched all 12 rows, four default warm-up rows and zero improvement rows.");
    try { _=new CsvCollection([one,one with {Path=Path.Combine(scratch,"ONE.csv")}]); throw new Exception("Duplicate accepted."); }
    catch (ArgumentException) {}
    var editor=new Editor();
    editor.Load(a);
    string assign=editor.Doc.Elements.Last(e=>e.Type=="assign").Id;
    editor.SetValue(assign,"lines",Value.Choice("PartType = \"=x;\"\"y\"\"\""));
    var locale=new CultureInfo("de-DE");
    var regional=new Output("assign 2",one.Path,new("TimeInLine","Unset"),new("Weight","Weight","kg",2),new("PartType","Type"));
    var pcOutput=regional with {Path=Path.Combine(evidence,"excel-on-this-pc.csv")};
    var pc=new CsvCollection([pcOutput],excelCulture:pcCulture);
    var pcRun=Experiment.Build(editor.Doc,0);
    pc.Attach(editor.Doc,pcRun);
    pcRun.Run(0,60);
    pc.Save();
    var excel=new CsvCollection([regional],excelCulture:locale);
    sim=Experiment.Build(editor.Doc,0);
    excel.Attach(editor.Doc,sim);
    sim.Run(0,60);
    excel.Save();
    Require(File.ReadAllBytes(one.Path).Take(3).SequenceEqual(new byte[]{239,187,191})&&File.ReadLines(one.Path).Last()=="1;60;1;;2,50;\"'=x;\"\"y\"\"\"","Regional CSV");
    byte[] previous=File.ReadAllBytes(one.Path);
    void Failure(Action action)
    {
        try { action(); throw new Exception("Expected file error."); }
        catch(IOException ex) { Require(ex.Message.Contains("available to retry"),ex.Message); }
        Require(File.ReadAllBytes(one.Path).SequenceEqual(previous),"Earlier file changed.");
        Require(excel.Lines(regional).Count()==1,"Lost rows.");
    }
    using(var locked=File.Open(one.Path,FileMode.Open,FileAccess.Read,FileShare.Read))
        Failure(()=>excel.Save());
    Failure(()=>excel.Save((_,_)=>throw new IOException("Injected full disk.")));
    Failure(()=>new CsvCollection([one with {Path=Path.Combine(scratch,"missing","file.csv")}]).Save());
    excel.Save();
    Console.WriteLine("Regional BOM, quoting, text protection, decimals, unset values, duplicate paths, locked file, missing folder and injected full disk passed.");
}

void QueueCheck()
{
    // M/M/1 with mean gap 2 s and service 1 s: Wq = rho/(mu-lambda) = 1 s.
    var editor=new Editor();
    string resource=editor.Add("resource",0,0)!;
    editor.SetValue(resource,"count",new(1));
    string source=editor.Add("create",0,0)!;
    editor.SetValue(source,"arrivals",Value.Choice("random"));
    editor.SetValue(source,"interval",new(2,"","s"));
    string work=editor.Add("process",0,0)!;
    editor.SetValue(work,"resource",Value.Choice(resource));
    editor.SetValue(work,"workVaries",Value.Choice("formula"));
    editor.SetValue(work,"work",new(null,"EXPONENTIAL(1)","s"));
    editor.Connect(source,0,work);
    editor.Connect(work,0,editor.Add("dispose",0,0)!);
    var doc=editor.Doc;
    var means=new double[16];
    long count=0;
    Parallel.For(0,means.Length,r=>{
        var observer=new QueueTrace();
        var sim=Experiment.Build(doc,r,observer);
        var output=new Output("process 1",Path.Combine(scratch,$"queue-{r}.csv"),new Column("WaitingTime","Wait","s"));
        var collection=new CsvCollection([output],true);
        collection.Attach(doc,sim);
        sim.Run(2000,160000);
        var plain=Experiment.Build(doc,r);
        plain.Run(2000,160000);
        Require(plain.Fingerprint()==sim.Fingerprint() && ((Process)plain["process 1"]).WaitSeconds.Sum==((Process)sim["process 1"]).WaitSeconds.Sum,"Random results changed.");
        collection.Save();
        double total=0;
        int rows=0;
        foreach(string line in File.ReadLines(output.Path).Skip(1))
        {
            var fields=line.Split(',');
            double wait=double.Parse(fields[3]);
            Require(observer.Waits.Remove(long.Parse(fields[2]),out double engineWait)&&wait==engineWait,"Individual wait mismatch");
            total+=wait;
            rows++;
        }
        Require(rows==((Dispose)sim["dispose 1"]).Counted,"Missing departures");
        Interlocked.Add(ref count,rows);
        means[r]=total/rows;
    });
    var ci=Estimate.Of(means);
    Console.WriteLine($"M/M/1: {count:N0} exported waits matched individually; mean {ci.Mean:F5} s, 95% CI [{ci.Low:F5}, {ci.High:F5}], theory 1 s.");
    Require(ci.Low>=.98 && ci.High<=1.02,"Confidence interval outside 2%.");
}

void Benchmark()
{
    var doc=AssignModels.Build(false);
    var output=new Output("assign 2",Path.Combine(scratch,"million.csv"),Columns("Serial","PartType","TotalWeight"));
    var timer=Stopwatch.StartNew();
    Experiment.Build(doc,0).Run(0,60_000_000);
    double plain=timer.Elapsed.TotalSeconds;
    timer.Restart();
    var measured=Experiment.Build(doc,0);
    var csv=new CsvCollection([output]);
    csv.Attach(doc,measured);
    measured.Run(0,60_000_000);
    double capture=timer.Elapsed.TotalSeconds;
    timer.Restart();
    csv.Save();
    double save=timer.Elapsed.TotalSeconds;
    Require(File.ReadLines(output.Path).LongCount()==1_000_001,"Million-row count");
    Console.WriteLine($"1,000,000 rows: baseline {plain:F2} s; recording run {capture:F2} s; file write {save:F2} s; additional elapsed {capture+save-plain:F2} s.");
}

internal sealed class QueueTrace : ISimulationListener
{
    private readonly Dictionary<long,long> arrived=[];
    internal readonly Dictionary<long,double> Waits=[];
    public void PartMoved(Part p, LineSimulator.Engine.Element from,IReadOnlyList<PassThrough> through,LineSimulator.Engine.Element to,long t)
    {
        if (to is Process) arrived.Add(p.Id,t);
    }
    public void WorkStarted(Part p,Process at,long t)
    {
        Waits.Add(p.Id,(t-arrived[p.Id])/1e6);
        arrived.Remove(p.Id);
    }
}
