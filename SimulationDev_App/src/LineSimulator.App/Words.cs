using System.Globalization;
using LineSimulator.Model;

namespace LineSimulator.App;

/// Turns a finished run into the words and figures shown on screen. Nothing is calculated here except rounding,
/// percentages of shares and the "from, to" of a tested change.
public sealed class Words
{
    private readonly Structure structure; // of the open model while results are current, otherwise of the model that was run
    private readonly ModelDoc doc;
    private readonly int decimals;
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    public RunResult Result { get; }

    public Words(FinishedRun run, Workspace workspace)
    {
        Result = run.Result;
        doc = workspace.ResultIsCurrent ? workspace.Doc : run.Doc;
        structure = workspace.ResultIsCurrent ? workspace.Structure : new(run.Doc);
        decimals = Result.Output.Mean >= 10 ? 1 : Result.Output.Mean >= 1 ? 2 : 3;
    }

    public string Name(string key) => key == Experiment.Arrivals ? "Arrivals" : structure.ByKey(key)!.DisplayName;
    public string Limiting => Experiment.List(Result.Limiting.Select(Name));

    /// Rounded first, and 0 added, so that a tiny loss does not show as "-0.0".
    private static string Rounded(double value, int places) => (Math.Round(value, places) + 0.0).ToString("F" + places, Culture);
    public string Figure(double value) => Rounded(value, decimals);
    public string Gain(double value) => (Math.Round(value, decimals) > 0 ? "+" : "") + Figure(value);
    public string Range(Estimate e) => !e.HasInterval ? "unavailable (one repeat)" : $"{Figure(e.Low)} to {Figure(e.High)}";
    public string GainPercent(Estimate gain) => $"{(gain.Mean > 0 ? "+" : "")}{Percent(gain.Mean / Result.Output.Mean)}%";
    public static string Percent(double share) => Rounded(100 * share, 1);

    // ---------------------------------------------------------------- answer
    public bool HasOutput => Result.Output.Mean > 0;
    private static bool IsMany(Candidate c) => c.Kind == LimitKind.Arrivals;
    public string Headline => !HasOutput ? "No finished parts in the measured time"
        : !Result.IsClear ? "Not clear what limits output"
        : $"{Limiting} {(IsMany(First) ? "limit" : "limits")} output";
    private Candidate First => Result.Candidates.First(c => c.Key == Result.Limiting[0]);

    public string Because
    {
        get
        {
            if (!HasOutput) return "Increase the simulated time, or check that parts can reach an output.";
            if (!Result.Output.HasInterval) return "One repeat gives an observed output. More repeats are needed to compare bottlenecks.";
            if (Result.Limiting.Count == 0) return "No single 10% change raised output enough to measure. Several elements may limit it together.";
            if (!Result.IsClear) return $"Too close to tell apart: {Limiting}. More repeats or a longer simulated time may settle it.";
            return First.Kind switch
            {
                LimitKind.Station => $"It is working, down or in changeover about {100 * Result.Stations.First(s => s.Key == First.Key).Busy:0}% of the time.",
                LimitKind.Process when structure.ByKey(First.Key)!.Cyclic => $"Shortening work at {Name(First.Key)} raised output the most.",
                LimitKind.Arrivals => "More parts arriving would raise output more than faster work.",
                _ => $"{Name(ResourceKey(First))} used about {100 * Result.Measures.First(m => m.Kind == MeasureKind.ResourceInUse && m.Key == ResourceKey(First)).Value.Mean:0}% of peak capacity on average."
            };
        }
    }
    private string ResourceKey(Candidate c) => c.Kind == LimitKind.Resource ? c.Key : structure.KeyOf(structure.ByKey(c.Key)!["resource"].Text);

    public string BestChanges => Experiment.List(Result.Improvements.Where(i => i.TiesWithBest).Select(Short), "or");
    private string Short(Improvement i) => i.Kind switch
    {
        ChangeKind.ShorterRepair => $"halving {Name(i.Key)} repairs",
        ChangeKind.ShorterChangeover => $"halving {Name(i.Key)} changeovers",
        ChangeKind.MoreArrivals => "10% less time between arrivals",
        _ when Result.Candidates.First(c => c.Key == i.Key).Kind == LimitKind.Station => $"a 10% shorter {Name(i.Key)} cycle",
        _ => $"10% shorter {Name(i.Key)} work"
    };

    // ---------------------------------------------------------------- details
    public string What(Improvement i) => i.Kind switch
    {
        ChangeKind.ShorterRepair => "Repair takes half as long",
        ChangeKind.ShorterChangeover => "Changeover takes half as long",
        ChangeKind.MoreArrivals => "Time between arrivals 10% shorter",
        _ => structure.ByKey(i.Key)!.Type == ElementTypes.Station ? "Cycle time 10% shorter" : "Work time 10% shorter"
    };

    public string FromTo(Improvement i)
    {
        var (field, factor) = i.Kind switch
        {
            ChangeKind.ShorterRepair => ("repair", Experiment.Half),
            ChangeKind.ShorterChangeover => ("changeover", Experiment.Half),
            ChangeKind.MoreArrivals => ("interval", Experiment.Shorter),
            _ => (structure.ByKey(i.Key)!.Type == ElementTypes.Station ? "cycle" : "work", Experiment.Shorter)
        };
        if (structure.ByKey(i.Key) is not { } e || e.Type == ElementTypes.Resource) return "All of them";
        if (field is "work" or "cycle" && e.Choice(field + "Varies") == "savedDistribution" &&
            doc.Distributions.FirstOrDefault(fit => fit.Id == e.Choice("distributionId")) is {} saved)
            return $"({saved.TimingExpression}) × {factor} s";
        var v = e[field];
        if (v.Number == null) return $"({v.Text}) × {factor} s";
        string Show(double n) => $"{Value.ShowNumber(Math.Round(n, 4), Culture)} {v.Unit}";
        return $"{Show(v.Number!.Value)} to {Show(v.Number.Value * factor)}";
    }

    /// Only says what the figures show.
    public string Why
    {
        get
        {
            if (!Result.Output.HasInterval) return "Only the original model was run.";
            const string rule = "The element whose 10% shorter time raises output most is the one that limits output.";
            if (!Result.IsClear || First.Kind != LimitKind.Station) return rule;
            if (Result.Stations.Any(s => structure.ByKey(s.Key)!.Choice("cycleVaries") is "formula" or "savedDistribution")) return rule;
            var stations = Result.Stations.Select(s => (Time: s, Cycle: structure.ByKey(s.Key)!.Seconds("cycle"))).ToList();
            var slowest = stations.MaxBy(s => s.Cycle);
            var limit = stations.First(s => s.Time.Key == First.Key);
            return slowest.Cycle > limit.Cycle && limit.Time.Down + limit.Time.Changeover > slowest.Time.Down + slowest.Time.Changeover
                ? $"{Name(slowest.Time.Key)} has the longest cycle time, but {Name(First.Key)} loses more time to breakdowns and changeovers. {rule}" : rule;
        }
    }

    public (string What, string Average, string Range) Describe(Measure m)
    {
        string name = Name(m.Key);
        int places = Math.Abs(m.Kind is MeasureKind.WaitSeconds or MeasureKind.HeldSeconds or MeasureKind.MatchSeconds or MeasureKind.UnitWaitSeconds
            or MeasureKind.SpaceWaitSeconds
            ? m.Value.Mean / 60 : m.Value.Mean) >= 1 ? 1 : 2;
        string Show(double x) => Rounded(x, places);
        string Both(Func<double, string> f) => !m.Value.HasInterval ? "unavailable (one repeat)" : $"{f(m.Value.Low)} to {f(m.Value.High)}";
        return m.Kind switch
        {
            MeasureKind.ScrapPerHour => ($"{name}: scrap, parts per hour", Show(m.Value.Mean), Both(Show)),
            MeasureKind.NotCountedPerHour => ($"{name}: not counted, parts per hour", Show(m.Value.Mean), Both(Show)),
            MeasureKind.PartsInBuffer => ($"{name}: parts in it, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.PartsWaitingToEnter => ($"{name}: parts waiting to enter, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.ResourceSeizures => ($"{name}: seizures per repeat", m.Value.Mean.ToString("0.###", Culture), Both(Show)),
            MeasureKind.ResourceInUse => ($"{name}: mean use (% of peak capacity)", Percent(m.Value.Mean), Both(Percent)),
            MeasureKind.ScheduledCapacity => ($"{name}: staffed units on average", Show(m.Value.Mean), Both(Show)),
            MeasureKind.PartsWaiting => ($"{name}: parts waiting in its queue, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.ResourceBusy => ($"{name}: units busy, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.HeldSeconds => ($"{name}: wait until released, min", Show(m.Value.Mean / 60), Both(x => Show(x / 60))),
            MeasureKind.MatchSeconds => ($"{name}: wait for a match, min", Show(m.Value.Mean / 60), Both(x => Show(x / 60))),
            MeasureKind.ResourceDown => ($"{name}: down for failures (% of the time)", Percent(m.Value.Mean), Both(Percent)),
            MeasureKind.ResourceFailures => ($"{name}: failures per repeat", m.Value.Mean.ToString("0.###", Culture), Both(Show)),
            MeasureKind.UnitWaitSeconds => ($"{name}: wait for a transporter unit, min", Show(m.Value.Mean / 60), Both(x => Show(x / 60))),
            MeasureKind.TransporterBusy => ($"{name}: units busy, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.TransporterInUse => ($"{name}: mean use (% of its units)", Percent(m.Value.Mean), Both(Percent)),
            MeasureKind.SpaceWaitSeconds => ($"{name}: wait for space on the conveyor, min", Show(m.Value.Mean / 60), Both(x => Show(x / 60))),
            MeasureKind.ConveyorParts => ($"{name}: parts on it, at any moment", Show(m.Value.Mean), Both(Show)),
            MeasureKind.ConveyorUse => ($"{name}: mean use (% of its cells)", Percent(m.Value.Mean), Both(Percent)),
            MeasureKind.BatchesReleasedBySize => ($"{name}: batches released by size per repeat", m.Value.Mean.ToString("0.###", Culture), Both(Show)),
            MeasureKind.BatchesReleasedByMaximumWait => ($"{name}: batches released by maximum wait per repeat", m.Value.Mean.ToString("0.###", Culture), Both(Show)),
            _ => ($"{name}: wait before work starts, min", Show(m.Value.Mean / 60), Both(x => Show(x / 60)))
        };
    }

    // Arena's entity statistics, in two tables as Arena reports them: how many, and where the time went.
    public static readonly string[] EntityCountHeaders = ["Parts", "In\nper repeat", "Out\nper repeat", "In the model\nat any moment",
        "Time in the model\nmin", "Shortest\nmin", "Longest\nmin"];
    public static readonly string[] EntityTimeHeaders = ["Parts", "Value added\nmin", "Non-value added\nmin", "Waiting\nmin", "Transfer\nmin",
        "Blocked\nmin", "Other\nmin", "Total\nmin"];
    public const string EntityDefinition = "After the warm-up, by entity type. Time in the model runs from when a part was made to when it left at a Dispose. "
        + "Work counts as value added unless its Process or Station allocates it otherwise; time on a Route counts as transfer; waiting is for a resource or in a buffer; "
        + "blocked is finished, with no room ahead; other is the rest. A part counts under the entity type it has at that moment. "
        + "Figures are averages over the repeats, with the half width of their 95% confidence interval after ±.";
    private static string EntityName(EntityStatistic e) => e.Type == null ? "All parts" : e.Type == "" ? "No entity type" : e.Type;
    private static string Amount(double? value, int places = 2) => value is double v ? Rounded(v, Math.Abs(v) >= 100 ? 1 : places) : "-";
    /// The average, and with several repeats the half width of its confidence interval, as Arena reports them.
    private static string Amount(Estimate? e, double scale = 1, int places = 2) => e is not { } x ? "-"
        : x.HasInterval ? $"{Amount(x.Mean / scale, places)} ± {Amount((x.High - x.Low) / 2 / scale, places)}" : Amount(x.Mean / scale, places);

    public static string[] DescribeCounts(EntityStatistic e) => [EntityName(e), Amount(e.In, places: 1), Amount(e.Out, places: 1), Amount(e.WorkInProcess),
        Amount(e.TotalSeconds, 60), Amount(e.MinimumSeconds / 60), Amount(e.MaximumSeconds / 60)];

    public static string[] DescribeTimes(EntityStatistic e) => [EntityName(e), Amount(e.ValueAddedSeconds, 60), Amount(e.NonValueAddedSeconds, 60),
        Amount(e.WaitingSeconds, 60), Amount(e.TransferSeconds, 60), Amount(e.BlockedSeconds, 60), Amount(e.OtherSeconds, 60), Amount(e.TotalSeconds, 60)];

    public string[] Describe(RecordedStatistic s)
    {
        string Show(double? x) => x is double v ? (Math.Round(v, Math.Abs(v) >= 100 ? 1 : 3) + 0.0).ToString(Math.Abs(v) >= 100 ? "0.#" : "0.###", Culture) : "-";
        string range = s.Value is not { } e ? "nothing recorded" : !e.HasInterval ? "unavailable (one repeat)" : $"{Show(e.Low)} to {Show(e.High)}";
        return [$"{s.Name} ({ResultsWorkbook.KindOf(s).ToLowerInvariant()})", Show(s.Value?.Mean), range, Show(s.Minimum), Show(s.Maximum),
            s.IsCounter || s.Kind != StatisticKind.Record ? "" : s.Observations.ToString("N0", Culture)];
    }

    public string[] Describe(FrequencyStatistic f, FrequencyValue v)
    {
        string Show(double x) => (Math.Round(x, Math.Abs(x) >= 100 ? 1 : 3) + 0.0).ToString(Math.Abs(x) >= 100 ? "0.#" : "0.###", Culture);
        string stay = v.AverageSeconds < 120 ? $"{Show(v.AverageSeconds)} s" : v.AverageSeconds < 7200 ? $"{Show(v.AverageSeconds / 60)} min" : $"{Show(v.AverageSeconds / 3600)} h";
        return [f.Name, v.State ?? Show(v.Value), Percent(v.Share.Mean), !v.Share.HasInterval ? "unavailable (one repeat)" : $"{Percent(v.Share.Low)} to {Percent(v.Share.High)}",
            Show(v.Stays.Mean), stay];
    }

    public string HowSure => (!Result.Output.HasInterval ? "One repeat. A confidence interval requires at least two independent repeats." : $"The model was simulated {doc.Setting("repeats").ToString(Culture)} times, {(Result.EndedEarly > 0 ? "up to " : "")}{doc.Setting("hours").ToString(Culture)} h of production each, after a "
        + $"{doc.Setting("warmup").ToString(Culture)} h warm-up. \"Likely\" ranges are 95% confidence ranges for the average. A single run can differ more: these runs gave between "
        + $"{Figure(Result.LowestRun)} and {Figure(Result.HighestRun)} good parts/h. An element is named as the limit only when it beats every other with 99% confidence.")
        + (EarlyEnds is { Length: > 0 } early ? " " + early : "");

    /// Repeats that ended before their full time, as Arena ends a replication by its terminating condition or when
    /// nothing is left to happen. Empty if every repeat ran its full time.
    public string EarlyEnds
    {
        get
        {
            if (Result.EndedEarly == 0 || Result.MeasuredHours is not { } measured) return "";
            int repeats = (int)doc.Setting("repeats");
            string which = Result.EndedEarly < repeats ? $"{Result.EndedEarly} of {repeats} repeats" : repeats == 1 ? "The repeat" : "Every repeat";
            string why = doc.Settings.GetValueOrDefault(ElementTypes.StopWhen, Value.Blank).IsBlank
                ? "because nothing was left to happen" : "by the stop condition, or because nothing was left to happen";
            return $"{which} ended early, {why}. {(repeats == 1 ? "It" : "They")} measured {measured.Mean.ToString("0.##", Culture)} h on average, "
                + "and rates such as good parts/h are per hour of the time measured.";
        }
    }
}
