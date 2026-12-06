using LineSimulator.Model;
using System.Text;

internal static class Comparison
{
    private sealed record Summary(double Mean, double VarianceOfMean, int N)
    {
        internal static Summary Of(double[] values)
        {
            double mean = values.Average();
            return new(mean, values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length, values.Length);
        }
        internal string Interval()
        {
            double half = Estimate.StudentT(.95,N-1) * Math.Sqrt(VarianceOfMean);
            return $"{Mean:F3} [{Mean-half:F3}, {Mean+half:F3}]";
        }
    }

    // Floor fractional Welch degrees of freedom to get a slightly conservative two-sided interval.
    private static (double Low, double High) Difference(Summary app, Summary arena, double scale = 1)
    {
        double a = app.VarianceOfMean, b = scale * scale * arena.VarianceOfMean;
        double delta = app.Mean - scale * arena.Mean;
        if (a + b == 0) return (delta,delta);
        int df = (int)Math.Floor((a+b)*(a+b) / (a*a/(app.N-1) + b*b/(arena.N-1)));
        double half = Estimate.StudentT(.95,df) * Math.Sqrt(a+b);
        return (delta-half,delta+half);
    }

    internal static string Tables(Observation single, Observation[] app, Observation original, Observation[] arena)
    {
        string[] labels = ["Arrivals", "Departures", "Throughput (orders/h)", .. Observation.Members.Select(m => m + " selections")];
        var table = new StringBuilder();
        table.AppendLine("## Single eight-hour replication").AppendLine()
            .AppendLine("| Measure | App | Published Arena | App − Arena |")
            .AppendLine("|---|---:|---:|---:|");
        for (int j = 0; j < labels.Length; j++)
        {
            double a = single.Metrics[j], b = original.Metrics[j];
            table.AppendLine($"| {labels[j]} | {a:0.###} | {b:0.###} | {a-b:+0.###;-0.###;0} |");
        }
        table.AppendLine().AppendLine("## Independent replication means").AppendLine()
            .AppendLine("Each engine contributes 100 eight-hour observations. Brackets give marginal 95% Student t confidence intervals. The difference uses an independent-sample Welch interval. Departures and throughput describe the same output in different units.")
            .AppendLine().AppendLine("| Measure | App mean [95% CI] | Arena mean [95% CI] | App − Arena [95% CI] | Difference from Arena mean |")
            .AppendLine("|---|---:|---:|---:|---:|");
        var inside = new List<string>();
        foreach (int j in Enumerable.Range(0,labels.Length))
        {
            var a = Summary.Of(app.Select(row => row.Metrics[j]).ToArray());
            var b = Summary.Of(arena.Select(row => row.Metrics[j]).ToArray());
            var ci = Difference(a,b);
            table.AppendLine($"| {labels[j]} | {a.Interval()} | {b.Interval()} | {a.Mean-b.Mean:F3} [{ci.Low:F3}, {ci.High:F3}] | {100*(a.Mean-b.Mean)/b.Mean:F2}% |");
            if (Difference(a,b,.95).Low > 0 && Difference(a,b,1.05).High < 0) inside.Add(labels[j]);
        }
        table.AppendLine().AppendLine($"{inside.Count} of {labels.Length} measures met the R5 ±5% margin at the individual-metric level. For each measure, the lower 95% confidence bound for app − 0.95 × Arena must exceed zero and the upper bound for app − 1.05 × Arena must fall below zero. These intervals carry no simultaneous-coverage adjustment.");
        if (inside.Count < labels.Length) table.AppendLine("Outside or unresolved: " + string.Join(", ",labels.Except(inside)) + ".");
        return table.ToString();
    }
}
