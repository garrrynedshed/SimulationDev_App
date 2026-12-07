using System.Globalization;
using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

internal static class AssignTests
{
    internal static void Run()
    {
        foreach (bool b in new[]{false,true})
        {
            var doc = AssignModels.Build(b);
            doc = ModelFile.Read(ModelFile.Write(doc));
            Check.Same("Reopened Assign model is ready",0,Checker.Check(doc).Count);
            foreach (var (repeat,warmup) in new[]{(0,0),(1,0),(0,144)})
            {
                var sim = Experiment.Build(doc,repeat);
                var data = new ModelFormulas(doc,sim,new(doc));
                string[] names = b ? ["TimeNow","Serial","Count","EnterTime","Blocked","BufferWait","TimeInLine"]
                    : ["TimeNow","Serial","PartType","NewType","TotalWeight","TimeInLine"];
                var readers = names.Select(data.Reader).ToArray();
                var rows = new List<string>();
                sim[b ? "assign 4":"assign 2"].InsertAfter(new Assign(sim,"Read",p=>{
                    if (sim.Measuring) rows.Add(string.Join(",",readers.Select(f=>Convert.ToString(f(p),CultureInfo.InvariantCulture))));
                    if (b && (!Equals(data.Reader("BlockedTime")(p),data.Reader("Blocked")(p)) ||
                        !Equals(data.Reader("WaitingTime")(p),data.Reader("BufferWait")(p)))) throw new Exception("Part timing differs.");
                }));
                sim.Run(warmup,(b?432:396)-warmup);
                var expected = (b?AssignModels.B:AssignModels.A).Where(s=>int.Parse(s.Split(',')[0])>warmup);
                Check.Same($"All values {(b?"B":"A")} repeat {repeat+1} warm-up {warmup}",string.Join("|",expected),string.Join("|",rows));
            }
        }
        var editor = new Editor();
        editor.Load(AssignModels.Build(false));
        string id = editor.Doc.Elements.First(e=>e.Type=="assign").Id;
        editor.SetValue(id,"lines",Value.Choice("Serial = 1\nCount = Serail"));
        Check.That("Unknown name before run",Checker.Check(editor.Doc).Any(p=>p.Faults.Any(f=>f.Fix.Contains("Assign 1, line 2")&&f.Fix.Contains("Serail"))));
        string[] formulas = ["NOT (1>2) AND 2<=2 OR 0", "MAX(0,MIN(1,3))", "ROUND(0.51)", "ROUNDUP(.01)",
            "MOD(3,2)", "IF(2<>3,1,1/0)", "UNIFORM(1,1)", "TRIANGULAR(1,1,1)", "NORMAL(1,0)",
            "IF(EXPONENTIAL(2)>=0,1,0)", "PICK(100,1,0,2)", "(2+4)/3*2-3"];
        editor.SetValue(id,"lines",Value.Choice(string.Join("\n",formulas.Select(s=>"Count = Count + ("+s+")"))));
        var station = editor.Doc.Elements.Single(e=>e.Type=="station");
        editor.SetValue(station.Id,"cycleVaries",Value.Choice("formula"));
        editor.SetValue(station.Id,"cycle",new(null,"Count","s"));
        var timed = Experiment.Build(editor.Doc,0);
        timed.Run(0,1);
        Check.Same("Formula functions and ordered updates",(double)formulas.Length,(double)timed.Variables["COUNT"]);
        editor.SetValue(station.Id,"cycle",new(null,"-1","s"));
        try { Experiment.Build(editor.Doc,0).Run(0,1); Check.That("Negative duration stops run",false); }
        catch (FormatException ex) { Check.That("Negative duration identifies station",ex.Message.Contains("S1")&&ex.Message.Contains("-1")); }
    }
}
