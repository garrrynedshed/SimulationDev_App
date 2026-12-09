namespace LineSimulator.Model;

/// One line of a Data collection block's saved columns text: value | heading | unit | decimals.
public sealed record CollectionEntry(string Value, string Heading = "", string Unit = "", string Decimals = "")
{
    /// Reads any line, right or wrong. Text after the third | goes into Decimals, where the check refuses it.
    public static CollectionEntry Read(string line)
    {
        int split = Delimiter(line);
        if (split < 0) return new(line.Trim());
        var rest = line[(split + 1)..].Split('|', 3, StringSplitOptions.TrimEntries);
        return new(line[..split].Trim(), rest[0], rest.ElementAtOrDefault(1) ?? "", rest.ElementAtOrDefault(2) ?? "");
    }

    /// An empty entry is a lone |, because blank lines are not entries. An open quote is closed, so that it does not take in the heading.
    public string Write()
    {
        string value = Value.Trim();
        if (value.Count(c => c == '"') % 2 == 1) value += '"';
        string line = $"{value} | {Heading.Trim()} | {Unit.Trim()} | {Decimals.Trim()}".TrimEnd(' ', '|');
        return line == "" ? "|" : line;
    }

    /// The first | outside quotes, or -1. A quoted name in the value may itself contain one.
    private static int Delimiter(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == '|' && !quoted) return i;
        }
        return -1;
    }

    /// The value without the | signs that would end it.
    public static string CleanValue(string text)
    {
        while (Delimiter(text) is >= 0 and var at) text = text.Remove(at, 1);
        return text;
    }

    public static string[] Lines(string columns) => columns.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// The names an entry can use: the ones the user declared, and the ones the simulation provides. A name that draws
    /// random numbers is left out, because recording it is refused.
    public static (string[] Mine, string[] BuiltIn) Names(ModelDoc doc)
    {
        var formulas = new ModelFormulas(doc, new(doc.Seed, 0), new Structure(doc));
        formulas.ValidateNamedFormulas();
        formulas.CheckExpressions();
        var mine = ModelFormulas.DeclaredNames(doc).ToArray();
        string[] builtIn = [.. ModelFormulas.Names(doc).Skip(mine.Length), .. doc.Elements.Where(e => e.Type == ElementTypes.Resource)
            .Select(e => $"ResourceUtilization(\"{e.Name.Replace("\"", "\"\"")}\")")];
        return ([.. mine.Where(formulas.CanCollect)], builtIn);
    }
}
