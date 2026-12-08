using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Input Analyzer: the functions of probability it needs, its fits, and its tests of each fit.
internal static class InputAnalyzerTests
{
    internal static void Run()
    {
        Check.Title("Input Analyzer: functions of probability against published values");
        Functions();
        Check.Title("Input Analyzer: fits and their tests");
        SmallSamples();
        LargeSamples();
        Problems();
        Check.Title("Input Analyzer: a fit applied to a model");
        Applied();
    }

    private static bool Near(double actual, double expected, double tolerance) => Math.Abs(actual - expected) <= tolerance;

    private static void Functions()
    {
        (string What, double Actual, double Expected, double Tolerance)[] values = [
            ("ln Gamma(0.5) = ln sqrt(pi)", Probability.LogGamma(0.5), 0.5723649429247001, 1e-13),
            ("ln Gamma(10) = ln 9!", Probability.LogGamma(10), Math.Log(362_880), 1e-12),
            ("ln Gamma(150.5)", Probability.LogGamma(150.5), 602.5139548705855, 1e-9),
            ("digamma(1) = -Euler's constant", Probability.Digamma(1), -0.5772156649015329, 1e-13),
            ("digamma(0.5) = -Euler's constant - 2 ln 2", Probability.Digamma(0.5), -1.9635100260214235, 1e-13),
            ("trigamma(1) = pi^2 / 6", Probability.Trigamma(1), Math.PI * Math.PI / 6, 1e-12),
            ("Normal: below 1.96", Probability.NormalBelow(1.96), 0.9750021048517795, 1e-13),
            ("Normal: below -1", Probability.NormalBelow(-1), 0.15865525393145707, 1e-13),
            ("Normal: below -8, in the far tail", Probability.NormalBelow(-8), 6.22096057427178e-16, 1e-27),
            ("Chi-square, 1 degree of freedom: above 3.841459", Probability.ChiSquareAbove(3.841459, 1), 0.05, 1e-7),
            ("Chi-square, 2 degrees: above 5.991465, e^-x/2", Probability.ChiSquareAbove(5.991465, 2), 0.05, 1e-7),
            ("Chi-square, 10 degrees: above 18.30704", Probability.ChiSquareAbove(18.30704, 10), 0.05, 1e-7),
            ("Chi-square, 30 degrees: above 50.89218", Probability.ChiSquareAbove(50.89218, 30), 0.01, 1e-7),
            ("Kolmogorov: above 1.358099, the 5% point", Probability.KolmogorovAbove(1.358099), 0.05, 1e-6),
            ("Kolmogorov: above 1.627624, the 1% point", Probability.KolmogorovAbove(1.627624), 0.01, 1e-6),
            ("Kolmogorov: above 0.8275735, the 50% point, by the other series", Probability.KolmogorovAbove(0.8275735), 0.5, 1e-6),
            ("Beta(2, 3): below 0.4", Probability.BetaBelow(2, 3, 0.4), 0.5248, 1e-13),
            ("Beta(0.5, 0.5): below 0.25, (2 / pi) asin 0.5", Probability.BetaBelow(0.5, 0.5, 0.25), 2 / Math.PI * Math.Asin(0.5), 1e-12),
            ("Gamma(3), scale 1: below 2", Probability.GammaBelow(3, 2), 1 - 5 * Math.Exp(-2), 1e-14),
            ("Poisson(4): at most 2, as the upper gamma", Probability.GammaAbove(3, 4), 13 * Math.Exp(-4), 1e-14)];
        foreach (var (what, actual, expected, tolerance) in values)
            Check.That(what, Near(actual, expected, tolerance), $"{actual:R}, not {expected:R}");
    }

    private static void SmallSamples()
    {
        // One to five: hand-worked fits.
        double[] five = [3, 1, 5, 2, 4];
        var normal = InputAnalyzer.Fit(five, "Normal");
        Check.That("Normal: the mean and the sample standard deviation", normal.Expression == "NORM(3, 1.58114)", normal.Expression);
        Check.That("Uniform and triangular: from the smallest to the largest, with the mode that keeps the mean",
            InputAnalyzer.Fit(five, "Uniform").Expression == "UNIF(1, 5)" && InputAnalyzer.Fit(five, "Triangular").Expression == "TRIA(1, 3, 5)");
        var expo = InputAnalyzer.Fit(five, "Exponential");
        Check.That("Exponential: an offset of the largest whole number below the smallest value, here 0", expo.Expression == "EXPO(3)", expo.Expression);
        double[] later = [.. five.Select(x => x + 10.5)];
        Check.That("From 11.5, the offset is 11", InputAnalyzer.Fit(later, "Exponential").Expression == "11 + EXPO(2.5)",
            InputAnalyzer.Fit(later, "Exponential").Expression);
        Check.That("A sample in minutes gives a formula in seconds", normal.Scaled(60) == "NORM(180, 94.8683)"
            && InputAnalyzer.Fit(later, "Exponential").Scaled(60) == "660 + EXPO(150)", normal.Scaled(60));
        Check.That("Whole numbers get one interval each, and an empirical DISC", InputAnalyzer.HistogramOf(five) is { Low: 0.5, Width: 1, Counts.Length: 5 }
            && InputAnalyzer.Empirical(five) == "DISC(0.2, 1, 0.4, 2, 0.6, 3, 0.8, 4, 1, 5)", InputAnalyzer.Empirical(five));
        Check.That("Other values get CONT, linear across each interval",
            InputAnalyzer.Empirical([0.5, 1.5, 2.5, 3.5], 2) == "CONT(0, 0.5, 0.5, 2, 1, 3.5)", InputAnalyzer.Empirical([0.5, 1.5, 2.5, 3.5], 2));
        var one = InputAnalyzer.FitAll([2.5, 2.5, 2.5]);
        Check.That("A sample of one value fits a constant only", one is [{ Family: "Constant", Expression: "2.5" }]);

        // The Kolmogorov-Smirnov statistic of 0, 1 and 2 against UNIF(0, 2) is 1/3.
        var ks = InputAnalyzer.Measure([0, 1, 2], "Uniform", [0, 2], 3).KolmogorovSmirnov!;
        Check.That("Kolmogorov-Smirnov: the largest distance between the sample's steps and the fitted chance, 1/3",
            Near(ks.Statistic, 1.0 / 3, 1e-15) && Near(ks.PValue, Probability.KolmogorovAbove((Math.Sqrt(3) + 0.12 + 0.11 / Math.Sqrt(3)) / 3), 1e-15),
            $"{ks.Statistic}, p {ks.PValue}");
        // 0.5, 1.5, ... 99.5 fall ten to each of ten intervals, as a uniform from 0.5 to 99.5 expects.
        double[] even = [.. Enumerable.Range(0, 100).Select(i => i + 0.5)];
        var uniform = InputAnalyzer.Fit(even, "Uniform");
        Check.That("A sample spread exactly as the fit expects: no square error, and a chi-square of 0 with 10 - 1 - 2 degrees of freedom",
            uniform is { SquareError: < 1e-28, ChiSquare: { Statistic: < 1e-20, DegreesOfFreedom: 7, PValue: 1 } }, $"{uniform}");
        // Twenty 0s, forty 1s, thirty 2s and ten 3s against a Poisson with mean 1.3.
        double[] counts = [.. new[] { 20, 40, 30, 10 }.SelectMany((n, value) => Enumerable.Repeat((double)value, n))];
        var poisson = InputAnalyzer.Fit(counts, "Poisson");
        double[] chance = [.. Enumerable.Range(0, 4).Select(k => Math.Exp(-1.3) * Math.Pow(1.3, k) / new[] { 1, 1, 2, 6 }[k])];
        double[] share = [0.2, 0.4, 0.3, 0.1];
        Check.That("Poisson: the mean, square error on one interval for each whole number, and no Kolmogorov-Smirnov test",
            poisson.Expression == "POIS(1.3)" && Near(poisson.SquareError, share.Zip(chance).Sum(c => (c.First - c.Second) * (c.First - c.Second)), 1e-15)
            && poisson.KolmogorovSmirnov == null, $"{poisson}");
        // The last interval also holds 4 and more. Each expects 5 or more, so none are joined: 4 - 1 - 1 degrees of freedom.
        double[] expected = [100 * chance[0], 100 * chance[1], 100 * chance[2], 100 * (1 - chance[0] - chance[1] - chance[2])];
        double statistic = expected.Select((e, i) => (100 * share[i] - e) * (100 * share[i] - e) / e).Sum();
        Check.That("Chi-square: the last interval takes the tail; 2 degrees of freedom, whose p-value is e^(-statistic / 2)",
            poisson.ChiSquare is { DegreesOfFreedom: 2 } test && Near(test.Statistic, statistic, 1e-12) && Near(test.PValue, Math.Exp(-statistic / 2), 1e-14),
            $"{poisson.ChiSquare}, expected {statistic}");
    }

    private static void LargeSamples()
    {
        // Samples from known distributions, from a fixed random sequence.
        var random = new Random(20_241_207);
        double U() => 1 - random.NextDouble();
        double Z() => Math.Sqrt(-2 * Math.Log(U())) * Math.Cos(2 * Math.PI * random.NextDouble());
        double[] Draw(Func<double> one) => [.. Enumerable.Range(0, 5000).Select(_ => one())];

        var erlang = Draw(() => -2 * (Math.Log(U()) + Math.Log(U()) + Math.Log(U())));
        var gamma = InputAnalyzer.Fit(erlang, "Gamma");
        Check.That("Gamma: the shape and scale of an Erlang with 3 phases of mean 2, within 8%",
            Near(gamma.Parameters[2], 3, 0.24) && Near(gamma.Parameters[1], 2, 0.16) && gamma.Parameters[0] == 0, gamma.Expression);
        double s = Math.Log(erlang.Average()) - erlang.Average(Math.Log);
        Check.That("The shape solves the likelihood equation, ln a - digamma(a) = ln mean - mean ln",
            Near(Math.Log(gamma.Parameters[2]) - Probability.Digamma(gamma.Parameters[2]), s, 1e-12));
        Check.That("Erlang: 3 phases", InputAnalyzer.Fit(erlang, "Erlang").Parameters[2] == 3, InputAnalyzer.Fit(erlang, "Erlang").Expression);
        Check.That("The gamma passes both tests, and the uniform fails them", gamma.ChiSquare!.PValue > 0.01 && gamma.KolmogorovSmirnov!.PValue > 0.01
            && InputAnalyzer.Fit(erlang, "Uniform") is { ChiSquare.PValue: < 1e-6, KolmogorovSmirnov.PValue: < 1e-6 },
            $"gamma p {gamma.ChiSquare?.PValue} and {gamma.KolmogorovSmirnov?.PValue}");

        var weibullSample = Draw(() => 5 * Math.Pow(-Math.Log(U()), 1 / 1.5));
        var weibull = InputAnalyzer.Fit(weibullSample, "Weibull");
        double k = weibull.Parameters[2], ratio = weibullSample.Sum(x => Math.Pow(x, k) * Math.Log(x)) / weibullSample.Sum(x => Math.Pow(x, k));
        Check.That("Weibull: shape 1.5 and scale 5, within 4%, solving the likelihood equation",
            Near(k, 1.5, 0.06) && Near(weibull.Parameters[1], 5, 0.2) && Near(ratio - 1 / k, weibullSample.Average(Math.Log), 1e-10), weibull.Expression);

        var normalSample = Draw(() => 100 + 10 * Z());
        var all = InputAnalyzer.FitAll(normalSample);
        var normal = all.Single(f => f.Family == "Normal");
        Check.That("Normal: mean 100 and standard deviation 10, passing both tests", Near(normal.Parameters[0], 100, 0.5) && Near(normal.Parameters[1], 10, 0.4)
            && normal.ChiSquare!.PValue > 0.01 && normal.KolmogorovSmirnov!.PValue > 0.01, $"{normal.Expression}, p {normal.ChiSquare?.PValue} and {normal.KolmogorovSmirnov?.PValue}");
        Check.That("Fit All ranks by square error, and the exponential fails both tests",
            all.Zip(all.Skip(1)).All(p => p.First.SquareError <= p.Second.SquareError) && all.Single(f => f.Family == "Exponential").ChiSquare!.PValue < 1e-6
            && all.All(f => f.Family != "Poisson"), string.Join(", ", all.Select(f => $"{f.Family} {f.SquareError:G3}")));

        var lognormalSample = Draw(() => Math.Exp(1 + 0.5 * Z()));
        var lognormal = InputAnalyzer.Fit(lognormalSample, "Lognormal");
        double mean = Math.Exp(1 + 0.125), sd = mean * Math.Sqrt(Math.Exp(0.25) - 1);
        Check.That("Lognormal: Arena's parameters, the mean and standard deviation of the value itself", lognormal.Parameters[0] == 0
            && Near(lognormal.Parameters[1], mean, 0.04 * mean) && Near(lognormal.Parameters[2], sd, 0.05 * sd), lognormal.Expression);

        var betaSample = Draw(() => 10 + 4 * Math.Sqrt(U()));
        var beta = InputAnalyzer.Fit(betaSample, "Beta");
        // Few values come near 10, where the density is 0, so the smallest is about 10.06.
        Check.That("Beta: on the sample's range, with about the shapes of a density that rises in a straight line, 2 and 1",
            beta.Expression.StartsWith("10.0") && beta.Expression.Contains(" * BETA(") && Near(beta.Parameters[2], 2, 0.2) && Near(beta.Parameters[3], 1, 0.1),
            beta.Expression);
        var counts = Draw(() =>
        {
            double limit = Math.Exp(-4), product = random.NextDouble();
            int n = 0;
            for (; product > limit; n++) product *= random.NextDouble();
            return n;
        });
        var poisson = InputAnalyzer.Fit(counts, "Poisson");
        Check.That("Poisson: mean 4, passing the chi-square test", Near(poisson.Parameters[0], 4, 0.1) && poisson.ChiSquare!.PValue > 0.01,
            $"{poisson.Expression}, p {poisson.ChiSquare!.PValue}");

        // The expressions run as formulas: a Process takes each as its work time.
        var b = new ModelTests.Builder();
        string staff = b.Add("resource", "Staff", ("count", 1, ""));
        string work = b.Add("process", "Work", ("resource", staff, ""), ("workVaries", "formula", ""));
        b.Line(b.Add("create", "Parts", ("arrivals", "random", ""), ("interval", 1, "min")), work, b.Add("dispose", "Out", ("countAs", "output", "")));
        var refused = new List<string>();
        foreach (var fit in InputAnalyzer.FitAll(erlang).Append(poisson).Append(beta).Append(lognormal))
        {
            b.Editor.SetValue(work, "work", new(null, fit.Expression, "s"));
            if (Checker.Check(b.Doc(1, 0, 1)).Count > 0) refused.Add(fit.Expression);
        }
        b.Editor.SetValue(work, "work", new(null, InputAnalyzer.Empirical(erlang), "s"));
        if (Checker.Check(b.Doc(1, 0, 1)).Count > 0) refused.Add(InputAnalyzer.Empirical(erlang));
        Check.That("Every expression, and the empirical CONT, is a formula a Process takes", refused.Count == 0, string.Join("; ", refused));
    }

    private static void Problems()
    {
        string? Refused(Func<object> fit)
        {
            try { fit(); return null; }
            catch (FormatException ex) { return ex.Message; }
        }
        (string What, string? Says, string Expected)[] problems = [
            ("A fit needs two values or more", Refused(() => InputAnalyzer.FitAll([4])), "A fit needs at least two values."),
            ("Every value must be a number", Refused(() => InputAnalyzer.FitAll([1, double.NaN])), "Every value must be a number."),
            ("The lognormal needs values above 0", Refused(() => InputAnalyzer.Fit([0, 1, 2], "Lognormal")), "The lognormal needs values above 0."),
            ("The exponential needs values of 0 or more", Refused(() => InputAnalyzer.Fit([-1, 1, 2], "Exponential")), "The exponential needs values of 0 or more."),
            ("The Poisson needs whole numbers", Refused(() => InputAnalyzer.Fit([0.5, 1, 2], "Poisson")), "The Poisson needs whole numbers of 0 or more."),
            ("A family with parameters out of order is refused", Refused(() => InputAnalyzer.Measure([1, 2, 3], "Triangular", [1, 4, 3])),
                "Check the parameters of the triangular: Lowest, Most likely, Highest.")];
        foreach (var (what, says, expected) in problems) Check.That(what, says == expected, says ?? "accepted");
        var all = InputAnalyzer.FitAll([-2, -1, 0.5, 1, 3]);
        Check.That("Fit All leaves out the families that cannot take the sample", all.Select(f => f.Family).Order().SequenceEqual(["Beta", "Normal", "Triangular", "Uniform"]),
            string.Join(", ", all.Select(f => f.Family)));
    }

    private static void Applied()
    {
        // Work times timed in minutes, about 2.5 min each, go into a Process in seconds.
        var random = new Random(20_241_208);
        double[] minutes = [.. Enumerable.Range(0, 2000).Select(_ => -2.5 * Math.Log(1 - random.NextDouble()))];
        var fit = InputAnalyzer.Fit(minutes, "Exponential");
        string formula = fit.Scaled(60);
        var b = new ModelTests.Builder();
        string staff = b.Add("resource", "Staff", ("count", 100, ""));
        string work = b.Add("process", "Work", ("resource", staff, ""), ("work", 30, "s"));
        string parts = b.Add("create", "Parts", ("arrivals", "random", ""), ("interval", 1, "min"));
        string output = b.Add("dispose", "Out", ("countAs", "output", ""));
        b.Line(parts, work, output);
        string? said = b.Editor.ApplyFormula(work, formula);
        var process = b.Editor.Doc.Find(work)!;
        Check.That("A fit in minutes goes into a Process as its formula in seconds", said == null && process.Choice("workVaries") == "formula"
            && process["work"] == new Value(null, formula, "s") && formula == $"EXPO({(60 * fit.Parameters[1]).ToString("G6", System.Globalization.CultureInfo.InvariantCulture)})"
            && fit.Parameters[0] == 0 && Near(fit.Parameters[1], 2.5, 0.15), $"{said ?? formula}, {process["work"]}");
        b.Editor.Undo();
        process = b.Editor.Doc.Find(work)!;
        Check.That("One undo puts back the time it had", process.Choice("workVaries") != "formula" && process["work"].Number == 30, $"{process["work"]}");
        b.Editor.Redo();
        var problems = Checker.Check(b.Doc(1, 0, 1));
        Check.That("The model with the formula has no problems", problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => f.Fix))));
        var result = Experiment.Run(b.Doc(50, 0, 1));
        double mean = 60 * fit.Parameters[1];
        Check.That("The run works each part for the fitted time, on average", result.Entities[0].WorkingSeconds is { } working
            && Near(working.Mean, mean, 0.05 * mean), $"{result.Entities[0].WorkingSeconds?.Mean} s against {mean} s");

        said = b.Editor.ApplyFormula(parts, fit.Scaled(60));
        var create = b.Editor.Doc.Find(parts)!;
        Check.That("A Create takes the formula as its time between arrivals", said == null && create.Choice("arrivals") == CreateArrivals.Formula
            && create["interval"] == new Value(null, formula, "s"), said ?? $"{create["interval"]}");
        string station = b.Station("Pack", 30);
        said = b.Editor.ApplyFormula(station, "TRIA(20, 30, 45)");
        var pack = b.Editor.Doc.Find(station)!;
        Check.That("A Station takes it as its cycle", said == null && pack.Choice("cycleVaries") == "formula" && pack["cycle"].Text == "TRIA(20, 30, 45)", said ?? "");

        string empirical = InputAnalyzer.Empirical(minutes, factor: 60);
        said = b.Editor.ApplyFormula(work, empirical);
        Check.That("The empirical distribution, in seconds, goes in as well", empirical.StartsWith("60 * CONT(0, 0") && said == null
            && b.Editor.Doc.Find(work)!["work"].Text == empirical, said ?? empirical);

        var saved = b.Editor.SaveDistribution("Packing", "Uniform", [20, 40], new("Stopwatch"), out string? savedId);
        b.Editor.SelectDistribution(work, savedId);
        said = b.Editor.ApplyFormula(work, formula);
        process = b.Editor.Doc.Find(work)!;
        Check.That("A formula takes the place of a saved distribution", saved == null && said == null && process.Choice("workVaries") == "formula"
            && process["distributionId"].IsBlank, said ?? saved ?? $"{process.Choice("workVaries")}");

        var before = b.Editor.Doc;
        (string What, string? Says)[] refused = [
            ("A formula the model cannot work out", b.Editor.ApplyFormula(work, "EXPO(10")),
            ("A blank formula", b.Editor.ApplyFormula(work, "  ")),
            ("An element without a time", b.Editor.ApplyFormula(output, formula)),
            ("An element that is not there", b.Editor.ApplyFormula("e999", formula))];
        foreach (var (what, says) in refused) Check.That($"{what} is refused, with a reason: {says}", says is { Length: > 0 });
        Check.That("A refused formula changes nothing", ReferenceEquals(before, b.Editor.Doc));
        Check.That("Applying the formula a part already has changes nothing", b.Editor.ApplyFormula(work, formula) == null && ReferenceEquals(before, b.Editor.Doc));
    }
}
