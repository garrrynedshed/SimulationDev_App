using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using LineSimulator.Engine;
using LineSimulator.Model;

namespace DataCollection;

internal sealed record Column(string Value,string Heading,string Unit = "",int? Decimals = null);
internal sealed record Output(string After,string Path,params Column[] Columns);

internal sealed class Recorder(Simulation sim,string key,Action<Part> record) : PassThrough(sim,key)
{
    protected override int Choose(Part part) => 0;
    protected override void Passed(Part part) { if (Sim.Measuring) record(part); }
}

internal sealed class CsvCollection
{
    private readonly Output[] outputs;
    private readonly CultureInfo culture;
    private readonly string separator;
    private readonly bool all, excel;
    private readonly ConcurrentDictionary<(Output,int),List<string>> rows = new();
    public CsvCollection(Output[] outputs,bool allRepeats=false,CultureInfo? excelCulture=null)
    {
        this.outputs = outputs;
        all = allRepeats;
        excel = excelCulture != null;
        culture = excelCulture ?? CultureInfo.InvariantCulture;
        separator = excel ? culture.TextInfo.ListSeparator : ",";
        if (outputs.Select(o=>Path.GetFullPath(o.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=outputs.Length)
            throw new ArgumentException("Choose a different CSV file for each block.");
        if (outputs.SelectMany(o=>o.Columns).Any(c=>c.Decimals is <0 or >15)) throw new ArgumentException("Use 0 to 15 decimals.");
    }
    private string Text(string s)
    {
        if (s.TrimStart() is {Length:>0} trimmed && "=+-@".Contains(trimmed[0])) s="'"+s;
        return s.Contains(separator) || s.IndexOfAny(['"', '\n','\r'])>=0 ? "\""+s.Replace("\"","\"\"")+"\"" : s;
    }
    public void Attach(ModelDoc doc, Simulation sim,bool improvement=false)
    {
        if (improvement || (!all && sim.Repeat!=1)) return;
        var data = new ModelFormulas(doc,sim,new(doc));
        for (int i=0;i<outputs.Length;i++)
        {
            var output = outputs[i];
            var read = output.Columns.Select(c=>data.Reader(c.Value)).ToArray();
            var batch = new List<string>();
            if (!rows.TryAdd((output,sim.Repeat),batch)) throw new InvalidOperationException("Repeat already recorded.");
            sim[output.After].InsertAfter(new Recorder(sim,"CSV "+i,p=>{
                var fields = new string[3+read.Length];
                fields[0]=sim.Repeat.ToString(culture);
                fields[1]=sim.Seconds.ToString("R",culture);
                fields[2]=p.Id.ToString(culture);
                for (int j=0;j<read.Length;j++)
                    fields[3+j]=read[j](p) switch {
                        null => "", string s => Text(s),
                        double n => n.ToString(output.Columns[j].Decimals is {} places ? $"F{places}" : "R",culture),
                        _ => throw new InvalidOperationException("Unexpected column type.")
                    };
                if (fields[^1].Length == 0) fields[^1] = "\"\"";
                batch.Add(string.Join(separator,fields));
            }));
        }
    }
    public IEnumerable<string> Lines(Output output) => rows.Where(k=>k.Key.Item1==output)
        .OrderBy(k=>k.Key.Item2).SelectMany(k=>k.Value);
    // Called after every simulation has succeeded. Each destination is committed independently.
    public void Save(Action<StreamWriter,string>? writeRow=null)
    {
        foreach (var output in outputs)
        {
            string temp = Path.GetFullPath(output.Path)+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using (var writer=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(excel)))
                {
                    writer.WriteLine(string.Join(separator,new[]{"Repeat","Time (s)","Part"}.Concat(output.Columns.Select(c=>Text(c.Unit==""?c.Heading:$"{c.Heading} ({c.Unit})")))));
                    foreach (var line in Lines(output))
                        if (writeRow==null) writer.WriteLine(line); else writeRow(writer,line);
                }
                File.Move(temp,output.Path,true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Could not save {output.Path}. Simulation results and CSV rows are available to retry. {e.Message}",e);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
