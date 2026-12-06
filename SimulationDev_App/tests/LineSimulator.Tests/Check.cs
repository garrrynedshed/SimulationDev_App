using LineSimulator.Model;

namespace LineSimulator.Tests;

internal static class Check
{
    public static int Failures, Count;

    public static void Title(string text) => Console.WriteLine($"\n{text}");
    public static bool That(string what, bool pass, string seen = "")
    {
        Count++;
        if (!pass) Failures++;
        Console.WriteLine($"  {(pass ? "PASS" : "FAIL")}  {what}{(seen == "" ? "" : ": " + seen)}");
        return pass;
    }
    public static void Same<T>(string what, T expected, T actual) => That(what, Equals(expected, actual), $"expected {expected}; actual {actual}");
    public static void Times(string what, double[] expected, List<double> actual) => Same(what, string.Join(", ", expected), string.Join(", ", actual));
    /// The whole 95% range must lie within the tolerance of the expected value.
    public static void Within(string what, double expected, Estimate actual, double tolerance) =>
        That(what, actual.Low >= expected - tolerance && actual.High <= expected + tolerance, $"expected {expected:0.###} +/-{tolerance:0.###}; actual {actual.Mean:0.###} [{actual.Low:0.###}, {actual.High:0.###}]");
    public static T? Throws<T>(Action action) where T : Exception
    {
        try { action(); return null; }
        catch (T e) { return e; }
    }
}
