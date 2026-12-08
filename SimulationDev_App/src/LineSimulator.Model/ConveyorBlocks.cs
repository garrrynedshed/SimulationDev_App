using System.Globalization;
using LineSimulator.Engine;

namespace LineSimulator.Model;

/// Arena's conveyors: the Conveyor and Segment data modules, and the Access, Convey and Exit modules.
public static class ConveyorBlocks
{
    public const string Belt = "conveyor", Segments = "segments", Speed = "speed", CellSize = "cellSize", Kind = "conveyorType", Cells = "cells";
    public const string NonAccumulating = "nonAccumulating", Accumulating = "accumulating";
    /// Whether a conveyor runs at the start of each repeat, or waits for a Start.
    public const string Status = "status", Running = "running", Stopped = "stopped";
    /// Fields that hold one formula on one line.
    public static readonly string[] OneLineFields = [Cells];

    internal static Field BeltField() =>
        new(Belt, "Conveyor", FieldKind.Reference) { ReferenceTo = ElementTypes.Conveyor, Arena = "Conveyor Name" };
    internal static Field CellsField() =>
        new(Cells, "Cells each part takes (formula; blank: 1)", FieldKind.Script) { MissingValue = Value.Blank, Arena = "# of Cells" };

    internal static readonly ElementType[] Types =
    [
        new(ElementTypes.Conveyor, "Conveyor", "Transfer",
            "A belt that runs one way along locations, measured in cells of one size. A part takes cells from an Access until an Exit, "
            + "and rides between the locations at the belt's speed. It is not connected: Access, Convey and Exit name it.",
            "M2 13h16M2 13a2 2 0 0 0 0 4h16a2 2 0 0 0 0-4M4 8h4v5H4zM11 8h4v5h-4z")
        {
            IsShared = true, HasEntry = false,
            Fields = [
                new(Segments, "Segments, in order, one per line: location | location | metres", FieldKind.Script)
                    { Arena = "Segment Name: the Segment data module's Beginning Station, Next Station and Length" },
                new(Speed, "Speed", FieldKind.Number, "metres per second") { Min = 0.001, Max = 1000, Arena = "Velocity" },
                new(CellSize, "Cell size", FieldKind.Number, "metres") { Min = 0.001, Max = 10_000, Arena = "Cell Size" },
                new(Kind, "When a part stands on it", FieldKind.Choice) { Options = [
                    new(NonAccumulating, "The whole belt stops",
                        "Every part on it stops while a part stands at a location: from its Access until it rides on, and from its arrival until its Exit."),
                    new(Accumulating, "Parts behind it bunch up",
                        "The belt keeps running. A part that catches up with one standing still stops behind it, nose to tail, and goes on with it.")],
                    Arena = "Type: Non-Accumulating or Accumulating" },
                new(Status, "At the start of each repeat", FieldKind.Choice) { Options = [
                    new(Running, "It runs"),
                    new(Stopped, "It is stopped, until a Start", "Parts can get on and off, but nothing on it moves until a Start.")],
                    MissingValue = Value.Choice(Running), OmitWhenDefault = true, Arena = "Initial Status: Active or Inactive" }]
        },
        new(ElementTypes.Access, "Access", "Transfer",
            "Waits until the cells a part needs are free on a conveyor, just behind the part's location, and takes them. The wait counts "
            + "as transfer time. The part stays on the conveyor until an Exit.",
            "M3 14h14M10 3v8M7 8l3 3 3-3")
        {
            Exits = [""],
            Fields = [BeltField(), CellsField()]
        },
        new(ElementTypes.Convey, "Convey", "Transfer",
            "Takes each part along its conveyor to a location. The ride counts as transfer time. The part stays on the conveyor until an "
            + "Exit. It is not connected onward: the location leads on.",
            "M2 14h16M4 10h8M9 7l3 3-3 3M15 10h1")
        {
            Fields = [BeltField(), .. TransferBlocks.DestinationFields()]
        },
        new(ElementTypes.Exit, "Exit", "Transfer",
            "Takes the part off its conveyor and gives back its cells.",
            "M3 14h14M10 11V3M7 6l3-3 3 3")
        {
            Exits = [""],
            Fields = [BeltField()]
        },
        new(ElementTypes.StartConveyor, "Start", "Transfer",
            "Sets a conveyor running again as each part passes. The parts on it go on as before. Takes no time.",
            "M2 15h16M8 4v7l5.5-3.5z")
        {
            Exits = [""],
            Fields = [BeltField()]
        },
        new(ElementTypes.StopConveyor, "Stop", "Transfer",
            "Stops a conveyor, with every part on it, as each part passes. Parts can still get on and off it. Takes no time.",
            "M2 15h16M7 4.5h6v6H7z")
        {
            Exits = [""],
            Fields = [BeltField()]
        },
    ];

    public static bool Uses(Element e) => e.Type is ElementTypes.Conveyor or ElementTypes.Access or ElementTypes.Convey or ElementTypes.Exit
        or ElementTypes.StartConveyor or ElementTypes.StopConveyor;

    /// The canvas summary.
    public static string Summary(Element e) => e.Type switch
    {
        ElementTypes.Conveyor => e[Speed].Number is { } speed
            ? $"{Value.ShowNumber(speed, CultureInfo.CurrentCulture)} m/s{(e.Choice(Kind) == Accumulating ? ", accumulating" : "")}"
                + (e.Choice(Status) == Stopped ? ", stopped" : "") : "",
        ElementTypes.Access => e[Cells].IsBlank ? "1 cell"
            : double.TryParse(e.Choice(Cells), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                ? $"{Value.ShowNumber(n, CultureInfo.CurrentCulture)} {(n == 1 ? "cell" : "cells")}" : "Cells by formula",
        ElementTypes.Convey => TransferBlocks.Sending(e).TrimStart(',', ' '),
        _ => ""
    };

    /// A segment line: the two locations, and the metres between them. NaN when the metres are not a number.
    private static (Element? From, Element? To, double Metres)? Segment(ModelDoc doc, string line)
    {
        string[] parts = line.Split('|');
        if (parts.Length != 3) return null;
        double metres = double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : double.NaN;
        return (TransferBlocks.FindLocation(doc, parts[0].Trim()), TransferBlocks.FindLocation(doc, parts[1].Trim()), metres);
    }

    /// The locations a conveyor's segments name, which the model's structure follows as it follows connections.
    internal static IEnumerable<string> NamedLocations(ModelDoc doc, Element e) => e.Type == ElementTypes.Conveyor
        ? TransferBlocks.Lines(e, Segments).SelectMany(line => line.Split('|').Take(2))
            .Select(name => TransferBlocks.FindLocation(doc, name.Trim())?.Id).OfType<string>()
        : [];

    /// The locations on conveyors. One that no part is sent to is a place on the belt only and needs no connections.
    internal static HashSet<string> BeltPlaces(ModelDoc doc) =>
        doc.Elements.Where(e => e.Type == ElementTypes.Conveyor).SelectMany(e => NamedLocations(doc, e)).ToHashSet();

    /// The cells in a length, if it is a whole number of them.
    private static int? WholeCells(double metres, double cellMetres)
    {
        double cells = metres / cellMetres;
        double whole = Math.Round(cells);
        return whole >= 1 && whole <= int.MaxValue && Math.Abs(cells - whole) <= 1e-9 * Math.Max(1, whole) ? (int)whole : null;
    }

    // ---------------------------------------------------------------- checking
    internal static void Check(ModelDoc doc, Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        switch (e.Type)
        {
            case ElementTypes.Conveyor:
                CheckSegments(doc, e, faults);
                if (e.Choice(Status) == Stopped && !doc.Elements.Any(s => s.Type == ElementTypes.StartConveyor && s.Choice(Belt) == e.Id))
                    faults.Add(new(Status, "No Start names this conveyor, so it never runs. Add a Start, or let it run from the start.", false));
                break;
            case ElementTypes.Access:
                CheckCells(e, formulas, faults);
                break;
            case ElementTypes.Convey:
                TransferBlocks.CheckDestination(doc, e, formulas, faults);
                CheckPasses(doc, e, faults);
                break;
        }
    }

    /// The cells each part takes, a formula that may be blank.
    internal static void CheckCells(Element e, ModelFormulas? formulas, List<Fault> faults)
    {
        if (!e[Cells].IsBlank)
            try { formulas?.Numeric($"{e.DisplayName}, cells", e.Choice(Cells), e.Id); }
            catch (FormatException ex) { faults.Add(new(Cells, ex.Message, false)); }
    }

    /// The conveyor passes the location a part is conveyed to.
    internal static void CheckPasses(ModelDoc doc, Element e, List<Fault> faults)
    {
        if (e.Choice(TransferBlocks.SendTo) == TransferBlocks.ToLocation && doc.Find(e.Choice(TransferBlocks.Destination)) is { } to
            && doc.Find(e.Choice(Belt)) is { Type: ElementTypes.Conveyor } belt && !NamedLocations(doc, belt).Contains(to.Id))
            faults.Add(new(TransferBlocks.Destination, $"{belt.DisplayName} does not pass {to.DisplayName}. Choose a location on its segments.", false));
    }

    private static void CheckSegments(ModelDoc doc, Element e, List<Fault> faults)
    {
        var lines = TransferBlocks.Lines(e, Segments);
        if (lines.Length == 0)
        {
            faults.Add(new(Segments, "Enter the conveyor's segments in order, one per line, such as Dock | Paint | 20.", true));
            return;
        }
        double? cellMetres = e[CellSize].Number is { } c && c > 0 && double.IsFinite(c) ? c : null;
        var visited = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            int line = i + 1;
            if (Segment(doc, lines[i]) is not { } segment)
            {
                faults.Add(new(Segments, $"Line {line}: enter two locations and the metres between them, such as Dock | Paint | 20.", false));
                return;
            }
            if (lines[i].Split('|').Take(2).Select(p => p.Trim()).FirstOrDefault(p => TransferBlocks.FindLocation(doc, p) == null) is { } missing)
            {
                faults.Add(new(Segments, $"Line {line}: there is no location named '{missing}'.", false));
                return;
            }
            var (from, to, metres) = segment;
            if (from!.Id == to!.Id)
            {
                faults.Add(new(Segments, $"Line {line}: a segment joins two different locations.", false));
                return;
            }
            if (!(metres > 0) || !double.IsFinite(metres))
            {
                faults.Add(new(Segments, $"Line {line}: the length must be a number of metres above 0.", false));
                return;
            }
            if (cellMetres is { } cell && WholeCells(metres, cell) == null)
            {
                faults.Add(new(Segments, $"Line {line}: {Value.ShowNumber(metres, CultureInfo.CurrentCulture)} m is not a whole number of cells of "
                    + $"{Value.ShowNumber(cell, CultureInfo.CurrentCulture)} m. Make each length a multiple of the cell size.", false));
                return;
            }
            if (i == 0) visited.Add(from.Id);
            else if (from.Id != visited[^1])
            {
                faults.Add(new(Segments, $"Line {line}: start where line {line - 1} ends, at {doc.Find(visited[^1])!.DisplayName}. "
                    + "The segments run in order along the conveyor.", false));
                return;
            }
            // Only the last segment may lead back to the first location, which makes the conveyor a loop.
            if (visited.Contains(to.Id) && !(i == lines.Length - 1 && to.Id == visited[0]))
            {
                faults.Add(new(Segments, $"Line {line}: {to.DisplayName} is already on the conveyor. Only the last segment may lead back "
                    + "to the first location, to make a loop.", false));
                return;
            }
            visited.Add(to.Id);
        }
    }

    // ---------------------------------------------------------------- building
    /// The model's conveyors, by element Id.
    internal static Dictionary<string, Conveyor> Build(Simulation sim, ModelDoc doc, Structure structure)
    {
        var built = new Dictionary<string, Conveyor>();
        foreach (var e in structure.InOrder.Where(e => e.Type == ElementTypes.Conveyor))
        {
            double cellMetres = e.Number(CellSize);
            var path = new List<(string Location, int Cell)>();
            int cells = 0;
            foreach (string line in TransferBlocks.Lines(e, Segments))
            {
                var (from, to, metres) = Segment(doc, line)!.Value;
                if (path.Count == 0) path.Add((structure.KeyOf(from!.Id), 0));
                cells += WholeCells(metres, cellMetres)!.Value;
                path.Add((structure.KeyOf(to!.Id), cells));
            }
            built[e.Id] = new Conveyor(sim, structure.KeyOf(e.Id), path, cellMetres, e.Number(Speed), e.Choice(Kind) == Accumulating,
                e.Choice(Status) == Stopped);
        }
        return built;
    }

    internal static Engine.Access BuildAccess(Simulation sim, Element e, string key, Conveyor conveyor, ModelFormulas formulas) =>
        new(sim, key, conveyor, e[Cells].IsBlank ? null : formulas.Numeric($"{e.DisplayName}, cells", e.Choice(Cells), key + "/cells"));
}
