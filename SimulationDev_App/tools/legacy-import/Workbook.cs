using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

static class Workbook
{
    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    static XElement Load(ZipArchive zip, string path)
    {
        var part = zip.GetEntry(path) ?? throw new InvalidDataException($"Missing workbook part {path}.");
        using var stream = part.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { MaxCharactersInDocument = 32000000 });
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }

    static string Target(XElement relation)
    {
        string target = (string?)relation.Attribute("Target") ?? "";
        if (target.Length == 0 || (string?)relation.Attribute("TargetMode") == "External")
            throw new InvalidDataException("Expected an internal workbook part.");
        return new Uri(new Uri("https://package.invalid/xl/workbook.xml"), target).AbsolutePath.TrimStart('/');
    }

    static string Text(XElement? container) => container == null ? "" :
        string.Concat(container.Elements().Select(e => e.Name == S + "t" ? e.Value :
            e.Name == S + "r" ? (string?)e.Element(S + "t") : ""));

    public static IEnumerable<string[]> Read(Stream input, string? name)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
        var sheets = Load(zip, "xl/workbook.xml").Element(S + "sheets")?.Elements(S + "sheet");
        var sheet = sheets?.FirstOrDefault(s => name == null || (string?)s.Attribute("name") == name)
            ?? throw new InvalidDataException($"Sheet '{name}' unavailable. Sheets: " +
                string.Join(", ", sheets?.Select(s => (string?)s.Attribute("name")) ?? []));
        var relationships = Load(zip, "xl/_rels/workbook.xml.rels").Elements().ToList();
        var relation = relationships.Single(r => (string?)r.Attribute("Id") == (string?)sheet.Attribute(R + "id"));
        if ((string?)relation.Attribute("Type") != R.NamespaceName + "/worksheet")
            throw new InvalidDataException("Select a worksheet containing table data.");
        var shared = relationships.SingleOrDefault(r => (string?)r.Attribute("Type") == R.NamespaceName + "/sharedStrings");
        string[] strings = shared == null ? [] : Load(zip, Target(shared)).Elements(S + "si").Select(Text).ToArray();
        var data = Load(zip, Target(relation)).Element(S + "sheetData")
            ?? throw new InvalidDataException("Worksheet contains no sheetData.");
        foreach (var row in data.Elements(S + "row"))
        {
            var fields = new List<string>();
            int previous = 0;
            foreach (var cell in row.Elements(S + "c"))
            {
                string? address = (string?)cell.Attribute("r");
                int column = previous + 1;
                if (address != null)
                {
                    var match = Regex.Match(address, @"^([A-Z]{1,3})[1-9][0-9]*$");
                    if (!match.Success) throw new InvalidDataException($"Invalid cell reference {address}.");
                    column = 0;
                    foreach (char c in match.Groups[1].Value) column = column * 26 + c - 'A' + 1;
                }
                if (column <= previous || column > 16384) throw new InvalidDataException($"Invalid column at {address}.");
                previous = column;
                var value = cell.Element(S + "v");
                if (cell.Element(S + "f") != null && value == null)
                    throw new InvalidDataException($"Formula at {address} has no cached value.");
                // Ignore trailing style-only cells. Interior gaps acquire their proper position below.
                if (value == null && cell.Element(S + "is") == null) continue;
                string raw = value?.Value ?? "";
                string result = (string?)cell.Attribute("t") switch
                {
                    "inlineStr" => Text(cell.Element(S + "is")),
                    "s" when int.TryParse(raw, out int index) && index >= 0 && index < strings.Length => strings[index],
                    "b" when raw == "1" => "TRUE",
                    "b" when raw == "0" => "FALSE",
                    null or "n" or "d" or "e" or "str" => raw,
                    _ => throw new InvalidDataException($"Unsupported or invalid cell at {address}.")
                };
                while (fields.Count < column - 1) fields.Add("");
                fields.Add(result);
            }
            yield return fields.ToArray();
        }
    }
}
