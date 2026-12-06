using System.Text.RegularExpressions;

namespace LineSimulator.App;

public static partial class SimanTranslator
{
    private sealed record Settings(string[] Members, double Hours, int Repeats);

    private static Dictionary<string, string> ExperimentSections(string text)
    {
        var sections = new Dictionary<string, string>(Names);
        foreach (var statement in Statements(text))
        {
            var m = Match(statement, @"([A-Z]+)\s*([:,])\s*(.*)", "experiment statement");
            string key = m.Groups[1].Value.ToUpperInvariant();
            if (key is not ("PROJECT" or "VARIABLES" or "QUEUES" or "PICTURES" or "RESOURCES" or "TALLIES"
                or "OUTPUTS" or "REPLICATE" or "ENTITIES" or "SETS")) throw Unsupported("experiment statement " + key);
            string delimiter = key is "PROJECT" or "REPLICATE" ? "," : ":";
            if (m.Groups[2].Value != delimiter || !sections.TryAdd(key, m.Groups[3].Value))
                throw Unsupported("duplicate or malformed " + key);
        }
        return sections;
    }

    private static Settings ReadExperiment(Dictionary<string, string> exp, string queue, string set, string entity,
        string source, string station, string sink)
    {
        string Need(string key) => exp.TryGetValue(key, out var value) ? value : throw Unsupported("missing " + key);
        Match(Need("QUEUES"), Regex.Escape(queue) + @",\s*FIFO,,\s*AUTOSTATS\(Yes,,\)", "QUEUES");
        var members = Match(Need("SETS"), Regex.Escape(set) + @",,,(.+)", "SETS").Groups[1].Value
            .Split(',', StringSplitOptions.TrimEntries);
        if (members.Length > 128 || members.Distinct(Names).Count() != members.Length)
            throw Unsupported("set size or duplicate member");
        var resources = new Dictionary<string, string>(Names);
        foreach (var record in Need("RESOURCES").Split(':', StringSplitOptions.TrimEntries))
        {
            var m = Match(record, $@"({Name}),\s*Capacity\((\d+)\),,,\s*COST\(0(?:\.0+)?,0(?:\.0+)?,0(?:\.0+)?\),\s*CATEGORY\(Resources\),,\s*AUTOSTATS\(Yes,,\)", "RESOURCES");
            string name = m.Groups[1].Value;
            if (Number(m.Groups[2].Value) != 1) throw Unsupported("cyclic resource requires capacity one: " + name);
            if (!resources.TryAdd(name, name)) throw Unsupported("duplicate resource " + name);
        }
        if (members.Length != resources.Count || members.Any(m => !resources.ContainsKey(m)))
            throw Unsupported("resources and set members differ");
        var run = Match(Need("REPLICATE"), $@"(\d+),,{Unit}\(({Num})\),Yes,Yes,,,,24,(Seconds|Minutes|Hours),No,No,,,No,No", "REPLICATE settings or warm-up");
        double hours = Number(run.Groups[3].Value) * Scale(run.Groups[2].Value) / 3600;
        double repeats = Number(run.Groups[1].Value);
        if (repeats is < 1 or > 1000 || hours is < .001 or > 100000) throw Unsupported("replication count or horizon");
        Match(Need("ENTITIES"), Regex.Escape(entity) + @",Picture\.[A-Za-z0-9 _-]+(?:,0(?:\.0+)?){6},AUTOSTATS\(Yes,,\)", "ENTITIES");

        // The following declarations describe Arena reporting/appearance. Only its generated
        // counters and plain output references are accepted. No user expressions are evaluated.
        if (exp.TryGetValue("PROJECT", out var project))
            Match(project, @"""[^""]*"",""[^""]*"",,,No,Yes,Yes,Yes,No,No,Yes,No,No,No", "PROJECT options");
        string p = Regex.Escape(station);
        string counter = $@"(?:{Regex.Escape(source)}\.NumberOut|{Regex.Escape(sink)}\.NumberOut|{p}\.(?:NumberIn|NumberOut|VATime|WaitTime|WIP))";
        void ValidateRows(string key, string pattern)
        {
            if (!exp.TryGetValue(key, out var section)) return;
            foreach (string row in section.Split(':', StringSplitOptions.TrimEntries)) Match(row, pattern, key);
        }
        ValidateRows("VARIABLES", counter + @",CLEAR\((?:System|Statistics)\),CATEGORY\(""Exclude(?:-Exclude)?""\)(?:,DATATYPE\(Real\))?");
        ValidateRows("PICTURES", @"Picture\.[A-Za-z0-9 _-]+");
        string database = @",DATABASE\(\s*,\s*""[^""]+"",\s*""Process"",\s*""" + p + @"""\)";
        ValidateRows("TALLIES", p + @"\.(?:WaitTime|VATime|TotalTime)PerEntity," + database);
        ValidateRows("OUTPUTS", counter + @",,\s*[A-Za-z0-9 _-]+" + database);
        return new(members.Select(m => resources[m]).ToArray(), hours, (int)repeats);
    }
}
