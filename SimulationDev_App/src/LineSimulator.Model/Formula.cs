using System.Globalization;
using System.Text.RegularExpressions;

namespace LineSimulator.Model;

/// The grammar depends only on a name resolver and a source of unit-uniform draws.
internal sealed class Formula<T>
{
    internal sealed record Expr(bool Text, Func<T, object?> Read)
    {
        public double Number(T context) => Read(context) is double n && double.IsFinite(n) ? n
            : throw new FormatException("Expected a finite number. Check unset attributes and arithmetic.");
        public string String(T context) => Read(context) as string ?? throw new FormatException("Expected text.");
    }

    private readonly string[] tokens;
    private readonly Func<string, Expr> resolve;
    private readonly Func<double>? draw;
    private readonly Func<string,Expr?,Expr>? utilization;
    private int index;
    private static readonly Regex Lex = new("""\G(?:\s+|"(?:[^"]|"")*"|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[Ee][+-]?[0-9]+)?|[A-Za-z_][A-Za-z_0-9.]*|<=|>=|<>|!=|[=<>+*/(),-])""");

    public Formula(string source, Func<string, Expr> resolve, Func<double>? draw, Func<string,Expr?,Expr>? utilization = null)
    {
        this.resolve = resolve;
        this.draw = draw;
        this.utilization = utilization;
        var words = new List<string>();
        int end = 0;
        foreach (Match m in Lex.Matches(source))
        {
            end += m.Length;
            if (!string.IsNullOrWhiteSpace(m.Value)) words.Add(m.Value);
        }
        if (end != source.Length) throw new FormatException($"Invalid token at '{source[end..]}'.");
        tokens = [.. words, ""];
    }
    private string Peek => tokens[index];
    private void Expect(string token)
    {
        if (Peek != token) throw new FormatException($"Expected '{token}' near '{Peek}'.");
        index++;
    }
    public Expr Parse()
    {
        var e = Expression(1);
        Expect("");
        return e;
    }
    private static int Priority(string op) => op switch
    {
        "OR" => 1, "AND" => 2, "=" or "<>" or "!=" or "<" or ">" or "<=" or ">=" => 3,
        "+" or "-" => 4, "*" or "/" => 5, _ => 0
    };
    private Expr Expression(int minimum)
    {
        var left = Atom();
        while (Priority(Peek.ToUpperInvariant()) >= minimum)
        {
            string op = tokens[index++].ToUpperInvariant();
            var right = Expression(Priority(op) + 1);
            left = Binary(op, left, right);
        }
        return left;
    }
    private static Expr Binary(string op, Expr a, Expr b)
    {
        if (Priority(op) == 3)
        {
            if (a.Text != b.Text) throw new FormatException($"Incompatible values for {op}.");
            return new(false, c => {
                int comparison = a.Text ? string.CompareOrdinal(a.String(c), b.String(c)) : a.Number(c).CompareTo(b.Number(c));
                bool yes = op switch { "=" => comparison == 0, "<" => comparison < 0, ">" => comparison > 0,
                    "<=" => comparison <= 0, ">=" => comparison >= 0, _ => comparison != 0 };
                return yes ? 1d : 0d;
            });
        }
        Numeric(a, b);
        return new(false, c => op switch { "+" => a.Number(c) + b.Number(c), "-" => a.Number(c) - b.Number(c),
            "*" => a.Number(c) * b.Number(c), "/" => a.Number(c) / b.Number(c),
            "AND" => a.Number(c) != 0 && b.Number(c) != 0 ? 1d : 0d,
            "OR" => a.Number(c) != 0 || b.Number(c) != 0 ? 1d : 0d, _ => throw new FormatException(op) });
    }
    private Expr Atom()
    {
        if (Peek == "") throw new FormatException("Expected a value at end of formula.");
        string token = tokens[index++];
        if (token == "(") { var e = Expression(1); Expect(")"); return e; }
        if (token is "-" or "+" || token.Equals("NOT", StringComparison.OrdinalIgnoreCase))
        {
            var e = Expression(token is "-" or "+" ? 6 : 3);
            Numeric(e);
            return new(false, c => token == "-" ? -e.Number(c) : token == "+" ? e.Number(c) : e.Number(c) == 0 ? 1d : 0d);
        }
        if (token.StartsWith('"')) return new(true, _ => token[1..^1].Replace("\"\"", "\""));
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return new(false, _ => n);
        if (Peek != "(") return resolve(token);
        index++;
        if (token.Equals("ResourceUtilization", StringComparison.OrdinalIgnoreCase) && utilization != null)
        {
            if (!Peek.StartsWith('"')) throw new FormatException("ResourceUtilization expects a quoted resource name or ID.");
            string resource = tokens[index++][1..^1].Replace("\"\"", "\"");
            Expr? hour = null;
            if (Peek == ",")
            {
                index++;
                if (double.TryParse(Peek, NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && tokens[index + 1] == ")" &&
                    (h < 0 || h >= 24 || h != Math.Truncate(h)))
                    throw new FormatException("ResourceUtilization needs a whole clock hour from 0 to 23.");
                hour = Expression(1);
                Numeric(hour);
            }
            Expect(")");
            return utilization(resource, hour);
        }
        var args = new List<Expr>();
        if (Peek != ")")
            while (true) { args.Add(Expression(1)); if (Peek != ",") break; index++; }
        Expect(")");
        return Function(token.ToUpperInvariant(), [.. args]);
    }
    private static void Numeric(params Expr[] values)
    {
        if (values.Any(e => e.Text)) throw new FormatException("Expected a numeric argument.");
    }
    private Expr Function(string name, Expr[] a)
    {
        if (name == "COALESCE" && a.Length == 2 && a[0].Text == a[1].Text)
            return new(a[0].Text, c => a[0].Read(c) ?? a[1].Read(c));
        if (draw == null && name is "PICK" or "EXPONENTIAL" or "UNIFORM" or "NORMAL" or "TRIANGULAR")
            throw new FormatException("Data collection expressions must use observed values or deterministic functions.");
        if (name == "IF" && a.Length == 3 && !a[0].Text && a[1].Text == a[2].Text)
            return new(a[1].Text, c => (a[0].Number(c) != 0 ? a[1] : a[2]).Read(c));
        // PICK(percent,value,...) accepts numeric or text outcomes.
        if (name == "PICK" && a.Length >= 2 && a.Length % 2 == 0 &&
            a.Where((_, i) => i % 2 == 0).All(e => !e.Text) && a.Where((_, i) => i % 2 == 1).All(e => e.Text == a[1].Text))
            return new(a[1].Text, c => {
                double mark = draw!() * 100, sum = 0;
                Expr? choice = null;
                for (int i = 0; i < a.Length; i += 2)
                {
                    double weight = a[i].Number(c);
                    if (weight < 0) throw new FormatException("PICK needs nonnegative percentages.");
                    sum += weight;
                    if (mark < sum) choice ??= a[i+1];
                }
                if (Math.Abs(sum - 100) > 1e-9) throw new FormatException("PICK percentages must total 100.");
                return (choice ?? a[^1]).Read(c);
            });
        Numeric(a);
        bool valid = name switch { "MIN" or "MAX" => a.Length >= 1, "ROUND" or "ROUNDUP" => a.Length is 1 or 2,
            "EXPONENTIAL" => a.Length == 1, "MOD" or "UNIFORM" or "NORMAL" => a.Length == 2,
            "TRIANGULAR" => a.Length == 3, _ => false };
        if (!valid) throw new FormatException($"Unknown function or invalid arguments: {name}.");
        return new(false, c => {
            var v = a.Select(e => e.Number(c)).ToArray();
            double x = v[0], y = v.ElementAtOrDefault(1);
            switch (name)
            {
                case "MIN": return v.Min();
                case "MAX": return v.Max();
                case "MOD": return x - y * Math.Floor(x / y);
                case "ROUND":
                case "ROUNDUP":
                    if (y != Math.Truncate(y) || Math.Abs(y) > 15) break;
                    double scale = Math.Pow(10, y);
                    return (name == "ROUND" ? Math.Round(x*scale, MidpointRounding.AwayFromZero)
                        : Math.CopySign(Math.Ceiling(Math.Abs(x)*scale), x)) / scale;
                case "EXPONENTIAL" when x > 0: return -x * Math.Log(1 - draw!());
                case "UNIFORM" when y >= x: return x + (y-x)*draw!();
                case "NORMAL" when y >= 0: return x + y * Math.Sqrt(-2*Math.Log(1-draw!())) * Math.Cos(2*Math.PI*draw());
                case "TRIANGULAR" when x <= y && y <= v[2]:
                    double u = draw!(), width = v[2]-x;
                    return u*width < y-x ? x+Math.Sqrt(u*width*(y-x)) : v[2]-Math.Sqrt((1-u)*width*(v[2]-y));
            }
            throw new FormatException($"Invalid arguments for {name}.");
        });
    }
}
