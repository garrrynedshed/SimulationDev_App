using System.Collections.Immutable;
using System.Globalization;
using LineSimulator.Engine;
using LineSimulator.Model;
using ModelElement = LineSimulator.Model.Element;

namespace LineSimulator.Tests;

/// Arena's expression language: operators, math functions, distributions with Arena's parameters, and system values.
internal static class ArenaExpressionTests
{
    internal static void Run()
    {
        Check.Title("Arena expressions");
        Operators();
        Distributions();
        Parameters();
        Streams();
        SystemValues();
        QueueAndResourceValues();
        Check.Title("Arena's arrays and Expression data module");
        Arrays();
        Expressions();
        ArrayProblems();
    }

    private static ModelDoc Declared(string declarations) =>
        new ModelDoc() with { Settings = new ModelDoc().Settings.SetItem("declarations", Value.Choice(declarations)) };
    private static ModelFormulas Formulas(ModelDoc doc, int replication = 0) => new(doc, new Simulation(doc.Seed, replication), new Structure(doc));
    private static double Evaluate(ModelFormulas formulas, string formula) => Convert.ToDouble(formulas.Reader(formula)(new Part()));
    /// A formula field on a stand-alone element, so that random functions get their own stream.
    private static Func<Part, double> Random(ModelFormulas formulas, string formula, string key = "decide 1") =>
        formulas.Numeric(new ModelElement("e1", ElementTypes.Decide, "Draw", 0, 0)
            { Values = ImmutableDictionary<string, Value>.Empty.Add("condition", Value.Choice(formula)) }, key, "condition");

    private static void Operators()
    {
        var formulas = Formulas(Declared("variable Count number = 3"));
        (string Formula, double Expected)[] cases = [
            ("2**3**2", 512), ("-2**2", -4), ("2*3**2", 18), ("(2+4)/3*2-3", 1),
            ("(1==1)+(2 .LT. 3)+(1 && 0)+(0 || 1)", 3), ("Count.EQ.3", 1), ("Count .NE. 3", 0),
            ("Count.GE.3.AND.Count.LT.4", 1), ("1 .OR. 0", 1), ("2 .GT. 3 .OR. 2 .LE. 2", 1), ("3 <> 4", 1),
            ("ABS(-2)", 2), ("SQRT(16)", 4), ("EP(0)", 1), ("EXP(0)", 1), ("LN(EP(2))", 2), ("LOG(1000)", 3),
            ("AINT(-2.7)", -2), ("ANINT(2.5)", 3), ("ANINT(-2.5)", -3), ("AMOD(-7,3)", -1), ("MOD(-7,3)", 2),
            ("MN(4,2,9)", 2), ("MX(1,5)", 5), ("SIN(0)+COS(0)+TAN(0)", 1), ("ATAN(1)*4", Math.PI), ("ASIN(1)*2", Math.PI),
            ("ACOS(1)", 0), ("HCOS(0)+HSIN(0)+HTAN(0)", 1), ("1.5E2", 150), ("NOT (1>2) AND 2<=2 OR 0", 1)];
        foreach (var (formula, expected) in cases)
        {
            double actual = Evaluate(formulas, formula);
            Check.That($"{formula} = {expected:0.######}", Math.Abs(actual - expected) < 1e-12, $"got {actual:R}");
        }
        Check.That("Dotted comparisons in a plain-looking name are read as a formula", Evaluate(formulas, "Count.EQ.3") == 1);
        Check.That("Random functions are refused where results must be repeatable",
            Check.Throws<FormatException>(() => formulas.Reader("EXPO(1)")) != null);
    }

    private static void Distributions()
    {
        const int draws = 40_000;
        var formulas = Formulas(new ModelDoc());
        // Means and variances as Arena documents them for each parameter order.
        (string Formula, double Mean, double Variance)[] cases = [
            ("EXPO(5)", 5, 25), ("ERLA(2,3)", 6, 12), ("GAMM(2,3)", 6, 12), ("GAMM(2,0.5)", 1, 2),
            ("BETA(2,3)", 0.4, 0.04), ("LOGN(5,2)", 5, 4), ("WEIB(2,3)", 2 * 0.8929795115692492, 4 * (0.9027452929509336 - 0.8929795115692492 * 0.8929795115692492)),
            ("POIS(3.5)", 3.5, 3.5), ("POIS(50)", 50, 50), ("DISC(0.3,1,0.8,2,1.0,5)", 2.3, 0.3 + 0.5 * 4 + 0.2 * 25 - 2.3 * 2.3),
            ("CONT(0,1,0.5,2,1.0,4)", 2.25, (1 + 2 + 4) / 6.0 + (4 + 8 + 16) / 6.0 - 2.25 * 2.25),
            ("TRIA(1,2,6)", 3, (1 + 4 + 36 - 2 - 6 - 12) / 18.0), ("UNIF(2,4)", 3, 4 / 12.0), ("NORM(10,2)", 10, 4),
            ("JOHN(0,1,1,0)", 0.5, double.NaN), ("JOHN(0,1,-1,0)", 0, double.NaN)];
        foreach (var (formula, mean, variance) in cases)
        {
            var draw = Random(formulas, formula);
            var part = new Part();
            double sum = 0, squares = 0;
            for (int i = 0; i < draws; i++) { double x = draw(part); sum += x; squares += x * x; }
            double m = sum / draws, v = squares / draws - m * m;
            // Five standard errors: wide enough not to fail by chance, narrow enough to catch a wrong parameter order.
            double spread = double.IsNaN(variance) ? v : variance, tolerance = 5 * Math.Sqrt(spread / draws);
            Check.That($"{formula} has mean {mean:0.####}", Math.Abs(m - mean) <= tolerance, $"sample mean {m:0.####} +/-{tolerance:0.####}");
            if (!double.IsNaN(variance))
                Check.That($"{formula} has variance {variance:0.####}", Math.Abs(v - variance) <= 0.08 * variance, $"sample variance {v:0.####}");
        }
        var discrete = Random(formulas, "DISC(0.3,1,0.8,2,1.0,5)");
        Check.That("DISC returns only its listed values", Enumerable.Range(0, 2000).Select(_ => discrete(new Part())).All(x => x is 1 or 2 or 5));
        var whole = Random(formulas, "POIS(50)");
        Check.That("POIS returns whole numbers", Enumerable.Range(0, 2000).Select(_ => whole(new Part())).All(x => x >= 0 && x == Math.Floor(x)));
        var first = Random(Formulas(new ModelDoc()), "GAMM(2,3)");
        var again = Random(Formulas(new ModelDoc()), "GAMM(2,3)");
        Check.That("The same stream gives the same draws", Enumerable.Range(0, 100).All(_ => first(new Part()) == again(new Part())));
        var otherRepeat = Random(Formulas(new ModelDoc(), 1), "GAMM(2,3)");
        Check.That("Another repeat gives other draws", Enumerable.Range(0, 10).Any(_ => first(new Part()) != otherRepeat(new Part())));
    }

    private static void Parameters()
    {
        var formulas = Formulas(new ModelDoc());
        (string Formula, string Says)[] wrong = [
            ("ERLA(2,1.5)", "whole number"), ("ERLA(-1,2)", "positive mean"), ("GAMM(0,1)", "positive scale"), ("BETA(1,-1)", "positive shape"),
            ("LOGN(-1,1)", "positive mean"), ("WEIB(1,0)", "positive scale"), ("POIS(-1)", "mean from 0"), ("JOHN(0,0,1,0)", "positive Delta"),
            ("DISC(0.5,1,0.4,2)", "rise from 0 to 1"), ("DISC(0.5,1,0.9,2)", "must be 1"), ("CONT(0,1,1.2,2)", "rise from 0 to 1"),
            ("GAMM(1)", "invalid arguments"), ("JOHN(1,2,3)", "invalid arguments")];
        foreach (var (formula, says) in wrong)
        {
            var problem = Check.Throws<FormatException>(() => Random(formulas, formula));
            Check.That($"{formula} is refused before the run", problem?.Message.Contains(says, StringComparison.OrdinalIgnoreCase) == true, problem?.Message ?? "accepted");
        }
        var late = Random(Formulas(Declared("variable K number = 1.5")), "ERLA(2,K)");
        var stopped = Check.Throws<FormatException>(() => late(new Part()));
        Check.That("A parameter known only during the run is checked when drawn", stopped?.Message.Contains("whole number") == true, stopped?.Message ?? "accepted");
        foreach (string arrivals in new[] { "EXPO(30)", "UNIF(10,50)", "TRIA(10,20,30)" })
        {
            var b = new ModelTests.Builder();
            string create = b.Add("create", "In", ("arrivals", "distribution", ""));
            b.Editor.SetValue(create, "interval", new(null, arrivals, "s"));
            b.Line(create, b.Station("Press", 20), b.Add("dispose", "Done", ("countAs", "output", "")));
            Check.That($"Specified arrivals accept Arena's {arrivals}", Checker.Check(b.Doc(1, 0, 1)).Count == 0);
        }
    }

    private static void Streams()
    {
        // Arena's stream argument: formulas that name stream 3 take turns on one stream for the whole model, wherever they
        // are. Without it, each element draws from its own stream.
        var formulas = Formulas(new ModelDoc());
        var first = Random(formulas, "UNIF(0, 1, 3)", "decide 1");
        var second = Random(formulas, "UNIF(0, 1, 3)", "decide 2");
        double[] turns = [first(new Part()), second(new Part()), first(new Part())];
        var alone = Random(Formulas(new ModelDoc()), "UNIF(0, 1, 3)", "decide 9");
        double[] stream = [alone(new Part()), alone(new Part()), alone(new Part())];
        Check.That("Formulas that name the same stream take turns on it, wherever they are", turns.SequenceEqual(stream),
            $"{string.Join(", ", turns)} against {string.Join(", ", stream)}");
        double own = Random(Formulas(new ModelDoc()), "UNIF(0, 1)", "decide 1")(new Part());
        double other = Random(Formulas(new ModelDoc()), "UNIF(0, 1, 4)", "decide 1")(new Part());
        Check.That("Without a stream an element draws from its own, and another stream gives other numbers", own != stream[0] && other != stream[0] && own != other);
        double expo = Random(Formulas(new ModelDoc()), "EXPO(10, 3)")(new Part());
        Check.That("EXPO(10, 3) is -10 ln(1 - u), for the first number u of stream 3", Math.Abs(expo + 10 * Math.Log(1 - stream[0])) < 1e-9,
            $"{expo} with u = {stream[0]}");
        Check.That("Another repeat gives other numbers on the same stream", Random(Formulas(new ModelDoc(), 1), "UNIF(0, 1, 3)")(new Part()) != stream[0]);

        foreach (string formula in new[] { "EXPO(5, 2)", "ERLA(2, 3, 2)", "GAMM(2, 3, 2)", "BETA(2, 3, 2)", "LOGN(5, 2, 2)", "WEIB(2, 3, 2)", "POIS(3.5, 2)",
                     "DISC(0.3, 1, 0.8, 2, 1.0, 5, 2)", "CONT(0, 1, 0.5, 2, 1.0, 4, 2)", "TRIA(1, 2, 6, 2)", "UNIF(2, 4, 2)", "NORM(10, 2, 2)", "JOHN(0, 1, 1, 0, 2)" })
        {
            double[] Draws(string text, string key)
            {
                var draw = Random(Formulas(new ModelDoc()), text, key);
                return [.. Enumerable.Range(0, 20).Select(_ => draw(new Part()))];
            }
            string without = formula[..formula.LastIndexOf(',')] + ")";
            Check.That($"{formula} draws from stream 2, the same on any element, and not as {without}",
                Draws(formula, "decide 1").SequenceEqual(Draws(formula, "decide 5")) && !Draws(formula, "decide 1").SequenceEqual(Draws(without, "decide 1")));
        }

        var declared = Formulas(Declared("variable Which number = 2"));
        (string Formula, string Says)[] wrong = [
            ("EXPO(5, 0)", "must be a whole number from 1 to 1,000,000"), ("EXPO(5, 2.5)", "must be a whole number"),
            ("UNIF(0, 1, Which)", "written as a number"), ("TRIA(1, 2, 6, 3, 4)", "invalid arguments")];
        foreach (var (formula, says) in wrong)
        {
            var problem = Check.Throws<FormatException>(() => Random(declared, formula));
            Check.That($"{formula} is refused before the run", problem?.Message.Contains(says) == true, problem?.Message ?? "accepted");
        }
        Check.That("A stream does not make a random function repeatable where results must be", Check.Throws<FormatException>(() => declared.Reader("EXPO(1, 2)")) != null);

        // Arrivals: a formula can name a stream; a specified distribution says how to give one.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", CreateArrivals.Formula, ""));
        b.Editor.SetValue(create, "interval", new Value(null, "EXPO(30, 5)", "s"));
        b.Line(create, b.Station("Press", 20), b.Add("dispose", "Done", ("countAs", "output", "")));
        Check.That("Arrivals by formula take Arena's EXPO(30, 5)", Checker.Check(b.Doc(1, 0, 1)).Count == 0);
        b.Editor.SetValue(create, "arrivals", Value.Choice("distribution"));
        string fault = string.Join("; ", Checker.Check(b.Doc(1, 0, 1)).SelectMany(p => p.Faults.Select(f => f.Fix)));
        Check.That("A specified distribution with a stream says to use a formula", fault.Contains("choose \"Formula (seconds)\""), fault);
    }

    private static void SystemValues()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min"));
        string assign = b.Add("assign", "Label");
        b.Editor.SetValue(assign, "lines", Value.Choice("Entity.Type = IF(MOD(Entity.SerialNumber,2)=0,\"Even\",\"Odd\")\nLast = TNOW"));
        string decide = b.Add("decide", "Even?", ("decideMode", "formula", ""));
        b.Editor.SetValue(decide, "condition", Value.Choice("Entity.Type == \"Even\""));
        string machine = b.Station("Press", 20);
        string done = b.Add("dispose", "Done", ("countAs", "output", ""));
        string other = b.Add("dispose", "Odd out", ("countAs", "neither", ""));
        b.Line(create, assign, decide, machine, done);
        b.Editor.Connect(decide, 1, other);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Last number = 0"));
        var doc = b.Doc(10, 0, 2);
        Check.Same("Model with Arena values is ready", 0, Checker.Check(doc).Count);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 1);
        var data = new ModelFormulas(doc, sim, structure);
        string[] names = ["TNOW", "NREP", "MREP", "TFIN", "Entity.Type", "Entity.SerialNumber", "Entity.CreateTime", "Entity.WaitTime"];
        var readers = names.Select(data.Reader).ToArray();
        int seen = 0, wrong = 0;
        sim[structure.KeyOf(assign)].InsertAfter(new Assign(sim, "Read", p =>
        {
            seen++;
            object?[] v = [.. readers.Select(r => r(p))];
            bool right = (double)v[0]! == sim.Seconds && (double)v[1]! == 2 && (double)v[2]! == 2 && (double)v[3]! == 36000
                && (string)v[4]! == (p.Id % 2 == 0 ? "Even" : "Odd") && (double)v[5]! == p.Id && (double)v[6]! == p.CreatedAt / 1e6
                && (double)v[7]! == p.Waiting / 1e6;
            if (!right) wrong++;
        }));
        sim.Run(0, 36000);
        Check.That("TNOW, NREP, MREP, TFIN and Entity values are read during the run", seen > 100 && wrong == 0, $"{wrong} of {seen} parts read wrong values");
        Check.That("An Assign of Entity.Type steers a Decide", sim[structure.KeyOf(other)] is Dispose odd && sim[structure.KeyOf(done)] is Dispose even
            && Math.Abs(odd.Entered - even.Entered) <= 1 && odd.Entered > 100, $"{(sim[structure.KeyOf(other)] as Dispose)?.Entered} odd");
        Check.That("TNOW is assigned like any formula", (double)sim.Variables["LAST"] > 35000);
        b.Editor.SetValue(assign, "lines", Value.Choice("Entity.Type = 3"));
        Check.That("Entity.Type takes text only", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Fix.Contains("Entity.Type takes text"))));
    }

    private static void QueueAndResourceValues()
    {
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 30, "s"));
        string pool = b.Add("resource", "Crew", ("count", 2, "units"));
        string check = b.Add("assign", "Look");
        b.Editor.SetValue(check, "lines", Value.Choice("Seen = NQ(Inspect.Queue) + 1000*NR(Crew) + 1000000*MR(Crew)"));
        string inspect = b.Add("process", "Inspect", ("resource", pool, ""), ("work", 55, "s"), ("workVaries", "random", ""));
        string done = b.Add("dispose", "Done", ("countAs", "output", ""));
        b.Line(create, check, inspect, done);
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Seen number = 0"));
        var doc = b.Doc(5, 0, 1);
        Check.Same("Model using NQ, NR and MR is ready", 0, Checker.Check(doc).Count);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        var process = (Process)sim[structure.KeyOf(inspect)];
        var crew = sim.Resources.Single();
        int seen = 0, wrong = 0, queued = 0;
        // Reads the engine directly just after the Assign has committed, before the part enters the Process.
        sim[structure.KeyOf(check)].InsertAfter(new Assign(sim, "Compare", _ =>
        {
            seen++;
            double expected = process.Queued + 1000.0 * crew.Busy + 1_000_000.0 * crew.StaffedCapacity;
            if ((double)sim.Variables["SEEN"] != expected) wrong++;
            if (process.Queued > 0) queued++;
        }));
        sim.Run(0, 5 * 3600);
        Check.That("NQ, NR and MR match the queue and the resource", seen > 100 && wrong == 0 && queued > 0, $"{wrong} of {seen} differ; {queued} saw a queue");
        b.Editor.SetValue(check, "lines", Value.Choice("Seen = NQ(Done)"));
        Check.That("NQ of an element without a queue is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Fix.Contains("has no queue"))));
        b.Editor.SetValue(check, "lines", Value.Choice("Seen = NR(Inspect)"));
        Check.That("NR of something that is not a Resource is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Fix.Contains("is not a Resource"))));
        b.Editor.SetValue(check, "lines", Value.Choice("Seen = NQ(Nowhere)"));
        Check.That("NQ of an unknown name is refused", Checker.Check(b.Editor.Doc).Any(p => p.Faults.Any(f => f.Fix.Contains("no element named"))));
    }

    private static void Arrays()
    {
        var formulas = Formulas(Declared("variable Demand(3) number = 10, 20, 30\nvariable Rates(2, 3) number = 1, 2, 3; 4, 5, 6\n"
            + "variable Zero(4) number = 7\nvariable Colors(2) text = \"Red, dark\", \"Blue\"\nvariable LOG number = 2"));
        (string Formula, double Expected)[] cases = [("Demand(1)", 10), ("Demand(3)", 30), ("Demand(2.9)", 20), ("Rates(2, 1)", 4), ("Rates(1,3)", 3),
            ("Rates(2, Demand(1) / 5 + 1)", 6), ("Zero(4)", 7), ("Colors(1) == \"Red, dark\"", 1), ("LOG(100) + LOG", 4)];
        foreach (var (formula, expected) in cases)
            Check.That($"{formula} = {expected}", Evaluate(formulas, formula) == expected, $"got {Evaluate(formulas, formula)}");
        formulas.Assignments(["Colors(2) = \"Green\"", "Rates(IF(Demand(1) == 10, 2, 1), 2) = -5"], line => $"line {line}", "assign 1")!(new Part());
        formulas.Setter("Demand(2)", CultureInfo.InvariantCulture)(new Part(), "42");
        Check.That("Assign sets one value of an array, at an index that holds a comparison, and ReadWrite reads into one",
            Evaluate(formulas, "Colors(2) == \"Green\"") == 1 && Evaluate(formulas, "Rates(2, 2)") == -5 && Evaluate(formulas, "Rates(1, 2)") == 2
            && Evaluate(formulas, "Demand(2)") == 42 && Evaluate(formulas, "Demand(1) + Demand(3)") == 40);
        var names = ModelFormulas.Names(Declared("variable Demand(3) number = 0\nattribute Grid(2, 2) number\nexpression Work = 5")).ToList();
        Check.That("Arrays and expressions are offered by name, with an index", names.Contains("Demand(1)") && names.Contains("Grid(1, 1)") && names.Contains("Work"),
            string.Join(", ", names.Take(4)));

        // Each part counts itself in the row of its step, and keeps the time in an attribute array.
        var b = new ModelTests.Builder();
        string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min"));
        string assign = b.Add("assign", "Count");
        b.Editor.SetValue(assign, "lines", Value.Choice("Step = MOD(Entity.SerialNumber, 3) + 1\nDemand(Step) = Demand(Step) + 1\nSeen(Step) = TNOW\n"
            + "Hits(IF(Step == 1, 1, 2)) = Hits(IF(Step == 1, 1, 2)) + 1"));
        b.Line(create, assign, b.Station("Press", 20), b.Add("dispose", "Done", ("countAs", "output", "")));
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Step number\nattribute Seen(3) number\nvariable Demand(3) number = 0\n"
            + "variable Hits(2) number = 100, 0"));
        var doc = b.Doc(10, 0, 1);
        Check.Same("A model with arrays is ready", 0, Checker.Check(doc).Count);
        var structure = new Structure(doc);
        var sim = Experiment.Build(doc, 0);
        var data = new ModelFormulas(doc, sim, structure);
        var demand = Enumerable.Range(1, 3).Select(k => data.Reader($"Demand({k})")).ToArray();
        var seen = data.Reader("Seen(Step)");
        var counts = new double[3];
        int parts = 0, wrong = 0;
        sim[structure.KeyOf(assign)].InsertAfter(new Assign(sim, "Read", p =>
        {
            parts++;
            counts[p.SerialNumber % 3]++;
            if (Enumerable.Range(0, 3).Any(k => (double)demand[k](p)! != counts[k]) || (double)seen(p)! != sim.Seconds) wrong++;
        }));
        sim.Run(0, 36000);
        var none = new Part();
        Check.That("Parts count themselves into a variable array, by a row from an attribute, and keep times in an attribute array",
            parts > 500 && wrong == 0 && (double)data.Reader("Hits(1)")(none)! == 100 + counts[1] && (double)data.Reader("Hits(2)")(none)! == counts[0] + counts[2],
            $"{wrong} of {parts} wrong");
        b.Editor.SetValue(assign, "lines", Value.Choice("Step = Entity.SerialNumber\nDemand(Step) = 1"));
        var late = Check.Throws<FormatException>(() => Experiment.Build(b.Editor.Doc, 0).Run(0, 36000));
        Check.That("An index outside the array stops the run, naming the line", late?.Message.Contains("Count, line 2") == true
            && late.Message.Contains("Demand: row 4 is not from 1 to 3") == true, late?.Message ?? "ran");
    }

    private static void Expressions()
    {
        var formulas = Formulas(Declared("variable Demand(3) number = 10, 20, 30\nexpression Twice = Demand(2) * 2\n"
            + "expression Grid(2, 2) = 1, Demand(3); Twice, MAX(4, 3)\nexpression Label = \"Hello\"\nexpression Names(2) = Label, \"World\""));
        (string Formula, double Expected)[] cases = [("Twice", 40), ("Grid(1, 2)", 30), ("Grid(2, 1)", 40), ("Grid(2, 2) + Twice", 44),
            ("Label == \"Hello\"", 1), ("Names(1) == Label", 1)];
        foreach (var (formula, expected) in cases)
            Check.That($"{formula} = {expected}", Evaluate(formulas, formula) == expected, $"got {Evaluate(formulas, formula)}");
        formulas.Assignments(["Demand(2) = 5"], line => $"line {line}", "assign 1")!(new Part());
        Check.That("An expression is worked out each time it is used", Evaluate(formulas, "Twice") == 10 && Evaluate(formulas, "Grid(2, 1)") == 10);

        // A machine's random time, written in place and as an expression, gives the same run: an expression draws from
        // the stream of the element that uses it.
        string Run(string declarations, string cycle)
        {
            var b = new ModelTests.Builder();
            string create = b.Add("create", "In", ("arrivals", "random", ""), ("interval", 1, "min"));
            string press = b.Station("Press", 20);
            b.Line(create, press, b.Add("dispose", "Done", ("countAs", "output", "")));
            b.Editor.SetValue(press, "cycleVaries", Value.Choice("formula"));
            b.Editor.SetValue(press, "cycle", new(null, cycle, "s"));
            b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice(declarations));
            var doc = b.Doc(10, 0, 1);
            if (Checker.Check(doc) is [var problem, ..]) return problem.Faults[0].Fix;
            var sim = Experiment.Build(doc, 0);
            sim.Run(0, 36000);
            return sim.Fingerprint();
        }
        string inPlace = Run("", "EXPO(45)");
        Check.That("A random expression gives the same run as its formula written in place, alone or in an array",
            Run("expression Work = EXPO(45)", "Work") == inPlace && Run("expression Work(2) = EXPO(45), 5", "Work(1)") == inPlace
            && Run("expression Work = EXPO(45)\nexpression Slow = Work", "Slow") == inPlace && inPlace != Run("", "EXPO(46)"), inPlace);
        string loop = Run("expression A = B + 1\nexpression B = 2 * A", "A");
        Check.That("An expression that uses itself, through another, is refused before the run", loop.Contains("A uses itself"), loop);
        string unused = Run("expression Spare = TRIA(1, 2)", "5");
        Check.That("A mistake in an expression shows before the run, even when nothing uses it", unused.Contains("Expression Spare")
            && unused.Contains("TRIANGULAR"), unused);
    }

    private static void ArrayProblems()
    {
        (string Declarations, string Says)[] declarations = [
            ("variable Demand(3) number = 1, 2", "Give Demand one value for every row, or 3 values"),
            ("variable Rates(2, 2) number = 1, 2, 3, 4", "2 rows of 2 values"),
            ("variable Rates(2, 2) number = 1, 2; 3", "2 rows of 2 values"),
            ("variable Demand(3) number = 1, , 3", "One of the values of Demand is empty"),
            ("variable Colors(2) text = Red, \"Blue\"", "Red is not text in quotes"),
            ("attribute Seen(3) number = 0", "Attributes start unset"),
            ("variable MIN(2) number = 0", "MIN is the name of a function"),
            ("expression TRIA = 5", "TRIA is the name of a function"),
            ("variable Big(1000, 1000) number = 0", "at most 100,000 values"),
            ("variable None(0) number = 0", "at least one row"),
            ("variable Demand(3) number", "Give the variable a starting value"),
            ("expression Work =", "Enter the formula after ="),
            ("expression Work(2) = 1", "Give Work 2 values, one for each row"),
            ("variable Count number = 0\nexpression Count = 1", "Duplicate or reserved name 'Count'")];
        foreach (var (declared, says) in declarations)
        {
            var problem = Check.Throws<FormatException>(() => Formulas(Declared(declared)));
            Check.That($"{declared.Replace('\n', ';')} is refused", problem?.Message.Contains(says) == true, problem?.Message ?? "accepted");
        }
        var formulas = Formulas(Declared("variable Demand(3) number = 0\nvariable Count number = 0\nattribute Seen(2, 2) number\n"
            + "expression Twice = 2\nexpression Mixed(2) = 1, \"a\""));
        (string Formula, string Says)[] formulasThatFail = [
            ("Demand", "Demand is an array. Give its row, such as Demand(1)"),
            ("Seen(1)", "Seen has two indexes, its row and column"),
            ("Demand(4)", "Demand: row 4 is not from 1 to 3"),
            ("Demand(0.5)", "Demand: row 0 is not from 1 to 3"),
            ("Demand(\"1\")", "The row of Demand must be numbers"),
            ("Count(1)", "Count has one value. Write it without brackets"),
            ("Mixed(1)", "its values must all be numbers, or all text")];
        foreach (var (formula, says) in formulasThatFail)
        {
            var problem = Check.Throws<FormatException>(() => formulas.Reader(formula));
            Check.That($"{formula} is refused before the run", problem?.Message.Contains(says) == true, problem?.Message ?? "accepted");
        }
        foreach (var (line, says) in new[] { ("Twice = 3", "Twice is an expression"), ("Demand = 3", "Demand is an array"), ("Seen(1, 3) = 1", "Seen: column 3") })
        {
            var problem = Check.Throws<FormatException>(() => formulas.Assignments([line], n => $"line {n}", "assign 1"));
            Check.That($"An assignment {line} is refused", problem?.Message.Contains(says) == true, problem?.Message ?? "accepted");
        }
    }
}
