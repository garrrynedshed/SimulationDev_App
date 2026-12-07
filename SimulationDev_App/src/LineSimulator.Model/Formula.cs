using System.Globalization;
using System.Text.RegularExpressions;

namespace LineSimulator.Model;

/// The grammar depends only on a name resolver and a source of unit-uniform draws.
/// Arena spellings are accepted beside the original ones: ** for powers, == for equality, && and ||, the dotted
/// comparisons (.EQ., .NE., .LT., .GT., .LE., .GE., .AND., .OR.), and Arena's distribution and math functions.
internal sealed class Formula<T>
{
    internal sealed record Expr(bool Text, Func<T, object?> Read)
    {
        /// The value of a number written in the formula, so arguments can be checked before the run.
        public double? Constant { get; init; }
        public double Number(T context) => Read(context) is double n && double.IsFinite(n) ? n
            : throw new FormatException("Expected a finite number. Check unset attributes and arithmetic.");
        public string String(T context) => Read(context) as string ?? throw new FormatException("Expected text.");
    }

    private readonly string[] tokens;
    private readonly Func<string, Expr> resolve;
    private readonly Func<double>? draw;
    private readonly Func<string,Expr?,Expr>? utilization;
    private readonly Func<string,string,Expr>? reference;
    private readonly Func<string,Expr[],Expr?>? indexed;
    private readonly Func<string,string,string[]>? sets;
    private readonly Func<int,Func<double>>? streams;
    private int index;
    private const string Dotted = "(?i:EQ|NE|LT|GT|LE|GE|AND|OR)";
    private static readonly Regex Lex = new($"""\G(?:\s+|"(?:[^"]|"")*"|\.{Dotted}\.|(?:[0-9]+(?:\.(?!{Dotted}\.)[0-9]*)?|\.[0-9]+)(?:[Ee][+-]?[0-9]+)?|[A-Za-z_][A-Za-z_0-9.]*|\*\*|==|&&|\|\||<=|>=|<>|!=|[=<>+*/(),-])""");
    private static readonly Regex DottedInName = new($@"(\.{Dotted}\.)");

    /// Functions that read an element by name, such as NQ(Inspect). Arena writes NQ(Inspect.Queue); the suffix is accepted.
    internal static readonly string[] ReferenceFunctions = ["NQ", "NR", "MR", "NC", "TAVG", "TNUM", "DAVG", "STATE", "NE", "NT", "MT", "NEC", "NEA", "LEC", "NSTO"];
    /// Functions that draw random numbers. Arena's names are listed with the originals.
    internal static readonly HashSet<string> RandomFunctions = ["PICK", "EXPONENTIAL", "UNIFORM", "NORMAL", "TRIANGULAR",
        "EXPO", "UNIF", "NORM", "TRIA", "ERLA", "GAMM", "BETA", "LOGN", "WEIB", "POIS", "DISC", "CONT", "JOHN"];
    /// Every function name, so that an array or expression cannot take one: Name(1) would mean two things.
    /// Arena's functions that read a set by place.
    internal static readonly string[] SetFunctions = ["MEMBER", "NUMMEMBERS", "MEMIDX"];
    internal static readonly HashSet<string> FunctionNames = new([.. RandomFunctions, .. ReferenceFunctions, .. SetFunctions, "RESOURCEUTILIZATION", "COALESCE", "IF",
        "MIN", "MAX", "MN", "MX", "MOD", "AMOD", "ROUND", "ROUNDUP", "ABS", "SQRT", "EP", "EXP", "LN", "LOG", "AINT", "ANINT",
        "SIN", "COS", "TAN", "ASIN", "ACOS", "ATAN", "HSIN", "HCOS", "HTAN"], StringComparer.OrdinalIgnoreCase);

    /// <param name="indexed">Reads one value of an array, such as Demand(2), or null when the name is not an array.</param>
    /// <param name="sets">The members of the set a function names, given the function and the set's name.</param>
    /// <param name="streams">Draws from the random number stream with the given number, which the whole model shares.</param>
    public Formula(string source, Func<string, Expr> resolve, Func<double>? draw, Func<string,Expr?,Expr>? utilization = null,
        Func<string,string,Expr>? reference = null, Func<string,Expr[],Expr?>? indexed = null, Func<string,string,string[]>? sets = null,
        Func<int,Func<double>>? streams = null)
    {
        this.streams = streams;
        this.resolve = resolve;
        this.draw = draw;
        this.utilization = utilization;
        this.reference = reference;
        this.indexed = indexed;
        this.sets = sets;
        var words = new List<string>();
        int end = 0;
        foreach (Match m in Lex.Matches(source))
        {
            end += m.Length;
            if (string.IsNullOrWhiteSpace(m.Value)) continue;
            // A name written against a dotted comparison, such as Count.EQ.3, is a name, the comparison and the rest.
            if (char.IsLetter(m.Value[0]) || m.Value[0] == '_')
                words.AddRange(DottedInName.Split(m.Value).Where(w => w != ""));
            else words.Add(m.Value);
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
    /// The one spelling used below for each operator.
    private static string Canonical(string op) => op.ToUpperInvariant() switch
    {
        "==" or ".EQ." => "=", ".NE." => "<>", ".LT." => "<", ".GT." => ">", ".LE." => "<=", ".GE." => ">=",
        "&&" or ".AND." => "AND", "||" or ".OR." => "OR", var other => other
    };
    private static int Priority(string op) => op switch
    {
        "OR" => 1, "AND" => 2, "=" or "<>" or "!=" or "<" or ">" or "<=" or ">=" => 3,
        "+" or "-" => 4, "*" or "/" => 5, "**" => 6, _ => 0
    };
    private Expr Expression(int minimum)
    {
        var left = Atom();
        while (Priority(Canonical(Peek)) >= minimum)
        {
            string op = Canonical(tokens[index++]);
            // Powers group from the right, as in Arena: 2**3**2 is 2**9.
            var right = Expression(op == "**" ? Priority(op) : Priority(op) + 1);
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
            "*" => a.Number(c) * b.Number(c), "/" => a.Number(c) / b.Number(c), "**" => Math.Pow(a.Number(c), b.Number(c)),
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
            return new(false, c => token == "-" ? -e.Number(c) : token == "+" ? e.Number(c) : e.Number(c) == 0 ? 1d : 0d)
                { Constant = token is "-" or "+" && e.Constant is double k ? (token == "-" ? -k : k) : null };
        }
        if (token.StartsWith('"')) return new(true, _ => token[1..^1].Replace("\"\"", "\""));
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return new(false, _ => n) { Constant = n };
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
        if (sets != null && SetFunctions.Contains(token.ToUpperInvariant())) return SetFunction(token.ToUpperInvariant());
        if (reference != null && ReferenceFunctions.Contains(token.ToUpperInvariant()))
        {
            if (Peek is "" or ")" || !(Peek.StartsWith('"') || char.IsLetter(Peek[0]) || Peek[0] == '_'))
                throw new FormatException($"{token.ToUpperInvariant()} expects the name of an element, such as {token.ToUpperInvariant()}(Inspect).");
            string target = Peek.StartsWith('"') ? Peek[1..^1].Replace("\"\"", "\"") : Peek;
            index++;
            Expect(")");
            return reference(token.ToUpperInvariant(), target);
        }
        var args = new List<Expr>();
        if (Peek != ")")
            while (true) { args.Add(Expression(1)); if (Peek != ",") break; index++; }
        Expect(")");
        return indexed?.Invoke(token, [.. args]) ?? Function(token.ToUpperInvariant(), [.. args]);
    }
    /// Arena's MEMBER(Set, place), NUMMEMBERS(Set) and MEMIDX(Set, name). A member is a name, so MEMBER gives text where
    /// Arena gives a number; MEMIDX gives 0 for a name that is not in the set.
    private Expr SetFunction(string function)
    {
        if (Peek is "" or ")" || !(Peek.StartsWith('"') || char.IsLetter(Peek[0]) || Peek[0] == '_'))
            throw new FormatException($"{function} expects the name of a Set, such as "
                + function switch { "MEMBER" => "MEMBER(Cells, 2).", "NUMMEMBERS" => "NUMMEMBERS(Cells).", _ => "MEMIDX(Cells, Entity.Station)." });
        string name = Peek.StartsWith('"') ? Peek[1..^1].Replace("\"\"", "\"") : Peek;
        index++;
        string[] members = sets!(function, name);
        if (function == "NUMMEMBERS")
        {
            Expect(")");
            return new(false, _ => (double)members.Length) { Constant = members.Length };
        }
        Expect(",");
        if (function == "MEMBER")
        {
            var place = Expression(1);
            Numeric(place);
            Expect(")");
            string Member(double value)
            {
                double n = Math.Truncate(value);
                return n >= 1 && n <= members.Length ? members[(int)n - 1]
                    : throw new FormatException($"MEMBER({name}, {n.ToString(CultureInfo.InvariantCulture)}): {name} has "
                        + (members.Length switch { 0 => "no members.", 1 => "1 member.", var count => $"members 1 to {count}." }));
            }
            // A place written as a number is checked now, so the problem shows before the run.
            if (place.Constant is double constant) Member(constant);
            return new(true, c => Member(place.Number(c)));
        }
        int start = index;
        Expr member;
        try { member = Expression(1); }
        catch (FormatException) when (start + 1 < tokens.Length && tokens[start] is [var first, ..] && (char.IsLetter(first) || first == '_')
            && tokens[start + 1] == ")" && members.Contains(tokens[start], StringComparer.OrdinalIgnoreCase))
        {
            throw new FormatException($"MEMIDX({name}, {tokens[start]}): write the member's name in quotes, as \"{tokens[start]}\".");
        }
        if (!member.Text) throw new FormatException($"MEMIDX({name}, ...) expects a name, as text, such as Entity.Station or \"Lathe\".");
        Expect(")");
        return new(false, c =>
        {
            string text = member.String(c).Trim();
            return (double)(Array.FindIndex(members, m => m.Equals(text, StringComparison.OrdinalIgnoreCase)) + 1);
        });
    }
    private static void Numeric(params Expr[] values)
    {
        if (values.Any(e => e.Text)) throw new FormatException("Expected a numeric argument.");
    }
    /// Arena's short names for functions that already had a long one here.
    private static string Alias(string name) => name switch
    {
        "EXPO" => "EXPONENTIAL", "UNIF" => "UNIFORM", "NORM" => "NORMAL", "TRIA" => "TRIANGULAR",
        "MN" => "MIN", "MX" => "MAX", "EXP" => "EP", _ => name
    };
    private Expr Function(string name, Expr[] a)
    {
        string written = name;
        name = Alias(name);
        if (name == "COALESCE" && a.Length == 2 && a[0].Text == a[1].Text)
            return new(a[0].Text, c => a[0].Read(c) ?? a[1].Read(c));
        if (draw == null && RandomFunctions.Contains(name))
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
        // Arena's optional last argument of a distribution: the number of a random number stream that the whole model
        // shares. Without it, a formula draws from its element's own stream.
        Func<double>? source = draw;
        if (Parameters(name, a.Length) is int parameters && a.Length == parameters + 1)
        {
            source = Stream(written, a[^1]);
            a = a[..^1];
        }
        bool valid = name switch { "MIN" or "MAX" => a.Length >= 1, "ROUND" or "ROUNDUP" => a.Length is 1 or 2,
            "EXPONENTIAL" or "POIS" => a.Length == 1, "MOD" or "UNIFORM" or "NORMAL" or "AMOD" => a.Length == 2,
            "ERLA" or "GAMM" or "BETA" or "LOGN" or "WEIB" => a.Length == 2,
            "TRIANGULAR" => a.Length == 3, "JOHN" => a.Length == 4,
            "DISC" or "CONT" => a.Length >= 2 && a.Length % 2 == 0,
            "ABS" or "SQRT" or "EP" or "LN" or "LOG" or "AINT" or "ANINT" or "SIN" or "COS" or "TAN"
                or "ASIN" or "ACOS" or "ATAN" or "HSIN" or "HCOS" or "HTAN" => a.Length == 1,
            _ => false };
        if (!valid) throw new FormatException($"Unknown function or invalid arguments: {name}.");
        // Arguments written as numbers are checked now, so the problem shows before the run.
        if (a.All(e => e.Constant != null)) CheckArguments(name, [.. a.Select(e => e.Constant!.Value)]);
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
                case "EXPONENTIAL" when x > 0: return -x * Math.Log(1 - source!());
                case "UNIFORM" when y >= x: return x + (y-x)*source!();
                case "NORMAL" when y >= 0: return x + y * Math.Sqrt(-2*Math.Log(1-source!())) * Math.Cos(2*Math.PI*source());
                case "TRIANGULAR" when x <= y && y <= v[2]:
                    double u = source!(), width = v[2]-x;
                    return u*width < y-x ? x+Math.Sqrt(u*width*(y-x)) : v[2]-Math.Sqrt((1-u)*width*(v[2]-y));
                case "ABS": return Math.Abs(x);
                case "SQRT" when x >= 0: return Math.Sqrt(x);
                case "EP": return Math.Exp(x);
                case "LN" when x > 0: return Math.Log(x);
                case "LOG" when x > 0: return Math.Log10(x);
                case "AINT": return Math.Truncate(x);
                case "ANINT": return Math.Round(x, MidpointRounding.AwayFromZero);
                case "AMOD" when y != 0: return x - Math.Truncate(x / y) * y;
                case "SIN": return Math.Sin(x);
                case "COS": return Math.Cos(x);
                case "TAN": return Math.Tan(x);
                case "ASIN" when Math.Abs(x) <= 1: return Math.Asin(x);
                case "ACOS" when Math.Abs(x) <= 1: return Math.Acos(x);
                case "ATAN": return Math.Atan(x);
                case "HSIN": return Math.Sinh(x);
                case "HCOS": return Math.Cosh(x);
                case "HTAN": return Math.Tanh(x);
                default:
                    if (!RandomFunctions.Contains(name)) break;
                    CheckArguments(name, v);
                    return Distributions.Draw(name, v, source!);
            }
            throw new FormatException($"Invalid arguments for {name}.");
        });
    }

    /// The number of parameters a distribution takes, without its stream; null for a function that takes no stream.
    private static int? Parameters(string name, int count) => name switch
    {
        "EXPONENTIAL" or "POIS" => 1,
        "UNIFORM" or "NORMAL" or "ERLA" or "GAMM" or "BETA" or "LOGN" or "WEIB" => 2,
        "TRIANGULAR" => 3,
        "JOHN" => 4,
        // Pairs of a cumulative probability and a value, so an odd count ends with a stream.
        "DISC" or "CONT" when count >= 3 && count % 2 == 1 => count - 1,
        _ => null
    };

    private Func<double> Stream(string name, Expr stream)
    {
        if (stream.Constant is not double n || n != Math.Truncate(n) || n < 1 || n > 1_000_000)
            throw new FormatException($"{name}: the random number stream, its last argument, must be a whole number from 1 to 1,000,000, written as a number.");
        return streams?.Invoke((int)n) ?? throw new FormatException($"{name}: a random number stream cannot be chosen here.");
    }

    /// The rules Arena states for each distribution's parameters.
    private static void CheckArguments(string name, double[] v)
    {
        string? problem = name switch
        {
            "ERLA" when v[0] <= 0 || v[1] < 1 || v[1] != Math.Truncate(v[1]) || v[1] > 1_000_000 =>
                "ERLA(ExpoMean, k) needs a positive mean and a whole number of phases k from 1 to 1,000,000.",
            "GAMM" when v[0] <= 0 || v[1] <= 0 => "GAMM(Beta, Alpha) needs a positive scale Beta and shape Alpha.",
            "BETA" when v[0] <= 0 || v[1] <= 0 => "BETA(Beta, Alpha) needs positive shape parameters.",
            "LOGN" when v[0] <= 0 || v[1] < 0 => "LOGN(LogMean, LogStd) needs a positive mean and a standard deviation of 0 or more.",
            "WEIB" when v[0] <= 0 || v[1] <= 0 => "WEIB(Beta, Alpha) needs a positive scale Beta and shape Alpha.",
            "POIS" when v[0] < 0 || v[0] > 1e9 => "POIS(Mean) needs a mean from 0 to 1,000,000,000.",
            "JOHN" when v[1] <= 0 || v[2] == 0 => "JOHN(Gamma, Delta, Lambda, Xi) needs a positive Delta and a nonzero Lambda.",
            "DISC" or "CONT" => CumulativeProblem(name, v),
            _ => null
        };
        if (problem != null) throw new FormatException(problem);
    }

    private static string? CumulativeProblem(string name, double[] v)
    {
        double previous = 0;
        for (int i = 0; i < v.Length; i += 2)
        {
            if (v[i] < previous || v[i] > 1 + 1e-9) return $"{name} needs cumulative probabilities that rise from 0 to 1, each followed by its value.";
            previous = v[i];
        }
        return Math.Abs(previous - 1) > 1e-9 ? $"{name}: the last cumulative probability must be 1." : null;
    }
}

/// Samples for Arena's distributions, with Arena's parameter order. Every function takes its uniform numbers from
/// the element's own stream, so changing one element leaves the random numbers of the others unchanged.
internal static class Distributions
{
    internal static double Draw(string name, double[] v, Func<double> draw)
    {
        double x = v[0], y = v.ElementAtOrDefault(1);
        switch (name)
        {
            case "ERLA":
                // The sum of k exponential phases, each with mean ExpoMean.
                double logs = 0;
                for (int i = 0; i < (int)y; i++) logs += Math.Log(1 - draw());
                return -x * logs;
            case "GAMM": return x * Gamma(y, draw);
            case "BETA":
                // Density x^(Beta-1) (1-x)^(Alpha-1) on 0 to 1, as Arena defines it.
                double g1 = Gamma(x, draw), g2 = Gamma(y, draw);
                return g1 / (g1 + g2);
            case "LOGN":
                // Arena's parameters are the mean and standard deviation of the lognormal value itself.
                double s2 = Math.Log(1 + y * y / (x * x));
                return Math.Exp(Math.Log(x) - s2 / 2 + Math.Sqrt(s2) * StandardNormal(draw));
            case "WEIB": return x * Math.Pow(-Math.Log(1 - draw()), 1 / y);
            case "POIS": return Poisson(x, draw);
            case "DISC":
            {
                double u = draw();
                for (int i = 0; i < v.Length; i += 2) if (u < v[i]) return v[i + 1];
                return v[^1];
            }
            case "CONT":
            {
                // Linear between the listed points. A first probability above 0 is the chance of exactly the first value.
                double u = draw();
                if (u < v[0]) return v[1];
                for (int i = 2; i < v.Length; i += 2)
                    if (u < v[i]) return v[i - 1] + (u - v[i - 2]) / (v[i] - v[i - 2]) * (v[i + 1] - v[i - 1]);
                return v[^1];
            }
            case "JOHN":
            {
                // Inverts z = Gamma + Delta*f((x - Xi)/|Lambda|). Lambda > 0 gives the bounded form (SB) on Xi to Xi + Lambda;
                // Lambda < 0 asks for the unbounded form (SU), whose scale is |Lambda|.
                double w = (StandardNormal(draw) - x) / y, lambda = v[2], xi = v[3];
                return lambda > 0 ? xi + lambda / (1 + Math.Exp(-w)) : xi - lambda * Math.Sinh(w);
            }
        }
        throw new FormatException($"Invalid arguments for {name}.");
    }

    internal static double StandardNormal(Func<double> draw) => Math.Sqrt(-2 * Math.Log(1 - draw())) * Math.Cos(2 * Math.PI * draw());

    /// Marsaglia and Tsang's method, scale 1.
    internal static double Gamma(double shape, Func<double> draw)
    {
        if (shape < 1) return Gamma(shape + 1, draw) * Math.Pow(1 - draw(), 1 / shape);
        double d = shape - 1.0 / 3, c = 1 / Math.Sqrt(9 * d);
        while (true)
        {
            double x, v;
            do { x = StandardNormal(draw); v = 1 + c * x; } while (v <= 0);
            v = v * v * v;
            double u = 1 - draw();
            if (u < 1 - 0.0331 * x * x * x * x || Math.Log(u) < 0.5 * x * x + d * (1 - v + Math.Log(v))) return d * v;
        }
    }

    /// Multiplication for small means; Hormann's transformed rejection (PTRS) for large ones.
    internal static double Poisson(double mean, Func<double> draw)
    {
        if (mean == 0) return 0;
        if (mean < 30)
        {
            double limit = Math.Exp(-mean), product = 1;
            int k = -1;
            do { k++; product *= draw(); } while (product > limit);
            return k;
        }
        double root = Math.Sqrt(mean), log = Math.Log(mean);
        double b = 0.931 + 2.53 * root, a = -0.059 + 0.02483 * b, inverseAlpha = 1.1239 + 1.1328 / (b - 3.4), vr = 0.9277 - 3.6224 / (b - 2);
        while (true)
        {
            double u = draw() - 0.5, v = draw(), us = 0.5 - Math.Abs(u);
            double k = Math.Floor((2 * a / us + b) * u + mean + 0.43);
            if (us >= 0.07 && v <= vr) return k;
            if (k < 0 || us < 0.013 && v > us) continue;
            if (Math.Log(v) + Math.Log(inverseAlpha) - Math.Log(a / (us * us) + b) <= -mean + k * log - LogFactorial(k)) return k;
        }
    }

    private static double LogFactorial(double k)
    {
        if (k < 10)
        {
            double f = 1;
            for (int i = 2; i <= (int)k; i++) f *= i;
            return Math.Log(f);
        }
        // Stirling's series for ln Gamma(k + 1); the error is below 1e-12 from k = 10.
        double z = k + 1;
        return (z - 0.5) * Math.Log(z) - z + 0.5 * Math.Log(2 * Math.PI) + 1 / (12 * z) - 1 / (360 * z * z * z) + 1 / (1260 * Math.Pow(z, 5));
    }
}
