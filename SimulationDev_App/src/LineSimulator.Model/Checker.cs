namespace LineSimulator.Model;

/// <param name="Field">Field key, "name", "to0", "to1", "in", or "" for none.</param>
/// <param name="Missing">Not filled in yet, as opposed to wrong.</param>
public sealed record Fault(string Field, string Fix, bool Missing);
/// <param name="Id">Element, Editor.SettingsId, or null for the model as a whole.</param>
public sealed record Problem(string? Id, string Name, IReadOnlyList<Fault> Faults);

/// Finds everything that must be fixed before a model can run.
public static class Checker
{
    public static List<Problem> Check(ModelDoc doc, string? csvDirectory = null)
    {
        var problems = new List<Problem>();
        var entered = doc.Elements.SelectMany(e => e.To).OfType<string>().ToHashSet();
        var reached = Reached(doc);
        var names = doc.Elements.Select(e => e.Name.Trim().ToUpperInvariant()).CountBy(n => n).ToDictionary();
        bool hasCreate = doc.Elements.Any(e => e.Type == ElementTypes.Create);

        ModelFormulas? formulas = null;
        try { formulas = new(doc, new(doc.Seed,0), new Structure(doc)); }
        catch (FormatException ex) { problems.Add(new(Editor.SettingsId,"Run settings",[new("declarations", ex.Message,false)])); }
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in doc.Elements)
        {
            var faults = new List<Fault>();
            if (e.Cyclic)
            {
                var members = e.MemberIds;
                if (members.Length == 0 || members.Distinct().Count() != members.Length)
                    faults.Add(new("resourceMembers","Choose at least one member and list each only once.",false));
                foreach (string id in members)
                    if (doc.Find(id) is not { Type: ElementTypes.Resource } member || member["count"].Number != 1)
                        faults.Add(new("resourceMembers",$"Member '{id}' must reference a Resource with capacity 1.",false));
            }
            if (e.Type == CollectionBlock.Key) CollectionBlock.Check(e, formulas, csvDirectory, destinations, faults);
            if (e.Name.Trim() == "") faults.Add(new("name", "Enter a name.", true));
            else if (names[e.Name.Trim().ToUpperInvariant()] > 1) faults.Add(new("name", "Another element has the same name. Give each its own.", false));
            foreach (var f in e.ShownFields)
            {
                try
                {
                    if (f.Key == "interval" && e.Choice("arrivals") == "distribution") TimeFit.ParseArrival(e["interval"],1);
                    else if (f.Key == "lines") formulas?.Assign(e,e.Id);
                    else if (f.Key is "work" or "cycle" && e.Choice(f.Key+"Varies") == "formula")
                        formulas?.Duration(e,e.Id,f.Key,1);
                    else if (CheckField(doc,f,e[f.Key]) is {} fault) faults.Add(fault);
                }
                catch (FormatException ex) { faults.Add(new(f.Key,ex.Message,false)); }
            }
            for (int i = 0; i < e.To.Length; i++)
                if (e.To[i] == null) faults.Add(new($"to{i}", e.Kind.Exits[i] == "" ? "Connect it to the next element." : $"Connect \"{e.Kind.Exits[i]}\" to the next element.", true));
            if (e.Kind.CanBeConnectedTo)
            {
                if (!entered.Contains(e.Id)) faults.Add(new("in", "Connect an element to it.", true));
                else if (hasCreate && !reached.Contains(e.Id)) faults.Add(new("in", "No parts can reach it. Connect it to the rest of the model.", true));
            }
            if (faults.Count == 0 && e.Type == ElementTypes.Create && e.Choice("arrivals") == ElementTypes.Always && NothingHoldsBack(doc, e))
                faults.Add(new("arrivals", "No station limits how fast these parts enter. Put a Station first, or choose \"At random times\".", false));
            if (faults.Count > 0) problems.Add(new(e.Id, e.DisplayName, faults));
        }
        if (doc.Elements.Count > 0)
        {
            if (!hasCreate) problems.Add(new(null, "Model", [new("", "Add a Create, where parts enter.", true)]));
            if (!doc.Elements.Any(e => e.Type == ElementTypes.Dispose && e.Choice("countAs") == ElementTypes.Output))
                problems.Add(new(null, "Model", [new("", "Add a Dispose that counts its parts as output.", true)]));
        }
        var settings = ElementTypes.SettingsFields.Select(f => CheckField(doc, f, doc.Settings[f.Key])).OfType<Fault>().ToList();
        if (settings.Count > 0) problems.Add(new(Editor.SettingsId, "Run settings", settings));
        return problems;
    }

    private static Fault? CheckField(ModelDoc doc, Field f, Value v)
    {
        if (f.Kind == FieldKind.Script) return null;
        string label = f.Label.ToLowerInvariant();
        if (f.Kind == FieldKind.Choice) return f.Options.Any(o => o.Code == v.Text) ? null : new(f.Key, $"Choose \"{label}\".", true);
        if (f.Kind == FieldKind.Reference)
        {
            string name = ElementTypes.Get(f.ReferenceTo).Name;
            return doc.Find(v.Text)?.Type == f.ReferenceTo ? null
                : new(f.Key, doc.Elements.Any(e => e.Type == f.ReferenceTo) ? $"Choose a {name}." : $"Add a {name} to the canvas, then choose it here.", true);
        }
        string unit = f.Kind == FieldKind.Time ? v.Unit : f.Suffix;
        if (v.IsBlank) return new(f.Key, $"Enter \"{label}\" in {unit}.", true);
        string? rule = null;
        if (v.Number is { } n && n > f.Max && f.Kind != FieldKind.Percent) rule = $"{f.Max:N0} or less";
        else if (f.Kind == FieldKind.Time)
        {
            if (v.Number is not > 0) rule = "a number above 0";
            else
            {
                double minimum = f.Key == "travelTime" ? 1e-6 : 0.001;
                if (v.Number * ElementTypes.SecondsPerUnit[v.Unit] < minimum)
                    rule = f.Key == "travelTime" ? "one microsecond or more" : "0.001 s or more";
            }
        }
        else if (v.Number is not { } m || m < f.Min || m > f.Max || f.Kind == FieldKind.Whole && m != Math.Floor(m))
            rule = f.Kind == FieldKind.Percent ? "a number from 0 to 100"
                : f.Key == "repeats" ? "a whole number from 1 to 1000"
                : f.Kind == FieldKind.Whole ? "a whole number, 1 or more"
                : f.Min == 0 ? "0 or more" : $"{f.Min} or more";
        return rule == null ? null : new(f.Key, $"\"{label}\": enter {rule}.", false);
    }

    private static HashSet<string> Reached(ModelDoc doc)
    {
        var seen = new HashSet<string>();
        var todo = new Stack<Element>(doc.Elements.Where(e => e.Type == ElementTypes.Create));
        while (todo.TryPop(out var e))
            foreach (var next in e.To.Select(doc.Find).OfType<Element>().Where(n => seen.Add(n.Id))) todo.Push(next);
        return seen;
    }

    /// True if an endless supply of parts would pour into the model at once, because no way out of the Create leads to a station first.
    private static bool NothingHoldsBack(ModelDoc doc, Element create)
    {
        var seen = new HashSet<string>();
        var todo = new Stack<Element>([create]);
        while (todo.TryPop(out var e))
            foreach (var next in e.To.Select(doc.Find).OfType<Element>().Where(n => seen.Add(n.Id)))
            {
                if (next.Type == ElementTypes.Station) return false;
                if (next.Type is ElementTypes.Buffer or ElementTypes.Decide or ElementTypes.Assign or CollectionBlock.Key) todo.Push(next);
            }
        return true;
    }
}
