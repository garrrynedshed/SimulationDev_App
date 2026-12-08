using System.Globalization;
using System.Text;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's ReadWrite module, reading a file: each part that passes reads the next line of a CSV file into attributes,
/// variables or Entity.Type, in the order of the columns. The Data collection block writes files.
public static class ReadWriteBlock
{
    public const string File = "readFile", Into = "readInto", Headings = "readHeadings", AtEnd = "readAtEnd", Style = "readStyle",
        Exit = "exit", Rewind = "rewind", Ignore = "ignore", Error = "error", Skip = "-";

    internal static readonly ElementType Type = new(ElementTypes.ReadWrite, "ReadWrite", "Flow",
        "Reads the next line of a CSV file as each part passes, into attributes, variables or Entity.Type. Takes no time. "
        + "Relative files are found beside the model. The file is read as each run starts.",
        "M4 3h8l4 4v10H4zM12 3v4h4M7 10h6M7 13h6")
    {
        Exits = ["Read", "File ended"],
        Fields = [
            new(File, "File to read (.csv or .txt)", FieldKind.Script) { Arena = "Operating System File Name, in the File data module" },
            new(Into, "Read into, one name per line in the order of the columns (- skips a column)", FieldKind.Script) { Arena = "Assignments" },
            new(Headings, "The first line of the file", FieldKind.Choice) { Options = [new("yes", "Has headings: skip it"), new("no", "Has values: read it")] },
            new(AtEnd, "When every line has been read", FieldKind.Choice) { Options = [
                new(Exit, "Parts leave by File ended", "Arena's Dispose: connect File ended to a Dispose to end them there."),
                new(Rewind, "Start again from the first line"),
                new(Ignore, "Parts read nothing", "Arena's Ignore: the values stay as they were."),
                new(Error, "Stop the run")], Arena = "End of File Action, in the File data module: Dispose, Rewind, Ignore or Error" },
            new(Style, "File style", FieldKind.Choice) { Options = [
                new("standard", "Standard", "Commas between values and a point before decimals."),
                new("excel", "Excel on this PC", "The list separator and decimal sign of this PC's region settings.")] }]
    };

    internal static string[] Exits(Element e) => e.Choice(AtEnd) == Exit ? ["Read", "File ended"] : [""];

    public static string Summary(Element e) => Path.GetFileName(e.Choice(File).Trim()) is { Length: > 0 } name ? name : "No file";

    private static string[] Names(Element e) => e.Choice(Into).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string PathOf(Element e, string directory)
    {
        string file = e.Choice(File).Trim();
        if (Path.GetExtension(file).ToLowerInvariant() is not (".csv" or ".txt") || file.IndexOfAny(Path.GetInvalidPathChars()) >= 0
            || Path.GetFileName(file).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException("Enter a file name ending in .csv or .txt.");
        return Path.GetFullPath(file, directory);
    }

    private static (CultureInfo Culture, string Separator) StyleOf(Element e) => e.Choice(Style) == "excel"
        ? (CultureInfo.CurrentCulture, CultureInfo.CurrentCulture.TextInfo.ListSeparator) : (CultureInfo.InvariantCulture, ",");

    /// <param name="directory">The model's folder, to look for the file. Null: not known, so the file is not looked for.</param>
    internal static void Check(Element e, ModelFormulas? formulas, string? directory, List<Fault> faults)
    {
        if (e[File].IsBlank) faults.Add(new(File, "Enter the file to read, such as orders.csv.", true));
        else
            try
            {
                string path = PathOf(e, directory ?? Environment.CurrentDirectory);
                if (directory != null && !System.IO.File.Exists(path)) faults.Add(new(File, $"There is no file {path}.", false));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException) { faults.Add(new(File, ex.Message, false)); }
        var names = Names(e);
        if (names.All(n => n == Skip)) faults.Add(new(Into, "Enter at least one name to read into, such as an attribute declared in the run settings.", true));
        else if (formulas != null)
            foreach (string name in names.Where(n => n != Skip))
                try { formulas.Setter(name, CultureInfo.InvariantCulture); }
                catch (FormatException ex)
                {
                    faults.Add(new(Into, ex.Message, false));
                    break;
                }
    }

    /// Reads the file, and makes the element part of the simulation.
    internal static ReadLines Build(Simulation sim, Element e, string key, ModelFormulas formulas, string directory)
    {
        string path = PathOf(e, directory), file = Path.GetFileName(path);
        var (culture, separator) = StyleOf(e);
        List<(int Line, string[] Values)> lines;
        try { lines = Parse(System.IO.File.ReadAllText(path), separator); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new FormatException($"{e.DisplayName}: could not read {path}. {ex.Message}"); }
        if (e.Choice(Headings) == "yes" && lines.Count > 0) lines.RemoveAt(0);
        var names = Names(e);
        var targets = names.Select(n => n == Skip ? null : formulas.Setter(n, culture)).ToArray();
        var atEnd = e.Choice(AtEnd) switch { Rewind => EndOfFile.Rewind, Ignore => EndOfFile.Ignore, Error => EndOfFile.Error, _ => EndOfFile.Exit };
        if (atEnd == EndOfFile.Rewind && lines.Count == 0) throw new FormatException($"{e.DisplayName}: {file} has no lines to read again and again.");
        return new ReadLines(sim, key, [.. lines.Select(l => l.Values)], (part, values, index) =>
        {
            string Where() => $"{e.DisplayName}: line {lines[index].Line} of {file}";
            if (values.Length < targets.Length)
                throw new FormatException($"{Where()} has {values.Length} values, but there are {targets.Length} names to read into.");
            for (int c = 0; c < targets.Length; c++)
                try { targets[c]?.Invoke(part, Unprotected(values[c])); }
                catch (FormatException ex) { throw new FormatException($"{Where()}, column {c + 1}: {ex.Message}"); }
        }, atEnd);
    }

    /// The Data collection block puts an apostrophe before text that starts as a spreadsheet formula would. It is taken off.
    private static string Unprotected(string value) => value.Length > 1 && value[0] == '\'' && "=+-@".Contains(value[1]) ? value[1..] : value;

    /// The lines of a CSV file, with the number of the line each starts on. Values in double quotes can hold the separator,
    /// line breaks and doubled quotes. Empty lines are left out.
    internal static List<(int Line, string[] Values)> Parse(string text, string separator)
    {
        var lines = new List<(int, string[])>();
        var values = new List<string>();
        var value = new StringBuilder();
        bool quoted = false, any = false;
        int line = 1, start = 1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') { value.Append(c); if (c == '\n') line++; }
                else if (i + 1 < text.Length && text[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && value.Length == 0) quoted = any = true;
            else if (string.CompareOrdinal(text, i, separator, 0, separator.Length) == 0)
            {
                values.Add(value.ToString());
                value.Clear();
                i += separator.Length - 1;
                any = true;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                End();
                start = ++line;
            }
            else
            {
                value.Append(c);
                any = true;
            }
        }
        End();
        return lines;

        void End()
        {
            if (any) lines.Add((start, [.. values, value.ToString()]));
            values.Clear();
            value.Clear();
            any = false;
        }
    }
}
