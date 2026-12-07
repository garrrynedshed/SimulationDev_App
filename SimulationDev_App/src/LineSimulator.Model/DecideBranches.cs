using System.Globalization;

namespace LineSimulator.Model;

/// Arena's N-way Decide: one branch per line, then Else for the parts that take none of them.
internal static class DecideBranches
{
    internal const string Chance = "nchance", Condition = "ncondition";

    internal static bool IsNWay(Element e) => e.Type == ElementTypes.Decide && e.Choice("decideMode") is Chance or Condition;

    internal static string[] Lines(Element e) => e.Choice(e.Choice("decideMode") == Chance ? "chances" : "conditions")
        .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// A Decide with no branch entered yet still has a first branch, so that switching modes keeps both connections.
    internal static string[] Labels(Element e)
    {
        var lines = Lines(e);
        bool chance = e.Choice("decideMode") == Chance;
        return [.. Enumerable.Range(0, Math.Max(1, lines.Length)).Select(i =>
            chance && i < lines.Length && double.TryParse(lines[i], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? lines[i] + "%"
            : chance ? $"Branch {i + 1}" : $"If {i + 1}"), "Else"];
    }

    /// Shares from 0 to 1, one per branch. Else takes what is left.
    internal static double[] Chances(Element e)
    {
        var lines = Lines(e);
        if (lines.Length == 0) throw new FormatException("Enter the percent for at least one branch, one per line.");
        var chances = new double[lines.Length];
        for (int i = 0; i < lines.Length; i++)
            chances[i] = double.TryParse(lines[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) && percent is >= 0 and <= 100
                ? percent / 100 : throw new FormatException($"Line {i + 1}: enter a percent from 0 to 100, with a decimal point.");
        if (chances.Sum() > 1 + 1e-9) throw new FormatException("The branch percents add up to more than 100.");
        return chances;
    }
}
