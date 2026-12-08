namespace LineSimulator.Model;

/// The functions of probability that fitting distributions needs, to double precision for the usual ranges.
public static class Probability
{
    // Lanczos's approximation, g = 7, with nine coefficients.
    private static readonly double[] Lanczos = [0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313,
        -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7];

    /// The natural logarithm of the gamma function, for x above 0.
    public static double LogGamma(double x)
    {
        if (!(x > 0)) throw new ArgumentOutOfRangeException(nameof(x));
        if (x < 0.5) return Math.Log(Math.PI / Math.Sin(Math.PI * x)) - LogGamma(1 - x);
        x -= 1;
        double sum = Lanczos[0], t = x + 7.5;
        for (int i = 1; i < Lanczos.Length; i++) sum += Lanczos[i] / (x + i);
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(sum);
    }

    /// The derivative of the logarithm of the gamma function, for x above 0.
    public static double Digamma(double x)
    {
        if (!(x > 0)) throw new ArgumentOutOfRangeException(nameof(x));
        // Up to 10 by the recurrence, then the asymptotic series, whose next term is below 1e-15.
        double result = 0;
        for (; x < 10; x++) result -= 1 / x;
        double f = 1 / (x * x);
        return result + Math.Log(x) - 0.5 / x - f * (1.0 / 12 - f * (1.0 / 120 - f * (1.0 / 252 - f * (1.0 / 240 - f * (1.0 / 132 - f * 691 / 32760)))));
    }

    /// The derivative of the digamma function, for x above 0.
    public static double Trigamma(double x)
    {
        if (!(x > 0)) throw new ArgumentOutOfRangeException(nameof(x));
        double result = 0;
        for (; x < 10; x++) result += 1 / (x * x);
        double f = 1 / (x * x);
        return result + 1 / x + f / 2 + f / x * (1.0 / 6 - f * (1.0 / 30 - f * (1.0 / 42 - f * (1.0 / 30 - f * 5 / 66))));
    }

    /// The regularized lower incomplete gamma function P(a, x): the chance that a gamma variable of shape a and scale 1
    /// is at most x.
    public static double GammaBelow(double a, double x)
    {
        if (!(a > 0)) throw new ArgumentOutOfRangeException(nameof(a));
        if (x <= 0) return 0;
        return x < a + 1 ? GammaSeries(a, x) : 1 - GammaFraction(a, x);
    }

    /// The regularized upper incomplete gamma function Q(a, x) = 1 - P(a, x), without the loss of digits near 0.
    public static double GammaAbove(double a, double x)
    {
        if (!(a > 0)) throw new ArgumentOutOfRangeException(nameof(a));
        if (x <= 0) return 1;
        return x < a + 1 ? 1 - GammaSeries(a, x) : GammaFraction(a, x);
    }

    private static double GammaSeries(double a, double x)
    {
        double sum = 1 / a, term = sum;
        for (int n = 1; n < 10_000; n++)
        {
            term *= x / (a + n);
            sum += term;
            if (Math.Abs(term) < Math.Abs(sum) * 1e-16) break;
        }
        return Math.Min(1, sum * Math.Exp(-x + a * Math.Log(x) - LogGamma(a)));
    }

    // Lentz's method for the continued fraction.
    private static double GammaFraction(double a, double x)
    {
        const double Tiny = 1e-300;
        double b = x + 1 - a, c = 1 / Tiny, d = 1 / b, h = d;
        for (int i = 1; i < 10_000; i++)
        {
            double an = -i * (i - a);
            b += 2;
            d = an * d + b;
            if (Math.Abs(d) < Tiny) d = Tiny;
            c = b + an / c;
            if (Math.Abs(c) < Tiny) c = Tiny;
            d = 1 / d;
            double delta = d * c;
            h *= delta;
            if (Math.Abs(delta - 1) < 1e-16) break;
        }
        return Math.Min(1, Math.Exp(-x + a * Math.Log(x) - LogGamma(a)) * h);
    }

    /// The regularized incomplete beta function: the chance that a beta variable with shapes a and b is at most x.
    public static double BetaBelow(double a, double b, double x)
    {
        if (!(a > 0) || !(b > 0)) throw new ArgumentOutOfRangeException(a > 0 ? nameof(b) : nameof(a));
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        double front = Math.Exp(LogGamma(a + b) - LogGamma(a) - LogGamma(b) + a * Math.Log(x) + b * Math.Log(1 - x));
        return x < (a + 1) / (a + b + 2) ? front * BetaFraction(a, b, x) / a : 1 - front * BetaFraction(b, a, 1 - x) / b;
    }

    private static double BetaFraction(double a, double b, double x)
    {
        const double Tiny = 1e-300;
        double sum = a + b, up = a + 1, down = a - 1, c = 1, d = 1 - sum * x / up;
        if (Math.Abs(d) < Tiny) d = Tiny;
        d = 1 / d;
        double h = d;
        for (int m = 1; m < 10_000; m++)
        {
            int twice = 2 * m;
            double step = m * (b - m) * x / ((down + twice) * (a + twice));
            d = 1 + step * d;
            if (Math.Abs(d) < Tiny) d = Tiny;
            c = 1 + step / c;
            if (Math.Abs(c) < Tiny) c = Tiny;
            d = 1 / d;
            h *= d * c;
            step = -(a + m) * (sum + m) * x / ((a + twice) * (up + twice));
            d = 1 + step * d;
            if (Math.Abs(d) < Tiny) d = Tiny;
            c = 1 + step / c;
            if (Math.Abs(c) < Tiny) c = Tiny;
            d = 1 / d;
            double delta = d * c;
            h *= delta;
            if (Math.Abs(delta - 1) < 1e-16) break;
        }
        return h;
    }

    /// The chance that a standard normal variable is at most z.
    public static double NormalBelow(double z)
    {
        if (double.IsNaN(z)) throw new ArgumentOutOfRangeException(nameof(z));
        double tail = 0.5 * GammaAbove(0.5, z * z / 2);
        return z < 0 ? tail : 1 - tail;
    }

    /// The chance that a chi-square variable with the given degrees of freedom is above x.
    public static double ChiSquareAbove(double x, int degreesOfFreedom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(degreesOfFreedom, 1);
        return GammaAbove(degreesOfFreedom / 2.0, x / 2);
    }

    /// The chance that Kolmogorov's limiting distribution is above lambda: the p-value of a Kolmogorov-Smirnov test
    /// whose statistic D, from n values, gives lambda = (sqrt(n) + 0.12 + 0.11 / sqrt(n)) D, by Stephens's correction.
    public static double KolmogorovAbove(double lambda)
    {
        if (double.IsNaN(lambda)) throw new ArgumentOutOfRangeException(nameof(lambda));
        if (lambda <= 0) return 1;
        double sum = 0;
        if (lambda < 1.18)
        {
            // The series that converges quickly for small lambda.
            double y = Math.Exp(-Math.PI * Math.PI / (8 * lambda * lambda));
            for (int j = 1; j < 200; j += 2)
            {
                double term = Math.Pow(y, (double)j * j);
                sum += term;
                if (term < 1e-17 * sum) break;
            }
            return Math.Clamp(1 - Math.Sqrt(2 * Math.PI) / lambda * sum, 0, 1);
        }
        for (int j = 1; j < 200; j++)
        {
            double term = Math.Exp(-2.0 * j * j * lambda * lambda);
            sum += j % 2 == 1 ? term : -term;
            if (term < 1e-17) break;
        }
        return Math.Clamp(2 * sum, 0, 1);
    }

    /// The chance that a Student t variable is above t. The degrees of freedom need not be whole, as in Welch's test.
    public static double StudentTAbove(double t, double degreesOfFreedom)
    {
        if (double.IsNaN(t)) throw new ArgumentOutOfRangeException(nameof(t));
        if (!(degreesOfFreedom > 0)) throw new ArgumentOutOfRangeException(nameof(degreesOfFreedom));
        if (double.IsInfinity(t)) return t > 0 ? 0 : 1;
        double tail = 0.5 * BetaBelow(degreesOfFreedom / 2, 0.5, degreesOfFreedom / (degreesOfFreedom + t * t));
        return t >= 0 ? tail : 1 - tail;
    }

    /// The t that a Student t variable is at most with the given chance.
    public static double StudentTQuantile(double chance, double degreesOfFreedom)
    {
        if (!(chance > 0 && chance < 1)) throw new ArgumentOutOfRangeException(nameof(chance));
        if (!(degreesOfFreedom > 0)) throw new ArgumentOutOfRangeException(nameof(degreesOfFreedom));
        if (chance == 0.5) return 0;
        double above = Math.Min(chance, 1 - chance);
        double t = Halve(x => StudentTAbove(x, degreesOfFreedom) > above);
        return chance < 0.5 ? -t : t;
    }

    /// The chance that an F variable, with the given degrees of freedom above and below, is above f.
    public static double FAbove(double f, double numeratorDegrees, double denominatorDegrees)
    {
        if (double.IsNaN(f)) throw new ArgumentOutOfRangeException(nameof(f));
        if (!(numeratorDegrees > 0)) throw new ArgumentOutOfRangeException(nameof(numeratorDegrees));
        if (!(denominatorDegrees > 0)) throw new ArgumentOutOfRangeException(nameof(denominatorDegrees));
        if (f <= 0) return 1;
        if (double.IsPositiveInfinity(f)) return 0;
        return BetaBelow(denominatorDegrees / 2, numeratorDegrees / 2, denominatorDegrees / (denominatorDegrees + numeratorDegrees * f));
    }

    /// The f that an F variable is at most with the given chance.
    public static double FQuantile(double chance, double numeratorDegrees, double denominatorDegrees)
    {
        if (!(chance > 0 && chance < 1)) throw new ArgumentOutOfRangeException(nameof(chance));
        return Halve(x => FAbove(x, numeratorDegrees, denominatorDegrees) > 1 - chance);
    }

    // The point above 0 where below(x) turns from true to false, for a below that is true near 0 and false far out.
    private static double Halve(Func<double, bool> below)
    {
        double low = 0, high = 1;
        while (below(high))
        {
            low = high;
            high *= 2;
            if (double.IsInfinity(high)) return double.MaxValue;
        }
        for (int i = 0; i < 2000 && high - low > 4 * double.Epsilon && high - low > 1e-15 * high; i++)
        {
            double middle = low + (high - low) / 2;
            if (below(middle)) low = middle; else high = middle;
        }
        return low + (high - low) / 2;
    }
}
