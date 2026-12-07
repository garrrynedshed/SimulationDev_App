using System.Globalization;
using System.Text.RegularExpressions;

namespace LineSimulator.Model;

/// Arena's spreadsheet view: the elements of one type in a table, one row each, with a column for each of the type's
/// fields. A field that does not apply to an element, given its other choices, has a blank cell that cannot be edited,
/// as in Arena. What is typed in a cell is read as the properties panel reads it, and each cell edit is undone on its own.
public sealed class ModuleTable
{
    /// The key of the first column, the element's name.
    public const string NameKey = "name";

    /// How a column is edited: by typing, by choosing from a list, or only in the properties panel.
    public enum Editing { Text, List, Panel }

    public sealed record Column(Field Field, string Header, Editing Editing);
    /// Applies is false when the field does not apply to the element as it is set up.
    public sealed record Cell(string Text, bool Applies);
    public sealed record Row(string Id, string Name, IReadOnlyList<Cell> Cells);

    public string Type { get; }
    public IReadOnlyList<Column> Columns { get; }
    public IReadOnlyList<Row> Rows { get; }

    public ModuleTable(ModelDoc doc, string type, CultureInfo culture)
    {
        Type = type;
        var fields = ElementTypes.Get(type).Fields;
        Columns = [.. fields.Select(f => new Column(f, Header(f), EditingOf(f)))];
        Rows = [.. doc.Elements.Where(e => e.Type == type).Select(e => new Row(e.Id, e.Name,
            [.. fields.Select(f => f.Shown(e) ? new Cell(Show(doc, e, f, culture), true) : new Cell("", false))]))];
    }

    /// The types that can have rows: every type that can be on the canvas on its own.
    public static IEnumerable<ElementType> Types => ElementTypes.All.Where(t => !t.IsAttachment);

    private static string Header(Field f) => f.Kind is FieldKind.Time || f.Suffix.Trim() == "" ? f.Label : $"{f.Label} ({f.Suffix.Trim()})";

    private static Editing EditingOf(Field f) => f.Key is "shiftSet" or "shiftMember" || f.Kind == FieldKind.Distribution ? Editing.Panel
        : f.Kind is FieldKind.Choice or FieldKind.Reference ? Editing.List : Editing.Text;

    /// The field holds a formula or other text, rather than a number with a unit.
    public static bool HoldsText(Element e, Field f) => f.Kind == FieldKind.Script
        || f.Key == "interval" && e.Choice("arrivals") is "distribution" or CreateArrivals.Formula
        || e.Choice(f.Key + "Varies") == "formula";

    /// A text field that takes several lines, such as a list of steps, rather than one formula or name.
    public static bool TakesLines(Field f) => f.Key is not ("csvFile" or "scheduleClockStart" or "statistic" or "value" or "expression" or "since"
            or "copies" or "batchBy" or "batchEntityType" or CreateArrivals.PerArrival or CreateArrivals.Max or CreateArrivals.EntityType
            or ElementTypes.StopWhen or "shiftSet" or "shiftMember")
        && !AdvancedBlocks.OneLineFields.Contains(f.Key) && f.Key != StatisticBlock.Formula
        && !FailureBlock.FormulaFields.Contains(f.Key) && f.Key != ReadWriteBlock.File && !TransferBlocks.OneLineFields.Contains(f.Key)
        && !TransporterBlocks.OneLineFields.Contains(f.Key) && !ConveyorBlocks.OneLineFields.Contains(f.Key)
        && !VariableBlocks.OneLineFields.Contains(f.Key) && !StateSetBlock.OneLineFields.Contains(f.Key)
        && !ProcessActions.OneLineFields.Contains(f.Key);

    /// The choices a list cell offers, as codes and labels. A reference can be left blank when the field allows it.
    public static IReadOnlyList<Option> Choices(ModelDoc doc, Field f) => f.Kind switch
    {
        FieldKind.Choice => f.Options,
        FieldKind.Reference => [.. f.MissingValue is { IsBlank: true } ? [new Option("", "None")] : Array.Empty<Option>(),
            .. doc.Elements.Where(e => ElementTypes.Fits(f, e)).Select(e => new Option(e.Id, e.DisplayName))],
        _ => []
    };

    /// The text a cell shows.
    public static string Show(ModelDoc doc, Element e, Field f, CultureInfo culture)
    {
        var v = e[f.Key];
        switch (f.Kind)
        {
            case FieldKind.Choice:
                return f.Options.FirstOrDefault(o => o.Code == v.Text)?.Label ?? v.Text;
            case FieldKind.Reference:
                return v.IsBlank ? "" : doc.Find(v.Text)?.DisplayName ?? v.Text;
            case FieldKind.Distribution:
                return doc.Distributions.FirstOrDefault(d => d.Id == v.Text)?.Name ?? "";
            case FieldKind.Script when f.Key == "shiftSet":
                return doc.ShiftSets.Find(s => s.Id == v.Text)?.Name ?? v.Text;
            case FieldKind.Script when f.Key == "shiftMember":
                return doc.ShiftSets.SelectMany(s => s.Members.IsDefault ? [] : s.Members.AsEnumerable()).FirstOrDefault(m => m.Id == v.Text)?.Name ?? v.Text;
            case FieldKind.Time when !HoldsText(e, f):
                return v.Number is null || v.Unit == "" ? v.Show(culture) : $"{v.Show(culture)} {v.Unit}";
            default:
                // Formulas use a decimal point whatever the culture, as in the properties panel.
                return v.Show(HoldsText(e, f) ? CultureInfo.InvariantCulture : culture);
        }
    }

    private static readonly Regex Units = new($@"^(.*?)\s*(?<![A-Za-z])({string.Join("|", ElementTypes.SecondsPerUnit.Keys)})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// The value that a cell's text gives, read as the properties panel reads it. A number that is not a number is kept
    /// as typed, and the checks say what is wrong, as in the panel. Throws when the text names nothing it can be.
    public static Value Read(ModelDoc doc, Element e, Field f, string text, CultureInfo culture)
    {
        string typed = text.Trim();
        switch (f.Kind)
        {
            case FieldKind.Choice or FieldKind.Reference:
                if (typed == "" && f.Kind == FieldKind.Reference && f.MissingValue is { IsBlank: true }) return Value.Blank;
                var choices = Choices(doc, f);
                var chosen = choices.FirstOrDefault(o => o.Label.Trim().Equals(typed, StringComparison.OrdinalIgnoreCase))
                    ?? choices.FirstOrDefault(o => o.Code != "" && o.Code.Equals(typed, StringComparison.OrdinalIgnoreCase));
                if (chosen != null) return Value.Choice(chosen.Code);
                if (f.Kind == FieldKind.Reference && !choices.Any(o => o.Code != ""))
                    throw new FormatException($"Add a {ElementTypes.Get(f.ReferenceTo).Name} to the canvas, then choose it here.");
                throw new FormatException($"Choose one of: {string.Join(", ", choices.Select(o => o.Label))}.");
            case FieldKind.Distribution:
                throw new FormatException("Choose a saved distribution in the properties panel.");
            case FieldKind.Script when f.Key is "shiftSet" or "shiftMember":
                throw new FormatException("Choose the shift set and its shifts in the properties panel.");
        }
        if (HoldsText(e, f)) return new(null, f.Kind == FieldKind.Script && TakesLines(f) ? text.Replace("\r\n", "\n").Trim('\n') : typed,
            f.Kind == FieldKind.Script ? "" : "s");
        string unit = e[f.Key].Unit;
        if (f.Kind == FieldKind.Time && Units.Match(typed) is { Success: true } m)
        {
            typed = m.Groups[1].Value;
            unit = ElementTypes.SecondsPerUnit.Keys.First(u => u.Equals(m.Groups[2].Value, StringComparison.OrdinalIgnoreCase));
        }
        if (f.Kind == FieldKind.Time && unit == "") unit = f.DefaultUnit;
        return Value.Parse(typed, unit, culture);
    }

    /// Puts what was typed in a cell into the model, as one change that Undo takes back on its own. Returns null, or why
    /// it was not taken.
    public static string? Apply(Editor editor, string id, string key, string text, CultureInfo culture)
    {
        if (editor.Locked) return "Stop the run before changing the model.";
        if (editor.Doc.Find(id) is not { } e) return "That element is no longer in the model.";
        editor.EndMerge();
        try
        {
            if (key == NameKey) editor.Rename(id, text.Trim());
            else
            {
                var f = e.Kind.Fields.FirstOrDefault(f => f.Key == key) ?? throw new FormatException($"{e.Kind.Name} has no field {key}.");
                if (!f.Shown(e)) throw new FormatException($"\"{f.Label}\" does not apply to {e.DisplayName} as it is set up.");
                editor.SetValue(id, key, Read(editor.Doc, e, f, text, culture));
            }
            return null;
        }
        catch (FormatException ex) { return ex.Message; }
        finally { editor.EndMerge(); }
    }

    /// Puts a choice from a list cell into the model, by its code, as one change that Undo takes back on its own. Returns
    /// null, or why it was not taken.
    public static string? Choose(Editor editor, string id, string key, string code)
    {
        if (editor.Locked) return "Stop the run before changing the model.";
        if (editor.Doc.Find(id) is not { } e) return "That element is no longer in the model.";
        if (e.Kind.Fields.FirstOrDefault(f => f.Key == key) is not { } f || !f.Shown(e) || f.Kind is not (FieldKind.Choice or FieldKind.Reference))
            return $"{e.DisplayName} has no list to choose from here.";
        if (!Choices(editor.Doc, f).Any(o => o.Code == code)) return "That choice is no longer available.";
        editor.EndMerge();
        editor.SetValue(id, key, Value.Choice(code));
        editor.EndMerge();
        return null;
    }

    /// Adds a row: an element of the type, placed on the canvas below the others. Returns its Id, or null while the model
    /// is locked.
    public static string? AddRow(Editor editor, string type)
    {
        var elements = editor.Doc.Elements;
        double x = elements.Select(e => e.X).DefaultIfEmpty(60).Min(), y = elements.Select(e => e.Y).DefaultIfEmpty(-55).Max() + 120;
        return editor.Add(type, x, y);
    }
}
