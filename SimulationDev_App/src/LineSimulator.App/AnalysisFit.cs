namespace LineSimulator.App;

// Parameters and observations are in the selected recording's units throughout fitting.
internal sealed record AnalysisFit(string Family, double[] Parameters, double KS, double BinError)
{
    internal string[] ParameterNames => Family switch
    {
        "Fixed" => ["Duration"],
        "Exponential" => ["Mean duration"],
        "Uniform" => ["Minimum", "Maximum"],
        _ => ["Minimum", "Most likely", "Maximum"]
    };
    internal static List<AnalysisFit> Rank(double[] sorted)
    {
        if (sorted.Length < 2) throw new FormatException("Fit needs at least two observed durations.");
        if (sorted[0] < 0 || sorted.Any(x => !double.IsFinite(x)))
            throw new FormatException("Fit requires finite, nonnegative durations. Check the selected column.");
        double low = sorted[0], high = sorted[^1];
        if (low == high) return [Score(sorted, "Fixed", [low])];
        // Scale before averaging; the triangular method matches the first moment given the sample extrema.
        double mean = Math.Max(double.Epsilon, high * sorted.Average(x => x / high));
        double span = high - low;
        double modeFraction = Math.Clamp(3 * sorted.Average(x => (x - low) / span) - 1, 0, 1);
        return new[] {
            Score(sorted, "Exponential", [mean]),
            Score(sorted, "Uniform", [low, high]),
            Score(sorted, "Triangular", [low, Math.Clamp(low + modeFraction * span, low, high), high])
        }.OrderBy(f => f.KS).ThenBy(f => f.BinError).ToList();
    }

    internal static AnalysisFit Score(double[] sorted, string family, double[] parameters)
    {
        var p = parameters;
        int count = family switch { "Fixed" or "Exponential" => 1, "Uniform" => 2, "Triangular" => 3, _ => 0 };
        if (count == 0 || p.Length != count || p.Any(x => !double.IsFinite(x) || x < 0))
            throw new FormatException("Enter a finite, nonnegative number for each parameter.");
        if (family == "Exponential" && p[0] == 0)
            throw new FormatException("Mean duration must be greater than zero.");
        if (count > 1 && p[0] >= p[^1])
            throw new FormatException("Maximum must be greater than Minimum.");
        if (count == 3 && (p[1] < p[0] || p[1] > p[2]))
            throw new FormatException("Most likely must be between Minimum and Maximum.");

        var fit = new AnalysisFit(family, p, 0, 0);
        double ks = 0;
        for (int i = 0; i < sorted.Length;)
        {
            int start = i;
            double x = sorted[i++];
            while (i < sorted.Length && sorted[i] == x) i++;
            ks = Math.Max(ks, Math.Max(Math.Abs((double)start / sorted.Length - fit.Cdf(x, true)),
                Math.Abs((double)i / sorted.Length - fit.Cdf(x))));
        }
        double low = sorted[0], high = sorted[^1];
        var counts = AnalysisValues.Histogram(sorted);
        int bins = counts.Length;
        // Total variation on the histogram bins, including probability outside the observed range.
        double below = fit.Cdf(low, true);
        double difference = below + 1 - fit.Cdf(high);
        for (int i = 1; i <= bins; i++)
        {
            double edge = i == bins ? high : low + (high - low) * ((double)i / bins);
            double until = fit.Cdf(edge, i < bins);
            difference += Math.Abs((double)counts[i - 1] / sorted.Length - (until - below));
            below = until;
        }
        return fit with { KS = ks, BinError = difference / 2 };
    }

    private double Cdf(double x, bool fromLeft = false)
    {
        var p = Parameters;
        if (Family == "Fixed") return x < p[0] || fromLeft && x == p[0] ? 0 : 1;
        if (Family == "Exponential") return x <= 0 ? 0 : -double.ExpM1(-x / p[0]);
        if (x <= p[0]) return 0;
        if (x >= p[^1]) return 1;
        double t = (x - p[0]) / (p[^1] - p[0]);
        if (Family == "Uniform") return t;
        if (x < p[1]) return t * ((x - p[0]) / (p[1] - p[0]));
        return 1 - (1 - t) * ((p[^1] - x) / (p[^1] - p[1]));
    }

    // Expected histogram count for a bin of the same width centered at x.
    // Integrating the distribution keeps steep curves and point masses on the count scale.
    internal double ExpectedCount(double x, double binWidth, int n)
    {
        if (binWidth == 0) return Family == "Fixed" && Parameters[0] == x ? n : 0;
        return n * Math.Clamp(Cdf(x + binWidth / 2) - Cdf(x - binWidth / 2, true), 0, 1);
    }
}
