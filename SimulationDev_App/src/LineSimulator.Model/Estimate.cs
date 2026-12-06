namespace LineSimulator.Model;

/// An average over the repeats with its confidence range, 95% unless stated otherwise.
public sealed record Estimate(double Mean, double Low, double High)
{
    public bool HasInterval { get; init; } = true;
    public static Estimate Of(IReadOnlyList<double> x, double confidence = 0.95)
    {
        if (x.Count == 0) throw new ArgumentException("Supply at least one repeat.", nameof(x));
        if (x.Count == 1) return new(x[0],x[0],x[0]) { HasInterval = false };
        double mean = x.Average(), variance = x.Sum(v => (v - mean) * (v - mean)) / (x.Count - 1);
        double half = variance == 0 ? 0 : StudentT(confidence, x.Count - 1) * Math.Sqrt(variance / x.Count);
        return new(mean, mean - half, mean + half);
    }

    /// The t for which a Student t variable lies between -t and t with the given probability.
    public static double StudentT(double probability, int degreesOfFreedom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(degreesOfFreedom,1);
        if (!(probability > 0 && probability < 1)) throw new ArgumentOutOfRangeException(nameof(probability));
        double low = 0, high = 1;
        while (Inside(high) < probability) high *= 2;
        for (int i = 0; i < 100; i++)
        {
            double middle = (low + high) / 2;
            if (Inside(middle) < probability) low = middle; else high = middle;
        }
        return (low + high) / 2;

        // Exact finite series for P(-t < T < t): Abramowitz and Stegun 26.7.3 (odd) and 26.7.4 (even).
        double Inside(double t)
        {
            bool odd = degreesOfFreedom % 2 == 1;
            double angle = Math.Atan(t / Math.Sqrt(degreesOfFreedom)), cos = Math.Cos(angle), sum = 0, term = odd ? cos : 1;
            for (int k = odd ? 3 : 2; k <= degreesOfFreedom; k += 2)
            {
                sum += term;
                term *= cos * cos * (k - 1) / k;
            }
            return odd ? 2 / Math.PI * (angle + Math.Sin(angle) * sum) : Math.Sin(angle) * sum;
        }
    }
}
