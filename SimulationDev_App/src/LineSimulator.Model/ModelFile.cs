using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LineSimulator.Model;

/// The file cannot be opened. The message is for the user.
public sealed class ModelFileException(string message) : Exception(message);

/// Model files are JSON. Numbers are stored independently of the PC's regional format, and times with their unit.
/// Reading is strict: a file that is not fully understood is refused, never partly loaded.
/// "simulation" holds the model inputs. The optional "animation" payload carries the separately authored scene.
public static class ModelFile
{
    public const int Version = 1;
    private const string Format = "line-simulator-model";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(ModelDoc doc)
    {
        var root = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["simulation"] = new JsonObject
            {
                ["run"] = new JsonObject(ElementTypes.SettingsFields.Where(f => f.MissingValue == null ||
                    doc.Settings.GetValueOrDefault(f.Key,f.MissingValue.Value) != f.MissingValue.Value)
                    .Select(f => KeyValuePair.Create(f.Key, WriteValue(f, doc.Settings[f.Key])))) { ["seed"] = doc.Seed },
                ["elements"] = new JsonArray([.. doc.Elements.Select(WriteElement)])
            }
        };
        if (doc.ShiftSets.Count > 0) root["simulation"]!["shiftSets"] = ShiftSet.Write(doc.ShiftSets);
        if (!doc.Distributions.IsEmpty) root["simulation"]!["distributions"] = SavedDistributions.Write(doc.Distributions);
        var canvas = new JsonObject();
        foreach (var e in doc.Elements.Where(e => e.Layout != BlockLayout.Default))
            canvas[e.Id] = new JsonObject { ["autoFit"] = e.Layout.AutoFit, ["width"] = e.Layout.Width, ["height"] = e.Layout.Height };
        if (canvas.Count > 0) root["canvas"] = canvas;
        var animation = doc.Animation == null ? null : JsonNode.Parse(doc.Animation);
        if (doc.Notes.Count > 0)
        {
            var envelope = animation as JsonObject ?? new JsonObject();
            if (animation != null && animation is not JsonObject) envelope["originalAnimation"] = animation;
            envelope["modelNotes"] = ModelNote.Write(doc.Notes);
            animation = envelope;
        }
        if (animation != null) root["animation"] = animation;
        return root.ToJsonString(Indented);
    }

    private static JsonNode WriteElement(Element e)
    {
        var o = new JsonObject { ["id"] = e.Id, ["type"] = e.Type, ["name"] = e.Name, ["x"] = e.X, ["y"] = e.Y };
        if (e.Type == ElementTypes.Station) { o["breakdowns"] = e.Breakdowns; o["changeovers"] = e.Changeovers; }
        o["values"] = new JsonObject(e.Kind.Fields.Where(f =>
            (f.Key is not ("staffingSchedule" or "shiftSet" or "shiftMember" or "hourStart" or "hourEnd" or SavedDistributions.Field) || !e[f.Key].IsBlank)
            && !(f.OmitWhenDefault && e[f.Key] == f.MissingValue))
            .Select(f => KeyValuePair.Create(f.Key, WriteValue(f, e[f.Key]))));
        o["to"] = new JsonArray([.. e.To.Select(t => (JsonNode?)t)]);
        return o;
    }

    /// In a number field, a JSON string is text that is not a number yet.
    private static JsonNode? WriteValue(Field f, Value v)
    {
        JsonNode? n = v.Number is { } x ? JsonValue.Create(x) : v.Text == "" ? null : JsonValue.Create(v.Text);
        return f.Units != null ? new JsonObject { ["value"] = n, ["unit"] = v.Unit } : n;
    }

    public static ModelDoc Read(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root || (string?)root["format"] != Format) throw new ModelFileException("This is not a Line simulator model.");
            int version = (int)root["version"]!;
            if (version > Version)
                throw new ModelFileException($"This model was saved by a newer version of the application (file version {version}; this one reads up to {Version}). Update the application to open it.");
            if (version < 1) throw Damaged("file version");
            Only(root, "format", "version", "simulation", "animation", "canvas");
            var simulation = root["simulation"]!.AsObject();
            Only(simulation, "run", "elements", "shiftSets", "distributions");
            var run = simulation["run"]!.AsObject();
            Only(run, [.. ElementTypes.SettingsFields.Select(f => f.Key), "seed"]);
            var animation = root["animation"];
            ImmutableList<ModelNote> notes = [];
            if (animation is JsonObject envelope && envelope.TryGetPropertyValue("modelNotes", out var noteData))
            {
                notes = ModelNote.Read(noteData!.AsArray());
                envelope.Remove("modelNotes");
                animation = envelope.Count == 0 ? null : envelope.Count == 1 && envelope.ContainsKey("originalAnimation")
                    ? envelope["originalAnimation"] : envelope;
            }
            var doc = new ModelDoc
            {
                Seed = (int)run["seed"]!,
                ShiftSets = simulation.TryGetPropertyValue("shiftSets", out var sets) ? ShiftSet.Read(sets) : [],
                Distributions = SavedDistributions.Read(simulation["distributions"]),
                Animation = animation?.ToJsonString(),
                Notes = notes,
                    Settings = ElementTypes.SettingsFields.ToImmutableDictionary(f => f.Key, f => run.ContainsKey(f.Key)
                        ? ReadValue(f,run[f.Key]) : f.MissingValue ?? ReadValue(f,null)),
                Elements = [.. simulation["elements"]!.AsArray().Select(e => ReadElement(e!.AsObject()))]
            };
            if (doc.Elements.DistinctBy(e => e.Id).Count() != doc.Elements.Count) throw Damaged("two elements have the same id");
            if (root["canvas"] is { } canvas)
            {
                var layouts = new Dictionary<string, BlockLayout>();
                foreach (var (id, entry) in canvas.AsObject())
                {
                    var item = entry!.AsObject();
                    Only(item, "autoFit", "width", "height");
                    var layout = new BlockLayout((bool)item["autoFit"]!, (double?)item["width"], (double?)item["height"]);
                    if (!layout.IsValid) throw Damaged("canvas dimensions");
                    layouts.Add(id, layout);
                }
                doc = doc with { Elements = doc.Elements.ConvertAll(e => layouts.Remove(e.Id, out var layout) ? e with { Layout = layout } : e) };
                if (layouts.Count > 0) throw Damaged("unknown canvas element");
            }
            foreach (var e in doc.Elements)
                foreach (string to in e.To.OfType<string>())
                    if (to == e.Id || doc.Find(to) is not { Kind.CanBeConnectedTo: true }) throw Damaged($"connection from {e.DisplayName}");
            return doc;
        }
        catch (JsonException) { throw new ModelFileException("This is not a Line simulator model."); }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or FormatException or ArgumentException or OverflowException)
        {
            throw Damaged("part of it is missing or wrong");
        }
    }

    private static ModelFileException Damaged(string what) => new($"This model file is damaged ({what}). Nothing was opened.");
    private static void Only(JsonObject o, params string[] known)
    {
        if (o.FirstOrDefault(p => !known.Contains(p.Key)).Key is { } extra) throw Damaged($"unknown entry \"{extra}\"");
    }

    private static Element ReadElement(JsonObject o)
    {
        Only(o, "id", "type", "name", "x", "y", "breakdowns", "changeovers", "values", "to");
        string id = (string)o["id"]!, type = (string)o["type"]!;
        if (!ElementTypes.Exists(type)) throw Damaged($"unknown element type \"{type}\"");
        if (id.Length is < 2 or > 9 || id[0] != 'e' || !id.Skip(1).All(char.IsAsciiDigit)) throw Damaged("element id");
        var kind = ElementTypes.Get(type);
        var values = o["values"]!.AsObject();
        Only(values, [.. kind.Fields.Select(f => f.Key)]);
        var to = o["to"]!.AsArray();
        bool station = type == ElementTypes.Station;
        var element = new Element(id, type, o["name"]!.GetValue<string>(), (double)o["x"]!, (double)o["y"]!)
        {
            Breakdowns = station && (bool)o["breakdowns"]!,
            Changeovers = station && (bool)o["changeovers"]!,
            Values = kind.Fields.ToImmutableDictionary(f => f.Key, f => values.ContainsKey(f.Key) ? ReadValue(f, values[f.Key]) : f.MissingValue ?? (f.Key switch
            {
                "firstArrival" or "resourceMode" => Value.Choice(f.Options[0].Code),
                "resourceMembers" => Value.Blank,
                _ => throw Damaged($"no \"{f.Key}\"")
            })),
            To = [.. to.Select(t => (string?)t)]
        };
        if (element.To.Length != element.ExitLabels.Length) throw Damaged("connections");
        return element;
    }

    private static Value ReadValue(Field f, JsonNode? n)
    {
        string unit = "";
        if (f.Units != null)
        {
            var o = n!.AsObject();
            Only(o, "value", "unit");
            unit = (string)o["unit"]!;
            if (!f.Units.ContainsKey(unit)) throw Damaged($"unknown unit \"{unit}\"");
            n = o["value"];
        }
        if (n == null) return new(null, "", unit);
        bool isText = n.GetValueKind() == JsonValueKind.String;
        if (f.Kind is FieldKind.Choice or FieldKind.Reference or FieldKind.Distribution && !isText) throw Damaged(f.Key);
        return isText ? new(null, (string)n!, unit) : new((double)n, "", unit);
    }

    public static void Save(ModelDoc doc, string path)
    {
        // Written next to the old file first, so that a failure halfway cannot destroy it.
        string temporary = path + ".saving";
        File.WriteAllText(temporary, Write(doc));
        File.Move(temporary, path, true);
    }
    public static ModelDoc Open(string path) => Read(File.ReadAllText(path));

    public static ModelDoc OpenSample()
    {
        using var reader = new StreamReader(typeof(ModelFile).Assembly.GetManifestResourceStream("five-station-line.model")!);
        return Read(reader.ReadToEnd());
    }
}
