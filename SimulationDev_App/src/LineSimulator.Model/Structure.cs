using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LineSimulator.Model;

/// The model without names, positions and the order in which it was built. Two models with the same elements, values
/// and connections get the same Signature and the same keys, and therefore exactly the same results.
/// Results refer to elements by key, such as "station 3".
public sealed class Structure
{
    private readonly Dictionary<string, string> keyOf = [];
    private readonly Dictionary<string, Element> byKey = [];
    private readonly Dictionary<string, string> cameFrom = []; // element Id to the Id it was first reached from
    /// Elements that take part in a run, in flow order.
    public IReadOnlyList<Element> InOrder { get; }
    public string Signature { get; }
    public string KeyOf(string id) => keyOf[id];
    /// The element of a key. An element built as several engine elements, such as an Enter, names the others after its own
    /// key, as in "enter 1/unload".
    public Element? ByKey(string key) => byKey.GetValueOrDefault(key)
        ?? (key.IndexOf('/') is > 0 and var slash ? byKey.GetValueOrDefault(key[..slash]) : null);

    public Structure(ModelDoc doc)
    {
        // A reference left blank that may be blank, as a Resource's state set, leads nowhere.
        IEnumerable<string?> Next(Element e) => e.To.Concat(e.ShownFields.Where(f => f.Kind == FieldKind.Reference
                && !(f.MissingValue is { IsBlank: true } && e[f.Key].IsBlank))
            .Select(f => doc.Find(e[f.Key].Text)?.Id)).Concat(e.Cyclic ? e.MemberIds : []).Concat(ResourceFields.AdditionalIds(e))
            .Concat(TransferBlocks.NamedLocations(doc, e)).Concat(TransporterBlocks.NamedLocations(doc, e))
            .Concat(ConveyorBlocks.NamedLocations(doc, e));

        // Counting what leads to each element tells apart models whose Creates look alike from where they stand.
        var leadIn = doc.Elements.SelectMany(Next).OfType<string>().CountBy(id => id).ToDictionary();

        string Walk(Element start, List<Element> order)
        {
            var text = new StringBuilder();
            var number = order.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i);
            var todo = new Stack<(Element? Element, string? From)>([(start, null)]);
            while (todo.TryPop(out var t))
            {
                if (t.Element is not { } e) { text.Append('-'); continue; }
                if (number.TryGetValue(e.Id, out int seen)) { text.Append('#').Append(seen); continue; }
                number[e.Id] = order.Count;
                order.Add(e);
                if (t.From != null) cameFrom.TryAdd(e.Id, t.From);
                text.Append('(').Append(e.Type).Append(e.Breakdowns ? "+b" : "").Append(e.Changeovers ? "+c" : "").Append('<').Append(leadIn.GetValueOrDefault(e.Id));
                var timing = SavedDistributions.ForSignature(doc, e);
                foreach (var f in timing.ShownFields.Where(f => f.Kind != FieldKind.Reference && !LegacyDefault(timing, f)))
                    text.Append('|').Append(f.Key switch
                    {
                        "additionalResources" => ResourceFields.AdditionalUnitSignature(e),
                        "shiftMember" => "clock shift",
                        _ => Text(f, timing[f.Key])
                    });
                text.Append(')');
                // Pushed in reverse, so that the first exit is followed first.
                foreach (string? id in Enumerable.Reverse(Next(e).ToList())) todo.Push((doc.Find(id), e.Id));
            }
            return text.ToString();
        }

        var order = new List<Element>();
        var signature = new StringBuilder();
        var creates = doc.Elements.Where(e => e.Type == ElementTypes.Create).ToList();
        if (creates.Count > 1 && doc.Elements.Any(e => e.Type == CollectionBlock.Key))
        {
            // Observer placement and output names must not change which Create or station gets each random stream.
            var observers = doc.Elements.Where(e => e.Type == CollectionBlock.Key).ToDictionary(e => e.Id);
            string? Beyond(string? id)
            {
                var seen = new HashSet<string>();
                while (id != null && observers.TryGetValue(id, out var observer))
                {
                    if (!seen.Add(id)) return null;
                    id = observer.To[0];
                }
                return id;
            }
            var flow = new Structure(doc with { Elements = [.. doc.Elements.Where(e => e.Type != CollectionBlock.Key)
                .Select(e => e with { To = [.. e.To.Select(Beyond)] })] });
            creates = [.. flow.InOrder.Where(e => e.Type == ElementTypes.Create).Select(e => doc.Find(e.Id)!)];
        }
        else creates = creates.OrderBy(e => Walk(e, []), StringComparer.Ordinal).ToList();
        cameFrom.Clear();
        foreach (var create in creates) signature.Append(Walk(create, order));
        // Sequences list the locations that parts are routed to, and parts name their sequence, so its name counts.
        foreach (var sequence in doc.Elements.Where(e => e.Type == ElementTypes.Sequence)
                     .OrderBy(e => Walk(e, []), StringComparer.Ordinal).ThenBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            signature.Append(Walk(sequence, order)).Append("name:").Append(sequence.Name.Trim().ToUpperInvariant());
        // Formulas name sets, and read their members by place.
        foreach (var set in doc.Elements.Where(e => e.Type == ElementTypes.Set)
                     .OrderBy(e => Walk(e, []), StringComparer.Ordinal).ThenBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            signature.Append(Walk(set, order)).Append("name:").Append(set.Name.Trim().ToUpperInvariant());
        // Locations that only a formula sends parts to.
        foreach (var location in doc.Elements.Where(e => ElementTypes.IsPlace(e.Type) && !order.Contains(e))
                     .OrderBy(e => Walk(e, []), StringComparer.Ordinal))
            signature.Append(Walk(location, order));
        // A Route can send parts to a location by its name, and formulas can read Entity.Station.
        foreach (var location in order.Where(e => ElementTypes.IsPlace(e.Type)))
            signature.Append("|location:").Append(location.Name.Trim().ToUpperInvariant());
        // Standalone resources also have scheduled capacity and measurable idle time.
        foreach (var resource in doc.Elements.Where(e => e.Type == ElementTypes.Resource && !order.Contains(e))
                     .OrderBy(e => Walk(e, []), StringComparer.Ordinal))
            signature.Append(Walk(resource, order));
        // Statistics stand alone too. Their names are what the results call them.
        foreach (var statistic in doc.Elements.Where(e => e.Type == ElementTypes.Statistic)
                     .OrderBy(e => Walk(e, []), StringComparer.Ordinal).ThenBy(StatisticBlock.NameOf, StringComparer.OrdinalIgnoreCase))
            signature.Append(Walk(statistic, order)).Append("name:").Append(StatisticBlock.NameOf(statistic).ToUpperInvariant());
        // Failures, in the order of the resources they fail.
        foreach (var failure in doc.Elements.Where(e => e.Type == ElementTypes.Failure)
                     .OrderBy(e => doc.Find(e.Choice(FailureBlock.Resource)) is { } resource ? order.IndexOf(resource) : -1)
                     .ThenBy(e => Walk(e, []), StringComparer.Ordinal))
            signature.Append(Walk(failure, order));
        foreach (var f in ElementTypes.SettingsFields)
        {
            var value = doc.Settings.GetValueOrDefault(f.Key,f.MissingValue ?? Value.Blank);
            if (f.MissingValue != value) signature.Append('|').Append(Text(f,value));
        }
        foreach (var element in doc.Elements.Where(e => DefinitionBlocks.IsDefinition(e.Type)).OrderBy(e => e.Type))
        {
            if (element[DefinitionBlocks.Field].IsBlank) continue;
            signature.Append('|').Append(element.Type).Append(':').Append(JsonSerializer.Serialize(element.Choice(DefinitionBlocks.Field)));
            if (element.Type != ElementTypes.Formulas) continue;
            try
            {
                foreach (var row in DefinitionBlocks.Read(element).Where(row => row.Type != DefinitionBlocks.FormulaSet))
                {
                    SignElementReferences(row.Value);
                    SignUtilizationReferences(row.Value);
                }
            }
            catch (FormatException) { } // Checker reports the malformed saved definitions.
        }
        // A qualified formula reference can bind differently after an element is renamed.
        // Include the resolved target in the signature, including for names not reached from a Create.
        foreach (var e in order)
        {
            string formula = e.Type == ElementTypes.Assign ? e.Choice("lines")
                : e.Type == ElementTypes.Decide && e.Choice("decideMode") == "formula" ? e.Choice("condition")
                : e.Type == ElementTypes.Decide && e.Choice("decideMode") == DecideBranches.Condition ? e.Choice("conditions")
                : e.Type == ElementTypes.Create && e.Choice("arrivals") == CreateArrivals.Formula ? e.Choice("interval")
                : e.Choice("cycleVaries") == "formula" ? e.Choice("cycle")
                : e.Choice("workVaries") == "formula" ? e.Choice("work") : "";
            formula += "\n" + e.Choice("priority");
            foreach (var f in e.ShownFields.Where(f => f.Kind == FieldKind.Time && f.Key is not ("work" or "cycle") && e.Choice(f.Key + "Varies") == "formula"))
                formula += "\n" + e.Choice(f.Key);
            foreach (string field in new[] { "value", "expression", "since", "copies", "batchBy", CreateArrivals.PerArrival, CreateArrivals.Max })
                formula += "\n" + e.Choice(field);
            if (AdvancedBlocks.Uses(e) || TransferBlocks.Uses(e) || TransporterBlocks.Uses(e) || ConveyorBlocks.Uses(e) || VariableBlocks.Uses(e)
                || EnterLeaveBlocks.Uses(e) || e.Type is ElementTypes.Statistic or ElementTypes.Failure)
                foreach (var f in e.ShownFields.Where(f => f.Kind == FieldKind.Script)) formula += "\n" + e.Choice(f.Key);
            SignElementReferences(formula);
            if (e.Type == CollectionBlock.Key) formula += "\n" + e.Choice("columns");
            SignUtilizationReferences(formula);
        }
        // The stop condition can name elements too.
        if (doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank) is { IsBlank: false } stop)
        {
            SignElementReferences(stop.Text);
            SignUtilizationReferences(stop.Text);
        }
        void SignElementReferences(string formula)
        {
            foreach (System.Text.RegularExpressions.Match reference in System.Text.RegularExpressions.Regex.Matches(formula, @"\b([a-zA-Z_][a-zA-Z0-9_]*)\.(?:state|count|busy|capacity)\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                string name = reference.Groups[1].Value;
                var target = doc.Find(name) ?? doc.Elements.FirstOrDefault(item => item.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
                signature.Append('|').Append(target == null ? -1 : order.IndexOf(target));
            }
        }
        void SignUtilizationReferences(string formula)
        {
            foreach (System.Text.RegularExpressions.Match reference in ResourceUtilization.Reference.Matches(formula))
            {
                var target = ResourceUtilization.Find(doc, reference.Groups[1].Value.Replace("\"\"", "\""));
                signature.Append("|util:").Append(target == null ? -1 : order.IndexOf(target));
            }
        }
        if (ShiftSet.Active(doc) is { } shiftSet && !shiftSet.Members.IsDefault)
        {
            var members = shiftSet.Members.OrderBy(member => member.StartMinute).ThenBy(member => member.EndMinute).ToArray();
            signature.Append("|shiftClock:").Append(JsonSerializer.Serialize(members.Select(member => new { member.Name, member.StartMinute, member.EndMinute })));
            foreach (var decide in order.Where(e => e.Type == ElementTypes.Decide && e.Choice("decideMode") == "shift"))
                signature.Append('|').Append(Array.FindIndex(members, member => member.Id == decide.Choice("shiftMember")));
        }
        Signature = signature.Append('|').Append(doc.Seed).ToString();
        InOrder = order;
        // Numbered within each type, so that adding a buffer does not change the random numbers of the stations.
        var count = new Dictionary<string, int>();
        foreach (var e in order)
        {
            string key = $"{e.Type} {count[e.Type] = count.GetValueOrDefault(e.Type) + 1}";
            keyOf[e.Id] = key;
            byKey[key] = e;
        }
    }

    private static string Text(Field f, Value v) => v.Number is not { } n ? "?" + v.Text
        : (f.Units != null ? n * f.Units[v.Unit] : n).ToString("R", CultureInfo.InvariantCulture);

    private static bool LegacyDefault(Element element, Field field) =>
        field.Key == ElementTypes.BatchMaximumWait && element[field.Key].IsBlank ||
        field.MissingValue is {} value && (element[field.Key] == value || !element.Values.ContainsKey(field.Key));

    /// True if parts pass "before" on their first way to "element", so that a move from "element" to "before" goes back.
    public bool IsBefore(Element before, Element element)
    {
        for (string? id = element.Id; id != null; id = cameFrom.GetValueOrDefault(id)) if (id == before.Id) return true;
        return false;
    }
}
