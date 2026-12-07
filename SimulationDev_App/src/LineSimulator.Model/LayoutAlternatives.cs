using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LineSimulator.Model;

/// A protected baseline is the embedded study's current assignment. Each alternative stores only overrides.
public sealed record LayoutAlternative(string Id,string Name,Dictionary<string,string> Assignments,string[] Pins,
    string Source = "manual",bool Archived = false,bool? ProvedOptimal = null);

public sealed record LayoutAlternatives(int Version, LayoutStudy Study, LayoutAlternative[] Alternatives, string? ActiveId = null)
{
    public static LayoutAlternatives Start(LayoutStudy study) => new(1,study,[]);
    [JsonIgnore] public LayoutAlternative? Active => Alternatives.FirstOrDefault(a=>a.Id==ActiveId);

    public static LayoutAlternatives Read(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > LayoutStudy.MaxFileBytes)
            throw new FormatException("A layout alternatives file must be 1 MiB or smaller.");
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("Supply a layout study or alternatives object.");
            if (!json.RootElement.TryGetProperty("study",out _)) return Start(LayoutStudy.Read(text));
            var document = JsonSerializer.Deserialize<LayoutAlternatives>(text,LayoutStudy.Format)
                ?? throw new FormatException("Supply a layout alternatives object.");
            document.Validate();
            return document;
        }
        catch (JsonException ex) { throw new FormatException($"Invalid layout alternatives JSON at {ex.Path ?? "$"}: {ex.Message}",ex); }
    }

    public string Write()
    {
        Validate();
        var text = JsonSerializer.Serialize(this,LayoutStudy.Format);
        if (Encoding.UTF8.GetByteCount(text) > LayoutStudy.MaxFileBytes)
            throw new FormatException("A layout alternatives file must be 1 MiB or smaller.");
        return text;
    }

    public void Validate()
    {
        if (Version != 1 || Study == null || Study.Departments == null || Study.Slots == null ||
            Alternatives is not { Length: <= 100 })
            throw new FormatException("Supply a version 1 alternatives document with one study and up to 100 alternatives.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) { "Baseline" };
        var departments = Study.Departments.Where(d=>d!=null).Select(d=>d.Id).ToHashSet(StringComparer.Ordinal);
        var movable = Study.Departments.Where(d=>d!=null&&!d.Fixed).Select(d=>d.Id).ToHashSet(StringComparer.Ordinal);
        var slots = Study.Slots.Where(s=>s!=null).Select(s=>s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var option in Alternatives)
        {
            if (option == null || string.IsNullOrWhiteSpace(option.Id) || !ids.Add(option.Id) ||
                string.IsNullOrWhiteSpace(option.Name) || !names.Add(option.Name.Trim()) ||
                option.Assignments == null || option.Pins == null || option.Source is not ("manual" or "solver"))
                throw new FormatException("Each alternative needs a unique ID and name, assignment overrides, pins and a recognized source.");
            if (option.Assignments.Any(p=>!departments.Contains(p.Key)||!slots.Contains(p.Value)) ||
                option.Pins.Distinct().Count()!=option.Pins.Length || option.Pins.Any(id=>!movable.Contains(id)))
                throw new FormatException($"'{option.Name}' references an unknown slot, department, or movable pin.");
            if (Study.Departments.Any(d=>d is { Fixed:true } && option.Assignments.TryGetValue(d.Id,out var slot) && slot!=d.CurrentSlot))
                throw new FormatException($"'{option.Name}' moves a protected department.");
        }
        if (ActiveId != null && !ids.Contains(ActiveId)) throw new FormatException("The selected alternative does not exist in this file.");
    }

    public LayoutAlternatives Put(LayoutAlternative option) => this with
    {
        Alternatives = Alternatives.Any(a=>a.Id==option.Id)
            ? Alternatives.Select(a=>a.Id==option.Id?option:a).ToArray() : [..Alternatives,option]
    };

    public LayoutStudy SearchStudy(LayoutAlternative? option)
    {
        if (option == null) return Study;
        if (Study.Departments.Any(d=>d.Fixed && option.Assignments.TryGetValue(d.Id,out var slot) && slot!=d.CurrentSlot))
            throw new FormatException($"'{option.Name}' moves a protected department.");
        var pins = option.Pins.ToHashSet(StringComparer.Ordinal);
        return Study with { Departments = Study.Departments.Select(d=>d with
        {
            CurrentSlot = option.Assignments.GetValueOrDefault(d.Id,d.CurrentSlot),
            Fixed = d.Fixed || pins.Contains(d.Id)
        }).ToArray() };
    }

    public LayoutAlternatives ApproveFootprint(string departmentId, LayoutSlot candidate)
    {
        var department = Study.Departments.FirstOrDefault(d=>d.Id==departmentId);
        if (department is not { Fixed:false }) throw new FormatException("Choose a movable department to approve a new footprint.");
        if (Study.Slots.Any(s=>s.Id==candidate.Id)) throw new FormatException("The footprint ID is already in the study.");
        // A previously unrestricted department should not silently acquire other departments' new footprints.
        string[] originalSlots = Study.Slots.Select(s=>s.Id).ToArray();
        var updated = Study.Departments.Select(d=>
        {
            if (d.Fixed) return d;
            string[] approved = d.AllowedSlots is { Length:>0 } allowed ? allowed : originalSlots;
            return d with { AllowedSlots = d.Id==departmentId ? [..approved,candidate.Id] : approved };
        }).ToArray();
        return this with
        {
            Study = Study with { Slots = [..Study.Slots,candidate], Departments = updated },
            Alternatives = Alternatives.Select(a=>a with { ProvedOptimal = null }).ToArray()
        };
    }
}
