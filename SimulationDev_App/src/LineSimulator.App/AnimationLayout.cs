using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using LineSimulator.Model;

namespace LineSimulator.App;

// Coordinates are percentages of the floor plan. Model elements keep their IDs across renames.
internal sealed record AnimationPoint(double X, double Y);
internal sealed record AnimationItem(string Id, string Label, string Symbol, AnimationPoint Position,
    string? ElementId = null, string? Image = null, bool AnchorOnly = false);
internal sealed record AnimationPath(string Id, string Label, AnimationPoint[] Points, string? TravelId = null);
internal sealed record FloorArea(string Id, string Name, AnimationPoint First, AnimationPoint Second);
internal sealed record FloorWall(string Id, AnimationPoint Start, AnimationPoint End);
internal sealed record FloorOpening(string Id, string WallId, double Position);
internal sealed record EdObjectBindings(string BedResourceId, string BedAnchorId, string ScanProcessId,
    string BloodProcessId, string WalkInSourceId, string AmbulanceSourceId);
internal sealed record AnimationLayout
{
    public EdObjectBindings? EdObjects { get; init; }
    public InspectionChartBinding? InspectionChart { get; init; }
    public int Version { get; init; } = 1;
    public AnimationItem[] Items { get; init; } = [];
    public AnimationPath[] Paths { get; init; } = [];
    public string? FloorPlan { get; init; }
    public double FloorOpacity { get; init; } = 1;
    public double? PlanAspectRatio { get; init; }
    public double? PlanWidthMeters { get; init; }
    public bool SnapGrid { get; init; }
    public bool SnapGeometry { get; init; }
    public FloorArea[] Areas { get; init; } = [];
    public FloorWall[] Walls { get; init; } = [];
    public FloorOpening[] Openings { get; init; } = [];
    public string? DefaultEntityImage { get; init; }
    public Dictionary<string,string> SourceImages { get; init; } = [];

    internal static AnimationLayout Read(string? json)
    {
        if (json == null) return new();
        if (JsonNode.Parse(json) is not JsonObject root) throw new InvalidDataException("This animation format is read-only.");
        if (root["workspace2d"] is not { } data) return new();
        var layout = data.Deserialize<AnimationLayout>() ?? throw new InvalidDataException("Missing animation layout.");
        if (layout.Version != 1) throw new InvalidDataException("This animation was saved by a different version.");
        if (layout.InspectionChart is { } chart &&
            (string.IsNullOrWhiteSpace(chart.ElementId) || string.IsNullOrWhiteSpace(chart.Formula)))
            throw new InvalidDataException("The animation contains an incomplete inspection chart binding.");
        static bool Valid(AnimationPoint? p) => p is { X: >= 0 and <= 100, Y: >= 0 and <= 100 };
        if (layout.Items == null || layout.Paths == null || layout.SourceImages == null ||
            layout.Items.Any(i => i == null || string.IsNullOrEmpty(i.Id) || !Valid(i.Position)) ||
            layout.Paths.Any(p => p == null || string.IsNullOrEmpty(p.Id) || p.Points == null || p.Points.Length < 2 || p.Points.Any(v => !Valid(v))) ||
            layout.Items.Select(i => i.Id).Concat(layout.Paths.Select(p => p.Id)).Distinct().Count() != layout.Items.Length + layout.Paths.Length)
            throw new InvalidDataException("The animation contains invalid positions or duplicate object IDs.");
        var bindings = layout.Paths.Select(p => p.TravelId).OfType<string>().ToArray();
        if (bindings.Any(string.IsNullOrWhiteSpace) || bindings.Distinct().Count() != bindings.Length ||
            layout.SourceImages.Any(p => string.IsNullOrWhiteSpace(p.Key) || string.IsNullOrEmpty(p.Value)))
            throw new InvalidDataException("The animation has an invalid Route binding or source picture.");
        if (layout.FloorOpacity is not (>= 0 and <= 1) ||
            layout.PlanAspectRatio is {} ratio && (!double.IsFinite(ratio) || ratio <= 0) ||
            layout.PlanWidthMeters is {} width && (!double.IsFinite(width) || width <= 0 || layout.PlanAspectRatio == null) ||
            layout.Areas == null || layout.Walls == null || layout.Openings == null ||
            layout.Areas.Any(a => a == null || string.IsNullOrWhiteSpace(a.Id) || string.IsNullOrWhiteSpace(a.Name) ||
                !Valid(a.First) || !Valid(a.Second) || a.First.X == a.Second.X || a.First.Y == a.Second.Y) ||
            layout.Walls.Any(w => w == null || string.IsNullOrWhiteSpace(w.Id) || !Valid(w.Start) || !Valid(w.End) || w.Start == w.End) ||
            layout.Openings.Any(o => o == null || string.IsNullOrWhiteSpace(o.Id) || o.Position is not (> 0 and < 1) ||
                !layout.Walls.Any(w => w.Id == o.WallId)))
            throw new InvalidDataException("The animation contains invalid floor plan geometry or scale.");
        var geometryIds = layout.Areas.Select(a => a.Id).Concat(layout.Walls.Select(w => w.Id)).Concat(layout.Openings.Select(o => o.Id)).ToArray();
        if (geometryIds.Distinct().Count() != geometryIds.Length)
            throw new InvalidDataException("The animation contains duplicate floor plan object IDs.");
        return layout;
    }

    internal string Write(string? previous)
    {
        var root = previous == null ? new JsonObject() : JsonNode.Parse(previous)!.AsObject();
        root["workspace2d"] = JsonSerializer.SerializeToNode(this);
        return root.ToJsonString();
    }

    internal AnimationLayout Put(AnimationItem item) => this with
    { Items = [.. Items.Where(i => i.Id != item.Id), item] };

    internal static string Embed(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > 8_388_608) throw new InvalidDataException("Choose a PNG or JPEG image up to 8 MiB.");
        byte[] bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        string encoded = Convert.ToBase64String(bytes);
        Decode(encoded);
        return encoded;
    }

    internal static BitmapSource Decode(string encoded)
    {
        if (encoded.Length > 11_184_812) throw new InvalidDataException("Embedded image exceeds 8 MiB.");
        using var stream = new MemoryStream(Convert.FromBase64String(encoded));
        var decoder = BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder)) throw new InvalidDataException("Choose a PNG or JPEG image.");
        if ((long)decoder.Frames[0].PixelWidth * decoder.Frames[0].PixelHeight > 32_000_000)
            throw new InvalidDataException("Choose an image of 32 megapixels or less.");
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = Math.Min(1600,decoder.Frames[0].PixelWidth);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
