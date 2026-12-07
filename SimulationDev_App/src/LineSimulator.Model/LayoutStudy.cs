using System.Text.Json;
using System.Text.Json.Serialization;

namespace LineSimulator.Model;

/// An external study uses percentages of each floor-plan axis. Area is percent of the entire plan.
public sealed record LayoutSlot(string Id, string Name, decimal X, decimal Y, decimal Width, decimal Height)
{
    internal decimal CenterX => X+Width/2;
    internal decimal CenterY => Y+Height/2;
    internal decimal Area => Width*Height/100;
    internal bool Overlaps(LayoutSlot other) =>
        X < other.X+other.Width && X+Width > other.X && Y < other.Y+other.Height && Y+Height > other.Y;
}

public sealed record LayoutDepartment(string Id, string Name, string CurrentSlot, bool Fixed = false,
    string[]? AllowedSlots = null, decimal MinWidth = 0, decimal MinHeight = 0, decimal MinArea = 0);
public sealed record LayoutTrip(string From, string To, long Trips);

public sealed record LayoutStudy(int Version, string Name, LayoutSlot[] Slots, LayoutDepartment[] Departments, LayoutTrip[] Flows,
    decimal? PlanWidthMeters = null, decimal? PlanHeightMeters = null, decimal? PlanAspectRatio = null)
{
    public const int MaxFileBytes = 1_048_576;
    internal static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    public static LayoutStudy Read(string text)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxFileBytes)
            throw new FormatException("A layout study must be 1 MiB or smaller.");
        try { return JsonSerializer.Deserialize<LayoutStudy>(text,Format) ?? throw new FormatException("Supply a layout study object."); }
        catch (JsonException ex) { throw new FormatException($"Invalid layout study JSON at {ex.Path ?? "$"}: {ex.Message}",ex); }
    }

    public string Write() => JsonSerializer.Serialize(this,Format);
}

public sealed record LayoutMetric(decimal Width, decimal Height, string DistanceUnit, string Source)
{
    public string CostUnit => "trip·"+DistanceUnit;

    public static LayoutMetric Resolve(LayoutStudy study, decimal? drawingAspect = null, decimal? calibratedWidth = null)
    {
        if (study.PlanAspectRatio is {} ratio && (ratio < .01m || ratio > 100m))
            throw new FormatException("Plan aspect ratio must be between 0.01 and 100.");
        if (study.PlanWidthMeters.HasValue != study.PlanHeightMeters.HasValue)
            throw new FormatException("Supply both plan dimensions in meters, or omit both.");
        decimal aspect = study.PlanAspectRatio ?? drawingAspect ?? 1;
        if (aspect is < .01m or > 100m) throw new FormatException("Plan aspect ratio must be between 0.01 and 100.");
        if (study.PlanWidthMeters is {} width && study.PlanHeightMeters is {} height)
            return Measured(width,height,"Study dimensions");
        if (calibratedWidth is {} calibrated)
        {
            decimal measuredAspect = drawingAspect ?? aspect;
            if (measuredAspect is < .01m or > 100m) throw new FormatException("Drawing aspect ratio must be between 0.01 and 100.");
            return Measured(calibrated,calibrated/measuredAspect,"Animation calibration");
        }
        string source = study.PlanAspectRatio.HasValue ? "Study aspect ratio, normalized width 100"
            : drawingAspect.HasValue ? "Drawing aspect ratio, normalized width 100" : "Square reference, normalized width 100";
        return new(100,100/aspect,"plan-units",source);
    }

    private static LayoutMetric Measured(decimal width, decimal height, string source)
    {
        if (width is <= 0 or > 10_000 || height is <= 0 or > 10_000)
            throw new FormatException("Measured plan dimensions must be positive and no greater than 10,000 m.");
        return new(width,height,"m",source);
    }

    internal decimal Distance(LayoutSlot a, LayoutSlot b) => decimal.Round(
        Math.Abs(a.CenterX-b.CenterX)*Width/100 + Math.Abs(a.CenterY-b.CenterY)*Height/100,9);
}

public sealed record LayoutPlacement(LayoutDepartment Department, LayoutSlot Slot);
public sealed record LayoutScore(decimal Cost, IReadOnlyList<LayoutPlacement> Placements);
public sealed record LayoutFlowComparison(string From, string To, long Trips, decimal CurrentDistance, decimal ProposedDistance)
{
    public decimal CurrentCost => Trips*CurrentDistance;
    public decimal ProposedCost => Trips*ProposedDistance;
    public decimal Reduction => CurrentCost-ProposedCost;
}
public sealed record LayoutSearchResult(LayoutScore Current, LayoutScore Proposed,
    IReadOnlyList<LayoutFlowComparison> Contributions, bool ProvedOptimal, int Explored, int Limit);

/// Validates approved slots and uses deterministic branch and bound over discrete assignments.
/// Its bound combines the minimum compatible distance of unplaced pairs with the exact cost of placed pairs.
public sealed class LayoutStudySolver
{
    private readonly LayoutStudy study;
    private readonly int[] current;
    private readonly int[][] candidates;
    private readonly decimal[,] distance;
    private readonly bool[,] compatible;
    private readonly long[,] pairTrips;
    private readonly (int From, int To, long Trips)[] flows;
    private readonly int[] order;
    private readonly Dictionary<string,int> slotsById;
    private readonly Dictionary<string,int> departmentsById;
    public LayoutMetric Metric { get; }
    public LayoutScore Current { get; }
    public bool HasTrips => flows.Length > 0;

    public LayoutStudySolver(LayoutStudy study, LayoutMetric metric)
    {
        this.study = study;
        Metric = metric;
        if (study.Version != 1) throw new FormatException("Only version 1 layout studies are supported.");
        if (string.IsNullOrWhiteSpace(study.Name)) throw new FormatException("Give the layout study a name.");
        if (study.Slots is not { Length: >= 1 and <= 100 } || study.Departments is not { Length: >= 1 and <= 40 } ||
            study.Flows is not { Length: <= 10_000 })
            throw new FormatException("Supply 1–100 slots, 1–40 departments and up to 10,000 flow entries.");
        if (metric.Width is <= 0 or > 10_000 || metric.Height is <= 0 or > 10_000)
            throw new FormatException("The scoring dimensions must be positive and no greater than 10,000 units.");
        var slotIndex = new Dictionary<string,int>(StringComparer.Ordinal);
        slotsById = slotIndex;
        for (int i = 0; i < study.Slots.Length; i++)
        {
            var slot = study.Slots[i];
            if (slot == null || string.IsNullOrWhiteSpace(slot.Id) || string.IsNullOrWhiteSpace(slot.Name) || !slotIndex.TryAdd(slot.Id,i))
                throw new FormatException("Every slot needs a unique ID and a name.");
            if (slot.X is < 0 or > 100 || slot.Y is < 0 or > 100 || slot.Width is <= 0 or > 100 || slot.Height is <= 0 or > 100 ||
                slot.X+slot.Width > 100 || slot.Y+slot.Height > 100)
                throw new FormatException($"Slot '{slot.Name}' must have positive dimensions and fit wholly inside the plan.");
        }
        distance = new decimal[study.Slots.Length,study.Slots.Length];
        compatible = new bool[study.Slots.Length,study.Slots.Length];
        for (int a = 0; a < study.Slots.Length; a++)
        for (int b = a+1; b < study.Slots.Length; b++)
        {
            compatible[a,b] = compatible[b,a] = !study.Slots[a].Overlaps(study.Slots[b]);
            distance[a,b] = distance[b,a] = metric.Distance(study.Slots[a],study.Slots[b]);
        }
        int count = study.Departments.Length;
        var departmentIndex = new Dictionary<string,int>(StringComparer.Ordinal);
        departmentsById = departmentIndex;
        current = new int[count];
        candidates = new int[count][];
        for (int i = 0; i < count; i++)
        {
            var department = study.Departments[i];
            if (department == null || string.IsNullOrWhiteSpace(department.Id) || string.IsNullOrWhiteSpace(department.Name) ||
                !departmentIndex.TryAdd(department.Id,i))
                throw new FormatException("Every department needs a unique ID and a name.");
            if (string.IsNullOrWhiteSpace(department.CurrentSlot) || !slotIndex.TryGetValue(department.CurrentSlot,out current[i]))
                throw new FormatException($"Choose an existing current slot for '{department.Name}'.");
            if (department.MinWidth is < 0 or > 100 || department.MinHeight is < 0 or > 100 || department.MinArea is < 0 or > 100)
                throw new FormatException($"Minimum width, height and area for '{department.Name}' must be percentages from 0 to 100.");
            var allowed = department.AllowedSlots ?? [];
            if (allowed.Any(id => id == null || !slotIndex.ContainsKey(id)))
                throw new FormatException($"An allowed slot for '{department.Name}' does not exist.");
            var permitted = allowed.ToHashSet(StringComparer.Ordinal);
            candidates[i] = [.. Enumerable.Range(0,study.Slots.Length).Where(slot =>
            {
                var shape = study.Slots[slot];
                return (!department.Fixed || slot == current[i]) && (permitted.Count == 0 || permitted.Contains(shape.Id)) &&
                    shape.Width >= department.MinWidth && shape.Height >= department.MinHeight && shape.Area >= department.MinArea;
            }).OrderBy(slot => slot != current[i]).ThenBy(slot => study.Slots[slot].Id,StringComparer.Ordinal)];
            if (!candidates[i].Contains(current[i]))
                throw new FormatException($"The current slot for '{department.Name}' is too small or excluded by its approved slots.");
            for (int j = 0; j < i; j++)
                if (!compatible[current[i],current[j]])
                    throw new FormatException($"Current slots for '{department.Name}' and '{study.Departments[j].Name}' overlap or are the same.");
        }

        const long maxTrips = 1_000_000_000_000;
        long total = 0;
        var directed = new Dictionary<(int From,int To),long>();
        foreach (var flow in study.Flows)
        {
            if (flow == null || flow.From == null || flow.To == null ||
                !departmentIndex.TryGetValue(flow.From,out int from) || !departmentIndex.TryGetValue(flow.To,out int to))
                throw new FormatException("Every flow needs known origin and destination department IDs.");
            if (flow.Trips < 0 || flow.Trips > maxTrips-total)
                throw new FormatException("Trip counts must be nonnegative whole numbers totaling no more than one trillion.");
            total += flow.Trips;
            if (from != to && flow.Trips > 0) directed[(from,to)] = directed.GetValueOrDefault((from,to))+flow.Trips;
        }
        flows = [..directed.Select(pair => (pair.Key.From,pair.Key.To,pair.Value))];
        pairTrips = new long[count,count];
        var traffic = new long[count];
        foreach (var (from,to,trips) in flows)
        {
            pairTrips[from,to] += trips;
            pairTrips[to,from] += trips;
            traffic[from] += trips;
            traffic[to] += trips;
        }
        order = [.. Enumerable.Range(0,count).OrderBy(i => candidates[i].Length).ThenByDescending(i => traffic[i])
            .ThenBy(i => study.Departments[i].Id,StringComparer.Ordinal)];
        Current = Score(current);
    }

    public LayoutScore EvaluateAssignment(IReadOnlyDictionary<string,string> overrides)
    {
        var positions = (int[])current.Clone();
        foreach (var (department,slot) in overrides)
        {
            if (!departmentsById.TryGetValue(department,out int i) || slot == null || !slotsById.TryGetValue(slot,out int j))
                throw new FormatException($"'{department}' → '{slot}' uses an unknown department or slot.");
            if (!candidates[i].Contains(j))
                throw new FormatException($"'{study.Slots[j].Name}' is too small or excluded for '{study.Departments[i].Name}'.");
            positions[i] = j;
        }
        for (int i = 0; i < positions.Length; i++)
        for (int j = 0; j < i; j++)
            if (!compatible[positions[i],positions[j]])
                throw new FormatException($"Slots for '{study.Departments[i].Name}' and '{study.Departments[j].Name}' overlap or are the same.");
        return Score(positions);
    }

    public IReadOnlyList<LayoutSlot> ApprovedSlots(string departmentId) =>
        candidates[departmentsById[departmentId]].Select(index=>study.Slots[index]).ToArray();

    public LayoutSearchResult Optimize(int maxNodes = 100_000, CancellationToken stop = default)
    {
        if (maxNodes is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(maxNodes));
        stop.ThrowIfCancellationRequested();
        int count = current.Length;
        // One-known costs include both directions. A negative entry means no compatible candidate.
        var oneKnown = new decimal[count,study.Slots.Length,count];
        var unknown = new decimal[count,count];
        for (int i = 0; i < count; i++)
        for (int j = 0; j < count; j++)
        {
            if (i == j) continue;
            decimal minimum = decimal.MaxValue;
            foreach (int a in candidates[i])
            {
                decimal bestFromA = decimal.MaxValue;
                foreach (int b in candidates[j])
                    if (compatible[a,b]) bestFromA = Math.Min(bestFromA,distance[a,b]*pairTrips[i,j]);
                oneKnown[i,a,j] = bestFromA == decimal.MaxValue ? -1 : bestFromA;
                minimum = Math.Min(minimum,bestFromA);
            }
            unknown[i,j] = minimum;
        }
        decimal lower = 0;
        for (int i = 0; i < count; i++)
        for (int j = i+1; j < count; j++)
            lower += unknown[i,j];

        int[] best = (int[])current.Clone(), placed = Enumerable.Repeat(-1,count).ToArray();
        decimal bestCost = Current.Cost;
        bool limited = false;
        int visited = 0;
        void Search(int depth, decimal bound)
        {
            stop.ThrowIfCancellationRequested();
            if (bound >= bestCost) return;
            if (visited == maxNodes) { limited = true; return; }
            visited++;
            if (depth == count)
            {
                bestCost = bound;
                Array.Copy(placed,best,count);
                return;
            }
            int department = order[depth];
            foreach (int slot in candidates[department])
            {
                decimal next = bound;
                bool feasible = true;
                for (int other = 0; other < count && feasible; other++)
                {
                    if (department == other) continue;
                    int used = placed[other];
                    if (used >= 0)
                    {
                        feasible = compatible[slot,used];
                        if (feasible)
                            next += distance[slot,used]*pairTrips[department,other]-oneKnown[other,used,department];
                    }
                    else
                    {
                        decimal contribution = oneKnown[department,slot,other];
                        feasible = contribution >= 0;
                        if (feasible) next += contribution-unknown[department,other];
                    }
                }
                if (!feasible) continue;
                placed[department] = slot;
                Search(depth+1,next);
                placed[department] = -1;
                if (limited) return;
            }
        }
        Search(0,lower);
        LayoutScore suggested = Score(best);
        return new(Current,suggested,Describe(Current,suggested),!limited,visited,maxNodes);
    }

    public IReadOnlyList<LayoutFlowComparison> Describe(LayoutScore baseline, LayoutScore suggested) =>
        [..flows.Select(flow => new LayoutFlowComparison(study.Departments[flow.From].Name,study.Departments[flow.To].Name,flow.Trips,
            Metric.Distance(baseline.Placements[flow.From].Slot,baseline.Placements[flow.To].Slot),
            Metric.Distance(suggested.Placements[flow.From].Slot,suggested.Placements[flow.To].Slot)))
            .OrderByDescending(flow => Math.Max(flow.CurrentCost,flow.ProposedCost))
            .ThenBy(flow => flow.From,StringComparer.Ordinal).ThenBy(flow => flow.To,StringComparer.Ordinal)];

    private LayoutScore Score(int[] slots) => new(flows.Sum(flow => flow.Trips*distance[slots[flow.From],slots[flow.To]]),
        [.. study.Departments.Select((department,i) => new LayoutPlacement(department,study.Slots[slots[i]]))]);
}
