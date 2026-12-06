using System.Text;

if (args.Length is < 2 or > 3)
{
    Console.Error.WriteLine("Usage: LegacyImport INPUT OUTPUT.csv [XLSX-SHEET]");
    return 2;
}

var utf8 = new UTF8Encoding(false, true);
try
{
    string output = Path.GetFullPath(args[1]);
    if (!Path.GetExtension(output).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Output must have a .csv extension.");
    if (File.Exists(output))
        throw new IOException("Output already exists. Choose a new path.");

    string format = Path.GetExtension(args[0]).ToLowerInvariant();
    if (args.Length == 3 && format != ".xlsx")
        throw new InvalidDataException("Sheet selection requires an XLSX source.");
    using var source = File.OpenRead(args[0]);
    using var reader = new StreamReader(source, utf8, true, leaveOpen: true);
    var records = format switch
    {
        ".csv" => Delimited.Read(reader, ','),
        ".tsv" => Delimited.Read(reader, '\t'),
        ".xlsx" => Workbook.Read(source, args.ElementAtOrDefault(2)),
        _ => throw new InvalidDataException("Supported inputs are .csv, .tsv and .xlsx.")
    };
    var table = records.Where(row => row.Any(value => value.Length != 0)).ToList();
    if (table.Count == 0)
        throw new InvalidDataException("Source contains no header.");
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string[] header = table[0];
    for (int i = 0; i < header.Length; i++)
    {
        string stem = header[i].Trim();
        if (stem.Length == 0) stem = $"Column_{i + 1}";
        string name = stem;
        for (int n = 2; !names.Add(name); n++) name = $"{stem}_{n}";
        header[i] = name;
    }

    string temp = Path.Combine(Path.GetDirectoryName(output)!, Path.GetRandomFileName());
    using (var staging = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
    {
        try
        {
            using (var writer = new StreamWriter(staging, utf8, leaveOpen: true))
            {
                foreach (var row in table)
                {
                    if (row.Length > header.Length)
                        throw new InvalidDataException($"Record has {row.Length} fields for {header.Length} headers.");
                    for (int i = 0; i < header.Length; i++)
                    {
                        if (i > 0) writer.Write(',');
                        writer.Write('"');
                        if (i < row.Length) writer.Write(row[i].Replace("\"", "\"\""));
                        writer.Write('"');
                    }
                    writer.Write("\r\n");
                }
            }
            staging.Position = 0;
            using var check = new StreamReader(staging, utf8, false, leaveOpen: true);
            int verified = 0;
            foreach (var fields in Delimited.Read(check, ','))
            {
                if (verified >= table.Count || fields.Length != header.Length ||
                    fields.Where((value, i) => value != (table[verified].ElementAtOrDefault(i) ?? "")).Any())
                    throw new InvalidDataException("Output field verification failed.");
                verified++;
            }
            if (verified != table.Count) throw new InvalidDataException("Output row count differs.");
            staging.Close();
            File.Move(temp, output);
        }
        finally
        {
            staging.Close();
            File.Delete(temp);
        }
    }
    Console.WriteLine($"Verified {table.Count - 1} data rows and {header.Length} columns. Wrote {output}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Import failed: {ex.Message}");
    return 1;
}

static class Delimited
{
    public static IEnumerable<string[]> Read(TextReader reader, char delimiter)
    {
        var row = new List<string>();
        while (reader.Peek() >= 0)
        {
            var field = new StringBuilder();
            if (reader.Peek() == '"')
            {
                reader.Read();
                while (true)
                {
                    int c = reader.Read();
                    if (c == -1) throw new InvalidDataException("Unterminated quoted field.");
                    if (c == '"')
                    {
                        if (reader.Peek() != '"') break;
                        reader.Read();
                    }
                    field.Append((char)c);
                }
            }
            else
            {
                while (reader.Peek() is int c && c >= 0 && c != delimiter && c != '\r' && c != '\n')
                {
                    if (c == '"') throw new InvalidDataException("Unexpected quote in an unquoted field.");
                    field.Append((char)reader.Read());
                }
            }
            row.Add(field.ToString());
            int end = reader.Read();
            if (end == delimiter)
            {
                if (reader.Peek() == -1) row.Add("");
                continue;
            }
            if (end == '\r' && reader.Peek() == '\n') reader.Read();
            if (end != -1 && end != '\r' && end != '\n')
                throw new InvalidDataException("Expected a delimiter or line ending after a field.");
            yield return row.ToArray();
            row.Clear();
        }
        if (row.Count > 0) yield return row.ToArray();
    }
}
