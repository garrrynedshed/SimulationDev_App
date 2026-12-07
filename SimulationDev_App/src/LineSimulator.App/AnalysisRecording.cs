using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace LineSimulator.App;

internal sealed class AnalysisRecording
{
    internal sealed record Row(int Repeat, string[] Cells);
    internal string[] Headers { get; }
    internal List<Row> Rows { get; } = [];
    private readonly NumberFormatInfo numbers;
    private AnalysisRecording(string[] headers, NumberFormatInfo numbers) => (Headers, this.numbers) = (headers, numbers);

    internal static AnalysisRecording Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("Recording exceeds the 8 MiB limit.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), true, 4096, true);
        var first = reader.ReadLine() ?? throw new InvalidDataException("The recording is empty.");
        var regional = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        string sep = new[] { ",", ";", regional, "\t" }.Distinct().FirstOrDefault(s =>
            first.StartsWith("Repeat" + s, StringComparison.OrdinalIgnoreCase) ||
            first.StartsWith("\"Repeat\"" + s, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Expected a recording with Repeat and Time (s) as the first two columns.");
        stream.Position = 0;
        using var parser = new TextFieldParser(stream, new UTF8Encoding(false, true), true, true)
            { Delimiters = [sep], HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        try
        {
            var headers = parser.ReadFields()!;
            if (headers.Length < 2 || headers.Length > 128 || headers.Any(string.IsNullOrWhiteSpace) ||
                !headers[1].Equals("Time (s)", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected Repeat, Time (s), and up to 126 other named columns.");
            var format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
            if (sep == regional) format = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone();
            var recording = new AnalysisRecording(headers, format) { DecimalComma = sep != "," };
            while (!parser.EndOfData)
            {
                var cells = parser.ReadFields()!;
                if (cells.Length != headers.Length || !int.TryParse(cells[0], NumberStyles.None,
                    CultureInfo.InvariantCulture, out int repeat) || repeat < 1)
                    throw new InvalidDataException($"Record {recording.Rows.Count + 1} has an invalid repeat or field count.");
                if ((recording.Rows.Count + 1L) * headers.Length > 300_000)
                    throw new InvalidDataException("Recording exceeds the 300,000-cell limit.");
                recording.Rows.Add(new(repeat, cells));
            }
            return recording;
        }
        catch (MalformedLineException ex) { throw new InvalidDataException($"Malformed CSV near line {ex.LineNumber}.", ex); }
    }

    internal double? Number(string cell)
    {
        if (!double.TryParse(cell, NumberStyles.Float, numbers, out double n) &&
            !double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out n))
        {
            // A semicolon-delimited Excel recording may have been written on another PC.
            if (cell.Contains('.') || !cell.Contains(',') || !DecimalComma ||
                !double.TryParse(cell.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return null;
        }
        return double.IsFinite(n) ? n : null;
    }
    private bool DecimalComma { get; init; }

    internal AnalysisValues Values(int column, int? repeat, bool gaps, bool series)
    {
        var result = new AnalysisValues();
        var previous = new Dictionary<int, double>();
        double? lastSeriesTime = null;
        foreach (var row in Rows.Where(r => !repeat.HasValue || r.Repeat == repeat))
        {
            result.Records++;
            var value = Number(row.Cells[column]);
            var time = series ? Number(row.Cells[1]) : null;
            if (value == null || series && time == null)
            {
                result.Missing++;
                previous.Remove(row.Repeat);
                result.Breaks.Add(result.Points.Count);
                continue;
            }
            if (series && time < lastSeriesTime)
                throw new InvalidDataException($"Simulation time decreases in repeat {row.Repeat}. Check event order.");
            if (series) lastSeriesTime = time;
            double y = value.Value;
            if (gaps)
            {
                bool adjacent = previous.TryGetValue(row.Repeat, out var last);
                previous[row.Repeat] = y;
                if (!adjacent) continue;
                if (y < last) throw new InvalidDataException($"Timestamp decreases in repeat {row.Repeat}. Check event order.");
                y -= last;
                if (!double.IsFinite(y)) throw new InvalidDataException("Timestamp difference exceeds the supported numeric range.");
            }
            result.Points.Add(new(time ?? 0, y));
        }
        result.Finish();
        return result;
    }
}

internal sealed class AnalysisValues
{
    internal List<System.Windows.Point> Points { get; } = [];
    internal HashSet<int> Breaks { get; } = [];
    internal int Records, Missing;
    internal double[] Sorted { get; private set; } = [];
    internal void Finish() => Sorted = Points.Select(p => p.Y).Order().ToArray();
    internal double Mean => Sorted.Sum(x => x / Sorted.Length);
    internal double Median => Sorted.Length % 2 == 1 ? Sorted[Sorted.Length / 2] :
        Sorted[Sorted.Length / 2 - 1] / 2 + Sorted[Sorted.Length / 2] / 2;
    internal double P95 => Sorted[(int)Math.Ceiling(.95 * Sorted.Length) - 1];
    internal static int BinCount(double[] sorted) => sorted[0] == sorted[^1] ? 1 : Math.Min(30, (int)Math.Ceiling(Math.Sqrt(sorted.Length)));
    internal int[] Histogram() => Histogram(Sorted);
    internal static int[] Histogram(double[] sorted)
    {
        int bins = BinCount(sorted);
        var counts = new int[bins];
        foreach (var x in sorted) counts[bins == 1 ? 0 : Math.Min(bins - 1, (int)(AnalysisPlot.Fraction(x, sorted[0], sorted[^1]) * bins))]++;
        return counts;
    }
}
