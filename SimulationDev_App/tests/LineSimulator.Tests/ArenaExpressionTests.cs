using System.Collections.Immutable;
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
        SystemValues();
        QueueAndResourceValues();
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
}
