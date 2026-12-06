using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using LineSimulator.Engine;

namespace LineSimulator.Model;

internal static class CollectionBlock
{
    public const string Key = "collection";
    public static readonly ElementType Type = new(Key, "Data collection", "Flow",
        "Record Repeat, Time (s), Part and selected values as a part passes. Relative files go beside the model, or in Documents for a new model.",
        "M3 3h14v14H3zM3 8h14M8 8v9")
    {
        Exits = [""],
        Fields = [
            new("csvFile", "Output file (.csv)", FieldKind.Script),
            new("columns", "Columns, one per line: value | heading | unit | decimals", FieldKind.Script),
            new("csvRepeats", "Record after warm-up", FieldKind.Choice) { Options = [new("first","First repeat"), new("all","All repeats")] },
            new("csvStyle", "File style", FieldKind.Choice) { Options = [new("excel","Excel on this PC"), new("standard","Standard")] }
        ]
    };

    internal sealed record Column(string Name, string Heading, int? Decimals);
    internal static IEnumerable<Column> Columns(Element e)
    {
        foreach (var line in e.Choice("columns").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split('|', StringSplitOptions.TrimEntries);
            if (fields.Length > 4 || fields[0] == "") throw new FormatException($"Invalid column '{line}'. Use value | heading | unit | decimals.");
            string heading = fields.ElementAtOrDefault(1) is { Length: > 0 } label ? label : fields[0];
            if (fields.ElementAtOrDefault(2) is { Length: > 0 } unit) heading += $" ({unit})";
            int? decimals = null;
            if (fields.ElementAtOrDefault(3) is { Length: > 0 } places)
            {
                if (!int.TryParse(places, out int n) || n is < 0 or > 15) throw new FormatException($"Use 0 to 15 decimals in '{line}'.");
                decimals = n;
            }
            yield return new(fields[0], heading, decimals);
        }
    }

    internal static string Destination(Element e, string directory)
    {
        string path = e.Choice("csvFile").Trim();
        if (!Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
            path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException("Enter a CSV file name ending in .csv.");
        return Path.GetFullPath(path, directory);
    }

    internal static void Check(Element e, ModelFormulas? formulas, string? directory, HashSet<string> paths, List<Fault> faults)
    {
        try
        {
            if (!paths.Add(Destination(e, directory ?? Environment.CurrentDirectory)))
                throw new FormatException("Choose a different CSV file for each block.");
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or NotSupportedException)
        { faults.Add(new("csvFile", ex.Message, false)); }
        try { foreach (var c in Columns(e)) formulas?.Reader(c.Name); }
        catch (FormatException ex) { faults.Add(new("columns", ex.Message, false)); }
    }
}

internal sealed class CsvFormat(Element e)
{
    internal bool Excel => e.Choice("csvStyle") == "excel";
    internal CultureInfo Culture => Excel ? CultureInfo.CurrentCulture : CultureInfo.InvariantCulture;
    internal string Separator => Excel ? Culture.TextInfo.ListSeparator : ",";
    internal string Text(string value)
    {
        if (value.TrimStart() is { Length: > 0 } trimmed && "=+-@".Contains(trimmed[0])) value = "'" + value;
        return value.Contains(Separator) || value.IndexOfAny(['"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

// Each baseline repeat owns its writers. I/O faults disable that block and leave the simulation running.
internal sealed class CollectionRepeat(string directory, ConcurrentDictionary<string,string> errors) : IDisposable
{
    private readonly List<(Element Block, StreamWriter Writer)> writers = [];
    internal static string Segment(string directory, Element block, int repeat) => Path.Combine(directory, $"{block.Id}-{repeat}.rows");
    internal static bool FileError(Exception ex) => ex is IOException or UnauthorizedAccessException;
    internal static string Message(Element e, Exception ex) => $"{e.DisplayName}: could not save {e.Choice("csvFile")}. Simulation results were kept. {ex.Message}";

    internal Action<Part> Observe(Element e, Simulation sim, ModelFormulas formulas)
    {
        if (sim.Repeat != 1 && e.Choice("csvRepeats") != "all") return _ => { };
        var format = new CsvFormat(e);
        var columns = CollectionBlock.Columns(e).Select(c => (Read: formulas.Reader(c.Name), Pattern: c.Decimals is int n ? $"F{n}" : "R")).ToArray();
        StreamWriter writer;
        try
        {
            writer = new StreamWriter(Segment(directory, e, sim.Repeat), false, new UTF8Encoding(format.Excel && sim.Repeat == 1));
            writers.Add((e,writer));
            if (sim.Repeat == 1)
                writer.WriteLine(string.Join(format.Separator, new[] { "Repeat", "Time (s)", "Part" }
                    .Concat(CollectionBlock.Columns(e).Select(c => format.Text(c.Heading)))));
        }
        catch (Exception ex) when (FileError(ex)) { errors[e.Id] = Message(e,ex); return _ => { }; }
        return part =>
        {
            if (!sim.Measuring || errors.ContainsKey(e.Id)) return;
            var fields = new string[3 + columns.Length];
            fields[0] = sim.Repeat.ToString(format.Culture);
            fields[1] = sim.Seconds.ToString("R",format.Culture);
            fields[2] = part.Id.ToString(format.Culture);
            for (int j = 0; j < columns.Length; j++)
                fields[3+j] = columns[j].Read(part) switch
                {
                    null => "", string s => format.Text(s),
                    double value => value.ToString(columns[j].Pattern,format.Culture),
                    _ => throw new InvalidOperationException("Unexpected column type.")
                };
            try { writer.WriteLine(string.Join(format.Separator, fields)); }
            catch (Exception ex) when (FileError(ex)) { errors[e.Id] = Message(e,ex); }
        };
    }

    public void Dispose()
    {
        foreach (var (block, writer) in writers)
            try { writer.Dispose(); }
            catch (Exception ex) when (FileError(ex)) { errors[block.Id] = Message(block,ex); }
    }
}
