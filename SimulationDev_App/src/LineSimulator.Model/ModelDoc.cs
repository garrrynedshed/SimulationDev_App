using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;

namespace LineSimulator.Model;

/// What the user entered in one field. Number is null when it is blank or not a number; Text then keeps what was typed.
public readonly record struct Value(double? Number, string Text = "", string Unit = "")
{
    public static readonly Value Blank = new(null);
    public static Value Choice(string code) => new(null, code);
    public bool IsBlank => Number == null && Text == "";

    /// Reads a number in the user's own format. Thousands separators are refused, because "1,500" could mean 1.5 or 1500.
    public static Value Parse(string text, string unit, CultureInfo culture) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, culture, out double n)
            ? new(n, "", unit) : new(null, text.Trim(), unit);
    public string Show(CultureInfo culture) => Number is { } n ? ShowNumber(n, culture) : Text;
    public static string ShowNumber(double n, CultureInfo culture) => n.ToString("0.###############", culture);
}

/// One element on the canvas. Immutable, so undo only has to keep earlier versions of the model.
public sealed record Element(string Id, string Type, string Name, double X, double Y)
{
    public BlockLayout Layout { get; init; } = BlockLayout.Default;
    public ImmutableDictionary<string, Value> Values { get; init; } = ImmutableDictionary<string, Value>.Empty;
    /// Where each exit leads, as an element Id.
    public ImmutableArray<string?> To { get; init; } = [];
    public bool Breakdowns { get; init; }
    public bool Changeovers { get; init; }

    /// Uses a set of resources. Only a Process that seizes, works and releases can.
    public bool Cyclic => Type == ElementTypes.Process && Choice("resourceMode") == "cyclic" && ProcessActions.Of(this) == ProcessActions.SeizeDelayRelease;
    public string[] MemberIds => Choice("resourceMembers").Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    public ElementType Kind => ElementTypes.Get(Type);
    /// One label per exit, "" for an unnamed one. Its length is the number of connections the element needs.
    public string[] ExitLabels => ElementTypes.ExitsOf(this);
    public IEnumerable<Field> ShownFields => Kind.Fields.Where(f => f.Shown(this));
    public Value this[string key] => Values.GetValueOrDefault(key, Value.Blank);
    public string Choice(string key) => this[key].Text;
    public double Number(string key) => this[key].Number ?? throw new InvalidOperationException($"{Name} has no value for {key}.");
    public double Seconds(string key) => Number(key) * ElementTypes.SecondsPerUnit[this[key].Unit];
    public string DisplayName => Name.Trim() is { Length: > 0 } n ? n : "Unnamed " + Kind.Name;
}

public sealed record ModelDoc
{
    public ImmutableList<Element> Elements { get; init; } = [];
    public ImmutableList<ShiftSet> ShiftSets { get; init; } = [];
    public ImmutableArray<SavedDistribution> Distributions { get; init; } = [];
    public ImmutableDictionary<string, Value> Settings { get; init; } = ImmutableDictionary<string, Value>.Empty
        .Add("declarations", Value.Blank).Add("scheduleClockStart", Value.Blank).Add("hours", new(80)).Add("warmup", new(8)).Add("repeats", new(20)).Add(ElementTypes.StopWhen, Value.Blank);
    public int Seed { get; init; } = 1;
    /// Animation artwork and placement, stored separately from simulation inputs.
    public string? Animation { get; init; }
    public ImmutableList<ModelNote> Notes { get; init; } = [];

    internal string? WithoutAnimationElement(string id)
    {
        if (Animation == null || JsonNode.Parse(Animation) is not JsonObject root ||
            root["workspace2d"] is not JsonObject layout || layout["Version"]?.ToJsonString() != "1" ||
            layout["Items"] is not JsonArray items) return Animation;
        var placed = items.OfType<JsonObject>().Where(i => i["ElementId"]?.ToString() == id).ToArray();
        bool changed = layout["SourceImages"] is JsonObject sources && sources.Remove(id);
        if (layout["Paths"] is JsonArray paths)
            foreach (var path in paths.OfType<JsonObject>().Where(p => p["TravelId"]?.ToString() == id))
                changed |= path.Remove("TravelId");
        if (placed.Length == 0 && !changed) return Animation;
        foreach (var item in placed) items.Remove(item);
        return root.ToJsonString();
    }

    public Element? Find(string? id) => id == null ? null : Elements.Find(e => e.Id == id);
    public ModelNote? FindNote(string? id) => id == null ? null : Notes.Find(note => note.Id == id);
    public double Setting(string key) => Settings[key].Number!.Value;
}
