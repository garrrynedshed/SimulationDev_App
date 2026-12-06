// Input data for MarkovLine: a straight line whose times are all exponential, in seconds.
namespace LineSimulator.Tests;

public readonly record struct Dist(double MeanSeconds, bool IsExponential)
{
    public static Dist Exp(double meanSeconds) => new(meanSeconds, true);
}

/// 0 means no breakdowns, or no changeovers.
public sealed record LineStation(string Name, Dist Cycle, double MeanOperatingSecondsToFailure = 0, Dist Repair = default, int ChangeoverEveryParts = 0, Dist Changeover = default);

/// Buffers[i] is the number of places between station i and station i+1.
public sealed record Line(LineStation[] Stations, int[] Buffers);
