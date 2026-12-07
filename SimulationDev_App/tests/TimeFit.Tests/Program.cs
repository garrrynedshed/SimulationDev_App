using System.Globalization;
using LineSimulator.Engine;
using LineSimulator.Model;

var original = ModelFile.Open(Path.Combine(AppContext.BaseDirectory,"distribution-fit.model"));
var editor = new Editor();
editor.Load(original);
string source = original.Elements.Single(e => e.Type == "create").Id;
string process = original.Elements.Single(e => e.Type == "process").Id;
int checks = 0;

void Check(bool pass,string label)
{
    if (!pass) throw new Exception(label);
    Console.WriteLine("PASS " + label);
    checks++;
}
void Apply(string target,string family,params double[] seconds)
{
    if (editor.ApplyFit(target,family,seconds) is {} error) throw new Exception(error);
}
Trace Observe(ModelDoc doc,int repeat=0)
{
    var trace = new Trace();
    Experiment.Build(doc,repeat,trace).Run(0,2000);
    return trace;
}

foreach ((string family,double[] parameters) in new (string,double[])[] {
    ("Constant",[2.1]),("Exponential",[3]),("Uniform",[0,4]),("Triangular",[0,0,5]) })
{
    editor.Load(original);
    Apply(source,family,parameters);
    Apply(process,family,parameters);
    var fit = editor.Doc;
    var a = Observe(fit);
    var reopened = ModelFile.Read(ModelFile.Write(fit));
    var b = Observe(reopened);
    var gaps = a.Arrivals.Zip(a.Arrivals.Prepend(0L),(now,previous)=>now-previous).ToArray();
    Check(Checker.Check(reopened).Count==0 && gaps.Length>100 && a.Services.Count>100 &&
        a.Arrivals.SequenceEqual(b.Arrivals) && a.Services.SequenceEqual(b.Services), family+" seeded arrival and service traces survive reopen");
    if (family=="Exponential")
        Check(a.Arrivals.SequenceEqual(Observe(original with {
            Elements = original.Elements.Replace(original.Find(source)!, original.Find(source)! with {
                Values = original.Find(source)!.Values.SetItem("interval",new(3,"","s")) })
        }).Arrivals),"Fitted exponential uses the existing Create stream and draw sequence");
    if (family!="Constant")
    {
        var other=Observe(fit,1);
        Check(!a.Arrivals.SequenceEqual(other.Arrivals) && !a.Services.SequenceEqual(other.Services),family+" independent repeat streams");
    }
    if (family!="Exponential")
        Check(gaps.Concat(a.Services).All(x=>x>=Simulation.ToMicroseconds(parameters[0]) && x<=Simulation.ToMicroseconds(parameters[^1])),
            family+" realized draws within specified support");
    Apply(process,"constant",0);
    Check(Observe(editor.Doc).Arrivals.SequenceEqual(a.Arrivals),"Changing service leaves "+family+" arrival draws identical");
}

editor.Load(original);
foreach ((string target,string family,double[] args_) in new (string,string,double[])[] {
    (source,"Fixed",[0]), (source,"Exponential",[0.03e-6]), (source,"Uniform",[0,1e-6]),
    (source,"Triangular",[0,0,2e-6]), (source,"Uniform",[4,2]), (process,"Triangular",[1,9,3]),
    (process,"Fixed",[double.PositiveInfinity]), (process,"Exponential",[0]), (source,"Uniform",[double.NaN,3]),
    (source,"Fixed",[1e20]), (process,"Fixed",[-1]), (source,"Unknown",[2]), (source,"Fixed",[]),
    ("deleted","Fixed",[1]), (original.Elements.First(e=>e.Type=="resource").Id,"Fixed",[1]) })
    Check(editor.ApplyFit(target,family,args_)!=null && ReferenceEquals(original,editor.Doc) && !editor.CanUndo,
        $"Reject {family}({string.Join(",",args_)}) for {target} before any clock or undo change");

editor.Locked=true;
Check(editor.ApplyFit(process,"constant",0)!=null && ReferenceEquals(editor.Doc,original),"Locked target rejected atomically");
editor.Locked=false;
Apply(source,"constant",1e-6);
Check(Checker.Check(editor.Doc).Count==0,"One-microsecond constant arrival accepted");
editor.SetValue(source,"interval",new(null,"EXPONENTIAL(0.00000003)","s"));
Check(Checker.Check(editor.Doc).Any(p=>p.Id==source && p.Faults.Any(f=>f.Fix.Contains("tick"))),"Loaded or manually entered tiny mean rejected before run");
editor.Load(original);
editor.SetValue(source,"firstArrival",Value.Choice("zero"));
Apply(source,"uniform",0,2e-6);
Apply(process,"constant",0);
var ties=new Trace();
Experiment.Build(editor.Doc,0,ties).Run(0,0.0005);
Check(ties.Arrivals[0]==0 && ties.Arrivals.Distinct().Count()<ties.Arrivals.Count && ties.Arrivals[^1]>=499 &&
    ties.Services.All(duration=>duration==0),"Zero first arrival preserved; valid simultaneous gaps and zero service advance through 500 microseconds");
editor.Load(original);
Apply(source,"constant",10);
var afterSource=editor.Doc;
Apply(process,"constant",3);
Apply(process,"constant",3);
editor.Undo();
Check(ReferenceEquals(afterSource,editor.Doc),"One undo restores full Process state after identical reapply");
editor.Undo();
Check(ReferenceEquals(original,editor.Doc) && !editor.CanUndo,"Second undo restores original Create and Process");
editor.Redo();
editor.Redo();

var temp=Directory.CreateTempSubdirectory("time-fit-");
try
{
    var path=Path.Combine(temp.FullName,"reopened.model");
    ModelFile.Save(editor.Doc,path);
    var doc=ModelFile.Open(path);
    var result=Experiment.Run(doc,csvStaging:temp.FullName,csvDirectory:temp.FullName);
    Check(result.CsvErrors.Count==0 && result.PartsIn==8640 && result.PartsOut==8637,
        "Three eight-hour repeats: 8640 arrivals, 8637 departures; improvement runs also completed");
    var collectors=doc.Elements.Where(e=>e.Type=="collection").ToArray();
    for (int repeat=1;repeat<=3;repeat++)
    {
        string[][] Rows(string id) => File.ReadLines(Path.Combine(temp.FullName,$"{id}-{repeat}.rows"))
            .Skip(repeat==1?1:0).Select(line=>line.Split(',')).ToArray();
        var admissions=Rows(collectors[0].Id);
        var services=Rows(collectors[1].Id);
        Check(admissions.Length==2880 && admissions.Select((r,i)=>double.Parse(r[3],CultureInfo.InvariantCulture)==(i+1)*10).All(x=>x) &&
            services.Length==2879 && services.All(r=>r[3]=="3" && r[4]=="0"),"Separate arrival and service recordings match every fitted value in repeat "+repeat);
    }
}
finally { temp.Delete(true); }
SavedDistributionChecks.Run(original, source, process, Check, doc => Observe(doc));
Console.WriteLine($"All {checks} fit checks passed.");

internal sealed class Trace : ISimulationListener
{
    public readonly List<long> Arrivals=[];
    public readonly List<long> Services=[];
    public void PartCreated(Part part,LineSimulator.Engine.Element at,long microseconds) => Arrivals.Add(microseconds);
    public void PartMoved(Part part,LineSimulator.Engine.Element from,IReadOnlyList<PassThrough> through,LineSimulator.Engine.Element to,long microseconds)
    {
        if (from is Process) Services.Add(part.Working);
    }
}
