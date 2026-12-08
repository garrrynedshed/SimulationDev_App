namespace LineSimulator.Model;

/// Two means compared, as Arena's Output Analyzer compares them: the first less the second, with a confidence interval,
/// and the p-value of a t test that the means are equal.
/// <param name="Paired">The paired t, repeat by repeat: for two runs with as many repeats. Otherwise Welch's t for two
/// samples, which does not take their variances to be equal.</param>
public sealed record MeanComparison(bool Paired, double FirstMean, double SecondMean, double Difference, double Low, double High,
    double DegreesOfFreedom, double PValue)
{
    /// The interval leaves 0 out: the means differ, at the confidence asked for.
    public bool Differs => Low > 0 || High < 0;
}

/// Two variances compared by an F test: the first over the second, with a confidence interval, and the p-value of the
/// test that they are equal.
public sealed record VarianceComparison(double FirstVariance, double SecondVariance, double Ratio, double Low, double High,
    int NumeratorDegrees, int DenominatorDegrees, double PValue)
{
    /// The interval leaves 1 out: the variances differ, at the confidence asked for.
    public bool Differs => Low > 1 || High < 1;
}

/// A one-way analysis of variance: whether groups, such as the scenarios of a model, have the same mean.
/// <param name="F">The mean square between the groups over the mean square within them.</param>
public sealed record OneWayAnalysis(IReadOnlyList<double> Means, double F, int BetweenDegrees, int WithinDegrees, double PValue)
{
    /// Below 0.05: the means are not all the same.
    public bool Differs(double significance = 0.05) => PValue < significance;
}

/// Arena's Output Analyzer: comparisons of the values of a response, one per repeat, from two or more runs.
public static class OutputAnalyzer
{
    /// The means of two samples compared: paired, repeat by repeat, or by Welch's t.
    public static MeanComparison CompareMeans(IReadOnlyList<double> first, IReadOnlyList<double> second, bool paired, double confidence = 0.95)
    {
        Valid(first, "The first sample");
        Valid(second, "The second sample");
        Valid(confidence);
        double m1 = first.Average(), m2 = second.Average();
        if (paired)
        {
            if (first.Count != second.Count) throw new FormatException("A paired comparison needs as many values in each sample, one for each repeat.");
            double[] d = [.. first.Zip(second, (x, y) => x - y)];
            double mean = d.Average();
            return Interval(true, m1, m2, mean, Variance(d, mean) / d.Length, d.Length - 1, confidence);
        }
        double e1 = Variance(first, m1) / first.Count, e2 = Variance(second, m2) / second.Count, both = e1 + e2;
        // Welch and Satterthwaite's degrees of freedom. With no spread on either side, the interval has no width anyway.
        double degrees = both == 0 ? first.Count + second.Count - 2 : both * both / (e1 * e1 / (first.Count - 1) + e2 * e2 / (second.Count - 1));
        return Interval(false, m1, m2, m1 - m2, both, degrees, confidence);
    }

    private static MeanComparison Interval(bool paired, double m1, double m2, double difference, double squaredError, double degrees, double confidence)
    {
        if (squaredError == 0) return new(paired, m1, m2, difference, difference, difference, degrees, difference == 0 ? 1 : 0);
        double error = Math.Sqrt(squaredError), half = Probability.StudentTQuantile(0.5 + confidence / 2, degrees) * error;
        double p = Math.Min(1, 2 * Probability.StudentTAbove(Math.Abs(difference) / error, degrees));
        return new(paired, m1, m2, difference, difference - half, difference + half, degrees, p);
    }

    /// The variances of two samples compared by an F test.
    public static VarianceComparison CompareVariances(IReadOnlyList<double> first, IReadOnlyList<double> second, double confidence = 0.95)
    {
        Valid(first, "The first sample");
        Valid(second, "The second sample");
        Valid(confidence);
        double v1 = Variance(first, first.Average()), v2 = Variance(second, second.Average());
        if (v2 == 0) throw new FormatException("The second sample's values are all the same, so the variances have no ratio.");
        int d1 = first.Count - 1, d2 = second.Count - 1;
        double ratio = v1 / v2, outside = (1 - confidence) / 2, above = Probability.FAbove(ratio, d1, d2);
        return new(v1, v2, ratio, ratio / Probability.FQuantile(1 - outside, d1, d2), ratio / Probability.FQuantile(outside, d1, d2),
            d1, d2, Math.Min(1, 2 * Math.Min(above, 1 - above)));
    }

    /// A one-way analysis of variance of two groups or more.
    public static OneWayAnalysis OneWay(IReadOnlyList<IReadOnlyList<double>> groups)
    {
        if (groups.Count < 2) throw new FormatException("Compare two samples or more.");
        for (int i = 0; i < groups.Count; i++) Valid(groups[i], $"Sample {i + 1}");
        double[] means = [.. groups.Select(g => g.Average())];
        int total = groups.Sum(g => g.Count), between = groups.Count - 1, within = total - groups.Count;
        double grand = groups.Sum(g => g.Sum()) / total;
        double betweenSquares = groups.Select((g, i) => g.Count * (means[i] - grand) * (means[i] - grand)).Sum();
        double withinSquares = groups.Select((g, i) => g.Sum(v => (v - means[i]) * (v - means[i]))).Sum();
        if (withinSquares == 0)
            return new(means, betweenSquares == 0 ? 0 : double.PositiveInfinity, between, within, betweenSquares == 0 ? 1 : 0);
        double f = betweenSquares / between / (withinSquares / within);
        return new(means, f, between, within, Probability.FAbove(f, between, within));
    }

    private static double Variance(IReadOnlyList<double> x, double mean) => x.Sum(v => (v - mean) * (v - mean)) / (x.Count - 1);

    private static void Valid(IReadOnlyList<double> values, string which)
    {
        if (values.Count < 2) throw new FormatException($"{which} needs 2 values or more, such as one from each of 2 repeats.");
        if (values.Any(v => !double.IsFinite(v))) throw new FormatException($"{which} has a value that is not a number.");
    }

    private static void Valid(double confidence)
    {
        if (!(confidence > 0 && confidence < 1)) throw new FormatException("The confidence is above 0 and below 1, such as 0.95.");
    }
}
