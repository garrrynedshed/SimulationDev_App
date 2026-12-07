using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Output Analyzer: the t and F distributions, comparisons of means and variances, a one-way analysis of
/// variance, and the value of each response in each repeat of a run.
internal static class OutputAnalyzerTests
{
    // Three samples, such as the time in the model in each repeat of three scenarios.
    private static readonly double[] First = [12.1, 14.3, 13.8, 15.2, 12.9, 14.7, 13.3, 15.8, 14.1, 13.6];
    private static readonly double[] Second = [11.4, 13.9, 12.6, 14.1, 12.2, 13.5, 12.8, 14.9, 13.2, 12.7];
    private static readonly double[] Third = [13.0, 15.1, 14.6, 16.0, 13.9];

    internal static void Run()
    {
        Check.Title("Output Analyzer: the t and F distributions against reference values");
        Distributions();
        Check.Title("Output Analyzer: comparisons of means and variances, and a one-way analysis of variance");
        Comparisons();
        Problems();
        Check.Title("Output Analyzer: the value of each response in each repeat of a run");
        Responses();
    }

    private static bool Near(double actual, double expected, double relative = 1e-9) =>
        Math.Abs(actual - expected) <= relative * Math.Max(1, Math.Abs(expected));

    private static void Distributions()
    {
        // The expected values come from SciPy 1.18's stats.t and stats.f.
        (string What, double Actual, double Expected)[] values = [
            ("t above 2, 5 degrees of freedom", Probability.StudentTAbove(2, 5), 0.050969739414929174),
            ("t above 1.5, 3.7 degrees of freedom, as Welch's test can have", Probability.StudentTAbove(1.5, 3.7), 0.10679908460100675),
            ("t above 0.7, 12.5 degrees of freedom", Probability.StudentTAbove(0.7, 12.5), 0.24837458036267335),
            ("t below -0.7, by symmetry", 1 - Probability.StudentTAbove(-0.7, 12.5), 0.24837458036267335),
            ("t at 97.5%, 9 degrees of freedom", Probability.StudentTQuantile(0.975, 9), 2.262157162798205),
            ("t at 2.5%, 9 degrees of freedom", Probability.StudentTQuantile(0.025, 9), -2.262157162798205),
            ("t at 97.5%, 7.3 degrees of freedom", Probability.StudentTQuantile(0.975, 7.3), 2.345066736547703),
            ("t at 99.5%, 1 degree of freedom", Probability.StudentTQuantile(0.995, 1), 63.656741162871526),
            ("F above 3.2, 2 and 27 degrees of freedom", Probability.FAbove(3.2, 2, 27), 0.056602226408500815),
            ("F above 0.5, 4 and 9 degrees of freedom", Probability.FAbove(0.5, 4, 9), 0.7369898721925505),
            ("F at 97.5%, 9 and 9 degrees of freedom", Probability.FQuantile(0.975, 9, 9), 4.025994158282978),
            ("F at 2.5%, 9 and 4 degrees of freedom", Probability.FQuantile(0.025, 9, 4), 0.21195069324827012),
            ("The half widths of the results use the same t", Estimate.StudentT(0.95, 9), Probability.StudentTQuantile(0.975, 9))];
        foreach (var (what, actual, expected) in values) Check.That(what, Near(actual, expected), $"expected {expected:R}; actual {actual:R}");
    }

    private static void Comparisons()
    {
        // The expected values come from SciPy 1.18's ttest_rel, ttest_ind with equal_var=False, f and f_oneway.
        var paired = OutputAnalyzer.CompareMeans(First, Second, paired: true);
        Check.That("Paired t: the difference of 0.85, with its interval, 9 degrees of freedom and p-value",
            paired.Paired && Near(paired.Difference, 0.85) && Near(paired.Low, 0.6526456037423072) && Near(paired.High, 1.0473543962576932)
            && paired.DegreesOfFreedom == 9 && Near(paired.PValue, 4.442044495245519e-06) && paired.Differs,
            $"{paired.Difference} [{paired.Low}, {paired.High}], {paired.DegreesOfFreedom} df, p {paired.PValue}");
        var welch = OutputAnalyzer.CompareMeans(First, Third, paired: false);
        Check.That("Welch's t for samples of 10 and 5: Satterthwaite's 7.78 degrees of freedom, and no difference shown",
            !welch.Paired && Near(welch.Difference, -0.54) && Near(welch.Low, -1.97072888840051) && Near(welch.High, 0.8907288884005047)
            && Near(welch.DegreesOfFreedom, 7.778292327235785) && Near(welch.PValue, 0.40793666304474774) && !welch.Differs
            && Near(welch.FirstMean, 13.98) && Near(welch.SecondMean, 14.52),
            $"{welch.Difference} [{welch.Low}, {welch.High}], {welch.DegreesOfFreedom} df, p {welch.PValue}");
        var ninety = OutputAnalyzer.CompareMeans(First, Second, paired: false, confidence: 0.90);
        Check.That("Welch's t at 90%: the interval leaves 0 out, as the p-value of 0.088 is below 0.10",
            Near(ninety.Low, 0.03194662283929561) && Near(ninety.High, 1.6680533771607002) && Near(ninety.DegreesOfFreedom, 17.894768715670264)
            && Near(ninety.PValue, 0.0883589061319306) && ninety.Differs, $"[{ninety.Low}, {ninety.High}], p {ninety.PValue}");
        Check.That("The same samples unpaired: the pairing is what shows the difference at 95%",
            !OutputAnalyzer.CompareMeans(First, Second, paired: false).Differs);

        var variances = OutputAnalyzer.CompareVariances(First, Third);
        Check.That("F test of the variances: the ratio, its interval for 9 and 4 degrees of freedom, and its p-value",
            Near(variances.Ratio, 0.916092833460852) && Near(variances.Low, 0.10287766290924806) && Near(variances.High, 4.322197863197265)
            && variances.NumeratorDegrees == 9 && variances.DenominatorDegrees == 4 && Near(variances.PValue, 0.8332185830482518) && !variances.Differs,
            $"{variances.Ratio} [{variances.Low}, {variances.High}], p {variances.PValue}");
        var anova = OutputAnalyzer.OneWay([First, Second, Third]);
        Check.That("One-way analysis of variance of three samples: F, 2 and 22 degrees of freedom, and its p-value",
            Near(anova.F, 3.1971241830065362) && anova.BetweenDegrees == 2 && anova.WithinDegrees == 22 && Near(anova.PValue, 0.0604109053175123)
            && !anova.Differs() && anova.Differs(0.10) && Near(anova.Means[2], 14.52), $"F {anova.F}, p {anova.PValue}");

        var steady = OutputAnalyzer.CompareMeans([1, 2, 3], [0, 1, 2], paired: true);
        Check.That("Differences that never change: an interval with no width, and a difference shown",
            steady.Difference == 1 && steady.Low == 1 && steady.High == 1 && steady.PValue == 0 && steady.Differs);
        var same = OutputAnalyzer.CompareMeans(First, First, paired: true);
        Check.That("A sample against itself: no difference, p-value 1", same.Difference == 0 && same.PValue == 1 && !same.Differs);
        var apart = OutputAnalyzer.OneWay([[1, 1], [2, 2]]);
        Check.That("Samples that do not vary within, with different means: F is infinite, p-value 0",
            double.IsPositiveInfinity(apart.F) && apart.PValue == 0 && apart.Differs());
    }

    private static void Problems()
    {
        string? Says(Action compare) => Check.Throws<FormatException>(compare)?.Message;
        (string What, string? Says, string Expected)[] problems = [
            ("A paired comparison needs as many values in each sample", Says(() => OutputAnalyzer.CompareMeans(First, Third, paired: true)),
                "A paired comparison needs as many values in each sample, one for each repeat."),
            ("Each sample needs two values", Says(() => OutputAnalyzer.CompareMeans([4], First, paired: false)),
                "The first sample needs 2 values or more, such as one from each of 2 repeats."),
            ("Every value is a number", Says(() => OutputAnalyzer.CompareMeans(First, [1, double.NaN], paired: false)),
                "The second sample has a value that is not a number."),
            ("The confidence is between 0 and 1", Says(() => OutputAnalyzer.CompareMeans(First, Second, paired: true, confidence: 95)),
                "The confidence is above 0 and below 1, such as 0.95."),
            ("Variances need a second sample that varies", Says(() => OutputAnalyzer.CompareVariances(First, [3, 3, 3])),
                "The second sample's values are all the same, so the variances have no ratio."),
            ("An analysis of variance needs two samples", Says(() => OutputAnalyzer.OneWay([First])), "Compare two samples or more."),
            ("Each of its samples needs two values", Says(() => OutputAnalyzer.OneWay([First, [2]])),
                "Sample 2 needs 2 values or more, such as one from each of 2 repeats.")];
        foreach (var (what, says, expected) in problems) Check.That(what, says == expected, says ?? "accepted");
    }

    private static void Responses()
    {
        var b = new ModelTests.Builder();
        string staff = b.Add("resource", "Staff", ("count", 1, ""));
        string work = b.Add("process", "Work", ("resource", staff, ""), ("work", 45, "s"), ("workVaries", "random", ""));
        b.Line(b.Add("create", "Parts", ("arrivals", "random", ""), ("interval", 1, "min")), work, b.Add("dispose", "Out", ("countAs", "output", "")));
        var doc = b.Doc(8, 0, 4);
        var result = Experiment.Run(doc);
        RunResponse? Named(string key) => result.Responses.FirstOrDefault(r => r.Key == key);
        Check.That("Output's value in each repeat averages to the output reported", Named("output") is { Repeats.Length: 4 } output
            && Near(output.Repeats.Average(), result.Output.Mean) && Near(output.Repeats.Min(), result.LowestRun), $"{Named("output")?.Repeats.Average()}");
        var all = result.Entities[0];
        Check.That("So do the parts' figures: out, in the model, time in the model and waiting",
            Named("parts/out") is { } outs && Near(outs.Repeats.Average(), all.Out.Mean)
            && Named("parts/inside") is { } inside && Near(inside.Repeats.Average(), all.WorkInProcess.Mean)
            && Named("parts/time") is { } time && Near(time.Repeats.Average(), all.TotalSeconds!.Mean)
            && Named("parts/waiting") is { } waiting && Near(waiting.Repeats.Average(), all.WaitingSeconds!.Mean));
        var missing = result.Measures.Where(m => result.Responses.FirstOrDefault(r => r.Key == $"measure/{m.Kind}/{m.Key}") is not { } r
            || !Near(r.Repeats.Average(), m.Value.Mean)).Select(m => $"{m.Kind} {m.Key}").ToList();
        Check.That("Each measure in the results is a response, with the same average", result.Measures.Count > 0 && missing.Count == 0, string.Join(", ", missing));
        string busy = $"measure/{MeasureKind.ResourceBusy}/{new Structure(doc).KeyOf(staff)}";
        string busyName = RunResponses.Name(new Structure(doc), busy);
        Check.That("A response is named as the results name it", Named(busy) != null && busyName == "Staff: Units busy, at any moment", busyName);
        Check.That("So are the others", RunResponses.Name(new Structure(doc), "parts/time") == "All parts: time in the model (s)"
            && RunResponses.Name(new Structure(doc), "tally/Cycle/time") == "Cycle/time: average");

        var quick = Experiment.Run(doc, limits: false);
        Check.That("A run that does not look for what limits output runs the model once, with the same results",
            quick.Candidates.Count == 0 && result.Candidates.Count > 0 && quick.Output == result.Output
            && quick.Responses.Select(r => r.Key).SequenceEqual(result.Responses.Select(r => r.Key))
            && quick.Responses.Zip(result.Responses).All(p => p.First.Repeats.SequenceEqual(p.Second.Repeats)));
    }
}
