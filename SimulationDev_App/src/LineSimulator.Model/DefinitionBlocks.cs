using System.Text.Json;

namespace LineSimulator.Model;

public sealed record ModelDefinition(string Name, string Type, string Value);

/// Model-level definitions live in their placeable blocks. The tab edits the same values.
public static class DefinitionBlocks
{
    public const string Field = "definitions";
    public const string FormulaSet = "set";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool IsDefinition(string type) => type is ElementTypes.Variables or ElementTypes.Formulas;

    public static ModelDefinition[] Read(Element? element)
    {
        string text = element?.Choice(Field) ?? "";
        if (text.Length == 0) return [];
        try
        {
            var rows = JsonSerializer.Deserialize<ModelDefinition[]>(text, Json);
            if (rows == null || rows.Any(row => row is not { Name: not null, Type: not null, Value: not null }))
                throw new FormatException("Definitions must include a name, type and value for each row.");
            return rows;
        }
        catch (JsonException)
        {
            throw new FormatException("The saved definitions could not be read.");
        }
    }

    public static Value Write(ModelDefinition[] rows) => rows.Length == 0 ? Value.Blank : Value.Choice(JsonSerializer.Serialize(rows, Json));
}

internal sealed class DefinitionProblemException(string blockId, string message) : FormatException(message)
{
    internal string BlockId { get; } = blockId;
}
