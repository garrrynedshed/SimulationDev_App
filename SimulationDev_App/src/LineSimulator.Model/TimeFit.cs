using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// A fitted duration uses seconds throughout, including when serialized into formula text.
internal sealed record TimeFit(string Family, double[] Seconds)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static TimeFit Validate(string family, double[] seconds, bool arrival, double factor = 1)
    {
        string kind = family?.Trim().ToUpperInvariant() switch
        {
            "FIXED" or "CONSTANT" => "FIXED",
            "EXPONENTIAL" or "EXPO" => "EXPONENTIAL",
            "UNIFORM" or "UNIF" => "UNIFORM",
            "TRIANGULAR" or "TRIA" => "TRIANGULAR",
            _ => throw new FormatException("Choose constant, exponential, uniform or triangular (Arena's EXPO, UNIF and TRIA also work).")
        };
        if (seconds == null || seconds.Any(p => !double.IsFinite(p) || p < 0))
            throw new FormatException("All parameters must be finite, nonnegative times in seconds.");
        int count = kind switch { "TRIANGULAR" => 3, "UNIFORM" => 2, _ => 1 };
        if (seconds.Length != count) throw new FormatException($"{kind} needs {count} parameter(s).");
        if (kind == "EXPONENTIAL" && seconds[0] <= 0) throw new FormatException("The exponential mean must be positive.");
        if (count > 1 && seconds[0] >= seconds[^1]) throw new FormatException("The maximum must exceed the minimum.");
        if (count == 3 && (seconds[1] < seconds[0] || seconds[1] > seconds[2]))
            throw new FormatException("The triangular mode must lie between the minimum and maximum.");
        double mean = kind switch
        {
            "UNIFORM" => seconds[0]/2 + seconds[1]/2,
            "TRIANGULAR" => seconds[0]/3 + seconds[1]/3 + seconds[2]/3,
            _ => seconds[0]
        };
        if (arrival && mean < 1e-6)
            throw new FormatException("Mean arrival gap must be at least one microsecond (one simulation clock tick).");
        // NextUnit supplies 53 random bits. Even an exponential has a largest possible draw on this clock.
        double largest = seconds[^1] * factor * (kind == "EXPONENTIAL" ? 53 * Math.Log(2) : 1);
        if (largest >= long.MaxValue / 1e6) throw new FormatException("Duration exceeds the simulation clock range.");
        if (arrival && Simulation.ToMicroseconds(largest) == 0)
            throw new FormatException("All arrival gaps round to zero on the microsecond clock.");
        return new(kind, seconds);
    }

    internal string Expression => Family == "FIXED" ? Seconds[0].ToString("R",Invariant)
        : $"{Family}({string.Join(",",Seconds.Select(n => n.ToString("R",Invariant)))})";

    internal static TimeFit ParseArrival(Value value, double factor)
    {
        if (value.Unit != "s") throw new FormatException("Enter distribution parameters in seconds.");
        if (value.Number is {} constant) return Validate("FIXED",[constant],true,factor);
        string text = value.Text.Trim();
        int open = text.IndexOf('(');
        string family = "FIXED";
        if (open >= 0)
        {
            if (!text.EndsWith(')')) throw new FormatException("Close the distribution with a right parenthesis.");
            family = text[..open];
            text = text[(open+1)..^1];
        }
        double[] parameters = text.Split(',').Select(s =>
            double.TryParse(s, NumberStyles.Float, Invariant, out var n) ? n
            : throw new FormatException("Expected a numeric parameter in seconds. Use a decimal point.")).ToArray();
        // Arena's stream, an extra last argument, needs a formula.
        int expected = family.Trim().ToUpperInvariant() switch { "EXPONENTIAL" or "EXPO" => 1, "UNIFORM" or "UNIF" => 2, "TRIANGULAR" or "TRIA" => 3, _ => 0 };
        if (expected > 0 && parameters.Length == expected + 1)
            throw new FormatException("A specified distribution has no random number stream. To give one, as in EXPO(30, 5), "
                + "choose \"Formula (seconds)\" for how parts arrive.");
        return Validate(family,parameters,true,factor);
    }

    internal Func<long> ArrivalClock(Simulation sim,string key,string name,double factor)
    {
        var rng = sim.Stream(key);
        var expression = new Formula<Simulation>(Expression,
            token => throw new FormatException($"Unknown parameter '{token}'."),rng.NextUnit).Parse();
        return () =>
        {
            double seconds = factor * expression.Number(sim);
            long delay = Simulation.ToMicroseconds(seconds);
            if (delay < 0 || delay > long.MaxValue - sim.Now)
                throw new FormatException($"{name}: arrival gap exceeds the simulation clock.");
            return delay;
        };
    }
}

public sealed partial class Editor
{
    /// Apply one fit as a single undoable edit. Parameters are seconds. Null means success.
    public string? ApplyFit(string targetId, string family, params double[] seconds)
    {
        if (Locked) return "Stop the run before applying a fit.";
        var e = Doc.Find(targetId);
        if (e == null || !SavedDistributions.IsTimingBlock(e)) return "Choose an existing Create, Process or Station.";
        bool arrival = e.Type == ElementTypes.Create;
        TimeFit fit;
        try { fit = TimeFit.Validate(family,seconds,arrival); }
        catch (FormatException ex) { return ex.Message; }

        string mode = SavedDistributions.ModeField(e);
        string duration = SavedDistributions.DurationField(e);
        var newMode = Value.Choice(arrival ? "distribution" : "formula");
        var newTime = new Value(null,fit.Expression,"s");
        if (e[mode] == newMode && e[duration] == newTime) return null;
        Update(e.Id, original => SavedDistributions.Inline(original, fit));
        return null;
    }
}
