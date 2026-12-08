using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace LineSimulator.Model;

/// A run's results as an Excel workbook, one sheet per kind of result, like the reports Arena exports. Times are in
/// seconds and shares from 0 to 1, so that the figures can be calculated with.
public static class ResultsWorkbook
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Document = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// One sheet: its name, the column headers, and rows of cells that are text, numbers or empty (null).
    public sealed record Sheet(string Name, string[] Headers, IReadOnlyList<object?[]> Rows);

    /// Writes the workbook beside the destination first, so that a failed export leaves an older file as it was.
    public static void Save(string path, ModelDoc doc, RunResult result)
    {
        string temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, Create(doc, result));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static byte[] Create(ModelDoc doc, RunResult result) => Write(Sheets(doc, result));

    /// The summary first, then only the sheets that have rows.
    public static IReadOnlyList<Sheet> Sheets(ModelDoc doc, RunResult result)
    {
        var structure = new Structure(doc);
        string Name(string key) => key == Experiment.Arrivals ? "Arrivals" : structure.ByKey(key)?.DisplayName ?? key;
        static double? HalfWidth(Estimate? e) => e is { HasInterval: true } x ? (x.High - x.Low) / 2 : null;
        string stop = doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank).Text.Trim();
        var sheets = new List<Sheet>
        {
            new("Summary", ["Item", "Value"],
            [
                ["Simulated time per repeat (h)", doc.Setting("hours")],
                ["Warm-up (h)", doc.Setting("warmup")],
                ["Repeats", doc.Setting("repeats")],
                ["Random seed", doc.Seed],
                ["Stop condition", stop == "" ? "None" : stop],
                ["Repeats that ended early", result.EndedEarly],
                ["Measured time per repeat, average (h)", result.MeasuredHours?.Mean],
                ["Output, good parts/h, average", result.Output.Mean],
                ["Output, half width", HalfWidth(result.Output)],
                ["Output, lowest repeat", result.LowestRun],
                ["Output, highest repeat", result.HighestRun],
                ["What limits output", result.Limiting.Count == 0 ? "Not clear" : string.Join(", ", result.Limiting.Select(Name)) + (result.IsClear ? "" : " (too close to tell apart)")],
                ["Parts in, all repeats", result.PartsIn],
                ["Parts out, all repeats", result.PartsOut],
                ["Parts inside at the end, all repeats", result.PartsInside],
                ["Parts ended in batches, all repeats", result.PartsEnded],
                ["Parts in batches at the end, all repeats", result.PartsInBatches],
            ]),
            new("Entities", ["Parts", "In per repeat", "Half width", "Out per repeat", "Half width", "In the model at any moment", "Half width",
                "Time in the model (s)", "Half width", "Shortest (s)", "Longest (s)", "Value added (s)", "Non-value added (s)", "Waiting (s)",
                "Transfer (s)", "Blocked (s)", "Other (s)"],
                [.. result.Entities.Select(e => new object?[] { e.Type == null ? "All parts" : e.Type == "" ? "No entity type" : e.Type,
                    e.In.Mean, HalfWidth(e.In), e.Out.Mean, HalfWidth(e.Out), e.WorkInProcess.Mean, HalfWidth(e.WorkInProcess),
                    e.TotalSeconds?.Mean, HalfWidth(e.TotalSeconds), e.MinimumSeconds, e.MaximumSeconds, e.ValueAddedSeconds?.Mean,
                    e.NonValueAddedSeconds?.Mean, e.WaitingSeconds?.Mean, e.TransferSeconds?.Mean, e.BlockedSeconds?.Mean, e.OtherSeconds?.Mean })]),
            new("Measures", ["Element", "Measure", "Average", "Half width", "Low", "High"],
                [.. result.Measures.Select(m => new object?[] { Name(m.Key), Describe(m.Kind), m.Value.Mean, HalfWidth(m.Value),
                    m.Value.HasInterval ? m.Value.Low : null, m.Value.HasInterval ? m.Value.High : null })]),
            new("Stations", ["Station", "Working", "Down", "Changeover", "Waiting", "Blocked"],
                [.. result.Stations.Select(s => new object?[] { Name(s.Key), s.Working, s.Down, s.Changeover, s.Waiting, s.Blocked })]),
            new("Resources", ["Resource", "Busy unit-hours", "Staffed unit-hours", "Utilization (%)"],
                [.. ResourceUtilization.Summarize(result.HourlyResources).Select(r => new object?[] { Name(r.Key), r.BusyUnitHours, r.StaffedUnitHours,
                    ResourceUtilization.Percent(r.BusyUnitHours, r.StaffedUnitHours) })]),
            new("Routes", ["Route", "Moves by", "Setting", "Time per trip (s)"],
                [.. RouteBlock.List(doc, System.Globalization.CultureInfo.CurrentCulture).Select(r => new object?[] { r.Name, r.MoveBy, r.Setting, r.Seconds })]),
            new("Recorded statistics", ["Statistic", "Kind", "Average", "Half width", "Minimum", "Maximum", "Observations", "Repeats"],
                [.. result.Statistics.Select(s => new object?[] { s.Name, KindOf(s), s.Value?.Mean, HalfWidth(s.Value),
                    s.Minimum, s.Maximum, s.IsCounter || s.Kind != StatisticKind.Record ? null : s.Observations, s.Repeats })]),
            new("Frequencies", ["Statistic", "Value", "State", "Share of the time", "Half width", "Stays per repeat", "Half width", "Average stay (s)"],
                [.. result.Frequencies.SelectMany(f => f.Values.Select(v => new object?[] { f.Name, v.Value, v.State, v.Share.Mean, HalfWidth(v.Share),
                    v.Stays.Mean, HalfWidth(v.Stays), v.AverageSeconds }))]),
            new("What limits output", ["Candidate", "Kind", "Gain if 10% faster (good parts/h)", "Half width", "Named as the limit"],
                [.. result.Candidates.Select(c => new object?[] { Name(c.Key), c.Kind.ToString(), c.Gain.Mean, HalfWidth(c.Gain),
                    result.Limiting.Contains(c.Key) ? "Yes" : "No" })]),
        };
        return [sheets[0], .. sheets.Skip(1).Where(s => s.Rows.Count > 0)];
    }

    public static string KindOf(RecordedStatistic s) => s.Kind switch
    {
        StatisticKind.TimePersistent => "Time-persistent",
        StatisticKind.Output => "Output",
        _ => s.IsCounter ? "Counter" : "Tally"
    };

    public static string Describe(MeasureKind kind) => kind switch
    {
        MeasureKind.ScrapPerHour => "Scrap, parts per hour",
        MeasureKind.NotCountedPerHour => "Not counted, parts per hour",
        MeasureKind.PartsInBuffer => "Parts in it, at any moment",
        MeasureKind.WaitSeconds => "Wait before work starts (s)",
        MeasureKind.ResourceInUse => "Use, share of peak capacity",
        MeasureKind.PartsWaitingToEnter => "Parts waiting to enter, at any moment",
        MeasureKind.ResourceSeizures => "Seizures per repeat",
        MeasureKind.ScheduledCapacity => "Staffed units on average",
        MeasureKind.PartsWaiting => "Parts waiting in its queue, at any moment",
        MeasureKind.ResourceBusy => "Units busy, at any moment",
        MeasureKind.HeldSeconds => "Wait until released (s)",
        MeasureKind.MatchSeconds => "Wait for a match (s)",
        MeasureKind.ResourceDown => "Down for failures, share of the time",
        MeasureKind.ResourceFailures => "Failures per repeat",
        MeasureKind.UnitWaitSeconds => "Wait for a transporter unit (s)",
        MeasureKind.TransporterBusy => "Units busy, at any moment",
        MeasureKind.TransporterInUse => "Use, share of its units",
        MeasureKind.SpaceWaitSeconds => "Wait for space on a conveyor (s)",
        MeasureKind.ConveyorParts => "Parts on it, at any moment",
        MeasureKind.ConveyorUse => "Use, share of its cells",
        MeasureKind.BatchesReleasedBySize => "Batches released by size per repeat",
        MeasureKind.BatchesReleasedByMaximumWait => "Batches released by maximum wait per repeat",
        _ => kind.ToString()
    };

    // ---------------------------------------------------------------- writing
    public static byte[] Write(IReadOnlyList<Sheet> sheets)
    {
        if (sheets.Count == 0) throw new ArgumentException("A workbook needs at least one sheet.", nameof(sheets));
        var names = SheetNames(sheets);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string path, XElement root)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new System.Text.UTF8Encoding(false));
                new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(writer, SaveOptions.DisableFormatting);
            }
            Part("[Content_Types].xml", new XElement(Types + "Types",
                new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(Types + "Override", new XAttribute("PartName", "/xl/workbook.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement(Types + "Override", new XAttribute("PartName", "/xl/styles.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")),
                sheets.Select((_, i) => new XElement(Types + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{i + 1}.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
            Part("_rels/.rels", new XElement(Rel + "Relationships", Relationship("rId1", "officeDocument", "xl/workbook.xml")));
            Part("xl/workbook.xml", new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R),
                new XElement(S + "sheets", sheets.Select((_, i) => new XElement(S + "sheet", new XAttribute("name", names[i]),
                    new XAttribute("sheetId", i + 1), new XAttribute(R + "id", $"rId{i + 1}"))))));
            Part("xl/_rels/workbook.xml.rels", new XElement(Rel + "Relationships",
                sheets.Select((_, i) => Relationship($"rId{i + 1}", "worksheet", $"worksheets/sheet{i + 1}.xml")),
                Relationship($"rId{sheets.Count + 1}", "styles", "styles.xml")));
            Part("xl/styles.xml", Styles());
            for (int i = 0; i < sheets.Count; i++) Part($"xl/worksheets/sheet{i + 1}.xml", Worksheet(sheets[i]));
        }
        return stream.ToArray();
    }

    private static XElement Relationship(string id, string type, string target) => new(Rel + "Relationship",
        new XAttribute("Id", id), new XAttribute("Type", $"{Document}/{type}"), new XAttribute("Target", target));

    /// Excel allows 31 characters, without : \ / ? * [ ], and no two sheets with the same name in any letter case.
    private static string[] SheetNames(IReadOnlyList<Sheet> sheets)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. sheets.Select(sheet =>
        {
            string name = string.Concat(Clean(sheet.Name).Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']'))).Trim('\'', ' ');
            if (name == "") name = "Sheet";
            name = name.Length > 31 ? name[..31] : name;
            for (int n = 2; !used.Add(name); n++) name = $"{(name.Length > 27 ? name[..27] : name)} ({n})";
            return name;
        })];
    }

    private static XElement Worksheet(Sheet sheet)
    {
        int columns = Math.Max(sheet.Headers.Length, sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Length));
        var rows = new List<XElement> { Row(1, [.. sheet.Headers], header: true) };
        for (int i = 0; i < sheet.Rows.Count; i++) rows.Add(Row(i + 2, sheet.Rows[i], header: false));
        return new(S + "worksheet",
            new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", 0),
                new XElement(S + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"),
                    new XAttribute("state", "frozen")))),
            new XElement(S + "cols",
                new XElement(S + "col", new XAttribute("min", 1), new XAttribute("max", 1), new XAttribute("width", 36), new XAttribute("customWidth", 1)),
                columns > 1 ? new XElement(S + "col", new XAttribute("min", 2), new XAttribute("max", columns), new XAttribute("width", 16), new XAttribute("customWidth", 1)) : null),
            new XElement(S + "sheetData", rows));
    }

    private static XElement Row(int number, object?[] cells, bool header) => new(S + "row", new XAttribute("r", number),
        cells.Select((value, i) => Cell($"{Column(i)}{number}", value, header)));

    private static XElement Cell(string reference, object? value, bool header)
    {
        var cell = new XElement(S + "c", new XAttribute("r", reference));
        if (header) cell.Add(new XAttribute("s", 1));
        double? number = value switch { double d => d, float f => f, int n => n, long n => n, decimal m => (double)m, _ => null };
        if (number is double x)
        {
            // Excel has no value for infinity or "not a number": such a cell stays empty.
            if (double.IsFinite(x)) cell.Add(new XElement(S + "v", x.ToString("R", CultureInfo.InvariantCulture)));
        }
        else if (value != null)
            cell.Add(new XAttribute("t", "inlineStr"), new XElement(S + "is",
                new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""))));
        return cell;
    }

    /// A, B, ..., Z, AA, AB, ...
    private static string Column(int index)
    {
        string name = "";
        for (int n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// Removes characters that XML cannot hold, such as control characters in a name.
    private static string Clean(string text) => text.All(XmlConvert.IsXmlChar) ? text : string.Concat(text.Where(XmlConvert.IsXmlChar));

    private static XElement Styles() => new(S + "styleSheet",
        new XElement(S + "fonts", new XAttribute("count", 2),
            new XElement(S + "font", new XElement(S + "sz", new XAttribute("val", 11)), new XElement(S + "name", new XAttribute("val", "Calibri"))),
            new XElement(S + "font", new XElement(S + "b"), new XElement(S + "sz", new XAttribute("val", 11)), new XElement(S + "name", new XAttribute("val", "Calibri")))),
        new XElement(S + "fills", new XAttribute("count", 2),
            new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "none"))),
            new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "gray125")))),
        new XElement(S + "borders", new XAttribute("count", 1),
            new XElement(S + "border", new XElement(S + "left"), new XElement(S + "right"), new XElement(S + "top"), new XElement(S + "bottom"), new XElement(S + "diagonal"))),
        new XElement(S + "cellStyleXfs", new XAttribute("count", 1),
            new XElement(S + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0))),
        new XElement(S + "cellXfs", new XAttribute("count", 2),
            new XElement(S + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0)),
            new XElement(S + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 1), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0),
                new XAttribute("applyFont", 1))),
        new XElement(S + "cellStyles", new XAttribute("count", 1),
            new XElement(S + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0))));
}
