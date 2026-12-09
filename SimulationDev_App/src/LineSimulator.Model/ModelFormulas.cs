using System.Globalization;
using System.Text.RegularExpressions;
using LineSimulator.Engine;
using Expr = LineSimulator.Model.Formula<LineSimulator.Engine.Part>.Expr;

namespace LineSimulator.Model;

public sealed class ModelFormulas(ModelDoc doc, Simulation sim, Structure structure, string streamPrefix = "")
{
    private enum NameKind { Attribute, Variable, Expression }
    /// A declared name: Arena's Attribute, Variable and Expression data modules. Rows is 0 for a single value, and Columns
    /// 0 for an array with one index. An array's values are kept row by row. An expression's type comes from its formulas.
    private sealed record Definition(string Name, NameKind Kind, bool Text, int Rows, int Columns, object?[] Initial, string[] Formulas, string? BlockId = null)
    {
        public bool Variable => Kind == NameKind.Variable;
        public int Indexes => Rows == 0 ? 0 : Columns == 0 ? 1 : 2;
        /// Where each value is kept, such as DEMAND(2) or RATES(1,3).
        public string[] Keys { get; } = KeysOf(Name, Rows, Columns);
    }
    private static string[] KeysOf(string name, int rows, int columns)
    {
        string key = name.ToUpperInvariant();
        if (rows == 0) return [key];
        if (columns == 0) return [.. Enumerable.Range(1, rows).Select(r => $"{key}({r})")];
        return [.. Enumerable.Range(0, rows * columns).Select(c => $"{key}({c / columns + 1},{c % columns + 1})")];
    }
    private readonly Dictionary<string, Definition> names = Declarations(doc);
    private readonly Dictionary<string, Expr[]> compiled = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> compiling = new(StringComparer.OrdinalIgnoreCase);
    /// A plain name is read directly. Anything else, including Arena's dotted comparisons such as Count.EQ.3, is a formula.
    public Func<Part, object?> Reader(string expression) =>
        expression is [var first, ..] && (char.IsLetter(first) || first == '_') && expression.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '.')
            && !DottedOperator.IsMatch(expression) ? Resolve(expression, null).Read :
            Parse(expression, null).Read;
    private static readonly Regex DottedOperator = new(@"\.(?:EQ|NE|LT|GT|LE|GE|AND|OR)\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private Expr Parse(string source, Func<double>? draw) =>
        new Formula<Part>(source, name => Resolve(name, draw), draw, Utilization, Reference, (name, index) => Indexed(name, index, draw),
            (function, name) => SetBlock.Parse(SetBlock.Find(doc, function, name)), Numbered).Parse();

    /// Arena's numbered random number streams, such as the 3 in EXPO(10, 3). Each is one stream for the whole model, in
    /// each repeat, wherever formulas name it.
    private readonly Dictionary<int, RandomStream> numbered = [];
    private Func<double> Numbered(int stream)
    {
        if (!numbered.TryGetValue(stream, out var random)) numbered[stream] = random = sim.Stream($"{streamPrefix}random stream {stream}");
        return random.NextUnit;
    }

    /// NQ, NR, MR and STATE read an element; NC, TAVG and TNUM read a statistic named by a Record element, and DAVG a
    /// time-persistent one named by a Statistic element.
    private Expr Reference(string function, string target)
    {
        string name = Regex.Replace(target.Trim(), @"\.Queue$", "", RegexOptions.IgnoreCase);
        if (function == "DAVG")
        {
            if (!StatisticBlock.OverTimeNamed(doc, name))
                throw new FormatException($"DAVG({target}): no Statistic element collects an average over time named '{name}'.");
            return new(false, _ => sim.Statistics.LevelOf(name)?.Mean ?? 0d);
        }
        // Arena's NSTO: the parts in a storage, which Store elements name.
        if (function == "NSTO")
        {
            if (!VariableBlocks.Storages(doc).Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new FormatException($"NSTO({target}): no Store element puts parts in a storage named '{name}'.");
            return new(false, _ => (double)sim.Storages.Count(name));
        }
        if (function is "NC" or "TAVG" or "TNUM")
        {
            bool counter = function == "NC";
            if (!RecordBlock.Statistics(doc).Any(s => s.IsCounter == counter && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new FormatException($"{function}({target}): no Record element collects a {(counter ? "counter" : "tally")} named '{name}'.");
            return function switch
            {
                "NC" => new(false, _ => sim.Statistics.CounterValue(name)),
                "TNUM" => new(false, _ => (double)(sim.Statistics.Tally(name)?.Count ?? 0)),
                _ => new(false, _ => sim.Statistics.Tally(name)?.Mean ?? 0d)
            };
        }
        var element = doc.Find(name) ?? doc.Elements.FirstOrDefault(e => e.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new FormatException($"{function}({target}): there is no element named '{name}'.");
        Node Node() => sim[structure.KeyOf(element.Id)];
        Resource? pool = null;
        Resource Pool() => pool ??= sim.Resources.First(r => r.Key == structure.KeyOf(element.Id));
        switch (function)
        {
            // Arena's NE: parts on their way to a location.
            case "NE" when ElementTypes.IsPlace(element.Type):
                return new(false, _ => (double)((Location)Node()).EnRoute);
            case "NE": throw new FormatException($"NE({target}): '{element.DisplayName}' is not a Location.");
            // Arena's NT and MT: a transporter's busy units, and all its units.
            case "NT" or "MT" when element.Type == ElementTypes.Transporter:
                Transporter? fleet = null;
                Transporter Fleet() => fleet ??= sim.Transporters.First(t => t.Key == structure.KeyOf(element.Id));
                return function == "NT" ? new(false, _ => (double)Fleet().Busy) : new(false, _ => (double)Fleet().Units.Count);
            case "NT" or "MT": throw new FormatException($"{function}({target}): '{element.DisplayName}' is not a Transporter.");
            // Arena's NEC, NEA and LEC: a conveyor's parts riding, parts held up behind another, and the length its parts take.
            case "NEC" or "NEA" or "LEC" when element.Type == ElementTypes.Conveyor:
                Conveyor? belt = null;
                Conveyor Belt() => belt ??= sim.Conveyors.First(c => c.Key == structure.KeyOf(element.Id));
                return function switch
                {
                    "NEC" => new(false, _ => (double)Belt().Conveying),
                    "NEA" => new(false, _ => (double)Belt().Accumulated),
                    _ => new(false, _ => Belt().LengthTaken)
                };
            case "NEC" or "NEA" or "LEC": throw new FormatException($"{function}({target}): '{element.DisplayName}' is not a Conveyor.");
            case "NQ" when element.Type is ElementTypes.Process or ElementTypes.Seize or ElementTypes.Buffer or ElementTypes.Batch or ElementTypes.Hold
                or ElementTypes.Match or ElementTypes.Request or ElementTypes.Access:
                return new(false, _ => (double)(Node() switch { Process p => p.Queued, Seize s => s.Queued, Batch b => b.Waiting,
                    Hold h => h.Queued, Engine.Match m => m.Queued, Engine.Request r => r.Queued, Engine.Access a => a.Queued, PartBuffer b => b.Inside, _ => 0 }));
            case "NQ": throw new FormatException($"NQ({target}): '{element.DisplayName}' has no queue. Use a Process, Seize, Hold, Match, Request, Access, Buffer or Batch.");
            case "NR" or "MR" when element.Type == ElementTypes.Resource:
                return function == "NR" ? new(false, _ => (double)Pool().Busy) : new(false, _ => (double)Pool().StaffedCapacity);
            // Arena's resource states, to compare with IDLE_RES, BUSY_RES, INACTIVE_RES and FAILED_RES, or a state of the
            // resource's state set that a part put it in, by its place in the set.
            case "STATE" when element.Type == ElementTypes.Resource:
                return new(false, _ => Pool() is { IsDown: true } ? FailedState : Pool().StaffedCapacity == 0 ? -3d : Pool().Busy == 0 ? -1d
                    : Pool().InUseState > 0 ? Pool().InUseState : -2d);
            default: throw new FormatException($"{function}({target}): '{element.DisplayName}' is not a Resource.");
        }
    }

    private Expr Utilization(string name, Expr? hour)
    {
        var element = ResourceUtilization.Find(doc, name) ?? throw new FormatException($"Unknown resource '{name}'.");
        string key = structure.KeyOf(element.Id);
        // During validation the simulation has no resources. During a run they are in place
        // before formulas are bound, allowing integration to start at simulation time zero.
        var pool = sim.Resources.FirstOrDefault(resource => resource.Key == key);
        pool?.MeasureByClockHour(ResourceFields.ClockStart(doc));
        return new(false, part =>
        {
            double? value = hour?.Number(part);
            if (value is double h && (h < 0 || h >= 24 || h != Math.Truncate(h)))
                throw new FormatException("ResourceUtilization needs a whole clock hour from 0 to 23.");
            var hours = pool!.MeasuredUnitHours((int?)value);
            return ResourceUtilization.Percent(hours.BusyUnitHours, hours.StaffedUnitHours);
        });
    }
    private bool collecting;
    private readonly HashSet<string> collectable = new(StringComparer.OrdinalIgnoreCase);
    /// A value that a Data collection block records. Recording must not change the results, so it cannot draw random numbers.
    internal Func<Part, object?> Collected(string expression, bool numeric = false)
    {
        collecting = true;
        try { return numeric ? NumericReader(expression) : Reader(expression); }
        finally { collecting = false; }
    }
    internal bool CanCollect(string expression)
    {
        try { Collected(expression); return true; }
        catch (FormatException) { return false; }
    }
    /// A named formula draws from its own stream, so here its text is also read without one, which refuses random functions.
    private void CheckCollected(Definition d, Func<double>? draw)
    {
        if (!collecting || draw != null || collectable.Contains(d.Name)) return;
        try { foreach (string formula in d.Formulas) Parse(formula, null); }
        catch (FormatException)
        {
            throw new FormatException($"'{d.Name}' draws random numbers, so recording it would change the results. Save its value in an attribute with Assign, and record the attribute.");
        }
        collectable.Add(d.Name);
    }
    private Func<Part, object?> NumericReader(string name)
    {
        var value = Resolve(name, null);
        return value.Text ? throw new FormatException($"'{name}' must be a numeric time in seconds.") : value.Read;
    }
    private static readonly Regex Declaration = new("""^(attribute|variable)\s+([a-z_][a-z0-9_]*)(?:\s*\(\s*([0-9]+)\s*(?:,\s*([0-9]+)\s*)?\))?\s+(number|text)(?:\s*=\s*(.*))?$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ExpressionLine = new("""^expression\s+([a-z_][a-z0-9_]*)(?:\s*\(\s*([0-9]+)\s*(?:,\s*([0-9]+)\s*)?\))?\s*=(.*)$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// The most values an array holds.
    private const int MostValues = 100_000;
    private static readonly Regex DefinitionName = new("^[a-z_][a-z0-9_]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Builtins = ["TimeNow","PartNumber","LineEntry","ElapsedInLine","WaitingTime","WorkingTime","BlockedTime","Repeat","PartsInLine",
        "TNOW","NREP","MREP","TFIN","IDLE_RES","BUSY_RES","INACTIVE_RES","FAILED_RES"];
    private const double FailedState = -4;
    /// Arena's entity attributes. Entity.Type is text and can be assigned.
    private static readonly string[] EntityNames = ["Entity.SerialNumber","Entity.CreateTime","Entity.WaitTime","Entity.Type"];
    /// Arena's entity attributes for routing by sequence. Entity.Sequence and Entity.Jobstep can be assigned.
    private static readonly string[] TransferNames = ["Entity.Sequence","Entity.Jobstep","Entity.Station"];
    internal static IEnumerable<string> DeclaredNames(ModelDoc doc) => Declarations(doc).Values
        .Select(d => d.Indexes switch { 0 => d.Name, 1 => d.Name + "(1)", _ => d.Name + "(1, 1)" });
    /// A name inside brackets, such as the Done in NC(Done). Formulas need quotes around one with a space or a sign.
    private static string InBrackets(string name) => DefinitionName.IsMatch(name) ? name : $"\"{name.Replace("\"", "\"\"")}\"";
    /// The declared names come first.
    public static IEnumerable<string> Names(ModelDoc doc) => DeclaredNames(doc).Concat(Builtins).Concat(EntityNames)
        .Concat(doc.Elements.Any(TransferBlocks.Uses) ? TransferNames : Array.Empty<string>())
        .Concat(doc.Elements.Any(e => e.Type == ElementTypes.Search) && !Declarations(doc).ContainsKey("J") ? ["J"] : Array.Empty<string>())
        .Concat(RecordBlock.Statistics(doc).Select(s => (s.IsCounter ? "NC(" : "TAVG(") + InBrackets(s.Name) + ")").Distinct())
        .Concat(doc.Elements.Where(e => e.Type == ElementTypes.Statistic && e.Choice(StatisticBlock.Kind) == StatisticBlock.OverTime)
            .Select(e => $"DAVG({InBrackets(StatisticBlock.NameOf(e))})"))
        .Concat(VariableBlocks.Storages(doc).Select(storage => $"NSTO({InBrackets(storage)})"))
        .Concat(ShiftSet.Active(doc) != null ? ["Clock.Hour", "Clock.Shift"] : Array.Empty<string>())
        .Concat(doc.Elements.SelectMany(e =>
        {
            string key = Regex.IsMatch(e.Name,"^[a-zA-Z_][a-zA-Z0-9_]*$") ? e.Name : e.Id;
            return e.Type switch
            {
                ElementTypes.Station => new[] { key+".State" },
                ElementTypes.Process or ElementTypes.Buffer or ElementTypes.Seize or ElementTypes.Hold => new[] { key+".Count" },
                ElementTypes.Resource => new[] { key+".Busy", key+".Capacity", $"STATE({key})" },
                _ => []
            };
        }));
    private static Dictionary<string, Definition> Declarations(ModelDoc doc)
    {
        var result = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, Definition definition)
        {
            if (Builtins.Concat(["NOT","AND","OR"]).Contains(name, StringComparer.OrdinalIgnoreCase) || !result.TryAdd(name, definition))
                throw new FormatException($"Duplicate or reserved name '{name}'.");
        }
        int line = 0;
        foreach (string raw in doc.Settings.GetValueOrDefault("declarations", Value.Blank).Text.Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                var definition = Declare(raw.Trim());
                Add(definition.Name, definition);
            }
            catch (FormatException ex) { throw new FormatException($"Line {line}, {raw.Trim()}: {ex.Message}"); }
        }
        foreach (var block in doc.Elements.Where(e => DefinitionBlocks.IsDefinition(e.Type)))
        {
            try
            {
                if (doc.Elements.Count(e => e.Type == block.Type) > 1) throw new FormatException($"Keep only one {block.Kind.Name} block.");
                var rows = DefinitionBlocks.Read(block);
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    string name = row.Name.Trim();
                    if (!DefinitionName.IsMatch(name)) throw new FormatException($"Row {i + 1}: enter a name using letters, digits or underscores, starting with a letter or underscore.");
                    if (block.Type == ElementTypes.Formulas)
                    {
                        if (row.Type == DefinitionBlocks.FormulaSet)
                        {
                            if (Formula<Part>.FunctionNames.Contains(name))
                                throw new FormatException($"'{name}' is a function name. Give the formula set another name.");
                            var members = row.Value.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                            if (members.Length == 0) throw new FormatException($"Formula set '{name}' needs at least one member.");
                            Add(name, new(name, NameKind.Expression, false, members.Length, 0, [], members, block.Id));
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(row.Value)) throw new FormatException($"'{name}' needs an expression.");
                            Add(name, new(name, NameKind.Expression, false, 0, 0, [], [row.Value], block.Id));
                        }
                    }
                    else if (row.Type == "text") Add(name, new(name, NameKind.Variable, true, 0, 0, [row.Value], []));
                    else if (row.Type == "number" && double.TryParse(row.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                        Add(name, new(name, NameKind.Variable, false, 0, 0, [number], []));
                    else throw new FormatException($"'{name}' needs a numeric starting value or the Text type.");
                }
            }
            catch (FormatException ex) { throw new DefinitionProblemException(block.Id, ex.Message); }
        }
        return result;
    }

    /// One line of the declarations: an attribute, a variable with its starting value, or an expression. An array has
    /// its rows, or rows and columns, after its name.
    private static Definition Declare(string line)
    {
        if (ExpressionLine.Match(line) is { Success: true } e)
        {
            string name = e.Groups[1].Value;
            if (Formula<Part>.FunctionNames.Contains(name)) throw new FormatException($"{name} is the name of a function. Give the expression another name.");
            var (rows, columns) = Size(name, e.Groups[2], e.Groups[3]);
            string formula = e.Groups[4].Value.Trim();
            if (formula == "") throw new FormatException("Enter the formula after =, such as TRIA(5, 8, 12).");
            return new(name, NameKind.Expression, false, rows, columns, [], rows == 0 ? [formula] : Values(name, formula, rows, columns, false));
        }
        var m = Declaration.Match(line);
        if (!m.Success)
            throw new FormatException("Use attribute Name number, variable Name text = \"value\" or expression Name = formula. For an array, put its rows, "
                + "or its rows and columns, after the name, such as variable Demand(3) number = 10, 20, 30.");
        string named = m.Groups[2].Value;
        var (r, c) = Size(named, m.Groups[3], m.Groups[4]);
        bool variable = m.Groups[1].Value.Equals("variable", StringComparison.OrdinalIgnoreCase);
        bool text = m.Groups[5].Value.Equals("text", StringComparison.OrdinalIgnoreCase);
        if (!variable)
            return m.Groups[6].Success ? throw new FormatException("Attributes start unset.") : new(named, NameKind.Attribute, text, r, c, [], []);
        if (!m.Groups[6].Success) throw new FormatException(text ? "Give the variable a starting value, such as = \"\"." : "Give the variable a starting value, such as = 0.");
        string given = m.Groups[6].Value.Trim();
        object?[] initial = [.. (r == 0 ? [given] : Values(named, given, r, c, true)).Select(v => Starting(v, text))];
        if (r > 0 && initial.Length == 1) initial = [.. Enumerable.Repeat(initial[0], r * Math.Max(1, c))];
        return new(named, NameKind.Variable, text, r, c, initial, []);
    }

    private static (int Rows, int Columns) Size(string name, Group rows, Group columns)
    {
        if (!rows.Success) return (0, 0);
        if (Formula<Part>.FunctionNames.Contains(name)) throw new FormatException($"{name} is the name of a function. Give the array another name.");
        int r = int.TryParse(rows.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
        int c = !columns.Success ? 0 : int.TryParse(columns.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 0;
        if (r < 1 || columns.Success && c < 1 || (long)r * Math.Max(1, c) > MostValues)
            throw new FormatException($"An array has at least one row{(columns.Success ? " and one column" : "")}, and at most {MostValues:N0} values.");
        return (r, c);
    }

    /// An array's values, row by row: commas between them, and a semicolon after each row of an array with two indexes.
    /// <param name="oneForAll">One value may stand for all of them, as a starting value can.</param>
    private static string[] Values(string name, string text, int rows, int columns, bool oneForAll)
    {
        var values = SplitTop(text, ';').Select(row => SplitTop(row, ',')).ToArray();
        if (oneForAll && values is [[_]]) return values[0];
        bool fits = columns == 0 ? values.Length == 1 && values[0].Length == rows : values.Length == rows && values.All(row => row.Length == columns);
        if (!fits)
            throw new FormatException(columns == 0
                ? $"Give {name} {(oneForAll ? "one value for every row, or " : "")}{rows} values, one for each row, with commas between them."
                : $"Give {name} {(oneForAll ? "one value for every place, or " : "")}{rows} rows of {columns} values: commas between the values, "
                    + "and a semicolon after each row but the last.");
        var flat = values.SelectMany(row => row).ToArray();
        return flat.Contains("") ? throw new FormatException($"One of the values of {name} is empty.") : flat;
    }

    /// Splits at the separator where it stands outside quotes and brackets, and trims each piece.
    private static string[] SplitTop(string text, char separator)
    {
        var pieces = new List<string>();
        int depth = 0, start = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == separator && depth == 0)
            {
                pieces.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        pieces.Add(text[start..].Trim());
        return [.. pieces];
    }

    private static object Starting(string value, bool text)
    {
        if (text && Regex.IsMatch(value, "^\"(?:[^\"]|\"\")*\"$")) return value[1..^1].Replace("\"\"","\"");
        if (!text && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)) return n;
        throw new FormatException(text ? $"{value} is not text in quotes, such as \"Red\"." : $"{value} is not a number, such as 0.");
    }

    /// Works out every expression's formulas, so that a mistake shows before the run, even in one that nothing uses yet.
    public void CheckExpressions()
    {
        foreach (var d in names.Values.Where(d => d.Kind == NameKind.Expression && d.BlockId == null)) Cells(d, () => 0.5);
    }

    private readonly HashSet<string> expanding = new(StringComparer.OrdinalIgnoreCase);
    /// An expression's formulas, read where it is used, so that each element draws its own random numbers, as with a
    /// formula written in place.
    private Expr[] Cells(Definition d, Func<double>? draw)
    {
        if (!expanding.Add(d.Name))
            throw new FormatException($"{d.Name} uses itself, so it has no value. An expression can use other expressions, but not itself, even through another.");
        try
        {
            var cells = new Expr[d.Formulas.Length];
            for (int c = 0; c < cells.Length; c++)
                try { cells[c] = Parse(d.Formulas[c], draw); }
                catch (FormatException ex) { throw new FormatException($"Expression {d.Name}{(d.Indexes == 0 ? "" : d.Keys[c][d.Name.Length..])}: {ex.Message}"); }
            if (cells.Any(cell => cell.Text != cells[0].Text)) throw new FormatException($"Expression {d.Name}: its values must all be numbers, or all text.");
            return cells;
        }
        finally { expanding.Remove(d.Name); }
    }

    private static bool IsFormulaSet(Definition d) => d.BlockId != null && d.Kind == NameKind.Expression && d.Indexes == 1;

    private static string WithoutIndex(Definition d) => IsFormulaSet(d)
        ? $"{d.Name} is a formula set. Give its member index, such as {d.Name}(1)."
        : d.Indexes == 1 ? $"{d.Name} is an array. Give its row, such as {d.Name}(1)."
        : $"{d.Name} is an array. Give its row and column, such as {d.Name}(1, 1).";

    private static Func<Part, int> FormulaSetIndex(Definition d, Expr[] index)
    {
        if (index is not [var member] || member.Text)
            throw new FormatException($"Formula set '{d.Name}' takes one numeric member index, such as {d.Name}(1).");
        int Place(double value) => value >= 1 && value <= d.Rows && value == Math.Truncate(value) ? (int)value - 1
            : throw new FormatException($"Formula set '{d.Name}' needs a whole index from 1 to {d.Rows}. Received {value.ToString(CultureInfo.InvariantCulture)}.");
        if (member.Constant is double value) Place(value);
        return part => Place(member.Number(part));
    }

    /// Which value of an array an index reads: the rows, then the columns, from 1. A fraction is cut off, as in Arena.
    private static Func<Part, int> CellOf(Definition d, Expr[] index)
    {
        if (index.Length != d.Indexes)
            throw new FormatException(d.Indexes == 1 ? $"{d.Name} has one index, its row, such as {d.Name}(1)."
                : $"{d.Name} has two indexes, its row and column, such as {d.Name}(1, 2).");
        if (index.Any(i => i.Text)) throw new FormatException($"The {(d.Indexes == 1 ? "row" : "row and column")} of {d.Name} must be numbers.");
        int Place(double value, int size, string what)
        {
            double n = Math.Truncate(value);
            return n >= 1 && n <= size ? (int)n - 1
                : throw new FormatException($"{d.Name}: {what} {n.ToString(CultureInfo.InvariantCulture)} is not from 1 to {size}.");
        }
        // Indexes written as numbers are checked now, so the problem shows before the run.
        if (index[0].Constant is double first) Place(first, d.Rows, "row");
        if (d.Indexes == 2 && index[1].Constant is double second) Place(second, d.Columns, "column");
        if (d.Indexes == 1) return p => Place(index[0].Number(p), d.Rows, "row");
        return p => Place(index[0].Number(p), d.Rows, "row") * d.Columns + Place(index[1].Number(p), d.Columns, "column");
    }

    /// One value of a declared array, such as Demand(2) or Rates(1, 3). Null when the name is not declared, so that a
    /// function of that name is called.
    private Expr? Indexed(string name, Expr[] index, Func<double>? draw)
    {
        if (!names.TryGetValue(name, out var d) || d.Indexes == 0 && Formula<Part>.FunctionNames.Contains(name)) return null;
        if (d.Indexes == 0) throw new FormatException($"{d.Name} has one value. Write it without brackets.");
        if (IsFormulaSet(d))
        {
            var member = FormulaSetIndex(d, index);
            var formulas = ResolveNamed(d);
            CheckCollected(d, draw);
            return new(formulas[0].Text, part => formulas[member(part)].Read(part));
        }
        var cell = CellOf(d, index);
        switch (d.Kind)
        {
            case NameKind.Variable:
                return new(d.Text, p =>
                {
                    int c = cell(p);
                    return sim.Variables.GetValueOrDefault(d.Keys[c], d.Initial[c]!);
                });
            case NameKind.Attribute: return new(d.Text, p => p.Attribute(d.Keys[cell(p)]));
            default:
                var cells = Cells(d, draw);
                return new(cells[0].Text, p => cells[cell(p)].Read(p));
        }
    }

    private static readonly Regex IndexedName = new(@"^([A-Za-z_][A-Za-z0-9_]*)\s*\((.*)\)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    /// A declared attribute or variable to set, and where its value is kept: for an array, at the row and column its
    /// index formulas give, worked out each time.
    private (Definition Definition, Func<Part, int> Cell) Target(string text, Func<double>? draw, Func<string, string> unknown)
    {
        var indexed = IndexedName.Match(text.Trim());
        string name = indexed.Success ? indexed.Groups[1].Value : text.Trim();
        if (!names.TryGetValue(name, out var d)) throw new FormatException(unknown(name));
        if (d.Kind == NameKind.Expression)
            throw new FormatException($"{d.Name} is an expression, worked out each time it is used, so it cannot be set. Set a variable or an attribute.");
        if (!indexed.Success)
            return d.Indexes > 0 ? throw new FormatException(WithoutIndex(d)) : (d, _ => 0);
        if (d.Indexes == 0) throw new FormatException($"{d.Name} has one value. Write it without brackets.");
        return (d, CellOf(d, [.. SplitTop(indexed.Groups[2].Value, ',').Select(i => Parse(i, draw))]));
    }

    /// A numeric variable that an element moves, as Arena's Adjust Variable does: its value, and how to set it, at the
    /// row and column its index gives when a part asks.
    public Func<Part, (double Value, Action<double> Set)> NumericVariable(string text, string detail, string stream)
    {
        try
        {
            var (d, cell) = Target(text, sim.Stream(stream).NextUnit,
                n => $"Unknown variable '{n}'. Declare it in the run settings, such as variable {n} number = 0.");
            if (!d.Variable || d.Text) throw new FormatException($"{d.Name} must be a variable that holds a number.");
            return part =>
            {
                int c;
                try { c = cell(part); }
                catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
                string key = d.Keys[c];
                return ((double)sim.Variables.GetValueOrDefault(key, d.Initial[c]!), value => sim.Variables[key] = value);
            };
        }
        catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
    }

    internal void ValidateNamedFormulas()
    {
        foreach (var definition in names.Values)
            if (definition.Kind == NameKind.Expression && definition.BlockId != null) ResolveNamed(definition);
    }

    internal Func<Part, double> InspectionValue(string name)
    {
        if (!names.TryGetValue(name, out var definition) || definition is not { Kind: NameKind.Expression, Indexes: 0, BlockId: not null })
            throw new FormatException($"Choose a saved model formula. '{name}' is unavailable.");
        var expression = ResolveNamed(definition)[0];
        if (expression.Text) throw new FormatException($"Inspection formula '{name}' must return a number.");
        return part =>
        {
            try { return expression.Number(part); }
            catch (FormatException ex) { throw new FormatException($"Inspection formula '{name}': {ex.Message}", ex); }
        };
    }

    private Expr[] ResolveNamed(Definition definition)
    {
        string name = definition.Name;
        if (compiled.TryGetValue(name, out var formulas)) return formulas;
        if (!compiling.Add(name)) throw new DefinitionProblemException(definition.BlockId!, $"Circular formula reference: {string.Join(" → ", compiling.Append(name))}.");
        bool isSet = IsFormulaSet(definition);
        try
        {
            return compiled[name] = isSet
                ? CompileFormulaSet(definition)
                : [Parse(definition.Formulas[0], sim.Stream(streamPrefix + "named formula/" + name.ToUpperInvariant()).NextUnit)];
        }
        catch (FormatException ex) when (ex is not DefinitionProblemException)
        {
            throw new DefinitionProblemException(definition.BlockId!, $"{(isSet ? "Formula set" : "Formula")} '{name}': {ex.Message}");
        }
        finally { compiling.Remove(name); }
    }

    private Expr[] CompileFormulaSet(Definition set)
    {
        var members = new Expr[set.Rows];
        for (int i = 0; i < members.Length; i++)
        {
            string name = set.Formulas[i];
            if (!names.TryGetValue(name, out var member) || member is not { Kind: NameKind.Expression, Indexes: 0, BlockId: not null })
                throw new FormatException($"Member {i + 1}, '{name}', must name an existing formula.");
            members[i] = ResolveNamed(member)[0];
            if (members[i].Text != members[0].Text)
                throw new FormatException($"Member {i + 1}, '{name}', must return the same type as the first member (all numbers or all text).");
        }
        return members;
    }
    private Expr Resolve(string name, Func<double>? draw)
    {
        if (name.Equals("Clock.Hour", StringComparison.OrdinalIgnoreCase) || name.Equals("Clock.Shift", StringComparison.OrdinalIgnoreCase))
        {
            if (ShiftSet.Active(doc) == null) throw new FormatException($"Configure a Shift Clock to use '{name}'.");
            return new(name.Equals("Clock.Shift", StringComparison.OrdinalIgnoreCase), _ => sim.Variables[name]);
        }
        if (names.TryGetValue(name, out var d))
        {
            if (d.Indexes > 0) throw new FormatException(WithoutIndex(d));
            if (d.Kind == NameKind.Expression && d.BlockId != null)
            {
                var formula = ResolveNamed(d)[0];
                CheckCollected(d, draw);
                return formula;
            }
            if (d.Kind == NameKind.Expression) return Cells(d, draw)[0];
            string key = d.Keys[0];
            return new(d.Text, p => d.Variable ? sim.Variables.GetValueOrDefault(key, d.Initial[0]!) : p.Attribute(key));
        }
        // Arena's J, which a Search sets. 0 until one does.
        if (name.Equals("J", StringComparison.OrdinalIgnoreCase)) return new(false, _ => sim.Variables.GetValueOrDefault("J") is double j ? j : 0d);
        Func<Part,double>? read = name.ToUpperInvariant() switch
        {
            "TIMENOW" or "TNOW" => _ => sim.Seconds, "PARTNUMBER" => p => p.Id, "ENTITY.SERIALNUMBER" => p => p.SerialNumber, "LINEENTRY" => p => p.LineEntry/1e6,
            "ELAPSEDINLINE" => p => (sim.Now-p.LineEntry)/1e6, "WAITINGTIME" or "ENTITY.WAITTIME" => p => p.Waiting/1e6,
            "WORKINGTIME" => p => p.Working/1e6, "BLOCKEDTIME" => p => p.BlockedTime/1e6,
            "REPEAT" or "NREP" => _ => sim.Repeat, "PARTSINLINE" => _ => sim.InLine,
            "ENTITY.CREATETIME" => p => p.CreatedAt/1e6,
            "MREP" => _ => doc.Setting("repeats"),
            "ENTITY.JOBSTEP" => p => p.Jobstep,
            "IDLE_RES" => _ => -1, "BUSY_RES" => _ => -2, "INACTIVE_RES" => _ => -3, "FAILED_RES" => _ => FailedState,
            "TFIN" => _ => (doc.Setting("warmup") + doc.Setting("hours")) * 3600, _ => null
        };
        if (read != null) return new(false, p => read(p));
        if (name.Equals("Entity.Type", StringComparison.OrdinalIgnoreCase)) return new(true, p => p.EntityType);
        if (name.Equals("Entity.Sequence", StringComparison.OrdinalIgnoreCase)) return new(true, p => p.Sequence);
        // Arena's Entity.Station is the number of a station; here it is the name of the location, blank before the first.
        if (name.Equals("Entity.Station", StringComparison.OrdinalIgnoreCase))
            return new(true, p => p.Station is { } at ? structure.ByKey(at.Key)?.Name.Trim() ?? "" : "");
        var path = name.Split('.');
        if (path.Length == 2 && (doc.Find(path[0]) ?? doc.Elements.FirstOrDefault(e => e.Name.Equals(path[0],StringComparison.OrdinalIgnoreCase))) is {} element)
        {
            Node Node() => sim[structure.KeyOf(element.Id)];
            if (path[1].Equals("State",StringComparison.OrdinalIgnoreCase) && element.Type == "station")
                return new(true,_ => ((Station)Node()).State.ToString());
            if (path[1].Equals("Count",StringComparison.OrdinalIgnoreCase) && element.Type is "buffer" or "process" or "seize" or "hold")
                return new(false,_ => (double)(Node() switch { Process process => process.Queued, Seize seize => seize.Queued,
                    Hold hold => hold.Queued, PartBuffer buffer => buffer.Inside, Delay => 0, _ => throw new FormatException($"'{name}' does not have a part count.") }));
            if (element.Type == ElementTypes.Resource)
            {
                Resource? pool = null;
                Resource Pool() => pool ??= sim.Resources.First(r => r.Key == structure.KeyOf(element.Id));
                if (path[1].Equals("Busy",StringComparison.OrdinalIgnoreCase)) return new(false,_ => (double)Pool().Busy);
                if (path[1].Equals("Capacity",StringComparison.OrdinalIgnoreCase)) return new(false,_ => (double)Pool().StaffedCapacity);
            }
        }
        throw new FormatException($"Unknown value '{name}'.");
    }
    /// Arena's ReadWrite: sets an attribute, a variable or Entity.Type to a value read from a file. The value is read as
    /// a number in the given culture, unless the name is declared as text.
    public Action<Part, string> Setter(string name, IFormatProvider culture)
    {
        string target = name.Trim().ToUpperInvariant();
        if (target == "ENTITY.TYPE") return (p, value) => p.EntityType = value;
        var (d, cell) = Target(name, null,
            n => $"Unknown name '{n}'. Declare it in the run settings as an attribute or a variable, or use Entity.Type.");
        return (p, text) =>
        {
            object value = d.Text ? text : double.TryParse(text, NumberStyles.Float, culture, out double n) && double.IsFinite(n) ? n
                : throw new FormatException($"'{text}' is not a number, which {name.Trim()} needs.");
            string key = d.Keys[cell(p)];
            if (d.Variable) sim.Variables[key] = value;
            else p.SetAttribute(key, value);
        };
    }

    public Action<Part> Assign(Element element, string key) =>
        Assignments(element.Choice("lines").Split('\n'), line => $"{element.DisplayName}, line {line}", key)
        ?? throw new FormatException($"{element.DisplayName}: enter at least one assignment.");

    /// Arena's assignments, made in order: name = formula. Null when there are none.
    /// <param name="where">Names a line, from 1, in error messages.</param>
    public Action<Part>? Assignments(IReadOnlyList<string> lines, Func<int, string> where, string key)
    {
        var rng = sim.Stream(key);
        var actions = new List<Action<Part>>();
        int line = 0;
        foreach (string raw in lines)
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string detail = $"{where(line)}, {raw.Trim()}";
            try
            {
                int equals = AssignmentSign(raw);
                if (equals < 1) throw new FormatException("Expected name = formula.");
                string target = raw[..equals].Trim().ToUpperInvariant();
                if (target is "ENTITY.TYPE" or "ENTITY.SEQUENCE")
                {
                    // Arena's Assign of type Entity Type, and of the sequence a part follows.
                    var text = Parse(raw[(equals+1)..], rng.NextUnit);
                    bool type = target == "ENTITY.TYPE";
                    if (!text.Text) throw new FormatException(type ? "Entity.Type takes text, such as \"Rework\"." : "Entity.Sequence takes the name of a Sequence, such as \"Job A\".");
                    actions.Add(p => {
                        try
                        {
                            if (type) p.EntityType = text.String(p);
                            else p.Sequence = text.String(p);
                        }
                        catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
                    });
                    continue;
                }
                if (target == "ENTITY.JOBSTEP")
                {
                    var step = Parse(raw[(equals+1)..], rng.NextUnit);
                    if (step.Text) throw new FormatException("Entity.Jobstep takes a number, such as 0.");
                    actions.Add(p => {
                        try { p.Jobstep = step.Number(p); }
                        catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
                    });
                    continue;
                }
                var (d, place) = Target(raw[..equals], rng.NextUnit, n => $"Unknown target '{n.ToUpperInvariant()}'.");
                var expression = Parse(raw[(equals+1)..],rng.NextUnit);
                if (d.Text != expression.Text) throw new FormatException("Target and value types differ.");
                actions.Add(p => {
                    try
                    {
                        string where = d.Keys[place(p)];
                        object value = d.Text ? expression.String(p) : expression.Number(p);
                        if (d.Variable) sim.Variables[where] = value;
                        else p.SetAttribute(where,value);
                    }
                    catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
                });
            }
            catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
        }
        if (actions.Count == 0) return null;
        return p => { foreach (var act in actions) act(p); };
    }
    /// The = of an assignment: the first one outside quotes and brackets, so that an index can hold a comparison.
    private static int AssignmentSign(string line)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == '=' && depth == 0) return i;
        }
        return -1;
    }

    /// A time field's formula, in seconds, worked out each time. Each field has its own random numbers.
    public Func<Part,long> Duration(Element element,string key,string field,double factor)
    {
        // Work and cycle times kept the stream they had before other times took formulas, so that results stay the same.
        var rng = sim.Stream(field is "work" or "cycle" ? key+"/formula" : $"{key}/{field}/formula");
        var expression = Parse(element[field].Show(CultureInfo.InvariantCulture),rng.NextUnit);
        string label = element.Type == ElementTypes.Travel && field == RouteBlock.Time ? "travel time" :
            element.Kind.Fields.FirstOrDefault(f => f.Key == field)?.Label.ToLowerInvariant() ?? field;
        if (expression.Text) throw new FormatException($"{element.DisplayName}: the {label} must be a number of seconds, not text.");
        return p => {
            try
            {
                double seconds = expression.Number(p)*factor;
                if (seconds < 0) throw new FormatException($"It came out as {seconds:0.###} s. Times cannot be negative.");
                if (seconds >= (long.MaxValue-sim.Now)/1e6) throw new FormatException($"It came out as {seconds:0.###} s, beyond the end of the simulation clock.");
                return Simulation.ToMicroseconds(seconds);
            }
            catch (FormatException ex) { throw new FormatException($"{element.DisplayName}, {label} '{element[field].Show(CultureInfo.InvariantCulture)}': {ex.Message}"); }
        };
    }

    public Func<Part, double> Numeric(Element element, string key, string field) =>
        Numeric($"{element.DisplayName}, {field}", element[field].Show(CultureInfo.InvariantCulture), key + "/" + field);

    /// A numeric formula with its own random stream. Detail names it in error messages.
    public Func<Part, double> Numeric(string detail, string formula, string stream)
    {
        try
        {
            var rng = sim.Stream(stream);
            var expression = Parse(formula, rng.NextUnit);
            if (expression.Text) throw new FormatException("Expected a numeric formula.");
            return part =>
            {
                try { return expression.Number(part); }
                catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
            };
        }
        catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
    }

    /// A text formula with its own random stream, such as the name of the location a Route sends a part to.
    public Func<Part, string> Text(string detail, string formula, string stream)
    {
        try
        {
            var rng = sim.Stream(stream);
            var expression = Parse(formula, rng.NextUnit);
            if (!expression.Text) throw new FormatException("Expected a text formula, such as Entity.Type or \"Paint\".");
            return part =>
            {
                try { return expression.String(part); }
                catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
            };
        }
        catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
    }

    /// A formula cut to a whole number, as Arena's signal values, limits and places in a queue.
    public Func<Part, long> Whole(Element element, string key, string field, long smallest = long.MinValue)
    {
        var value = Numeric(element, key, field);
        return part =>
        {
            double n = Math.Truncate(value(part));
            if (double.IsNaN(n) || n < smallest)
                throw new FormatException($"{element.DisplayName}, {field}: the value must be {smallest} or more, not {n}.");
            return n >= long.MaxValue ? long.MaxValue : n <= long.MinValue ? long.MinValue : (long)n;
        };
    }

    /// A Search sets the variable J, so J cannot be declared as text or as an attribute.
    public void CheckJ()
    {
        if (names.TryGetValue("J", out var j) && (j.Text || !j.Variable || j.Indexes > 0))
            throw new FormatException("A Search sets J to the place it found, so J must be a numeric variable. Declare it as variable J number = 0, or not at all.");
    }

    /// Arena's Record: what happens as a part passes. The statistics are cleared when the warm-up ends.
    public Action<Part> Record(Element element, string key)
    {
        string name = RecordBlock.NameOf(element);
        var statistics = sim.Statistics;
        switch (element.Choice("recordType"))
        {
            case RecordBlock.Count:
            {
                var value = element["value"].IsBlank ? null : Numeric(element, key, "value");
                statistics.DefineCounter(name);
                return part => statistics.Count(name, value?.Invoke(part) ?? 1);
            }
            case RecordBlock.Expression or RecordBlock.Interval:
            {
                bool interval = element.Choice("recordType") == RecordBlock.Interval;
                var value = Numeric(element, key, interval ? "since" : "expression");
                statistics.DefineTally(name);
                return part => statistics.Observe(name, interval ? sim.Seconds - value(part) : value(part));
            }
            default:
            {
                statistics.DefineTally(name);
                double? last = null;
                return _ =>
                {
                    if (last is double previous) statistics.Observe(name, sim.Seconds - previous);
                    last = sim.Seconds;
                };
            }
        }
    }

    /// Arena's "# of Duplicates", worked out for each part. A fraction is cut off, as in Arena.
    public Func<Part, int> Copies(Element element, string key)
    {
        if (element["copies"].IsBlank) return _ => 1;
        var copies = Numeric(element, key, "copies");
        return part =>
        {
            double n = Math.Truncate(copies(part));
            return n is >= 0 and <= 1_000_000 ? (int)n
                : throw new FormatException($"{element.DisplayName}: the number of copies must be from 0 to 1,000,000, not {n}.");
        };
    }

    /// Arena's Create by expression: the time to the next arrival, in seconds, worked out again before each arrival.
    public Func<long> ArrivalGap(Element create, string key, double factor)
    {
        var interval = create["interval"];
        if (interval.Unit is not ("s" or "")) throw new FormatException("Enter the time between arrivals as a formula in seconds.");
        var gap = Numeric($"{create.DisplayName}, time between arrivals", interval.Show(CultureInfo.InvariantCulture), key);
        var none = new Part();
        int zeros = 0;
        return () =>
        {
            double seconds = gap(none) * factor;
            if (!(seconds >= 0)) throw new FormatException($"{create.DisplayName}: the time between arrivals came out as {seconds} s. It must be 0 s or more.");
            if (seconds >= (long.MaxValue - sim.Now) / 1e6) throw new FormatException($"{create.DisplayName}: the time between arrivals, {seconds} s, is beyond the simulation clock.");
            long delay = Simulation.ToMicroseconds(seconds);
            // Parts would otherwise keep arriving without time passing.
            if (delay > 0) zeros = 0;
            else if (++zeros == ZeroGapsInARow)
                throw new FormatException($"{create.DisplayName}: the time between arrivals came out as 0 s {ZeroGapsInARow:N0} times in a row, so time would never pass.");
            return delay;
        };
    }
    private const int ZeroGapsInARow = 10_000;

    /// Arena's "Entities per Arrival", worked out at each arrival. A fraction is cut off. Null for one part each time.
    public Func<int>? PerArrival(Element create, string key)
    {
        if (create[CreateArrivals.PerArrival].IsBlank) return null;
        var count = Numeric($"{create.DisplayName}, parts per arrival", create[CreateArrivals.PerArrival].Show(CultureInfo.InvariantCulture),
            key + "/" + CreateArrivals.PerArrival);
        var none = new Part();
        return () =>
        {
            double n = Math.Truncate(count(none));
            return n is >= 0 and <= 1_000_000 ? (int)n
                : throw new FormatException($"{create.DisplayName}: the number of parts per arrival must be from 0 to 1,000,000, not {n}.");
        };
    }

    /// Arena's "Max Arrivals", worked out before each arrival, so that a variable can end the arrivals. A fraction is cut
    /// off. Null for no limit.
    public Func<long>? MaxArrivals(Element create, string key)
    {
        if (CreateArrivals.Unlimited(create)) return null;
        var most = Numeric($"{create.DisplayName}, most arrivals", create[CreateArrivals.Max].Show(CultureInfo.InvariantCulture),
            key + "/" + CreateArrivals.Max);
        var none = new Part();
        return () =>
        {
            double n = Math.Truncate(most(none));
            return n >= long.MaxValue ? long.MaxValue : n >= 0 ? (long)n
                : throw new FormatException($"{create.DisplayName}: the most arrivals must be 0 or more, not {n}.");
        };
    }

    /// Arena's terminating condition: asked after every event, and a value other than 0 ends the repeat there. Null when
    /// the run setting is blank.
    public Func<bool>? StopWhen()
    {
        var condition = doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank);
        if (condition.IsBlank) return null;
        var value = Numeric("Run settings, stop condition", condition.Show(CultureInfo.InvariantCulture), "stop");
        var none = new Part();
        return () => value(none) != 0;
    }

    public Action<Part>? ServiceStart(Element element)
    {
        string name = element.Choice("startTimeAttribute").Trim();
        if (name == "") return null;
        string key = NumericAttribute(element, name);
        return part => part.SetAttribute(key, sim.Seconds);
    }

    /// Arena's Save Attribute: an attribute that keeps the place in the set, counting from 1, of the member each part is given.
    public Action<Part, int>? SaveMember(Element element)
    {
        string name = element.Choice(ProcessActions.SaveAttribute).Trim();
        if (name == "") return null;
        string key = NumericAttribute(element, name);
        return (part, place) => part.SetAttribute(key, (double)place);
    }

    /// The key of a declared numeric attribute, by its name.
    private string NumericAttribute(Element element, string name) =>
        names.TryGetValue(name, out var definition) && definition is { Kind: NameKind.Attribute, Text: false, Indexes: 0 } ? definition.Keys[0]
            : throw new FormatException($"{element.DisplayName}: '{name}' must be a declared numeric attribute.");
}
