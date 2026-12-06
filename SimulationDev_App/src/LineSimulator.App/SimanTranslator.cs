using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using LineSimulator.Model;

namespace LineSimulator.App;

/// <summary>Translates a single CREATE, FIFO cyclic seize/delay/release and DISPOSE path.</summary>
public static partial class SimanTranslator
{
    private const string Name = @"[A-Za-z][A-Za-z0-9 _-]{0,127}";
    private const string Num = @"(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)";
    private const string Unit = "(Seconds|Minutes|Hours)ToBaseTime";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static InvalidDataException Unsupported(string message) => new("Unsupported SIMAN: " + message);
    private static Match Match(string text, string pattern, string context)
    {
        var m = Regex.Match(text, @"\A(?:" + pattern + @")\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(300));
        return m.Success ? m : throw Unsupported($"{context}: {text[..Math.Min(text.Length, 180)]}");
    }

    private static string[] Statements(string text)
    {
        if (text.Length > 2_000_000) throw Unsupported("input exceeds 2 million characters");
        // Arena emits whole comment lines starting with a semicolon.
        string source = string.Join(' ', text.Split('\n').Where(l => !l.TrimStart().StartsWith(';')));
        var statements = source.Split(';');
        if (statements.Length > 4096 || statements.Any(s => s.Length > 65536) ||
            !string.IsNullOrWhiteSpace(statements[^1])) throw Unsupported("statement limit or missing semicolon");
        return statements[..^1].Select(s => Regex.Replace(s.Trim(), @"\s+", " "))
            .Where(s => s.Length > 0).ToArray();
    }

    private sealed record Block(string Label, string Op, string Args, string? Next);

    private static List<Block> Flow(string model)
    {
        var blocks = new List<Block>();
        var byLabel = new Dictionary<string, int>();
        foreach (var text in Statements(model))
        {
            var m = Match(text, @"(\d+\$) ([A-Z]+)\s*[:,]\s*(.*)", "model block");
            string args = m.Groups[3].Value;
            var next = Regex.Match(args, @":\s*NEXT\((\d+\$)\)$", RegexOptions.IgnoreCase);
            if (!byLabel.TryAdd(m.Groups[1].Value, blocks.Count)) throw Unsupported("duplicate block label");
            blocks.Add(new(m.Groups[1].Value, m.Groups[2].Value.ToUpperInvariant(),
                (next.Success ? args[..next.Index] : args).Trim(), next.Success ? next.Groups[1].Value : null));
        }
        int index = blocks.FindIndex(b => b.Op == "CREATE");
        var path = new List<Block>();
        var visited = new HashSet<int>();
        while (index >= 0 && index < blocks.Count)
        {
            if (!visited.Add(index)) throw Unsupported("cycle at " + blocks[index].Label);
            var block = blocks[index];
            path.Add(block);
            if (block.Op == "DISPOSE" && block.Next == null) break;
            if (block.Next == null) index++;
            else if (!byLabel.TryGetValue(block.Next, out index)) throw Unsupported("unknown destination " + block.Next);
        }
        if (visited.Count != blocks.Count) throw Unsupported("disconnected or unreachable blocks");
        return path;
    }

    private static double Number(string text)
    {
        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ||
            !double.IsFinite(n)) throw Unsupported("numeric value " + text);
        return n;
    }
    private static double Scale(string unit) => unit.ToUpperInvariant() switch
    {
        "SECONDS" => 1, "MINUTES" => 60, "HOURS" => 3600, _ => throw Unsupported("time unit " + unit)
    };

    public static ModelDoc Translate(string modelText, string experimentText)
    {
        var path = Flow(modelText);
        var exp = ExperimentSections(experimentText);
        int pos = 0;
        bool At(string op) => pos < path.Count && path[pos].Op == op;
        string Take(string op) => At(op) ? path[pos++].Args : throw Unsupported($"expected {op} at " +
            (pos < path.Count ? path[pos].Label + " " + path[pos].Op : "end of path"));
        string Counter(string fallback)
        {
            if (!At("ASSIGN")) return fallback;
            var m = Match(Take("ASSIGN"), $@"({Name})\.NumberOut\s*=\s*\1\.NumberOut\s*\+\s*1", "ASSIGN");
            return m.Groups[1].Value;
        }
        void Optional(string op, string pattern)
        {
            if (At(op)) Match(Take(op), pattern, op);
        }

        var create = Match(Take("CREATE"), $@"1,\s*{Unit}\(({Num})\),\s*({Name}):\s*{Unit}\(EXPO\(({Num})\)\)", "CREATE");
        if (Number(create.Groups[2].Value) != 0) throw Unsupported("positive fixed first-arrival offset");
        double interval = Scale(create.Groups[4].Value) * Number(create.Groups[5].Value);
        if (interval <= 0) throw Unsupported("EXPO mean must be positive");
        string source = Counter("Create");
        var queue = path.SingleOrDefaultUnique("QUEUE");
        string queueName = queue.Args;
        string station = queueName.EndsWith(".Queue", StringComparison.OrdinalIgnoreCase) ? queueName[..^6] : queueName;
        string p = Regex.Escape(station);
        Optional("ASSIGN", $@"{p}\.NumberIn\s*=\s*{p}\.NumberIn\s*\+\s*1:\s*{p}\.WIP\s*=\s*{p}\.WIP\s*\+\s*1");
        bool stack = At("STACK");
        if (stack) Match(Take("STACK"), @"1:\s*Save", "STACK");
        Take("QUEUE");
        var seize = Match(Take("SEIZE"), $@"2,\s*VA:\s*SELECT\(({Name}),\s*CYC,\s*\),\s*1", "SEIZE");
        string set = seize.Groups[1].Value;
        var delay = Match(Take("DELAY"), $@"{Unit}\(Triangular\(({Num}),\s*({Num}),\s*({Num})\)\),,\s*VA", "DELAY");
        double[] times = delay.Groups.Cast<Group>().Skip(2)
            .Select(g => Scale(delay.Groups[1].Value) * Number(g.Value)).ToArray();
        if (times[0] > times[1] || times[1] > times[2] || times[0] <= 0 || !double.IsFinite(times[2]))
            throw Unsupported("triangular service bounds");
        Optional("ASSIGN", $@"{p}\.WaitTime\s*=\s*{p}\.WaitTime\s*\+\s*Diff\.WaitTime");
        while (At("TALLY"))
        {
            string tally = Take("TALLY");
            Match(tally, $@"{p}\.(?:WaitTimePerEntity,\s*Diff\.WaitTime|TotalTimePerEntity,\s*Diff\.StartTime),\s*1", "TALLY");
        }
        Optional("ASSIGN", $@"{p}\.VATime\s*=\s*{p}\.VATime\s*\+\s*Diff\.VATime");
        Optional("TALLY", $@"{p}\.VATimePerEntity,\s*Diff\.VATime,\s*1");
        Match(Take("RELEASE"), $@"SELECT\({Regex.Escape(set)},\s*LAST\),\s*1", "RELEASE");
        if (stack) Match(Take("STACK"), @"1:\s*Destroy", "STACK");
        Optional("ASSIGN", $@"{p}\.NumberOut\s*=\s*{p}\.NumberOut\s*\+\s*1:\s*{p}\.WIP\s*=\s*{p}\.WIP\s*-\s*1");
        string sink = Counter("Dispose");
        Match(Take("DISPOSE"), "Yes", "DISPOSE");
        if (pos != path.Count || path[^1].Next != null) throw Unsupported("control flow after DISPOSE");
        var settings = ReadExperiment(exp, queueName, set, create.Groups[3].Value, source, station, sink);
        return Build(source, station, sink, interval, times, settings);
    }

    private static Block SingleOrDefaultUnique(this List<Block> path, string op)
    {
        var matches = path.Where(b => b.Op == op).ToArray();
        return matches.Length == 1 ? matches[0] : throw Unsupported("expected one " + op);
    }

    private static ModelDoc Build(string source, string station, string sink, double interval, double[] times, Settings settings)
    {
        var editor = new Editor();
        string Add(string type, string name, int x, int y)
        {
            string id = editor.Add(type, x, y)!;
            editor.Rename(id, name);
            return id;
        }
        string start = Add(ElementTypes.Create, source, 60, 65);
        string work = Add(ElementTypes.Process, station, 325, 65);
        string end = Add(ElementTypes.Dispose, sink, 590, 65);
        editor.Connect(start, 0, work);
        editor.Connect(work, 0, end);
        editor.SetValue(start, "arrivals", Value.Choice("random"));
        editor.SetValue(start, "interval", new(interval, "", "s"));
        editor.SetValue(start, "firstArrival", Value.Choice("zero"));
        var ids = new List<string>();
        foreach (string member in settings.Members)
        {
            string id = Add(ElementTypes.Resource, member, 60 + 165 * (ids.Count % 5), 250 + 100 * (ids.Count / 5));
            editor.SetValue(id, "count", new(1));
            ids.Add(id);
        }
        editor.SetValue(work, "resourceMode", Value.Choice("cyclic"));
        editor.SetValue(work, "resourceMembers", Value.Choice(string.Join("\n", ids)));
        editor.SetValue(work, "workVaries", Value.Choice("formula"));
        editor.SetValue(work, "work", new(null, $"TRIANGULAR({string.Join(",", times.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))})", "s"));
        editor.SetValue(Editor.SettingsId, "hours", new(settings.Hours));
        editor.SetValue(Editor.SettingsId, "repeats", new(settings.Repeats));
        editor.SetValue(Editor.SettingsId, "warmup", new(0));
        var problems = Checker.Check(editor.Doc);
        if (problems.Count > 0) throw Unsupported(string.Join(", ", problems.SelectMany(pr => pr.Faults.Select(f => pr.Name + " " + f.Fix))));
        return editor.Doc;
    }
}
