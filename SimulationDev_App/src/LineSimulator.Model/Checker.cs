using System.Globalization;

namespace LineSimulator.Model;

/// <param name="Field">Field key, "name", "to0", "to1", "in", or "" for none.</param>
/// <param name="Missing">Not filled in yet, as opposed to wrong.</param>
public sealed record Fault(string Field, string Fix, bool Missing)
{
    /// Which entry of a Data collection block is wrong, from 1. 0 for other faults.
    public int Entry { get; init; }
}
/// <param name="Id">Element, Editor.SettingsId, or null for the model as a whole.</param>
public sealed record Problem(string? Id, string Name, IReadOnlyList<Fault> Faults);

/// Finds everything that must be fixed before a model can run.
public static class Checker
{
    public static List<Problem> Check(ModelDoc doc, string? csvDirectory = null)
    {
        var problems = new List<Problem>();
        DefinitionProblemException? definitionProblem = null;
        var entered = doc.Elements.SelectMany(e => e.To).OfType<string>().Concat(doc.Elements.SelectMany(e => TransferBlocks.Destinations(doc, e))).ToHashSet();
        var reached = Reached(doc);
        // Places where no part arrives: for transporter units only, or on a conveyor's path only.
        var placesOnly = TransporterBlocks.UnitPlaces(doc);
        placesOnly.UnionWith(ConveyorBlocks.BeltPlaces(doc));
        placesOnly.ExceptWith(entered);
        var names = doc.Elements.Select(e => e.Name.Trim().ToUpperInvariant()).CountBy(n => n).ToDictionary();
        bool hasCreate = doc.Elements.Any(e => e.Type == ElementTypes.Create);
        int clockCount = doc.Elements.Count(e => e.Type == ElementTypes.ShiftClock);
        var activeShiftSet = ShiftSet.Active(doc);

        ModelFormulas? formulas = null;
        try
        {
            formulas = new(doc, new(doc.Seed,0), new Structure(doc));
            formulas.ValidateNamedFormulas();
        }
        catch (DefinitionProblemException ex) { definitionProblem = ex; formulas = null; }
        catch (FormatException ex) { problems.Add(new(Editor.SettingsId,"Run settings",[new("declarations", ex.Message,false)])); }
        try { formulas?.CheckExpressions(); }
        catch (FormatException ex) { problems.Add(new(Editor.SettingsId,"Run settings",[new("declarations", ex.Message,false)])); }
        int clockStart = 0;
        try { clockStart = ResourceFields.ClockStart(doc); }
        catch (FormatException ex) { problems.Add(new(Editor.SettingsId,"Run settings",[new("scheduleClockStart",ex.Message,false)])); }
        try { formulas?.StopWhen(); }
        catch (FormatException ex) { problems.Add(new(Editor.SettingsId, "Run settings", [new(ElementTypes.StopWhen, ex.Message, false)])); }
        var capacities = new Dictionary<string,int>();
        var staffingFaults = new Dictionary<string,Fault>();
        foreach (var resource in doc.Elements.Where(e => e.Type == ElementTypes.Resource))
        {
            if (resource["count"].Number is not {} count || count < 0 || count > 1_000_000 || count != Math.Floor(count)) continue;
            try
            {
                int peak = ResourceFields.Staffing(resource,clockStart)?.MaximumUnits ?? (int)count;
                if (peak > 0) capacities[resource.Id] = peak;
            }
            catch (FormatException ex) { staffingFaults[resource.Id] = new("staffingSchedule",ex.Message,false); }
        }
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in doc.Elements)
        {
            var faults = new List<Fault>();
            if (definitionProblem?.BlockId == e.Id) faults.Add(new(DefinitionBlocks.Field, definitionProblem.Message, false));
            if (e.Type == ElementTypes.ShiftClock)
            {
                if (clockCount > 1) faults.Add(new("shiftSet", "Keep only one Shift Clock in the model.", false));
                if (activeShiftSet == null) faults.Add(new("shiftSet", "Choose a shift set for the Shift Clock.", e["shiftSet"].IsBlank));
                else
                {
                    try { activeShiftSet.Day(); }
                    catch (FormatException ex) { faults.Add(new("shiftSet", ex.Message, false)); }
                }
            }
            if (e.Type == ElementTypes.Decide && e.Choice("decideMode") is "shift" or "hour")
            {
                if (activeShiftSet == null || clockCount != 1)
                    faults.Add(new("decideMode", "Configure a Shift Clock to use this branch mode.", true));
                else if (e.Choice("decideMode") == "shift" && !activeShiftSet.Members.IsDefault &&
                    !activeShiftSet.Members.Any(member => member.Id == e.Choice("shiftMember")))
                    faults.Add(new("shiftMember", "Choose a shift from the active set.", e["shiftMember"].IsBlank));
                if (e.Choice("decideMode") == "hour" && e["hourStart"].Number is double start && e["hourEnd"].Number == start)
                    faults.Add(new("hourEnd", "Choose different start and end hours.", false));
            }
            if (staffingFaults.TryGetValue(e.Id,out var staffingFault)) faults.Add(staffingFault);
            if (e.Cyclic)
            {
                var members = e.MemberIds;
                if (members.Length == 0 || members.Distinct().Count() != members.Length)
                    faults.Add(new("resourceMembers","Choose at least one member and list each only once.",false));
                foreach (string id in members)
                    if (doc.Find(id) is not { Type: ElementTypes.Resource })
                        faults.Add(new("resourceMembers",$"Member '{id}' must reference a Resource.",false));
            }
            CheckResources(doc,e,capacities,faults);
            if (e.Type == CollectionBlock.Key) CollectionBlock.Check(e, formulas, csvDirectory, destinations, faults);
            if (e.Type == ElementTypes.Record) RecordBlock.Check(doc, e, formulas, faults);
            if (AdvancedBlocks.Uses(e)) AdvancedBlocks.Check(e, formulas, faults);
            if (e.Type == ElementTypes.Statistic) StatisticBlock.Check(doc, e, formulas, faults);
            if (e.Type == ElementTypes.Failure) FailureBlock.Check(e, formulas, faults);
            if (e.Type == ElementTypes.StateSet) StateSetBlock.Check(e, faults);
            if (e.Type == ElementTypes.Set) SetBlock.Check(doc, e, faults);
            if (e.Type is ElementTypes.Seize or ElementTypes.Process) StateSetBlock.CheckState(doc, e, faults);
            if (e.Type == ElementTypes.ReadWrite) ReadWriteBlock.Check(e, formulas, csvDirectory, faults);
            if (TransferBlocks.Uses(e)) TransferBlocks.Check(doc, e, formulas, faults);
            if (TransporterBlocks.Uses(e)) TransporterBlocks.Check(doc, e, formulas, faults);
            if (ConveyorBlocks.Uses(e)) ConveyorBlocks.Check(doc, e, formulas, faults);
            if (EnterLeaveBlocks.Uses(e)) EnterLeaveBlocks.Check(doc, e, formulas, faults);
            if (VariableBlocks.Uses(e)) VariableBlocks.Check(doc, e, formulas, faults);
            if (e.Name.Trim() == "") faults.Add(new("name", "Enter a name.", true));
            else if (names[e.Name.Trim().ToUpperInvariant()] > 1) faults.Add(new("name", "Another element has the same name. Give each its own.", false));
            foreach (var f in e.ShownFields)
            {
                try
                {
                    if (f.Key is "shiftSet" or "shiftMember") continue; // Catalog references are validated above.
                    if (f.Key == ElementTypes.BatchMaximumWait && e[f.Key].IsBlank) continue;
                    if (e.Type == ElementTypes.Record && f.Kind == FieldKind.Script) continue; // RecordBlock.Check above.
                    if ((AdvancedBlocks.Uses(e) || TransferBlocks.Uses(e) || TransporterBlocks.Uses(e) || ConveyorBlocks.Uses(e) || VariableBlocks.Uses(e)
                            || EnterLeaveBlocks.Uses(e)
                            || e.Type is ElementTypes.Statistic or ElementTypes.Failure or ElementTypes.ReadWrite)
                        && f.Kind == FieldKind.Script)
                        continue; // Checked above.
                    if (f.Kind == FieldKind.Distribution)
                    {
                        if (e[f.Key].IsBlank) faults.Add(new(f.Key, "Choose a saved distribution.", true));
                        else SavedDistributions.Resolve(doc, e);
                    }
                    else if (f.Key == "interval" && e.Choice("arrivals") == "distribution") TimeFit.ParseArrival(e["interval"],1);
                    else if (f.Key == "interval" && e.Choice("arrivals") == CreateArrivals.Formula)
                    {
                        if (e[f.Key].IsBlank) faults.Add(new(f.Key, "Enter the time between arrivals, as a formula in seconds.", true));
                        else formulas?.ArrivalGap(e, e.Id, 1);
                    }
                    else if (f.Key == CreateArrivals.ScheduleField)
                    {
                        if (e[f.Key].IsBlank) faults.Add(new(f.Key, "Enter the arrivals per hour for each period of the day, such as 08:00-17:00 20.", true));
                        else CreateArrivals.PerHourByMinute(e);
                    }
                    else if (f.Key == CreateArrivals.PerArrival) formulas?.PerArrival(e, e.Id);
                    else if (f.Key == CreateArrivals.Max) formulas?.MaxArrivals(e, e.Id);
                    else if (f.Key is CreateArrivals.EntityType or "batchEntityType")
                    {
                        if (e.Choice(f.Key).Contains('"')) faults.Add(new(f.Key, "Enter the type as plain text, without quotes, such as Rush.", false));
                    }
                    else if (f.Key == "lines") formulas?.Assign(e,e.Id);
                    else if (f.Key == "condition" || f.Key == "priority" && !e[f.Key].IsBlank) formulas?.Numeric(e, e.Id, f.Key);
                    else if (f.Key == "chances") DecideBranches.Chances(e);
                    else if (f.Key == "copies" && !e[f.Key].IsBlank) formulas?.Numeric(e, e.Id, f.Key);
                    else if (f.Key == "batchBy")
                    {
                        if (e[f.Key].Text.Trim() == "") faults.Add(new(f.Key, "Enter the value that parts in one batch must share, such as Entity.Type.", true));
                        else formulas?.Reader(e[f.Key].Text.Trim());
                    }
                    else if (f.Key == "conditions")
                    {
                        var lines = DecideBranches.Lines(e);
                        if (lines.Length == 0) faults.Add(new(f.Key, "Enter the condition for at least one branch, one per line.", true));
                        for (int i = 0; i < lines.Length; i++) formulas?.Numeric($"Condition {i + 1}", lines[i], e.Id);
                    }
                    else if (f.Key == "startTimeAttribute") formulas?.ServiceStart(e);
                    else if (f.Key == ProcessActions.SetIndex)
                    {
                        string index = e.Choice(f.Key).Trim();
                        int count = e.MemberIds.Length;
                        if (index == "") faults.Add(new(f.Key, "Enter the member's place in the list, such as 2, or a formula that gives it, such as an attribute.", true));
                        else if (double.TryParse(index, NumberStyles.Float, CultureInfo.InvariantCulture, out double place)
                            && (place != Math.Floor(place) || place < 1 || place > count) && count > 0)
                            faults.Add(new(f.Key, count == 1 ? "The set has one member, so its place is 1." : $"The set has members 1 to {count}.", false));
                        else formulas?.Numeric(e, e.Id, f.Key);
                    }
                    else if (f.Key == ProcessActions.SaveAttribute) formulas?.SaveMember(e);
                    else if (f.Kind == FieldKind.Time && e.Choice(f.Key+"Varies") == "formula")
                    {
                        if (e[f.Key].Show(CultureInfo.InvariantCulture).Trim() == "") faults.Add(new(f.Key, $"Enter the formula for \"{f.Label}\", such as TRIA(5, 8, 12).", true));
                        else formulas?.Duration(e,e.Id,f.Key,1);
                    }
                    else
                    {
                        var limits = f.Key == "count" && !string.IsNullOrWhiteSpace(e.Choice("staffingSchedule"))
                            ? f with { Min = 0, Label = "Always available" } : f;
                        if (CheckField(doc,limits,e.Values.GetValueOrDefault(f.Key,f.MissingValue ?? Value.Blank)) is {} fault)
                            faults.Add(fault);
                    }
                }
                catch (FormatException ex) { faults.Add(new(f.Key,ex.Message,false)); }
            }
            // A place for transporter units only, or on a conveyor's path only, where no part arrives, needs no connections.
            bool placeOnly = placesOnly.Contains(e.Id);
            for (int i = 0; i < e.To.Length; i++)
                if (e.To[i] == null && !placeOnly && e.ExitLabels.ElementAtOrDefault(i) is var exit)
                    faults.Add(new($"to{i}", string.IsNullOrEmpty(exit) ? "Connect it to the next element." : $"Connect \"{exit}\" to the next element.", true));
            if (e.Kind.CanBeConnectedTo && !placeOnly)
            {
                if (!entered.Contains(e.Id)) faults.Add(new("in", "Connect an element to it.", true));
                else if (hasCreate && !reached.Contains(e.Id)) faults.Add(new("in", "No parts can reach it. Connect it to the rest of the model.", true));
            }
            // A limit on arrivals keeps the supply of parts finite.
            if (faults.Count == 0 && e.Type == ElementTypes.Create && e.Choice("arrivals") == ElementTypes.Always && CreateArrivals.Unlimited(e) && NothingHoldsBack(doc, e))
                faults.Add(new("arrivals", "No station limits how fast these parts enter. Put a Station first, or choose \"At random times\".", false));
            if (faults.Count == 0 && e.Type == ElementTypes.Travel && e.Choice("travelTimeVaries") != "formula" && RouteBlock.Seconds(e) == null)
                faults.Add(new(RouteBlock.Speed, "The trip must take between one microsecond and 1,000,000 h. Change the distance or the speed.", false));
            if (ProcessActions.Seizes(e) && ProcessActions.HighestFirst(e) && e["priority"].IsBlank)
                faults.Add(new("priority", "Enter the priority formula, so that the part with the highest value can go first.", true));
            if (faults.Count > 0) problems.Add(new(e.Id, e.DisplayName, faults));
        }
        if (doc.Elements.Count > 0)
        {
            if (!hasCreate) problems.Add(new(null, "Model", [new("", "Add a Create, where parts enter.", true)]));
            if (!doc.Elements.Any(e => e.Type == ElementTypes.Dispose && e.Choice("countAs") == ElementTypes.Output))
                problems.Add(new(null, "Model", [new("", "Add a Dispose that counts its parts as output.", true)]));
        }
        var settings = ElementTypes.SettingsFields.Select(f => CheckField(doc,f,doc.Settings.GetValueOrDefault(f.Key,f.MissingValue ?? Value.Blank)))
            .OfType<Fault>().ToList();
        if (settings.Count > 0) problems.Add(new(Editor.SettingsId, "Run settings", settings));
        return problems;
    }

    private static void CheckResources(ModelDoc doc, Element element, IReadOnlyDictionary<string,int> capacities, List<Fault> faults)
    {
        if (element.Type is not (ElementTypes.Process or ElementTypes.Seize or ElementTypes.TrySeize or ElementTypes.Release)
            || !ProcessActions.UsesResource(element)) return;
        string resource = element.Choice("resource");
        if (!element.Cyclic && doc.Find(resource) is { Type: ElementTypes.Resource } primary &&
            element["units"].Number is {} units && capacities.TryGetValue(resource,out int peak) && units > peak)
            faults.Add(new("units",$"'{primary.DisplayName}' never has {units:0} units available at once.",false));
        if (element.Type != ElementTypes.Process || element["additionalResources"].IsBlank) return;
        try
        {
            var used = element.Cyclic ? element.MemberIds.ToHashSet() : new HashSet<string>([resource]);
            foreach (var (id, required) in ResourceFields.AdditionalRequests(element))
            {
                if (!used.Add(id))
                    faults.Add(new("additionalResources", $"'{id}' was already requested. List each resource once.", false));
                else if (doc.Find(id) is not { Type: ElementTypes.Resource } pool)
                    faults.Add(new("additionalResources", $"'{id}' does not identify a Resource.", false));
                else if (capacities.TryGetValue(id,out int poolPeak) && poolPeak < required)
                    faults.Add(new("additionalResources",$"'{pool.DisplayName}' never has {required} units available at once.",false));
            }
        }
        catch (FormatException ex) { faults.Add(new("additionalResources", ex.Message, false)); }
    }

    private static Fault? CheckField(ModelDoc doc, Field f, Value v)
    {
        if (f.Kind == FieldKind.Script) return null;
        string label = f.Label.ToLowerInvariant();
        if (f.Kind == FieldKind.Choice) return f.Options.Any(o => o.Code == v.Text) ? null : new(f.Key, $"Choose \"{label}\".", true);
        if (f.Kind == FieldKind.Reference)
        {
            // A reference that is blank when missing can stay blank, as a Resource's state set.
            if (v.IsBlank && f.MissingValue is { IsBlank: true }) return null;
            string name = ElementTypes.Get(f.ReferenceTo).Name;
            return doc.Find(v.Text) is { } target && ElementTypes.Fits(f, target) ? null
                : new(f.Key, doc.Elements.Any(e => ElementTypes.Fits(f, e)) ? $"Choose a {name}." : $"Add a {name} to the canvas, then choose it here.", true);
        }
        string unit = f.Units != null ? v.Unit : f.Suffix;
        if (v.IsBlank) return new(f.Key, $"Enter \"{label}\" in {unit}.", true);
        string? rule = null;
        if (v.Number is { } n && n > f.Max && f.Kind != FieldKind.Percent) rule = $"{f.Max:N0} or less";
        else if (f.Kind == FieldKind.Time && f.Key is TransferBlocks.RouteTime or EnterLeaveBlocks.Unload or EnterLeaveBlocks.Load)
        {
            // A route can take no time, as Arena's Connect, and so can loading and unloading.
            if (v.Number is not >= 0) rule = "0 or more";
        }
        else if (f.Units != null)
        {
            if (v.Number is not > 0) rule = "a number above 0";
            else if (f.Kind == FieldKind.Time)
            {
                double minimum = f.Key is RouteBlock.Time or ElementTypes.BatchMaximumWait ? 1e-6 : 0.001;
                if (v.Number * ElementTypes.SecondsPerUnit[v.Unit] < minimum)
                    rule = minimum == 1e-6 ? "one microsecond or more" : "0.001 s or more";
            }
        }
        else if (v.Number is not { } m || m < f.Min || m > f.Max || f.Kind == FieldKind.Whole && m != Math.Floor(m))
            rule = f.Kind == FieldKind.Percent ? "a number from 0 to 100"
                : f.Key == "repeats" ? "a whole number from 1 to 1000"
                : f.Kind == FieldKind.Whole ? $"a whole number, {f.Min:0} or more"
                : f.Min == 0 ? "0 or more" : $"{f.Min} or more";
        return rule == null ? null : new(f.Key, $"\"{label}\": enter {rule}.", false);
    }

    private static HashSet<string> Reached(ModelDoc doc)
    {
        var seen = new HashSet<string>();
        var todo = new Stack<Element>(doc.Elements.Where(e => e.Type == ElementTypes.Create));
        while (todo.TryPop(out var e))
            foreach (var next in e.To.Concat(TransferBlocks.Destinations(doc, e)).Select(doc.Find).OfType<Element>().Where(n => seen.Add(n.Id))) todo.Push(next);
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
                if (next.Type is ElementTypes.Buffer or ElementTypes.Decide or ElementTypes.Assign or CollectionBlock.Key or ElementTypes.Record
                    or ElementTypes.Batch or ElementTypes.Separate or ElementTypes.Signal or ElementTypes.Search or ElementTypes.Remove
                    or ElementTypes.Pickup or ElementTypes.Dropoff or ElementTypes.ReadWrite or ElementTypes.StartConveyor or ElementTypes.StopConveyor)
                    todo.Push(next);
            }
        return true;
    }
}
