using System.Text;

namespace LineSimulator.Engine;

/// A duration: always the same, or varying at random (exponential) around a mean.
public readonly record struct Duration(double MeanSeconds, bool IsRandom)
{
    public static Duration Fixed(double seconds) => new(seconds, false);
    public static Duration Random(double meanSeconds) => new(meanSeconds, true);
}

/// xoshiro256** generator (public domain algorithm). Every source of variation gets its own stream, so changing
/// one part of a model does not change the random numbers used by the rest.
public sealed class RandomStream
{
    private ulong a, b, c, d;

    public RandomStream(int seed, int replication, string source)
    {
        ulong x = (uint)seed;
        x = Mix(ref x) ^ (uint)replication;
        x = Mix(ref x);
        foreach (byte v in Encoding.UTF8.GetBytes(source)) { x ^= v; x = Mix(ref x); }
        a = Mix(ref x); b = Mix(ref x); c = Mix(ref x); d = Mix(ref x);
    }

    private static ulong Mix(ref ulong x)
    {
        ulong z = x += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    /// At least 0, below 1.
    public double NextUnit()
    {
        ulong r = ulong.RotateLeft(b * 5, 7) * 9, t = b << 17;
        c ^= a; d ^= b; b ^= c; a ^= d; c ^= t; d = ulong.RotateLeft(d, 45);
        return (r >> 11) * (1.0 / (1UL << 53));
    }

    public long NextMicroseconds(Duration duration) => Simulation.ToMicroseconds(
        duration.IsRandom ? -Math.Log(1 - NextUnit()) * duration.MeanSeconds : duration.MeanSeconds);
}
