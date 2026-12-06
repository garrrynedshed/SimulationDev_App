using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

internal sealed record Observation(long In, long Out, long[] Seizures)
{
    internal static readonly string[] Members = ["Jane","Sam","Pete","Mary","Joe"];
    internal double[] Metrics => [In, Out, Out / 8.0, .. Seizures.Select(n => (double)n)];

    public void Check()
    {
        long selected = Seizures.Sum();
        if (In < selected || selected < Out || selected - Out > Members.Length || Seizures.Any(n => n < 0))
            throw new InvalidDataException($"Inconsistent counts: {In} arrivals, {selected} service starts, {Out} departures.");
    }
}

internal static class ArenaReports
{
    // Match only individual replication OUTPUTS. The final ensemble summary has a different heading and layout.
    internal static Observation[] Read(string path, int count)
    {
        var text = File.ReadAllText(path);
        if (!text.Contains("Simulation run complete.")) throw new InvalidDataException($"Incomplete Arena report: {path}");
        var sections = Regex.Split(text.Split("Output Summary for", StringSplitOptions.None)[0],
            @"(?m)^\s*Summary for Replication (\d+) of (\d+)[^\n]*\n");
        if (sections.Length != 1 + 3 * count) throw new InvalidDataException($"Expected {count} replications in {path}.");
        var observations = new Observation[count];
        for (int i = 0; i < count; i++)
        {
            int start = 1 + i * 3;
            string report = sections[start+2];
            if (int.Parse(sections[start]) != i+1 || int.Parse(sections[start+1]) != count ||
                !Regex.IsMatch(report, @"Replication ended at time\s*:\s*8\.0 Hours") ||
                !Regex.IsMatch(report, @"Project:\s*Using Resource Sets\s+Run execution date"))
                throw new InvalidDataException($"Unexpected experiment or replication at {i+1}.");
            long Read(string key)
            {
                var matches = Regex.Matches(report, @"(?m)^" + Regex.Escape(key) + @"[ \t]+(\d+(?:\.0+)?)[ \t]*\r?$");
                if (matches.Count != 1) throw new InvalidDataException($"Expected one {key} in replication {i+1}.");
                return (long)decimal.Parse(matches[0].Groups[1].Value,CultureInfo.InvariantCulture);
            }
            var run = new Observation(Read("Entity 1.NumberIn"), Read("System.NumberOut"),
                Observation.Members.Select(name => Read(name + ".NumberSeized")).ToArray());
            if (run.Out != Read("Entity 1.NumberOut")) throw new InvalidDataException("System and entity departures differ.");
            run.Check();
            observations[i] = run;
        }
        return observations;
    }
}
