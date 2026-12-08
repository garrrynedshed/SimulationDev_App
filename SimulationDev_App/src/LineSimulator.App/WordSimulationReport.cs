using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using LineSimulator.Model;

namespace LineSimulator.App;

internal static class WordSimulationReport
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";

    internal static void Save(string destination, string name, ModelDoc doc, IReadOnlyList<string> activity,
        FinishedRun? current, FinishedRun? comparison, string comparisonName, IReadOnlyList<ReportFigure> figures)
    {
        string path = Path.GetFullPath(destination);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                void Xml(string part, XElement element)
                {
                    using var stream = zip.CreateEntry(part).Open();
                    new XDocument(element).Save(stream, SaveOptions.DisableFormatting);
                }
                XElement Link(string id, string type, string target) => new(Rel + "Relationship",
                    new XAttribute("Id", id), new XAttribute("Type", R.NamespaceName + "/" + type), new XAttribute("Target", target));
                XElement Override(string part, string mime) => new(Types + "Override",
                    new XAttribute("PartName", "/word/" + part + ".xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + mime + "+xml"));
                Xml("[Content_Types].xml", new(Types + "Types",
                    new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(Types + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")),
                    Override("document", "document.main"), Override("styles", "styles")));
                Xml("_rels/.rels", new(Rel + "Relationships", Link("document", "officeDocument", "word/document.xml")));
                var links = new XElement(Rel + "Relationships", Link("styles", "styles", "styles.xml"));
                var body = new XElement(W + "body", Paragraph("Simulation report", "Title"), Paragraph(name, "Subtitle"));
                body.Add(Paragraph("Session activity", "Heading1"));
                foreach (string entry in activity) body.Add(Paragraph(entry));
                if (activity.Count == 0) body.Add(Paragraph("No activity was recorded in this session."));
                body.Add(Paragraph("Simulation results", "Heading1"));
                if (current == null)
                    body.Add(Paragraph("Run the current model to include its simulation results."));
                else
                {
                    var metrics = new List<string[]> { new[] { "Run measure", name } };
                    if (comparison != null) metrics[0] = ["Run measure", name, comparisonName];
                    void Metric(string label, Func<FinishedRun, string> value) => metrics.Add(comparison == null
                        ? [label, value(current)] : [label, value(current), value(comparison)]);
                    Metric("Run length per repeat (h)", r => r.Doc.Setting("hours").ToString("G"));
                    Metric("Warm-up (h)", r => r.Doc.Setting("warmup").ToString("G"));
                    Metric("Repeats", r => r.Doc.Setting("repeats").ToString("G"));
                    Metric("Random seed", r => r.Doc.Seed.ToString());
                    if (current.Result.EndedEarly + (comparison?.Result.EndedEarly ?? 0) > 0 || HasStopCondition(current) || comparison != null && HasStopCondition(comparison))
                    {
                        Metric("Stop condition", r => r.Doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank).Text is { Length: > 0 } stop ? stop : "None");
                        Metric("Repeats that ended early", r => r.Result.EndedEarly.ToString("N0"));
                        Metric("Measured time per repeat, average (h)", r => r.Result.MeasuredHours?.Mean.ToString("0.###") ?? "-");
                    }
                    Metric("Output (completed units/h)", r => r.Result.Output.Mean.ToString("0.###"));
                    Metric("Parts entered", r => r.Result.PartsIn.ToString("N0"));
                    Metric("Parts exited", r => r.Result.PartsOut.ToString("N0"));
                    Metric("Parts remaining", r => r.Result.PartsInside.ToString("N0"));
                    if (current.Result.PartsEnded + current.Result.PartsInBatches + (comparison?.Result.PartsEnded ?? 0) + (comparison?.Result.PartsInBatches ?? 0) > 0)
                    {
                        Metric("Parts ended in batches", r => r.Result.PartsEnded.ToString("N0"));
                        Metric("Parts held in batches at the end", r => r.Result.PartsInBatches.ToString("N0"));
                    }
                    body.Add(Table(metrics, comparison == null ? [5100, 4260] : [3000, 3180, 3180]));
                    void AddVisits(FinishedRun scenario, string scenarioName)
                    {
                        if (scenario.Result.Visits.Length == 0) return;
                        var structure = new Structure(scenario.Doc);
                        body.Add(Paragraph("Patient waiting time in the system", "Heading1",
                            pageBreak: scenario == current || current.Result.Visits.Length == 0));
                        body.Add(Paragraph(scenarioName, "Heading2"));
                        foreach (var visit in scenario.Result.Visits)
                        {
                            body.Add(Paragraph(VisitDisplay.Description(structure.ByKey(visit.Key))));
                            body.Add(Table(VisitDisplay.Rows(visit).Prepend(VisitDisplay.Headers), [4900, 2260, 2200]));
                        }
                    }
                    AddVisits(current, name);
                    if (comparison != null) AddVisits(comparison, comparisonName);
                    if (current.Result.Entities.Count > 0 || comparison?.Result.Entities.Count > 0)
                    {
                        body.Add(Paragraph("Parts in the model", "Heading1"));
                        body.Add(Paragraph(Words.EntityDefinition));
                        foreach (var (scenario, scenarioName) in comparison == null ? [(current, name)] : new[] { (current, name), (comparison, comparisonName) })
                        {
                            if (scenario.Result.Entities.Count == 0) continue;
                            if (comparison != null) body.Add(Paragraph(scenarioName, "Heading2"));
                            body.Add(Table(scenario.Result.Entities.Select(Words.DescribeCounts).Prepend([.. Words.EntityCountHeaders.Select(h => h.Replace('\n', ' '))]),
                                [2160, 1200, 1200, 1200, 1200, 1200, 1200]));
                            body.Add(Paragraph(""));
                            body.Add(Table(scenario.Result.Entities.Select(Words.DescribeTimes).Prepend([.. Words.EntityTimeHeaders.Select(h => h.Replace('\n', ' '))]),
                                [1660, 1100, 1100, 1100, 1100, 1100, 1100, 1100]));
                        }
                    }
                    if (figures.Count > 0)
                    {
                        bool hourly = current.Result.HourlyResources.Length + current.Result.HourlyWaits.Length > 0;
                        body.Add(Paragraph(hourly ? "Hourly results" : "Result graphs", "Heading1", pageBreak: true));
                    }
                    for (int i = 0; i < figures.Count; i++)
                    {
                        var figure = figures[i];
                        string id = $"figure{i + 1}", media = $"media/{id}.png";
                        using (var stream = zip.CreateEntry("word/" + media, CompressionLevel.NoCompression).Open())
                            stream.Write(figure.Png);
                        links.Add(Link(id, "image", media));
                        body.Add(Paragraph(figure.Title, "Heading2"), Image(i + 1, id, figure), Paragraph(figure.Description, "Caption"));
                    }
                    AddResourceUtilization(body, current, name);
                    if (comparison != null) AddResourceUtilization(body, comparison, comparisonName);
                }
                body.Add(Paragraph("Process flow", "Heading1", pageBreak: true));
                var elements = doc.Elements.Where(e => !e.Kind.IsShared).ToArray();
                var roots = elements.Where(e => e.Type == ElementTypes.Create).Select(e => e.DisplayName);
                var exits = elements.Where(e => e.Type == ElementTypes.Dispose).Select(e => e.DisplayName);
                if (roots.Any()) body.Add(Paragraph("Entries: " + string.Join(", ", roots) + "."));
                if (exits.Any()) body.Add(Paragraph("Exits: " + string.Join(", ", exits) + "."));
                if (elements.Length > 0)
                {
                    body.Add(Paragraph("Read each connected sequence from left to right. At its last step, follow the listed exit into the next sequence."));
                    body.Add(Table(FlowRows(elements), [5800, 3560]));
                }
                var resources = doc.Elements.Where(e => e.Type == ElementTypes.Resource).ToArray();
                if (resources.Length > 0)
                {
                    body.Add(Paragraph("Model resources", "Heading1"));
                    var rows = new List<string[]> { new[] { "Resource", "Base units", "Daily staffing shifts" } };
                    foreach (var e in resources)
                        rows.Add([e.DisplayName, e["count"].Number?.ToString("G") ?? "—",
                            string.IsNullOrWhiteSpace(e.Choice("staffingSchedule")) ? "Constant capacity" : e.Choice("staffingSchedule")]);
                    body.Add(Table(rows, [3700, 1260, 4400]));
                }
                var routes = RouteBlock.List(doc, System.Globalization.CultureInfo.CurrentCulture).ToArray();
                if (routes.Length > 0)
                {
                    body.Add(Paragraph("Routes", "Heading1"));
                    body.Add(Table(routes.Select(r => new[] { r.Name, r.MoveBy, r.Setting == "" ? "—" : r.Setting, r.Seconds?.ToString("0.######") ?? "—" })
                        .Prepend(["Route", "Moves by", "Setting", "Time per trip (s)"]), [3700, 1260, 2600, 1800]));
                }
                body.Add(new XElement(W + "sectPr",
                    new XElement(W + "pgSz", new XAttribute(W + "w", 12240), new XAttribute(W + "h", 15840)),
                    new XElement(W + "pgMar", new[] { "left", "right", "top", "bottom" }.Select(side => new XAttribute(W + side, 1440)))));
                Xml("word/document.xml", new(W + "document", new XAttribute(XNamespace.Xmlns + "w", W), body));
                Xml("word/styles.xml", Styles());
                Xml("word/_rels/document.xml.rels", links);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static bool HasStopCondition(FinishedRun run) => !run.Doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank).IsBlank;

    private static void AddResourceUtilization(XElement body, FinishedRun run, string scenario)
    {
        if (run.Result.HourlyResources.Length == 0) return;
        var structure = new Structure(run.Doc);
        string Name(string key) => structure.ByKey(key)?.DisplayName ?? key;
        body.Add(Paragraph("Resource utilization summary", "Heading1", pageBreak: true),
            Paragraph(scenario, "Heading2"), Paragraph(UtilizationDisplay.Definition));
        var summary = UtilizationDisplay.SummaryRows(run.Result, Name).Prepend(UtilizationDisplay.SummaryHeaders);
        body.Add(Table(summary, [3450, 1900, 2100, 1910]));

        var collectors = run.Doc.Elements.Where(e => e.Type == "collection")
            .SelectMany(e => ResourceUtilization.CollectionColumns(e).Select(column => new[] {
                e.DisplayName, column.Heading, column.Expression,
                e.Choice("csvRepeats") == "all" ? "Every repeat" : "First repeat"
            })).ToArray();
        if (collectors.Length > 0)
        {
            body.Add(Paragraph("Data collection measurements", "Heading2"),
                Paragraph("These CSV columns sample utilization up to the instant an entity passes the named block after warm-up. The utilization tables use elapsed busy and staffed time across the measured run."),
                Table(collectors.Prepend(["Data collection block", "CSV heading", "Expression", "Recording"]), [2200, 2250, 3350, 1560]));
        }

        var byResource = run.Result.HourlyResources.GroupBy(r => r.Key)
            .OrderBy(g => Name(g.Key), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (Name: Name(g.Key), Hours: g.ToDictionary(r => r.Hour))).ToArray();
        body.Add(Paragraph("Hourly resource utilization (%)", "Heading1", pageBreak: true),
            Paragraph(scenario, "Heading2"),
            Paragraph("Each column begins at the model clock hour shown and covers the next hour across all measured days and repeats."));
        for (int start = 0; start < 24; start += 6)
        {
            var hours = Enumerable.Range(start, 6).ToArray();
            string[] headers = ["Resource", .. hours.Select(h => $"{h:00}:00")];
            var rows = byResource.Select(group => new[] { group.Name }.Concat(
                hours.Select(h => UtilizationDisplay.Percent(group.Hours.GetValueOrDefault(h)))).ToArray());
            body.Add(Paragraph($"{scenario} · {start:00}:00–{(start + 6) % 24:00}:00", "Heading2"),
                Table(rows.Prepend(headers), [3030, 1055, 1055, 1055, 1055, 1055, 1055]));
        }
    }

    private static IEnumerable<string[]> FlowRows(Element[] elements)
    {
        yield return ["Connected model steps", "Next step or branch"];
        var byId = elements.ToDictionary(e => e.Id);
        var inbound = elements.SelectMany(e => e.To.OfType<string>()).CountBy(id => id).ToDictionary();
        var queued = new Queue<Element>();
        var seen = new HashSet<string>();
        // Follow ordinary chains. A merge, split, cycle or page-sized chain boundary gets its own row.
        foreach (var fallback in elements.Where(e => e.Type == ElementTypes.Create || !inbound.ContainsKey(e.Id)).Concat(elements))
        {
            if (queued.Count == 0 && !seen.Contains(fallback.Id)) queued.Enqueue(fallback);
            while (queued.TryDequeue(out var head))
            {
                if (seen.Contains(head.Id)) continue;
                var steps = new List<string>();
                var node = head;
                while (true)
                {
                    seen.Add(node.Id);
                    steps.Add(node.DisplayName);
                    if (steps.Count >= 5 || node.To.Length != 1 || node.To[0] is not string target ||
                        !byId.TryGetValue(target, out var next) || seen.Contains(target) || inbound[target] != 1) break;
                    node = next;
                }
                var destinations = new List<string>();
                for (int i = 0; i < node.To.Length; i++)
                {
                    string? dest = node.To.ElementAtOrDefault(i);
                    var next = dest == null ? null : byId.GetValueOrDefault(dest);
                    string branch = node.ExitLabels.ElementAtOrDefault(i) ?? "";
                    destinations.Add((branch.Length > 0 ? branch + " → " : "") + (next?.DisplayName ?? "Unconnected exit"));
                    if (next != null && !seen.Contains(next.Id)) queued.Enqueue(next);
                }
                yield return [string.Join(" → ", steps), destinations.Count == 0 ? "End of flow" : string.Join("\n", destinations)];
            }
        }
    }

    private static XElement Paragraph(string text, string? style = null, bool pageBreak = false) =>
        new(W + "p", new XElement(W + "pPr", style == null ? null : Val("pStyle", style), pageBreak ? new XElement(W + "pageBreakBefore") : null),
            new XElement(W + "r", text.Replace("\r", "").Split('\n').SelectMany((line, index) =>
                index == 0 ? new[] { new XElement(W + "t", line) } : [new XElement(W + "br"), new XElement(W + "t", line)])));
    private static XElement Val(string name, object value) => new(W + name, new XAttribute(W + "val", value));

    private static XElement Table(IEnumerable<string[]> rows, int[] widths) => new(W + "tbl",
        new XElement(W + "tblPr", new XElement(W + "tblW", new XAttribute(W + "w", widths.Sum()), new XAttribute(W + "type", "dxa")),
            new XElement(W + "tblBorders", new XElement(W + "insideH", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D8E2E8"))),
            new XElement(W + "tblLayout", new XAttribute(W + "type", "fixed"))),
        new XElement(W + "tblGrid", widths.Select(width => new XElement(W + "gridCol", new XAttribute(W + "w", width)))),
        rows.Select((row, index) => new XElement(W + "tr",
            new XElement(W + "trPr", new XElement(W + "cantSplit"), index == 0 ? new XElement(W + "tblHeader") : null),
            row.Select((cell, column) => new XElement(W + "tc",
                new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", widths[column]), new XAttribute(W + "type", "dxa")),
                    index == 0 ? new XElement(W + "shd", new XAttribute(W + "fill", "DEEBF1"), new XAttribute(W + "val", "clear")) : null),
                Paragraph(cell, index == 0 ? "TableHeader" : "TableText"))))));

    private static XElement Styles()
    {
        XElement Style(string id, string name, int size, string color, bool bold, int before, int after, bool keep = false, int? level = null) =>
            new(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", id),
                id == "Normal" ? new XAttribute(W + "default", 1) : null, Val("name", name),
                id == "Normal" ? null : Val("basedOn", "Normal"), new XElement(W + "pPr",
                    keep ? new XElement(W + "keepNext") : null, new XElement(W + "spacing", new XAttribute(W + "before", before), new XAttribute(W + "after", after)),
                    level.HasValue ? Val("outlineLvl", level.Value) : null),
                new XElement(W + "rPr", new XElement(W + "rFonts", new XAttribute(W + "ascii", "Calibri"), new XAttribute(W + "hAnsi", "Calibri")),
                    bold ? new XElement(W + "b") : null, Val("color", color), Val("sz", size)));
        return new(W + "styles", Style("Normal", "Normal", 22, "243847", false, 0, 80),
            Style("Title", "Title", 46, "13384E", true, 0, 80, true), Style("Subtitle", "Subtitle", 29, "326279", false, 0, 110, true),
            Style("Heading1", "heading 1", 30, "13384E", true, 160, 80, true, 0), Style("Heading2", "heading 2", 24, "145973", true, 120, 45, true, 1),
            Style("Caption", "Caption", 20, "435867", false, 25, 90), Style("TableText", "Table text", 20, "243847", false, 40, 40),
            Style("TableHeader", "Table header", 20, "13384E", true, 50, 50));
    }

    private static XElement Image(int index, string id, ReportFigure figure)
    {
        const long width = 5_943_600; // 6.5 inches in English Metric Units
        long height = (long)(width * (double)figure.Height / figure.Width);
        XElement Extent(XName name) => new(name, new XAttribute("cx", width), new XAttribute("cy", height));
        var picture = new XElement(Pic + "pic",
            new XElement(Pic + "nvPicPr", new XElement(Pic + "cNvPr", new XAttribute("id", index), new XAttribute("name", figure.Title)), new XElement(Pic + "cNvPicPr")),
            new XElement(Pic + "blipFill", new XElement(A + "blip", new XAttribute(R + "embed", id)), new XElement(A + "stretch", new XElement(A + "fillRect"))),
            new XElement(Pic + "spPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), Extent(A + "ext")),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))));
        return new(W + "p", new XElement(W + "pPr", new XElement(W + "keepNext")),
            new XElement(W + "r", new XElement(W + "drawing", new XElement(Wp + "inline", Extent(Wp + "extent"),
                new XElement(Wp + "docPr", new XAttribute("id", index), new XAttribute("name", figure.Title), new XAttribute("descr", figure.Description)),
                new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", Pic.NamespaceName), picture))))));
    }
}
