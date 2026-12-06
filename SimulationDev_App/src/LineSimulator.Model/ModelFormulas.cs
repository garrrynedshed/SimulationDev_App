using System.Globalization;
using System.Text.RegularExpressions;
using LineSimulator.Engine;
using Expr = LineSimulator.Model.Formula<LineSimulator.Engine.Part>.Expr;

namespace LineSimulator.Model;

public sealed class ModelFormulas(ModelDoc doc, Simulation sim, Structure structure)
{
    private sealed record Definition(bool Variable, bool Text, object? Initial);
    private readonly Dictionary<string, Definition> names = Declarations(doc);
    public Func<Part, object?> Reader(string name) => Resolve(name).Read;
    private static readonly Regex Declaration = new("""^(attribute|variable)\s+([a-z_][a-z0-9_]*)\s+(number|text)(?:\s*=\s*(.*))?$""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Builtins = ["TimeNow","PartNumber","LineEntry","ElapsedInLine","WaitingTime","WorkingTime","BlockedTime","Repeat","PartsInLine"];
    public static IEnumerable<string> Names(ModelDoc doc) => Declarations(doc).Keys.Concat(Builtins)
        .Concat(doc.Elements.Where(e => e.Type is "station" or "buffer" or "process").Select(e =>
            (Regex.IsMatch(e.Name, "^[a-zA-Z_][a-zA-Z0-9_]*$") ? e.Name : e.Id) + (e.Type == "station" ? ".State" : ".Count")));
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
        if (names.TryGetValue(name, out var d))
        {
            string key = name.ToUpperInvariant();
            return new(d.Text, p => d.Variable ? sim.Variables.GetValueOrDefault(key, d.Initial!) : p.Attribute(key));
        }
        Func<Part,double>? read = name.ToUpperInvariant() switch
        {
            "TIMENOW" => _ => sim.Seconds, "PARTNUMBER" => p => p.Id, "LINEENTRY" => p => p.LineEntry/1e6,
            "ELAPSEDINLINE" => p => (sim.Now-p.LineEntry)/1e6, "WAITINGTIME" => p => p.Waiting/1e6,
            "WORKINGTIME" => p => p.Working/1e6, "BLOCKEDTIME" => p => p.BlockedTime/1e6,
            "REPEAT" => _ => sim.Repeat, "PARTSINLINE" => _ => sim.InLine, _ => null
        };
        if (read != null) return new(false, p => read(p));
        var path = name.Split('.');
        if (path.Length == 2 && (doc.Find(path[0]) ?? doc.Elements.FirstOrDefault(e => e.Name.Equals(path[0],StringComparison.OrdinalIgnoreCase))) is {} element)
        {
            Node Node() => sim[structure.KeyOf(element.Id)];
            if (path[1].Equals("State",StringComparison.OrdinalIgnoreCase) && element.Type == "station")
                return new(true,_ => ((Station)Node()).State.ToString());
            if (path[1].Equals("Count",StringComparison.OrdinalIgnoreCase) && element.Type is "buffer" or "process")
                return new(false,_ => (double)(Node() is Process process ? process.Queued : ((PartBuffer)Node()).Inside));
        }
        throw new FormatException($"Unknown value '{name}'.");
    }
    public Action<Part> Assign(Element element, string key)
    {
        var rng = sim.Stream(key);
        var actions = new List<Action<Part>>();
        int line = 0;
        foreach (string raw in element.Choice("lines").Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string detail = $"{element.DisplayName}, line {line}, {raw.Trim()}";
            try
            {
                int equals = raw.IndexOf('=');
                if (equals < 1) throw new FormatException("Expected name = formula.");
                string target = raw[..equals].Trim().ToUpperInvariant();
                if (!names.TryGetValue(target,out var d)) throw new FormatException($"Unknown target '{target}'.");
                var expression = new Formula<Part>(raw[(equals+1)..],Resolve,rng.NextUnit).Parse();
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
        if (actions.Count == 0) throw new FormatException($"{element.DisplayName}: enter at least one assignment.");
        return p => { foreach (var act in actions) act(p); };
    }
    public Func<Part,long> Duration(Element element,string key,string field,double factor)
    {
        var rng = sim.Stream(key+"/formula");
        var expression = new Formula<Part>(element[field].Show(CultureInfo.InvariantCulture),Resolve,rng.NextUnit).Parse();
        if (expression.Text) throw new FormatException($"{element.DisplayName}: work time must be numeric (seconds).");
        return p => {
            try
            {
                double seconds = expression.Number(p)*factor;
                if (seconds < 0 || seconds >= (long.MaxValue-sim.Now)/1e6) throw new FormatException($"Duration {seconds} s is outside the clock range.");
                return Simulation.ToMicroseconds(seconds);
            }
            catch (FormatException ex) { throw new FormatException($"{element.DisplayName}, {field} '{element.Choice(field)}': {ex.Message}"); }
        };
    }
}
