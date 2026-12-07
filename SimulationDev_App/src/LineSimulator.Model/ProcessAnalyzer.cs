using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LineSimulator.Model;

/// A number that the scenarios of a model set, as a control of Arena's Process Analyzer: a field of an element, such as
/// a Resource's count or a Buffer's room, or the starting value of a variable.
/// <param name="ElementId">The element, or Variables for a variable.</param>
/// <param name="Field">The field's key, or the variable's name.</param>
public sealed record ScenarioControl(string ElementId, string Field)
{
    public const string Variables = "variables";
}

/// A control the model offers: its label, and its value in the model.
public sealed record ControlChoice(ScenarioControl Control, string Label, double Value);

/// A scenario: its name, and its value for each control, in the order of the controls.
public sealed record Scenario(string Name, IReadOnlyList<double> Values);

/// The controls and scenarios of a model, as Arena's Process Analyzer keeps them, in a file of their own.
public sealed record ScenarioSet(IReadOnlyList<ScenarioControl> Controls, IReadOnlyList<Scenario> Scenarios);

/// One scenario's results, or the problem that stopped it.
public sealed record ScenarioRun(Scenario Scenario, RunResult? Result, string? Problem)
{
    /// The response's value in each repeat. Null if the scenario did not run, or did not observe the response in every repeat.
    public double[]? Response(string key) => Result?.Responses.FirstOrDefault(r => r.Key == key)?.Repeats;
}

/// Arena's Process Analyzer: scenarios of one model, each with its own values of the controls, run with the same random
/// numbers in each repeat, so that scenarios can be compared repeat by repeat.
public static class ProcessAnalyzer
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly Regex NumberVariable = new("""^(\s*variable\s+([a-z_][a-z0-9_]*)\s+number\s*=\s*)(.*?)\s*$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// The controls the model offers: each number that an element shows, such as a Resource's count, and each variable
    /// whose starting value is one number.
    public static IReadOnlyList<ControlChoice> Controls(ModelDoc doc)
    {
        var list = new List<ControlChoice>();
        foreach (var e in doc.Elements)
            foreach (var f in e.ShownFields.Where(f => f.Kind is FieldKind.Whole or FieldKind.Number or FieldKind.Time or FieldKind.Percent))
                if (e.Values.GetValueOrDefault(f.Key, f.MissingValue ?? Value.Blank) is { Number: double n } v)
                    list.Add(new(new(e.Id, f.Key), $"{e.DisplayName}: {f.Label}" +
                        (v.Unit is { Length: > 0 } unit ? $" ({unit})" : f.Suffix is { Length: > 0 } suffix ? " " + suffix : ""), n));
        foreach (var (name, value) in NumberVariables(doc))
            list.Add(new(new(ScenarioControl.Variables, name), $"Variable {name}: starting value", value));
        return list;
    }

    private static IEnumerable<(string Name, double Value)> NumberVariables(ModelDoc doc)
    {
        foreach (string line in Declarations(doc))
            if (NumberVariable.Match(line) is { Success: true } m
                && double.TryParse(m.Groups[3].Value, NumberStyles.Float, Invariant, out double value))
                yield return (m.Groups[2].Value, value);
    }

    private static string[] Declarations(ModelDoc doc) => doc.Settings.GetValueOrDefault("declarations", Value.Blank).Text.Split('\n');

    /// The model with a scenario's values in place.
    public static ModelDoc Apply(ModelDoc doc, IReadOnlyList<ScenarioControl> controls, IReadOnlyList<double> values)
    {
        if (values.Count != controls.Count) throw new FormatException($"Give the scenario {controls.Count} values, one for each control.");
        for (int i = 0; i < controls.Count; i++)
        {
            var control = controls[i];
            double value = values[i];
            if (!double.IsFinite(value)) throw new FormatException($"Enter a number for control {i + 1}.");
            if (control.ElementId == ScenarioControl.Variables)
            {
                string[] lines = Declarations(doc);
                int at = Array.FindIndex(lines, line => NumberVariable.Match(line) is { Success: true } m
                    && m.Groups[2].Value.Equals(control.Field, StringComparison.OrdinalIgnoreCase));
                if (at < 0) throw new FormatException($"The model has no variable {control.Field} with a number to start from. Remove the control.");
                lines[at] = NumberVariable.Match(lines[at]).Groups[1].Value + value.ToString("R", Invariant);
                var old = doc.Settings.GetValueOrDefault("declarations", Value.Blank);
                doc = doc with { Settings = doc.Settings.SetItem("declarations", old with { Text = string.Join('\n', lines) }) };
                continue;
            }
            var e = doc.Find(control.ElementId);
            var field = e?.Kind.Fields.FirstOrDefault(f => f.Key == control.Field);
            if (e == null || field == null) throw new FormatException($"Control {i + 1} names an element or field the model no longer has. Remove the control.");
            var before = e.Values.GetValueOrDefault(field.Key, field.MissingValue ?? Value.Blank);
            var after = before.Number == null ? new Value(value, "", field.DefaultUnit) : before with { Number = value };
            doc = doc with { Elements = doc.Elements.Replace(e, e with { Values = e.Values.SetItem(field.Key, after) }) };
        }
        return doc;
    }

    /// Runs each scenario in turn, with the same seed, so that its repeats use the same random numbers as the other
    /// scenarios' repeats. A scenario with a problem, such as a value out of range, reports it, and the rest still run.
    /// <param name="run">Runs one model, such as in a worker process.</param>
    /// <param name="progress">The scenarios finished, before each starts and at the end.</param>
    public static async Task<IReadOnlyList<ScenarioRun>> RunAsync(ModelDoc doc, ScenarioSet set, Func<ModelDoc, CancellationToken, Task<RunResult>> run,
        Action<int>? progress = null, CancellationToken stop = default)
    {
        var runs = new List<ScenarioRun>();
        foreach (var scenario in set.Scenarios)
        {
            stop.ThrowIfCancellationRequested();
            progress?.Invoke(runs.Count);
            try { runs.Add(new(scenario, await run(Apply(doc, set.Controls, scenario.Values), stop), null)); }
            catch (FormatException ex) { runs.Add(new(scenario, null, ex.Message)); }
            catch (RunProblemException ex) { runs.Add(new(scenario, null, $"{ex.Problem.Title}. {ex.Problem.Text}")); }
        }
        progress?.Invoke(runs.Count);
        return runs;
    }

    /// The best scenario for a response, and those that cannot be told from it: Arena's Identify Best Scenarios, done by
    /// paired comparisons. Each other scenario is compared with the one with the best mean, at a confidence that keeps
    /// all the comparisons together at the confidence asked for. A scenario is among the best unless its interval shows
    /// it worse by more than the tolerance. Scenarios without the response are left out.
    public static IReadOnlyList<int> Best(IReadOnlyList<ScenarioRun> runs, string response, bool higherIsBetter, double tolerance = 0, double confidence = 0.95)
    {
        if (!(tolerance >= 0)) throw new FormatException("The tolerance is 0 or more.");
        var known = runs.Select((run, i) => (Index: i, Values: run.Response(response))).Where(x => x.Values != null).ToList();
        if (known.Count == 0) return [];
        double Sign(double x) => higherIsBetter ? x : -x;
        var best = known.MaxBy(x => Sign(x.Values!.Average()));
        if (known.Count == 1) return [best.Index];
        double each = 1 - (1 - confidence) / (known.Count - 1);
        return [.. known.Where(x => x.Index == best.Index || x.Values!.Length < 2 || x.Values.Length != best.Values!.Length
                || OutputAnalyzer.CompareMeans(best.Values, x.Values, paired: true, each) is var c
                    && (higherIsBetter ? c.Low : -c.High) <= tolerance)
            .Select(x => x.Index)];
    }

    public static string Save(ScenarioSet set) => JsonSerializer.Serialize(set, Json);

    public static ScenarioSet Load(string json)
    {
        try
        {
            var set = JsonSerializer.Deserialize<ScenarioSet>(json, Json) ?? throw new FormatException("The file has no scenarios.");
            if (set.Controls == null || set.Scenarios == null || set.Controls.Any(c => c?.ElementId == null || c.Field == null)
                || set.Scenarios.Any(s => s?.Name == null || s.Values == null || s.Values.Count != set.Controls.Count))
                throw new FormatException("The file's scenarios do not each have a value for each control.");
            return set;
        }
        catch (JsonException) { throw new FormatException("The file is not a set of scenarios."); }
    }
}
