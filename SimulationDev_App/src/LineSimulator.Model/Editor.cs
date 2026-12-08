using System.Collections.Immutable;

namespace LineSimulator.Model;

/// Every change to a model goes through here, whether it comes from the mouse, the keyboard or a test.
/// A command that is refused returns the reason, and changes nothing.
public sealed partial class Editor
{
    public const string SettingsId = "settings";
    private readonly Stack<ModelDoc> undo = new(), redo = new();
    private string? mergeKey;

    public ModelDoc Doc { get; private set; } = new();
    /// Identifies the open model for unsaved editor drafts. Ordinary edits, undo, and redo preserve it.
    public long LoadRevision { get; private set; }
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool CanUndoAnimation => NextIsAnimation(undo);
    public bool CanRedoAnimation => NextIsAnimation(redo);
    /// The model is locked while it runs.
    public bool Locked { get; set; }
    public event Action? Changed;

    public void Load(ModelDoc doc)
    {
        undo.Clear();
        redo.Clear();
        mergeKey = null;
        Doc = doc;
        LoadRevision++;
        Changed?.Invoke();
    }

    public void Undo() => Step(undo, redo);
    public void Redo() => Step(redo, undo);
    private bool NextIsAnimation(Stack<ModelDoc> history) =>
        !Locked && history.TryPeek(out var next) && next.Animation != Doc.Animation && (next with { Animation = Doc.Animation }) == Doc;
    private void Step(Stack<ModelDoc> from, Stack<ModelDoc> to)
    {
        if (Locked || from.Count == 0) return;
        to.Push(Doc);
        Doc = from.Pop();
        mergeKey = null;
        Changed?.Invoke();
    }

    /// Changes with the same key in a row, such as typing in one field, are undone together.
    private void Set(ModelDoc doc, string? key = null)
    {
        if (Locked) return;
        if (key == null || key != mergeKey) undo.Push(Doc);
        mergeKey = key;
        redo.Clear();
        Doc = doc;
        Changed?.Invoke();
    }
    /// The next change is undone on its own, even if it is to the same field.
    public void EndMerge() => mergeKey = null;

    public void SetAnimation(string json)
    {
        if (Doc.Animation != json) Set(Doc with { Animation = json });
    }

    private Element Get(string id) => Doc.Find(id) ?? throw new ArgumentException($"There is no element {id}.");
    private void Update(string id, Func<Element, Element> change, string? key = null) =>
        Set(Doc with { Elements = Doc.Elements.Replace(Get(id), change(Get(id))) }, key);

    // ---------------------------------------------------------------- elements
    private Element New(string type, double x, double y)
    {
        var t = ElementTypes.Get(type);
        if (t.IsAttachment) throw new ArgumentException($"{t.Name} belongs on a station.");
        int id = 1 + Doc.Elements.Select(e => int.Parse(e.Id[1..])).DefaultIfEmpty(0).Max(), k = 1;
        while (Doc.Elements.Any(e => e.Name == $"{t.Name} {k}")) k++;
        return new($"e{id}", type, $"{t.Name} {k}", Math.Round(x), Math.Round(y))
        {
            To = [.. t.Exits.Select(_ => (string?)null)],
            // Numbers start blank, so that nothing can be mistaken for a real value.
            Values = t.Fields.ToImmutableDictionary(f => f.Key, f => f.MissingValue ??
                (f.Kind == FieldKind.Choice ? Value.Choice(f.Options[0].Code) : Value.Blank with { Unit = f.DefaultUnit }))
        };
    }

    public string? Add(string type, double x, double y)
    {
        if (Locked) return null;
        if ((type == ElementTypes.ShiftClock || DefinitionBlocks.IsDefinition(type)) && Doc.Elements.Find(e => e.Type == type) is { } existing)
            return existing.Id;
        var e = New(type, x, y);
        Set(Doc with { Elements = Doc.Elements.Add(e) });
        return e.Id;
    }

    public static bool CanInsert(string type) => ElementTypes.Get(type) is { CanBeConnectedTo: true, Exits.Length: > 0 };
    /// Adds an element in the middle of an existing connection. Its first exit leads to where the connection went.
    public string? Insert(string type, string fromId, int exit, double x, double y)
    {
        if (Locked) return null;
        var source = Get(fromId);
        var e = New(type, x, y);
        e = e with { To = e.To.SetItem(0, source.To[exit]) };
        Set(Doc with { Elements = Doc.Elements.Replace(source, source with { To = source.To.SetItem(exit, e.Id) }).Add(e) });
        return e.Id;
    }

    public void Remove(string id)
    {
        if (Locked || Doc.Find(id) is not { } gone) return;
        Set(Doc with
        {
            Animation = Doc.WithoutAnimationElement(id),
            Elements = Doc.Elements.Remove(gone).ConvertAll(e => e with
            {
                To = [.. e.To.Select(t => t == id ? null : t)],
                Values = RemoveReferences(e,id)
            })
        });
    }

    private static ImmutableDictionary<string,Value> RemoveReferences(Element e,string id)
    {
        var values = e.Values.SetItems(e.Kind.Fields.Where(f => f.Kind == FieldKind.Reference && e[f.Key].Text == id)
            .Select(f => KeyValuePair.Create(f.Key, Value.Blank)));
        if (e.MemberIds.Contains(id))
            values = values.SetItem("resourceMembers",Value.Choice(string.Join("\n",e.MemberIds.Where(member => member != id))));
        return values;
    }

    public void Move(string id, double x, double y)
    {
        if (Get(id) is var e && (e.X != Math.Round(x) || e.Y != Math.Round(y))) Update(id, _ => e with { X = Math.Round(x), Y = Math.Round(y) }, "move " + id);
    }
    public bool MoveGroup(IReadOnlyDictionary<string, (double X, double Y)> origins, double dx, double dy)
    {
        if (Locked) return false;
        bool changed = false;
        var elements = Doc.Elements.ConvertAll(e =>
        {
            if (!origins.TryGetValue(e.Id, out var origin)) return e;
            double x = origin.X + Math.Round(dx), y = origin.Y + Math.Round(dy);
            if (e.X == x && e.Y == y) return e;
            changed = true;
            return e with { X = x, Y = y };
        });
        if (changed) Set(Doc with { Elements = elements }, "move group");
        return changed;
    }
    public void SetBlockLayout(string id, BlockLayout layout)
    {
        if (!layout.IsValid) throw new ArgumentOutOfRangeException(nameof(layout));
        if (Get(id).Layout != layout) Update(id, e => e with { Layout = layout }, "layout " + id);
    }

    public void Rename(string id, string name)
    {
        if (Get(id).Name != name) Update(id, e => e with { Name = name }, "name " + id);
    }

    // ---------------------------------------------------------------- connections
    public string? Connect(string fromId, int exit, string? toId)
    {
        if (fromId == toId) return "An element cannot connect to itself.";
        if (toId != null && Doc.Find(toId) is not { Kind.CanBeConnectedTo: true }) return $"{Doc.Find(toId)?.DisplayName ?? "That"} cannot be connected to.";
        if (Get(fromId).To[exit] != toId) Update(fromId, e => e with { To = e.To.SetItem(exit, toId) });
        return null;
    }

    // ---------------------------------------------------------------- values
    public void SetValue(string id, string field, Value value)
    {
        if (id == SettingsId)
        {
            if (Doc.Settings.GetValueOrDefault(field, Value.Blank) != value) Set(Doc with { Settings = Doc.Settings.SetItem(field, value) }, $"{id} {field}");
        }
        else if (Get(id)[field] != value) Update(id, e => Reconnect(e, e with { Values = e.Values.SetItem(field, value) }), $"{id} {field}");
    }

    /// Keeps the connections when a value changes the number of exits, as for an N-way Decide: the first exits keep
    /// their places and the last one (No or Else) stays last. A Match's queues keep theirs.
    private static Element Reconnect(Element before, Element after)
    {
        int n = before.To.Length, m = after.ExitLabels.Length;
        if (n == m) return after;
        var to = new string?[m];
        // A Match's exits are its queues, in order: each keeps its connection.
        if (after.Type == ElementTypes.Match) for (int i = 0; i < Math.Min(n, m); i++) to[i] = before.To[i];
        else if (n >= 2 && m >= 2)
        {
            for (int i = 0; i < Math.Min(n, m) - 1; i++) to[i] = before.To[i];
            to[m - 1] = before.To[n - 1];
        }
        else if (n > 0 && m > 0) to[0] = before.To[0];
        return after with { To = [.. to] };
    }

    /// Adds breakdowns or changeovers to a station.
    public string? Attach(string? id, string type)
    {
        var t = ElementTypes.Get(type);
        if (Doc.Find(id) is not { Type: ElementTypes.Station } e) return $"Select a station first, or drag {t.Name} onto one.";
        if (type == ElementTypes.Breakdown ? e.Breakdowns : e.Changeovers) return $"{e.DisplayName} already has {t.Name.ToLowerInvariant()}s.";
        SetAttached(e.Id, type, true);
        return null;
    }
    public void SetAttached(string id, string type, bool on) =>
        Update(id, e => type == ElementTypes.Breakdown ? e with { Breakdowns = on } : e with { Changeovers = on });
}
