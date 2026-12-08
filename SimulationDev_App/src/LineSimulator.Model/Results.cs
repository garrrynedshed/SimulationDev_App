namespace LineSimulator.Model;

// What a run returns. It travels from the worker to the window as JSON, so everything here is plain data.
// Elements are named by their Structure key. Output and gains are good parts per hour of production.

public enum LimitKind { Station, Process, Resource, Arrivals }
public enum ChangeKind { ShorterTime, ShorterRepair, ShorterChangeover, MoreArrivals }

/// Something that could limit output, and what a 10% shorter time there gains.
/// <param name="Key">The station, the process, or the resource that several processes share. "arrivals" for all random arrivals.</param>
public sealed record Candidate(string Key, LimitKind Kind, Estimate Gain);

/// <param name="TiesWithBest">Cannot be told apart from the change with the largest gain.</param>
public sealed record Improvement(string Key, ChangeKind Kind, Estimate Gain, Estimate Output, bool TiesWithBest);

/// Shares of the measured time, 0 to 1.
public sealed record StationTime(string Key, double Working, double Down, double Changeover, double Waiting, double Blocked)
{
    public double Busy => Working + Down + Changeover;
}

/// New kinds go at the end: results travel as JSON, with each kind as its number.
public enum MeasureKind { ScrapPerHour, NotCountedPerHour, PartsInBuffer, WaitSeconds, ResourceInUse, PartsWaitingToEnter, ResourceSeizures, ScheduledCapacity,
    /// Arena's number waiting: parts in the queue of a Process or Seize, at any moment.
    PartsWaiting,
    /// Arena's number busy: units of a resource in use, at any moment.
    ResourceBusy,
    /// Arena's waiting time in a Hold's queue: seconds from coming in until released.
    HeldSeconds,
    /// Arena's waiting time in a Match's queues: seconds from coming in until matched.
    MatchSeconds,
    /// Arena's failed state: the share of the time a resource is down for failures.
    ResourceDown,
    /// Failures of a resource that started in the measured time, per repeat.
    ResourceFailures,
    /// Arena's waiting time in a Request's queue: seconds until a transporter unit is free.
    UnitWaitSeconds,
    /// Arena's number busy: units of a transporter that belong to a part, at any moment.
    TransporterBusy,
    /// Arena's utilization of a transporter: the share of its units busy.
    TransporterInUse,
    /// Arena's waiting time in an Access's queue: seconds until the cells a part needs are free on the conveyor.
    SpaceWaitSeconds,
    /// Parts on a conveyor, from their Access until their Exit, at any moment.
    ConveyorParts,
    /// The share of a conveyor's cells that parts take, on average.
    ConveyorUse,
    BatchesReleasedBySize, BatchesReleasedByMaximumWait }
public sealed record Measure(MeasureKind Kind, string Key, Estimate Value);
/// What Record elements collected, as Arena reports counters and tallies.
/// <param name="Value">A counter's count per repeat, or a tally's average observation per repeat. Null if nothing was observed.</param>
/// <param name="Minimum">The smallest count, or the smallest single observation in any repeat.</param>
/// <param name="Observations">Tallies: observations over all repeats. Counters: the number of repeats.</param>
/// <param name="Repeats">Repeats in Value: for a tally, those that observed anything.</param>
public sealed record RecordedStatistic(string Name, bool IsCounter, Estimate? Value, double? Minimum, double? Maximum, long Observations, int Repeats)
{
    /// A Record element's counter or tally, which IsCounter tells apart, or one of Arena's Statistic module.
    public StatisticKind Kind { get; init; }
}
public enum StatisticKind
{
    Record,
    /// The average of a formula over the measured time. Minimum and Maximum are the extremes it held in any repeat.
    TimePersistent,
    /// A formula's value at the end of each repeat. Minimum and Maximum are the extremes over the repeats.
    Output
}
/// Arena's frequency statistic: the share of the measured time a formula spent at each of its values.
/// <param name="Values">Each value it held for some measured time in any repeat: from the smallest, or for a resource's
/// state in Arena's order: idle, busy, inactive, failed.</param>
public sealed record FrequencyStatistic(string Name, IReadOnlyList<FrequencyValue> Values);
/// <param name="State">For the state of a resource, Arena's name for it: Idle, Busy, Inactive or Failed. Otherwise null.</param>
/// <param name="Share">The share of each repeat's measured time at this value, from 0 to 1: none in a repeat without it.</param>
/// <param name="Stays">How many times per repeat the formula came to this value and stayed for some time.</param>
/// <param name="AverageSeconds">How long it stayed each time, over all repeats.</param>
public sealed record FrequencyValue(double Value, string? State, Estimate Share, Estimate Stays, double AverageSeconds);
/// Arena's entity statistics, over the unchanged model's repeats. Counts and times are after the warm-up.
/// <param name="Type">The entity type, "" for parts without one, or null for all parts.</param>
/// <param name="In">Parts per repeat that came into the model: made by a Create, or as a batch or a copy.</param>
/// <param name="Out">Parts per repeat that left at a Dispose.</param>
/// <param name="WorkInProcess">Parts in the model at any moment, on average.</param>
/// <param name="TotalSeconds">Average time in the model of the parts that left, from when they were made, in each repeat in which
/// any left. Null if none left. Working, waiting and blocked are parts of it; the rest is travel and other delays.</param>
/// <param name="WorkingSeconds">Value added and non-value added, as Arena allocates the time of each Process and Station.</param>
/// <param name="MinimumSeconds">The shortest time in the model of any part that left, in any repeat.</param>
public sealed record EntityStatistic(string? Type, Estimate In, Estimate Out, Estimate WorkInProcess, Estimate? TotalSeconds,
    Estimate? WorkingSeconds, Estimate? WaitingSeconds, Estimate? BlockedSeconds, double? MinimumSeconds, double? MaximumSeconds)
{
    /// The working time allocated as value added, Arena's VA time.
    public Estimate? ValueAddedSeconds { get; init; }
    /// The working time allocated as non-value added, Arena's NVA time.
    public Estimate? NonValueAddedSeconds { get; init; }
    /// Travel, and time allocated as transfer.
    public Estimate? TransferSeconds { get; init; }
    /// The rest of the time in the model: allocated as other, and delays such as waiting to enter at a Create or in a batch.
    public Estimate? OtherSeconds { get; init; }
}
public sealed record HourlyResource(string Key, int Hour, double ObservedHours, double BusyUnitHours, double StaffedUnitHours);
public sealed record HourlyWait(string Key, int Hour, long Count, double TotalWaitSeconds);
public sealed record CompletedVisits(string Key, long Count, double WaitSeconds, double StaySeconds,
    long FirstContactCount, double FirstContactSeconds);

/// A response's value in each repeat of the unchanged model, as Arena's Output Analyzer reads one from a run, for
/// comparisons between runs. RunResponses.Name gives the name the results show.
/// <param name="Key">The same in each scenario of a model: "output", "parts/out", a measure's kind and element key, or a
/// statistic's kind and name.</param>
public sealed record RunResponse(string Key, double[] Repeats);

/// The names of a run's responses, as the results show them. Results name elements by key, so that renaming an element
/// does not change them.
public static class RunResponses
{
    public static string Name(Structure structure, string key)
    {
        if (key.StartsWith("measure/", StringComparison.Ordinal) && key.Split('/', 3) is [_, var kind, var element]
            && Enum.TryParse(kind, out MeasureKind measure))
            return $"{structure.ByKey(element)?.DisplayName ?? element}: {ResultsWorkbook.Describe(measure)}";
        foreach (var (prefix, what) in Statistics)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) return key[prefix.Length..] + what;
        return key switch
        {
            "output" => "Output, good parts per hour",
            "parts/in" => "All parts: in per repeat",
            "parts/out" => "All parts: out per repeat",
            "parts/inside" => "All parts: in the model at any moment",
            "parts/time" => "All parts: time in the model (s)",
            "parts/waiting" => "All parts: waiting (s)",
            _ => key
        };
    }

    private static readonly (string Prefix, string What)[] Statistics =
        [("counter/", ": count per repeat"), ("tally/", ": average"), ("level/", ": average over time"), ("end/", ": at the end")];
}

public sealed record RunResult
{
    /// Output, the parts' figures, each measure and each statistic, with a value in every repeat. A measure that some
    /// repeat did not observe, such as a wait where nothing waited, is left out. Empty in results from earlier versions.
    public IReadOnlyList<RunResponse> Responses { get; init; } = [];
    public HourlyResource[] HourlyResources { get; init; } = [];
    public HourlyWait[] HourlyWaits { get; init; } = [];
    public CompletedVisits[] Visits { get; init; } = [];
    public LineSimulator.Engine.AnimationTrace? AnimationTrace { get; init; }
    public Dictionary<string,string> CsvErrors { get; init; } = [];
    /// Actual measured acquisitions, in baseline replication order, keyed by resource.
    public Dictionary<string,long[]> ResourceSeizures { get; init; } = [];
    /// Counters and tallies of Record elements, counters first, each group by name.
    public IReadOnlyList<RecordedStatistic> Statistics { get; init; } = [];
    /// Frequency statistics of Statistic elements, by name.
    public IReadOnlyList<FrequencyStatistic> Frequencies { get; init; } = [];
    /// All parts first, then each entity type by name if any part had one.
    public IReadOnlyList<EntityStatistic> Entities { get; init; } = [];
    public required string Signature { get; init; }
    public required Estimate Output { get; init; }
    public required double LowestRun { get; init; }
    public required double HighestRun { get; init; }
    /// Hours measured in each repeat of the unchanged model, after the warm-up. Output and other rates are per hour of
    /// this time. A repeat that ended early, by its stop condition or because nothing was left to happen, measured less
    /// than the run setting. Null in results from versions without early ends.
    public Estimate? MeasuredHours { get; init; }
    /// Repeats of the unchanged model that ended before their full time.
    public int EndedEarly { get; init; }
    /// True if one candidate clearly gains more than every other.
    public required bool IsClear { get; init; }
    /// One key if clear. Otherwise those too close to tell apart, or none.
    public required IReadOnlyList<string> Limiting { get; init; }
    public required IReadOnlyList<Candidate> Candidates { get; init; }
    /// Tests at the limiting elements, largest gain first.
    public required IReadOnlyList<Improvement> Improvements { get; init; }
    public required IReadOnlyList<StationTime> Stations { get; init; }
    public required IReadOnlyList<Measure> Measures { get; init; }
    /// Totals over the unchanged model's repeats, including warm-up. PartsIn counts every part made, batches and
    /// copies included, so PartsIn = PartsOut + PartsInside + PartsEnded + PartsInBatches.
    public required long PartsIn { get; init; }
    public required long PartsOut { get; init; }
    public required long PartsInside { get; init; }
    /// Parts that ended without reaching a Dispose: those batched permanently, and temporary batches that were split.
    public long PartsEnded { get; init; }
    /// Parts held in temporary batches at the end.
    public long PartsInBatches { get; init; }
}

/// A run that could not give a result. The texts are for the user.
public sealed record RunProblem(string Title, string Text, IReadOnlyList<string> Keys);

/// <param name="Step">1: finding what limits output. 2: testing improvements.</param>
public sealed record RunProgress(int Step, int Done, int Total);

public sealed class RunProblemException(RunProblem problem) : Exception(problem.Title + ". " + problem.Text)
{
    public RunProblem Problem => problem;
}
