namespace LineSimulator.Model;

/// Arena's Set and Advanced Set data modules, for sets of locations and of other names. Formulas read a set by place, as
/// in Arena: MEMBER(Cells, 2) gives the name of the second member, NUMMEMBERS(Cells) the number of members, and
/// MEMIDX(Cells, Entity.Station) the place of a name in the set, or 0. A Route can send each part to MEMBER(Cells, i).
public static class SetBlock
{
    public const string Members = "members", Kind = "setType", Locations = "locations", Names = "names";

    internal static readonly ElementType Type = new(ElementTypes.Set, "Set", "Flow",
        "A list of names that formulas read by place: MEMBER(Cells, 2) gives the second, NUMMEMBERS(Cells) how many there are, and "
        + "MEMIDX(Cells, Entity.Station) the place of a name, or 0. A Route can send parts to a member of a set of locations. It is not connected.",
        "M8 3c-2 0-2 1.5-2 3s0 3-2 4c2 1 2 2.5 2 4s0 3 2 3M12 3c2 0 2 1.5 2 3s0 3 2 4c-2 1-2 2.5-2 4s0 3-2 3")
    {
        IsShared = true, HasEntry = false,
        Fields = [
            new(Kind, "Its members are", FieldKind.Choice) { Options = [
                new(Names, "Names", "Any names, such as entity types."),
                new(Locations, "Locations", "Each names a Location or an Enter on the canvas.")],
                MissingValue = Value.Choice(Names), OmitWhenDefault = true,
                Arena = "Set Type Other, in the Advanced Set; for locations, a Station or an Enter of Station Type Set" },
            new(Members, "Members, one per line", FieldKind.Script) { Arena = "Members" }]
    };

    /// The members, in order. Blank lines do not count, and a name may be listed more than once.
    public static string[] Parse(Element set) => [.. set.Choice(Members).Split('\n').Select(line => line.Trim()).Where(line => line != "")];

    /// The canvas summary.
    public static string Summary(Element e)
    {
        int count = Parse(e).Length;
        bool places = e.Choice(Kind) == Locations;
        return count == 1 ? places ? "1 location" : "1 name" : $"{count} {(places ? "locations" : "names")}";
    }

    /// The set a formula names, by its name; or the reason there is none.
    internal static Element Find(ModelDoc doc, string function, string name)
    {
        string trimmed = name.Trim();
        var element = doc.Elements.FirstOrDefault(e => e.Name.Trim().Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? doc.Find(trimmed);
        return element is { Type: ElementTypes.Set } ? element
            : throw new FormatException(element != null ? $"{function}: '{element.DisplayName}' is not a Set."
                : $"{function}: there is no Set named '{trimmed}'.");
    }

    internal static void Check(ModelDoc doc, Element e, List<Fault> faults)
    {
        var members = Parse(e);
        if (members.Length == 0)
        {
            faults.Add(new(Members, "Enter the members, one per line, such as Lathe.", true));
            return;
        }
        if (e.Choice(Kind) != Locations) return;
        int line = 0;
        foreach (string raw in e.Choice(Members).Split('\n'))
        {
            line++;
            string member = raw.Trim();
            if (member == "" || doc.Elements.Any(l => ElementTypes.IsPlace(l.Type) && l.Name.Trim().Equals(member, StringComparison.OrdinalIgnoreCase))) continue;
            faults.Add(new(Members, $"Line {line}: there is no Location or Enter named {member}.", false));
            return;
        }
    }
}
