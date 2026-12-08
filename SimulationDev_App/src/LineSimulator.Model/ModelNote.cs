using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace LineSimulator.Model;

/// Text on the model canvas. It has no simulation behavior.
public sealed record ModelNote(string Id, double X, double Y, double Width, string Text)
{
    public const double MinWidth = 160, MaxWidth = 1600;
    public const int MaxTextLength = 8000;
    internal bool IsValid => !string.IsNullOrWhiteSpace(Id) && double.IsFinite(X) && double.IsFinite(Y) &&
        Width is >= MinWidth and <= MaxWidth && Text.Length <= MaxTextLength;

    internal static ImmutableList<ModelNote> Read(JsonArray data)
    {
        var notes = ImmutableList.CreateBuilder<ModelNote>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in data)
        {
            var item = entry!.AsObject();
            var note = new ModelNote((string)item["id"]!, (double)item["x"]!, (double)item["y"]!,
                (double)item["width"]!, (string)item["text"]!);
            if (!note.IsValid || !ids.Add(note.Id)) throw new FormatException("Invalid model note.");
            notes.Add(note);
        }
        return notes.ToImmutable();
    }

    internal static JsonArray Write(IEnumerable<ModelNote> notes) => new([.. notes.Select(note => new JsonObject
    {
        ["id"] = note.Id, ["x"] = note.X, ["y"] = note.Y, ["width"] = note.Width, ["text"] = note.Text
    })]);
}

public sealed partial class Editor
{
    public string? AddModelNote(double x, double y)
    {
        if (Locked) return null;
        var note = new ModelNote(Guid.NewGuid().ToString("N"), Math.Round(x), Math.Round(y), 360, "Model note");
        if (!note.IsValid) return null;
        Set(Doc with { Notes = Doc.Notes.Add(note) });
        return note.Id;
    }

    public void UpdateModelNote(ModelNote note, string edit)
    {
        if (Locked || !note.IsValid || Doc.FindNote(note.Id) is not { } original || original == note) return;
        Set(Doc with { Notes = Doc.Notes.Replace(original, note) }, $"note {edit} {note.Id}");
    }

    public void RemoveModelNote(string id)
    {
        if (Doc.FindNote(id) is { } note) Set(Doc with { Notes = Doc.Notes.Remove(note) });
    }
}
