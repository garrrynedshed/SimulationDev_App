using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace LineSimulator.Model;

public enum DistributionMeasurement { Other, QueueWait, Elapsed }

public sealed record DistributionSource(string Summary, DistributionMeasurement Measure = DistributionMeasurement.Other);

/// A snapshot of a fitted distribution. Parameters are always stored in seconds.
public sealed record SavedDistribution(string Id, string Name, string Family, ImmutableArray<double> Seconds, DistributionSource Source)
{
    public string TimingExpression => new TimeFit(Family, [.. Seconds]).Expression;
    public bool IsValidForCreate => ProblemForCreate == null;

    public string? ProblemForCreate
    {
        get
        {
            try { Validate(true); return null; }
            catch (FormatException ex) { return ex.Message; }
        }
    }

    public string ServiceWarning => Source.Measure switch
    {
        DistributionMeasurement.QueueWait => "Queue wait measures delay before service. The model generates queue wait separately.",
        DistributionMeasurement.Elapsed => "Total elapsed time includes waiting. Using it as service can count waiting twice.",
        _ => ""
    };

    internal TimeFit Validate(bool arrival) => TimeFit.Validate(Family, [.. Seconds], arrival);
}

internal static class SavedDistributions
{
    internal const string Mode = "savedDistribution", Field = "distributionId";

    internal static string ModeField(Element element) => element.Type == ElementTypes.Create ? "arrivals" : DurationField(element) + "Varies";
    internal static string DurationField(Element element) => element.Type switch
    {
        ElementTypes.Create => "interval", ElementTypes.Station => "cycle", _ => "work"
    };
    internal static bool IsTimingBlock(Element element) => element.Type is ElementTypes.Create or ElementTypes.Process or ElementTypes.Station;
    internal static bool IsActive(Element element) => IsTimingBlock(element) && element.Choice(ModeField(element)) == Mode;

    internal static TimeFit Resolve(ModelDoc doc, Element element)
    {
        string id = element.Choice(Field);
        if (id.Length == 0) throw new FormatException("Choose a saved distribution.");
        var fit = doc.Distributions.FirstOrDefault(item => item.Id == id)
            ?? throw new FormatException($"Saved distribution '{id}' is missing. Choose another distribution.");
        try { return fit.Validate(element.Type == ElementTypes.Create); }
        catch (FormatException ex) { throw new FormatException($"Saved distribution '{fit.Name}': {ex.Message}"); }
    }

    // Reuse the same timing inputs as a one-off Apply, including their canonical representation in Structure.
    internal static Element Inline(Element element, TimeFit fit)
    {
        bool arrival = element.Type == ElementTypes.Create;
        return element with { Values = element.Values
            .SetItem(ModeField(element), Value.Choice(arrival ? "distribution" : "formula"))
            .SetItem(DurationField(element), new Value(null, fit.Expression, "s"))
            .Remove(Field) };
    }

    internal static Element EffectiveElement(ModelDoc doc, Element element) => IsActive(element)
        ? Inline(element, Resolve(doc, element)) : element;

    // An unfinished document also needs a Structure so Check can report the block with the bad reference.
    internal static Element ForSignature(ModelDoc doc, Element element)
    {
        try { return EffectiveElement(doc, element); }
        catch (FormatException) { return element; }
    }

    internal static JsonArray Write(ImmutableArray<SavedDistribution> distributions) => new([.. distributions.Select(fit =>
        new JsonObject
        {
            ["id"] = fit.Id, ["name"] = fit.Name, ["family"] = fit.Family,
            ["seconds"] = new JsonArray([.. fit.Seconds.Select(seconds => (JsonNode?)JsonValue.Create(seconds))]),
            ["source"] = fit.Source.Summary, ["measurement"] = fit.Source.Measure.ToString()
        })]);

    internal static ImmutableArray<SavedDistribution> Read(JsonNode? node)
    {
        if (node == null) return [];
        var result = ImmutableArray.CreateBuilder<SavedDistribution>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in node.AsArray())
        {
            var entry = item!.AsObject();
            if (entry.Count != 6) throw new FormatException("Invalid saved distribution entry.");
            string id = (string)entry["id"]!, name = (string)entry["name"]!, family = (string)entry["family"]!;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !ids.Add(id) || !names.Add(name) ||
                !Enum.TryParse((string?)entry["measurement"], out DistributionMeasurement measure) || !Enum.IsDefined(measure) ||
                (string?)entry["source"] is not {} summary)
                throw new FormatException("Invalid saved distribution entry.");
            var fit = TimeFit.Validate(family, [.. entry["seconds"]!.AsArray().Select(value => (double)value!)], false);
            result.Add(new(id, name, fit.Family, [.. fit.Seconds], new(summary, measure)));
        }
        return result.ToImmutable();
    }
}

public sealed partial class Editor
{
    public string? SaveDistribution(string name, string family, IEnumerable<double> seconds, DistributionSource source, out string? id)
    {
        id = null;
        if (Locked) return "Stop the run before saving a distribution.";
        name = name.Trim();
        if (DistributionNameProblem(name) is {} problem) return problem;
        if (!Enum.IsDefined(source.Measure) || source.Summary == null) return "Choose a valid distribution source.";
        TimeFit fit;
        try { fit = TimeFit.Validate(family, [.. seconds], false); }
        catch (FormatException ex) { return ex.Message; }
        id = Guid.NewGuid().ToString("N");
        Set(Doc with { Distributions = Doc.Distributions.Add(new(id, name, fit.Family, [.. fit.Seconds], source)) });
        return null;
    }

    public string? RenameDistribution(string id, string name)
    {
        if (Locked) return "Stop the run before renaming a distribution.";
        var fit = Doc.Distributions.FirstOrDefault(item => item.Id == id);
        if (fit == null) return "Choose an existing saved distribution.";
        name = name.Trim();
        if (DistributionNameProblem(name, id) is {} problem) return problem;
        if (fit.Name != name) Set(Doc with { Distributions = Doc.Distributions.Replace(fit, fit with { Name = name }) });
        return null;
    }

    public string? DeleteDistribution(string id)
    {
        if (Locked) return "Stop the run before deleting a distribution.";
        var fit = Doc.Distributions.FirstOrDefault(item => item.Id == id);
        if (fit == null) return "Choose an existing saved distribution.";
        var users = Doc.Elements.Where(e => SavedDistributions.IsActive(e) && e.Choice(SavedDistributions.Field) == id)
            .Select(e => e.DisplayName).ToArray();
        if (users.Length > 0) return $"'{fit.Name}' is used by {string.Join(", ", users)}. Choose other timing there before deleting it.";
        var elements = Doc.Elements.ConvertAll(e => e.Choice(SavedDistributions.Field) == id
            ? e with { Values = e.Values.Remove(SavedDistributions.Field) } : e);
        Set(Doc with { Distributions = Doc.Distributions.Remove(fit), Elements = elements });
        return null;
    }

    public string? SelectDistribution(string elementId, string? distributionId)
    {
        if (Locked) return "Stop the run before choosing a distribution.";
        if (Doc.Find(elementId) is not {} element || !SavedDistributions.IsTimingBlock(element))
            return "Choose an existing Create, Process or Station.";
        var choice = distributionId == null ? Value.Blank : Value.Choice(distributionId);
        string modeField = SavedDistributions.ModeField(element);
        if (element.Choice(modeField) == SavedDistributions.Mode && element[SavedDistributions.Field] == choice) return null;
        var updated = element with { Values = element.Values
            .SetItem(modeField, Value.Choice(SavedDistributions.Mode)).SetItem(SavedDistributions.Field, choice) };
        if (distributionId != null)
        {
            try { SavedDistributions.Resolve(Doc, updated); }
            catch (FormatException ex) { return ex.Message; }
        }
        Update(elementId, _ => updated);
        return null;
    }

    private string? DistributionNameProblem(string name, string? permittedId = null) => name.Length == 0
        ? "Enter a name for the distribution."
        : Doc.Distributions.Any(item => item.Id != permittedId && item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ? $"A saved distribution named '{name}' already exists. Enter a different name." : null;
}
