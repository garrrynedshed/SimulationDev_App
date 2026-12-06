using System.Globalization;
using System.IO;
using LineSimulator.Engine;
using LineSimulator.Model;

internal static class QueueAcceptance
{
    public static async Task Run(string directory)
    {
        var editor = new Editor();
        string resource = editor.Add("resource",0,0)!;
        editor.SetValue(resource,"count",new(1));
        string source = editor.Add("create",0,0)!;
        editor.SetValue(source,"arrivals",Value.Choice("random"));
        editor.SetValue(source,"interval",new(2,"","s"));
        string process = editor.Add("process",0,0)!;
        editor.SetValue(process,"resource",Value.Choice(resource));
        editor.SetValue(process,"workVaries",Value.Choice("formula"));
        editor.SetValue(process,"work",new(null,"EXPONENTIAL(1)","s"));
        editor.Connect(source,0,process);
        editor.Connect(process,0,editor.Add("dispose",0,0));
        const int repeats = 16;
        editor.SetValue(Editor.SettingsId,"hours",new(160000.0/3600));
        editor.SetValue(Editor.SettingsId,"warmup",new(2000.0/3600));
        editor.SetValue(Editor.SettingsId,"repeats",new(repeats));
        var plain = editor.Doc;
        string block = editor.Insert("collection", process, 0, 0, 0)!;
        editor.SetValue(block,"csvFile",Value.Choice("waits.csv"));
        editor.SetValue(block,"csvRepeats",Value.Choice("all"));
        editor.SetValue(block,"csvStyle",Value.Choice("standard"));
        editor.SetValue(block,"columns",Value.Choice("WaitingTime | Wait | s"));
        var client = new WorkerClient(Path.Combine(AppContext.BaseDirectory,"LineSimulator.Worker.exe"));
        var result = await client.RunAsync(editor.Doc, _ => { }, default, directory);
        if (result.CsvErrors.Count != 0) throw new Exception(string.Join("\n",result.CsvErrors.Values));
        var means = new double[repeats];
        using var rows = File.ReadLines(Path.Combine(directory,"waits.csv")).Skip(1).GetEnumerator();
        long total = 0;
        for (int r = 0; r < repeats; r++)
        {
            var trace = new QueueTrace();
            var sim = Experiment.Build(plain,r,trace);
            sim.Run(2000,160000);
            foreach (var (part,time,wait) in trace.Departures)
            {
                if (!rows.MoveNext()) throw new Exception("Missing departure");
                var fields = rows.Current.Split(',');
                if (int.Parse(fields[0]) != r+1 || double.Parse(fields[1],CultureInfo.InvariantCulture) != time ||
                    long.Parse(fields[2]) != part || double.Parse(fields[3],CultureInfo.InvariantCulture) != wait)
                    throw new Exception("Recorded departure differs from the independent engine trace");
            }
            total += trace.Departures.Count;
            means[r] = trace.Departures.Average(row => row.Wait);
        }
        var ci = Estimate.Of(means);
        if (rows.MoveNext() || ci.Low < .98 || ci.High > 1.02) throw new Exception("M/M/1 row count or confidence range");
        Console.WriteLine($"M/M/1: {total:N0} individual waits matched; mean {ci.Mean:F5} s, 95% CI [{ci.Low:F5}, {ci.High:F5}], theory 1 s.");
    }

    private sealed class QueueTrace : ISimulationListener
    {
        private readonly Dictionary<long,long> arrivals = [];
        private readonly Dictionary<long,double> waits = [];
        internal readonly List<(long Part,double Time,double Wait)> Departures = [];
        public void PartMoved(Part part, LineSimulator.Engine.Element from, IReadOnlyList<PassThrough> through, LineSimulator.Engine.Element to, long microseconds)
        {
            if (to is Process) arrivals.Add(part.Id,microseconds);
            if (to is Dispose && waits.Remove(part.Id, out double wait) && microseconds > 2_000_000_000)
                Departures.Add((part.Id,microseconds/1e6,wait));
        }
        public void WorkStarted(Part part, Process at, long microseconds)
        {
            waits.Add(part.Id,(microseconds-arrivals[part.Id])/1e6);
            arrivals.Remove(part.Id);
        }
    }
}
