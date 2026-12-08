using System.Globalization;

namespace LineSimulator.Model;

/// A test of how well a distribution fits a sample: its statistic, and the chance of one at least as large if the sample
/// came from the distribution. A small p-value, such as below 0.05, says that it did not.
public sealed record FitTest(double Statistic, int DegreesOfFreedom, double PValue);

/// A distribution fitted to a sample, as Arena's Input Analyzer fits one. The parameters are in the sample's units, in
/// the order of the family's Parameters names. Expression is the formula that uses it, such as 2 + GAMM(1.5, 3.2).
/// <param name="SquareError">The squared differences between the share of the sample in each interval of the histogram and
/// the fitted chance of the interval, added up. Smaller is closer.</param>
/// <param name="ChiSquare">Null when the intervals, once each expects 5 values or more, leave no degree of freedom.</param>
/// <param name="KolmogorovSmirnov">Null for a family of whole numbers.</param>
public sealed record InputFit(string Family, double[] Parameters, double SquareError, FitTest? ChiSquare, FitTest? KolmogorovSmirnov)
{
    /// The names of the parameters, in order.
    public string[] Names => InputAnalyzer.ParameterNames(Family);
    public string Expression => Scaled(1);

    /// The expression for values in other units: each value times the factor, such as 60 for a sample in minutes and
    /// a formula in seconds.
    public string Scaled(double factor)
    {
        if (!(factor > 0) || !double.IsFinite(factor)) throw new ArgumentOutOfRangeException(nameof(factor));
        var p = Parameters;
        string N(double value) => InputAnalyzer.Show(value * factor);
        // An offset is a whole number, shown in full, so that the values keep their place.
        string Plus(double offset, string formula) => offset == 0 ? formula : $"{InputAnalyzer.Exact(offset * factor)} + {formula}";
        return Family switch
        {
            "Constant" => N(p[0]),
            "Normal" => $"NORM({N(p[0])}, {N(p[1])})",
            "Exponential" => Plus(p[0], $"EXPO({N(p[1])})"),
            "Lognormal" => Plus(p[0], $"LOGN({N(p[1])}, {N(p[2])})"),
            "Gamma" => Plus(p[0], $"GAMM({N(p[1])}, {InputAnalyzer.Show(p[2])})"),
            "Weibull" => Plus(p[0], $"WEIB({N(p[1])}, {InputAnalyzer.Show(p[2])})"),
            "Erlang" => Plus(p[0], $"ERLA({N(p[1])}, {p[2].ToString(CultureInfo.InvariantCulture)})"),
            "Beta" => $"{(p[0] == 0 ? "" : InputAnalyzer.Show(p[0] * factor, down: true) + " + ")}{InputAnalyzer.Show(p[1] * factor, up: true)} * BETA("
                + $"{InputAnalyzer.Show(p[2])}, {InputAnalyzer.Show(p[3])})",
            "Uniform" => $"UNIF({InputAnalyzer.Show(p[0] * factor, down: true)}, {InputAnalyzer.Show(p[1] * factor, up: true)})",
            "Triangular" => $"TRIA({InputAnalyzer.Show(p[0] * factor, down: true)}, {N(p[1])}, {InputAnalyzer.Show(p[2] * factor, up: true)})",
            "Poisson" => factor == 1 ? $"POIS({N(p[0])})" : $"{InputAnalyzer.Show(factor)} * POIS({InputAnalyzer.Show(p[0])})",
            _ => throw new InvalidOperationException(Family)
        };
    }

    /// The chance of a value at most x.
    public double Below(double x) => InputAnalyzer.Cdf(Family, Parameters, x);
}

/// Arena's Input Analyzer: fits distributions to a sample, by maximum likelihood where it has a usual form, and tests each
/// fit with Arena's square error, a chi-square test and a Kolmogorov-Smirnov test. The tests use parameters fitted to the
/// same sample, so their p-values are on the high side.
public static class InputAnalyzer
{
    /// The families Fit All tries, in alphabetical order.
    public static readonly string[] Families = ["Beta", "Erlang", "Exponential", "Gamma", "Lognormal", "Normal", "Poisson", "Triangular", "Uniform", "Weibull"];
    /// The most intervals in a histogram.
    public const int MostIntervals = 40;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string[] ParameterNames(string family) => family switch
    {
        "Constant" => ["Value"],
        "Normal" => ["Mean", "Standard deviation"],
        "Exponential" => ["Offset", "Mean"],
        "Lognormal" => ["Offset", "Mean", "Standard deviation"],
        "Gamma" or "Weibull" => ["Offset", "Scale (Beta)", "Shape (Alpha)"],
        "Erlang" => ["Offset", "Mean of each phase", "Phases (k)"],
        "Beta" => ["Lowest", "Width", "Shape (Beta)", "Shape (Alpha)"],
        "Uniform" => ["Lowest", "Highest"],
        "Triangular" => ["Lowest", "Most likely", "Highest"],
        "Poisson" => ["Mean"],
        _ => throw new ArgumentException($"Unknown family {family}.", nameof(family))
    };

    /// The parameters each fit estimates from the sample, which the chi-square test takes from its degrees of freedom.
    private static int Estimated(string family) => family switch
    {
        "Exponential" or "Poisson" => 1,
        "Triangular" => 3,
        "Beta" => 4,
        _ => 2
    };

    /// The histogram the fits are measured on: about the square root of the sample size of equal intervals, from 5 to 40,
    /// from the smallest value to the largest. Whole numbers that span 40 values or fewer get one interval each.
    public sealed record Histogram(double Low, double Width, int[] Counts)
    {
        public double Edge(int i) => Low + Width * i;
    }

    public static Histogram HistogramOf(IReadOnlyList<double> sample, int? intervals = null)
    {
        var sorted = Sorted(sample);
        double low = sorted[0], high = sorted[^1];
        bool whole = sorted.All(x => x == Math.Floor(x)) && high - low < MostIntervals;
        int n = intervals ?? (whole ? (int)(high - low) + 1 : Math.Clamp((int)Math.Round(Math.Sqrt(sorted.Length)), 5, MostIntervals));
        if (n < 1 || n > 1000) throw new ArgumentOutOfRangeException(nameof(intervals));
        if (whole && intervals == null) return Count(sorted, low - 0.5, 1, n);
        return Count(sorted, low, high == low ? 1 : (high - low) / n, n);
    }

    private static Histogram Count(double[] sorted, double low, double width, int n)
    {
        var counts = new int[n];
        foreach (double x in sorted) counts[Math.Clamp((int)Math.Floor((x - low) / width), 0, n - 1)]++;
        return new(low, width, counts);
    }

    private static double[] Sorted(IReadOnlyList<double> sample)
    {
        if (sample.Count < 2) throw new FormatException("A fit needs at least two values.");
        if (sample.Any(x => !double.IsFinite(x))) throw new FormatException("Every value must be a number.");
        return [.. sample.Order()];
    }

    /// Every family that fits the sample, the smallest square error first. A sample of one value fits a constant only.
    public static IReadOnlyList<InputFit> FitAll(IReadOnlyList<double> sample, int? intervals = null)
    {
        var sorted = Sorted(sample);
        if (sorted[0] == sorted[^1]) return [new("Constant", [sorted[0]], 0, null, null)];
        var fits = new List<InputFit>();
        foreach (string family in Families)
            try { fits.Add(Fit(sorted, family, intervals)); }
            catch (FormatException) { } // The family cannot take this sample.
        return [.. fits.OrderBy(f => f.SquareError).ThenBy(f => f.Family, StringComparer.Ordinal)];
    }

    /// One family fitted to the sample.
    public static InputFit Fit(IReadOnlyList<double> sample, string family, int? intervals = null)
    {
        var x = Sorted(sample);
        double low = x[0], high = x[^1], mean = Mean(x);
        if (low == high) throw new FormatException("All the values are the same: use the constant.");
        // A family that starts at 0 starts at the largest whole number below the smallest value instead, when that is above 0.
        double offset = Math.Max(0, Math.Ceiling(low) - 1);
        double[] Shifted() => [.. x.Select(v => v - offset)];
        double[] p = family switch
        {
            "Normal" => [mean, Math.Sqrt(Variance(x, mean))],
            "Exponential" => low >= 0 ? [offset, mean - offset] : throw new FormatException("The exponential needs values of 0 or more."),
            "Lognormal" => Lognormal(Positive(Shifted(), family), offset),
            "Gamma" => Gamma(Positive(Shifted(), family), offset),
            "Erlang" => Erlang(Positive(Shifted(), family), offset),
            "Weibull" => Weibull(Positive(Shifted(), family), offset),
            "Beta" => Beta(x),
            "Uniform" => [low, high],
            "Triangular" => [low, Math.Clamp(3 * mean - low - high, low, high), high],
            "Poisson" => x.All(v => v >= 0 && v == Math.Floor(v)) ? [mean] : throw new FormatException("The Poisson needs whole numbers of 0 or more."),
            _ => throw new ArgumentException($"Unknown family {family}.", nameof(family))
        };
        return Measure(x, family, p, HistogramOf(x, intervals));
    }

    /// The tests of a family with given parameters, such as ones a person changed.
    public static InputFit Measure(IReadOnlyList<double> sample, string family, double[] parameters, int? intervals = null)
    {
        var x = Sorted(sample);
        Check(family, parameters);
        return Measure(x, family, parameters, HistogramOf(x, intervals));
    }

    private static InputFit Measure(double[] x, string family, double[] p, Histogram histogram)
    {
        double F(double v) => Cdf(family, p, v);
        int n = x.Length, cells = histogram.Counts.Length;
        // Square error, over the histogram's intervals.
        double square = 0;
        for (int i = 0; i < cells; i++)
        {
            double share = (double)histogram.Counts[i] / n, chance = F(histogram.Edge(i + 1)) - F(histogram.Edge(i));
            square += (share - chance) * (share - chance);
        }
        // Chi-square, with the first and last intervals open to the tails, and neighbours joined until each expects 5.
        var joined = new List<(double Observed, double Expected)>();
        double observed = 0, expected = 0;
        for (int i = 0; i < cells; i++)
        {
            observed += histogram.Counts[i];
            expected += n * ((i == cells - 1 ? 1 : F(histogram.Edge(i + 1))) - (i == 0 ? 0 : F(histogram.Edge(i))));
            if (expected < 5) continue;
            joined.Add((observed, expected));
            (observed, expected) = (0, 0);
        }
        if (observed > 0 || expected > 0)
        {
            if (joined.Count == 0) joined.Add((observed, expected));
            else joined[^1] = (joined[^1].Observed + observed, joined[^1].Expected + expected);
        }
        int freedom = joined.Count - 1 - Estimated(family);
        FitTest? chiSquare = null;
        if (freedom >= 1)
        {
            double statistic = joined.Sum(c => c.Expected > 0 ? (c.Observed - c.Expected) * (c.Observed - c.Expected) / c.Expected
                : c.Observed > 0 ? double.PositiveInfinity : 0);
            chiSquare = new(statistic, freedom, double.IsPositiveInfinity(statistic) ? 0 : Probability.ChiSquareAbove(statistic, freedom));
        }
        // Kolmogorov-Smirnov, for continuous families. Equal values step together.
        FitTest? ks = null;
        if (family != "Poisson")
        {
            double d = 0;
            for (int i = 0; i < n;)
            {
                int start = i;
                double v = x[i++];
                while (i < n && x[i] == v) i++;
                double at = F(v);
                d = Math.Max(d, Math.Max(Math.Abs(at - (double)start / n), Math.Abs((double)i / n - at)));
            }
            double root = Math.Sqrt(n);
            ks = new(d, 0, Probability.KolmogorovAbove((root + 0.12 + 0.11 / root) * d));
        }
        return new(family, p, square, chiSquare, ks);
    }

    /// The empirical distribution of the sample, from its histogram: Arena's CONT, linear across each interval, or DISC
    /// for whole numbers with one interval each. A factor other than 1 multiplies it, for a formula in other units.
    public static string Empirical(IReadOnlyList<double> sample, int? intervals = null, double factor = 1)
    {
        if (!(factor > 0) || !double.IsFinite(factor)) throw new ArgumentOutOfRangeException(nameof(factor));
        var x = Sorted(sample);
        var histogram = HistogramOf(x, intervals);
        bool whole = histogram.Width == 1 && x.All(v => v == Math.Floor(v)) && histogram.Low == x[0] - 0.5;
        var parts = new List<string>();
        int seen = 0;
        if (!whole) parts.Add($"0, {Show(x[0], down: true)}");
        for (int i = 0; i < histogram.Counts.Length; i++)
        {
            seen += histogram.Counts[i];
            if (whole && histogram.Counts[i] == 0) continue;
            string chance = seen == x.Length ? "1" : Math.Round((double)seen / x.Length, 4).ToString("0.####", Invariant);
            parts.Add($"{chance}, {(whole ? Show(x[0] + i) : Show(i == histogram.Counts.Length - 1 ? x[^1] : histogram.Edge(i + 1), up: i == histogram.Counts.Length - 1))}");
        }
        string empirical = $"{(whole ? "DISC" : "CONT")}({string.Join(", ", parts)})";
        return factor == 1 ? empirical : $"{Show(factor)} * {empirical}";
    }

    private static double[] Positive(double[] y, string family) =>
        y.All(v => v > 0) ? y : throw new FormatException($"The {family.ToLowerInvariant()} needs values above 0.");

    private static double Mean(double[] x) => x.Average(v => v - x[0]) + x[0];
    private static double Variance(double[] x, double mean) => x.Sum(v => (v - mean) * (v - mean)) / (x.Length - 1);

    // Maximum likelihood: the mean and standard deviation of the logarithms, given as Arena's mean and standard deviation
    // of the value itself.
    private static double[] Lognormal(double[] y, double offset)
    {
        double mu = y.Average(Math.Log), s2 = y.Sum(v => (Math.Log(v) - mu) * (Math.Log(v) - mu)) / y.Length;
        if (s2 == 0) throw new FormatException("The lognormal needs values that differ.");
        double mean = Math.Exp(mu + s2 / 2);
        return [offset, mean, mean * Math.Sqrt(double.ExpM1(s2))];
    }

    /// The shape of the gamma by maximum likelihood: Newton's method on ln(a) - digamma(a) = ln(mean) - mean of ln.
    private static double GammaShape(double[] y)
    {
        double s = Math.Log(y.Average()) - y.Average(Math.Log);
        if (!(s > 0)) throw new FormatException("The gamma needs values that differ.");
        double a = (3 - s + Math.Sqrt((s - 3) * (s - 3) + 24 * s)) / (12 * s);
        for (int i = 0; i < 100; i++)
        {
            double step = (Math.Log(a) - Probability.Digamma(a) - s) / (1 / a - Probability.Trigamma(a));
            double next = a - step;
            a = next > 0 ? next : a / 2;
            if (Math.Abs(step) < 1e-14 * a) break;
        }
        return a;
    }

    private static double[] Gamma(double[] y, double offset)
    {
        double shape = GammaShape(y);
        return [offset, y.Average() / shape, shape];
    }

    // The gamma's shape, rounded to a whole number of phases.
    private static double[] Erlang(double[] y, double offset)
    {
        double k = Math.Max(1, Math.Round(GammaShape(y)));
        return [offset, y.Average() / k, k];
    }

    /// The shape of the Weibull by maximum likelihood: Newton's method on the sum of y^k ln y over the sum of y^k, less
    /// 1/k, equal to the mean of ln y. The values are divided by the largest first, which leaves the shape unchanged.
    private static double[] Weibull(double[] y, double offset)
    {
        double largest = y.Max();
        double[] logs = [.. y.Select(v => Math.Log(v / largest))];
        double meanLog = logs.Average(), spread = Math.Sqrt(logs.Sum(l => (l - meanLog) * (l - meanLog)) / logs.Length);
        if (spread == 0) throw new FormatException("The Weibull needs values that differ.");
        double k = 1.2 / spread;
        for (int i = 0; i < 200; i++)
        {
            double s0 = 0, s1 = 0, s2 = 0;
            foreach (double l in logs)
            {
                double w = Math.Exp(k * l);
                (s0, s1, s2) = (s0 + w, s1 + w * l, s2 + w * l * l);
            }
            double g = s1 / s0 - 1 / k - meanLog, slope = (s2 * s0 - s1 * s1) / (s0 * s0) + 1 / (k * k);
            double next = k - g / slope;
            next = next > 0 ? next : k / 2;
            bool done = Math.Abs(next - k) < 1e-14 * k;
            k = next;
            if (done) break;
        }
        double scale = largest * Math.Pow(logs.Average(l => Math.Exp(k * l)), 1 / k);
        return [offset, scale, k];
    }

    // The bounds reach past the smallest and largest values by the range over n - 1, and the shapes match the mean and
    // the variance between them.
    private static double[] Beta(double[] x)
    {
        double reach = (x[^1] - x[0]) / (x.Length - 1), low = x[0] - reach, width = x[^1] + reach - low;
        double[] z = [.. x.Select(v => (v - low) / width)];
        double m = z.Average(), v = Variance(z, m);
        if (!(v < m * (1 - m))) throw new FormatException("The beta cannot match the spread of these values.");
        double common = m * (1 - m) / v - 1;
        return [low, width, m * common, (1 - m) * common];
    }

    private static void Check(string family, double[] p)
    {
        _ = ParameterNames(family);
        bool fine = p.Length == ParameterNames(family).Length && p.All(double.IsFinite) && family switch
        {
            "Normal" => p[1] > 0,
            "Exponential" => p[1] > 0,
            "Lognormal" or "Gamma" or "Weibull" => p[1] > 0 && p[2] > 0,
            "Erlang" => p[1] > 0 && p[2] >= 1 && p[2] == Math.Floor(p[2]),
            "Beta" => p[1] > 0 && p[2] > 0 && p[3] > 0,
            "Uniform" => p[0] < p[1],
            "Triangular" => p[0] < p[2] && p[0] <= p[1] && p[1] <= p[2],
            "Poisson" => p[0] > 0,
            _ => true
        };
        if (!fine) throw new FormatException($"Check the parameters of the {family.ToLowerInvariant()}: {string.Join(", ", ParameterNames(family))}.");
    }

    internal static double Cdf(string family, double[] p, double v) => family switch
    {
        "Constant" => v < p[0] ? 0 : 1,
        "Normal" => Probability.NormalBelow((v - p[0]) / p[1]),
        "Exponential" => v <= p[0] ? 0 : -double.ExpM1(-(v - p[0]) / p[1]),
        "Lognormal" => v <= p[0] ? 0 : LognormalBelow(v - p[0], p[1], p[2]),
        "Gamma" or "Erlang" => v <= p[0] ? 0 : Probability.GammaBelow(p[2], (v - p[0]) / p[1]),
        "Weibull" => v <= p[0] ? 0 : -double.ExpM1(-Math.Pow((v - p[0]) / p[1], p[2])),
        "Beta" => Probability.BetaBelow(p[2], p[3], Math.Clamp((v - p[0]) / p[1], 0, 1)),
        "Uniform" => Math.Clamp((v - p[0]) / (p[1] - p[0]), 0, 1),
        "Triangular" => v <= p[0] ? 0 : v >= p[2] ? 1 : v <= p[1] ? (v - p[0]) * (v - p[0]) / ((p[2] - p[0]) * (p[1] - p[0]))
            : 1 - (p[2] - v) * (p[2] - v) / ((p[2] - p[0]) * (p[2] - p[1])),
        "Poisson" => v < 0 ? 0 : Probability.GammaAbove(Math.Floor(v) + 1, p[0]),
        _ => throw new ArgumentException($"Unknown family {family}.", nameof(family))
    };

    private static double LognormalBelow(double y, double mean, double sd)
    {
        double s2 = Math.Log(1 + sd * sd / (mean * mean));
        if (s2 == 0) return y < mean ? 0 : 1;
        return Probability.NormalBelow((Math.Log(y) - (Math.Log(mean) - s2 / 2)) / Math.Sqrt(s2));
    }

    /// A number with six significant digits, as a formula takes it. Rounded down or up for a bound that must stay below
    /// or above the values.
    internal static string Show(double value, bool down = false, bool up = false)
    {
        if (value == 0) return "0";
        double scale = Math.Pow(10, 5 - Math.Floor(Math.Log10(Math.Abs(value))));
        double shown = (down ? Math.Floor(value * scale) : up ? Math.Ceiling(value * scale) : Math.Round(value * scale)) / scale;
        return shown.ToString("0.###############", Invariant);
    }

    internal static string Exact(double value) => value.ToString("0.###############", Invariant);
}

public sealed partial class Editor
{
    /// Make a Create's time between arrivals, or a Process's or Station's time, the formula, in seconds, as one undoable
    /// edit: the way an expression from the Input Analyzer goes into a model. Null means it is applied; otherwise the
    /// reason it is not, such as a formula the model cannot work out.
    public string? ApplyFormula(string targetId, string formula)
    {
        if (Locked) return "Stop the run before applying a fit.";
        if (Doc.Find(targetId) is not {} e || !SavedDistributions.IsTimingBlock(e)) return "Choose an existing Create, Process or Station.";
        formula = formula?.Trim() ?? "";
        if (formula.Length == 0) return "Enter the formula.";
        string modeField = SavedDistributions.ModeField(e), timeField = SavedDistributions.DurationField(e);
        var mode = Value.Choice(e.Type == ElementTypes.Create ? CreateArrivals.Formula : "formula");
        var time = new Value(null, formula, "s");
        if (e[modeField] == mode && e[timeField] == time && !e.Values.ContainsKey(SavedDistributions.Field)) return null;
        var updated = e with { Values = e.Values.SetItem(modeField, mode).SetItem(timeField, time).Remove(SavedDistributions.Field) };
        var refused = Checker.Check(Doc with { Elements = Doc.Elements.Replace(e, updated) })
            .FirstOrDefault(problem => problem.Id == e.Id)?.Faults.FirstOrDefault(fault => fault.Field == timeField);
        if (refused != null) return refused.Fix;
        Update(e.Id, _ => updated);
        return null;
    }
}
