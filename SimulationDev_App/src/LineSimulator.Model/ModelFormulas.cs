using System.Globalization;
using System.Text.RegularExpressions;
using LineSimulator.Engine;
using Expr = LineSimulator.Model.Formula<LineSimulator.Engine.Part>.Expr;

namespace LineSimulator.Model;

public sealed class ModelFormulas(ModelDoc doc, Simulation sim, Structure structure)
{
    private sealed record Definition(bool Variable, bool Text, object? Initial);
    private readonly Dictionary<string, Definition> names = Declarations(doc);
    /// A plain name is read directly. Anything else, including Arena's dotted comparisons such as Count.EQ.3, is a formula.
    public Func<Part, object?> Reader(string expression) =>
        expression is [var first, ..] && (char.IsLetter(first) || first == '_') && expression.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '.')
            && !DottedOperator.IsMatch(expression) ? Resolve(expression).Read :
            Parse(expression, null).Read;
    private static readonly Regex DottedOperator = new(@"\.(?:EQ|NE|LT|GT|LE|GE|AND|OR)\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private Expr Parse(string source, Func<double>? draw) => new Formula<Part>(source, Resolve, draw, Utilization, Reference).Parse();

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
            case "NE" when element.Type == ElementTypes.Location:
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
            // Arena's resource states, to compare with IDLE_RES, BUSY_RES, INACTIVE_RES and FAILED_RES.
            case "STATE" when element.Type == ElementTypes.Resource:
                return new(false, _ => Pool() is { IsDown: true } ? FailedState : Pool().StaffedCapacity == 0 ? -3d : Pool().Busy > 0 ? -2d : -1d);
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
    internal Func<Part, object?> NumericReader(string name)
    {
        var value = Resolve(name);
        return value.Text ? throw new FormatException($"'{name}' must be a numeric time in seconds.") : value.Read;
    }
    private static readonly Regex Declaration = new("""^(attribute|variable)\s+([a-z_][a-z0-9_]*)\s+(number|text)(?:\s*=\s*(.*))?$""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Builtins = ["TimeNow","PartNumber","LineEntry","ElapsedInLine","WaitingTime","WorkingTime","BlockedTime","Repeat","PartsInLine",
        "TNOW","NREP","MREP","TFIN","IDLE_RES","BUSY_RES","INACTIVE_RES","FAILED_RES"];
    private const double FailedState = -4;
    /// Arena's entity attributes. Entity.Type is text and can be assigned.
    private static readonly string[] EntityNames = ["Entity.SerialNumber","Entity.CreateTime","Entity.WaitTime","Entity.Type"];
    /// Arena's entity attributes for routing by sequence. Entity.Sequence and Entity.Jobstep can be assigned.
    private static readonly string[] TransferNames = ["Entity.Sequence","Entity.Jobstep","Entity.Station"];
    public static IEnumerable<string> Names(ModelDoc doc) => Declarations(doc).Keys.Concat(Builtins).Concat(EntityNames)
        .Concat(doc.Elements.Any(TransferBlocks.Uses) ? TransferNames : Array.Empty<string>())
        .Concat(doc.Elements.Any(e => e.Type == ElementTypes.Search) && !Declarations(doc).ContainsKey("J") ? ["J"] : Array.Empty<string>())
        .Concat(RecordBlock.Statistics(doc).Select(s => (s.IsCounter ? "NC(" : "TAVG(") + s.Name + ")").Distinct())
        .Concat(doc.Elements.Where(e => e.Type == ElementTypes.Statistic && e.Choice(StatisticBlock.Kind) == StatisticBlock.OverTime)
            .Select(e => $"DAVG({StatisticBlock.NameOf(e)})"))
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
        int line = 0;
        foreach (string raw in doc.Settings.GetValueOrDefault("declarations", Value.Blank).Text.Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                var m = Declaration.Match(raw.Trim());
                if (!m.Success) throw new FormatException("Use attribute Name number or variable Name text = \"value\".");
                string name = m.Groups[2].Value;
                bool variable = m.Groups[1].Value.Equals("variable", StringComparison.OrdinalIgnoreCase);
                bool text = m.Groups[3].Value.Equals("text", StringComparison.OrdinalIgnoreCase);
                string initial = m.Groups[4].Value.Trim();
                object? value = null;
                if (variable)
                {
                    if (text && Regex.IsMatch(initial, "^\"(?:[^\"]|\"\")*\"$")) value = initial[1..^1].Replace("\"\"","\"");
                    else if (!text && double.TryParse(initial, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)) value = n;
                    else throw new FormatException("Supply a matching starting value.");
                }
                else if (m.Groups[4].Success) throw new FormatException("Attributes start unset.");
                if (Builtins.Concat(["NOT","AND","OR"]).Contains(name,StringComparer.OrdinalIgnoreCase) || !result.TryAdd(name,new(variable,text,value)))
                    throw new FormatException($"Duplicate or reserved name '{name}'.");
            }
            catch (FormatException ex) { throw new FormatException($"Line {line}, {raw.Trim()}: {ex.Message}"); }
        }
        return result;
    }
    private Expr Resolve(string name)
    {
        if (name.Equals("Clock.Hour", StringComparison.OrdinalIgnoreCase) || name.Equals("Clock.Shift", StringComparison.OrdinalIgnoreCase))
        {
            if (ShiftSet.Active(doc) == null) throw new FormatException($"Configure a Shift Clock to use '{name}'.");
            return new(name.Equals("Clock.Shift", StringComparison.OrdinalIgnoreCase), _ => sim.Variables[name]);
        }
        if (names.TryGetValue(name, out var d))
        {
            string key = name.ToUpperInvariant();
            return new(d.Text, p => d.Variable ? sim.Variables.GetValueOrDefault(key, d.Initial!) : p.Attribute(key));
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
        if (!names.TryGetValue(target, out var d))
            throw new FormatException($"Unknown name '{name.Trim()}'. Declare it in the run settings as an attribute or a variable, or use Entity.Type.");
        return (p, text) =>
        {
            object value = d.Text ? text : double.TryParse(text, NumberStyles.Float, culture, out double n) && double.IsFinite(n) ? n
                : throw new FormatException($"'{text}' is not a number, which {name.Trim()} needs.");
            if (d.Variable) sim.Variables[target] = value;
            else p.SetAttribute(target, value);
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
                int equals = raw.IndexOf('=');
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
                if (!names.TryGetValue(target,out var d)) throw new FormatException($"Unknown target '{target}'.");
                var expression = Parse(raw[(equals+1)..],rng.NextUnit);
                if (d.Text != expression.Text) throw new FormatException("Target and value types differ.");
                actions.Add(p => {
                    try
                    {
                        object value = d.Text ? expression.String(p) : expression.Number(p);
                        if (d.Variable) sim.Variables[target] = value;
                        else p.SetAttribute(target,value);
                    }
                    catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
                });
            }
            catch (FormatException ex) { throw new FormatException($"{detail}: {ex.Message}"); }
        }
        if (actions.Count == 0) return null;
        return p => { foreach (var act in actions) act(p); };
    }
    /// A time field's formula, in seconds, worked out each time. Each field has its own random numbers.
    public Func<Part,long> Duration(Element element,string key,string field,double factor)
    {
        // Work and cycle times kept the stream they had before other times took formulas, so that results stay the same.
        var rng = sim.Stream(field is "work" or "cycle" ? key+"/formula" : $"{key}/{field}/formula");
        var expression = Parse(element[field].Show(CultureInfo.InvariantCulture),rng.NextUnit);
        string label = element.Kind.Fields.FirstOrDefault(f => f.Key == field)?.Label.ToLowerInvariant() ?? field;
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
        if (names.TryGetValue("J", out var j) && (j.Text || !j.Variable))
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
        if (!names.TryGetValue(name, out var definition) || definition.Variable || definition.Text)
            throw new FormatException($"{element.DisplayName}: '{name}' must be a declared numeric attribute.");
        string key = name.ToUpperInvariant();
        return part => part.SetAttribute(key, sim.Seconds);
    }
}
