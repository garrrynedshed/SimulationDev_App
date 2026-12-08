using LineSimulator.Engine;
using Node = LineSimulator.Engine.Node;
using T = LineSimulator.Model.ElementTypes;

namespace LineSimulator.Model;

/// Builds the engine's version of a model and runs the tests that answer "What limits output?".
///
/// Every repeat of a test uses the same random numbers as the same repeat of the unchanged model, so gains are
/// like-for-like (paired) comparisons. The element named is the one whose 10% shorter time raises output most. The
/// busiest element is not a safe guide.
public static class Experiment
{
    public const double Shorter = 0.9, Half = 0.5;
    /// Named only if it beats every other candidate with this confidence,
    private const double Confidence = 0.99;
    /// and if it gains at least this share of output. Below that, calling it "the limit" would mislead.
    private const double SmallestGain = 0.005;
    public const string Arrivals = "arrivals";

    private sealed record Change(string Key, ChangeKind Kind, HashSet<string> ElementIds, string Field, double Factor);
    private sealed record Case(double[] Output, Change? Change);

    // ---------------------------------------------------------------- building
    private static readonly Part NoPart = new();
    /// <param name="fileDirectory">Where relative files that the model reads are found: the model's folder. Null: the current folder.</param>
    public static Simulation Build(ModelDoc doc, int replication, ISimulationListener? listener = null, CancellationToken stop = default, string? fileDirectory = null) =>
        Build(doc, new Structure(doc), null, replication, listener, stop, fileDirectory: fileDirectory);

    private static Simulation Build(ModelDoc doc, Structure structure, Change? change, int replication, ISimulationListener? listener, CancellationToken stop,
        CollectionRepeat? recording = null, HourlyObservations? hourly = null, string? fileDirectory = null)
    {
        var sim = new Simulation(doc.Seed, replication, listener, stop);
        var formulas = new ModelFormulas(doc,sim,structure);
        int clockStart = ResourceFields.ClockStart(doc);
        ShiftSet.Active(doc)?.SetClock(sim, clockStart);
        var resources = structure.InOrder.Where(e => e.Type == T.Resource).ToDictionary(e => e.Id,e =>
            e["staffingSchedule"].IsBlank || ResourceFields.Staffing(e,clockStart) is not {} schedule
                ? new Resource(sim,structure.KeyOf(e.Id),(int)e.Number("count")) : new Resource(sim,structure.KeyOf(e.Id),schedule));
        var nodes = new Dictionary<string, Node>();
        // The last engine element of a model element built as several in a row, which its connections leave from.
        var exits = new Dictionary<string, Node>();
        var sequences = structure.InOrder.Any(e => e.Type == T.Sequence) ? new TransferBlocks.SequenceSet(doc, structure, sim, formulas) : null;
        var transporters = TransporterBlocks.Build(sim, doc, structure);
        var conveyors = ConveyorBlocks.Build(sim, doc, structure);
        if (hourly != null)
            foreach (var resource in resources.Values)
                hourly.Resources.Add(resource.Key, resource.MeasureByClockHour(clockStart));
        foreach (var element in structure.InOrder.Where(e => e.Type is not (T.Resource or T.Statistic or T.Failure or T.Sequence or T.Transporter or T.Conveyor
                     or T.StateSet or T.Set)))
        {
            var e = SavedDistributions.EffectiveElement(doc, element);
            string key = structure.KeyOf(e.Id);
            double Factor(string field) => change?.Field == field && change.ElementIds.Contains(e.Id) ? change.Factor : 1;
            double Seconds(string field) => e.Seconds(field) * Factor(field);
            Func<Part,long>? FormulaTime(string field) => e.Choice(field+"Varies") == "formula" ? formulas.Duration(e,key,field,change?.Field == field && change.ElementIds.Contains(e.Id) ? change.Factor : 1) : null;
            Duration Time(string field, string varies) => e.Choice(varies) == "formula" ? default : new(Seconds(field), e.Choice(varies) == T.Random);
            bool IsFormula(string field) => e.Choice(field + "Varies") == "formula";
            // Breakdowns and repairs happen to the station, not to a part.
            Func<long>? WithoutPart(Func<Part, long>? time) => time == null ? null : () => time(NoPart);
            Func<Part,double>? Priority()
            {
                if (e["priority"].IsBlank) return null;
                var priority = formulas.Numeric(e,key,"priority");
                // Arena's Highest Attribute Value first: the queue puts the lowest value first.
                return ProcessActions.HighestFirst(e) ? part => -priority(part) : priority;
            }
            bool LastInFirstOut() => e.Choice(ProcessActions.Ranking) == ProcessActions.LastInFirstOut;
            ResourceDemand[] Additional() => [.. ResourceFields.AdditionalRequests(e).Select(r => new ResourceDemand(resources[r.Id], r.Units))];
            ProcessOptions ProcessUse() => new(e.Cyclic ? 1 : ResourceFields.Units(e), Additional(),
                Priority(),e.Choice("preemption") == "interrupt",e.Choice("interruptible") == "yes",formulas.ServiceStart(e),
                ProcessActions.Of(e) == ProcessActions.SeizeDelay, LastInFirstOut(), !e.Cyclic ? SetRule.Cyclic : e.Choice(ProcessActions.SetRule) switch
                {
                    ProcessActions.Preferred => SetRule.Preferred, ProcessActions.Random => SetRule.Random,
                    ProcessActions.MostFree => SetRule.LargestRemainingCapacity, ProcessActions.FewestBusy => SetRule.SmallestNumberBusy,
                    ProcessActions.Specific => SetRule.SpecificMember, _ => SetRule.Cyclic
                }, TimeAllocations.Of(e), StateSetBlock.Places(doc, e, resources),
                ProcessActions.TakesSpecificMember(e) ? formulas.Numeric($"{e.DisplayName}, member's place", e.Choice(ProcessActions.SetIndex), key + "/member") : null,
                e.Cyclic ? formulas.SaveMember(e) : null);
            // Arena's Enter and Leave are several engine elements in a row: parts come into the first, and the last leads on.
            Node Chain(params Node?[] steps)
            {
                Node[] built = [.. steps.OfType<Node>()];
                for (int i = 1; i < built.Length; i++) built[i - 1].To(built[i]);
                exits[e.Id] = built[^1];
                return built[0];
            }
            // A load or unload time, if it can be other than 0.
            Delay? Pause(string field, string name) => e.Choice(field + "Varies") == "formula" || Seconds(field) > 0
                ? new Delay(sim, $"{key}/{name}", Time(field, field + "Varies"), FormulaTime(field), allocation: TimeAllocations.Of(e)) : null;
            Func<Part, Location> WhereTo() => TransferBlocks.WhereTo(sim, e, key + "/move", doc, structure, formulas, sequences);
            CreateOptions CreateUse() => new(e.Choice(CreateArrivals.EntityType).Trim(),
                e.Choice("arrivals") == T.Always ? null : formulas.PerArrival(e, key), formulas.MaxArrivals(e, key));
            nodes[e.Id] = e.Type switch
            {
                CollectionBlock.Key => new Assign(sim, key, (recording?.Observe(e, sim, formulas) + hourly?.Observe(e,key,sim,formulas,clockStart)) ?? (_ => { })),
                T.Assign => new Assign(sim,key,formulas.Assign(e,key)),
                T.Record => new Assign(sim, key, formulas.Record(e, key)),
                T.Batch => new Batch(sim, key, new((int)e.Number("batchSize"), e.Choice("batchType") == "permanent",
                    e.Choice("saveCriterion") switch { "last" => BatchSave.Last, "sum" => BatchSave.Sum, "product" => BatchSave.Product, _ => BatchSave.First },
                    e.Choice("batchRule") == "attribute" ? formulas.Reader(e.Choice("batchBy").Trim()) : null,
                    e.Choice("batchEntityType").Trim() is { Length: > 0 } entityType ? entityType : null,
                    e[T.BatchMaximumWait].IsBlank ? null : Simulation.ToMicroseconds(e.Seconds(T.BatchMaximumWait)))),
                T.Separate when e.Choice("separateType") == "split" => new Separate(sim, key, e.Choice("memberValues") == "take"),
                T.Separate => new Separate(sim, key, formulas.Copies(e, key)),
                T.Create when e.Choice("arrivals") == "distribution" => new Create(sim,key,null,e.Choice("firstArrival") == "zero",
                    TimeFit.ParseArrival(e["interval"],Factor("interval")).ArrivalClock(sim,key,e.DisplayName,Factor("interval")),CreateUse()),
                T.Create when e.Choice("arrivals") == CreateArrivals.Formula => new Create(sim, key, null, e.Choice("firstArrival") == "zero",
                    formulas.ArrivalGap(e, key, Factor("interval")), CreateUse()),
                T.Create when e.Choice("arrivals") == CreateArrivals.Schedule => new Create(sim, key, null, false,
                    CreateArrivals.Gaps(sim, key, CreateArrivals.PerHourByMinute(e), clockStart, Factor("interval")), CreateUse()),
                T.Create => new Create(sim, key, e.Choice("arrivals") == T.Always ? null : Duration.Random(Seconds("interval")), e.Choice("firstArrival") == "zero",
                    null, CreateUse()),
                T.Process when ProcessActions.Of(e) == ProcessActions.Delay => new Delay(sim, key, Time("work", "workVaries"), FormulaTime("work"),
                    allocation: TimeAllocations.Of(e)),
                T.Process when ProcessActions.Of(e) == ProcessActions.DelayRelease => new Delay(sim, key, Time("work", "workVaries"), FormulaTime("work"),
                    [new(resources[e["resource"].Text], ResourceFields.Units(e)), .. Additional()], TimeAllocations.Of(e)),
                T.Process when e.Cyclic => new Process(sim,key,e.MemberIds.Select(id => resources[id]).ToArray(),Time("work","workVaries"),FormulaTime("work"),ProcessUse()),
                T.Process => new Process(sim, key, resources[e["resource"].Text], Time("work", "workVaries"),FormulaTime("work"),ProcessUse()),
                T.Seize => new Seize(sim,key,new(resources[e.Choice("resource")],ResourceFields.Units(e),StateSetBlock.Place(doc,e,e.Choice("resource"))),
                    Priority(),LastInFirstOut()),
                T.TrySeize => new TrySeize(sim,key,new(resources[e.Choice("resource")],ResourceFields.Units(e))),
                T.Release => new Release(sim,key,new(resources[e.Choice("resource")],ResourceFields.Units(e))),
                T.Decide when e.Choice("decideMode") == "formula" => new FormulaDecide(sim, key, formulas.Numeric(e,key,"condition")),
                T.Decide when e.Choice("decideMode") == DecideBranches.Chance => new ChanceDecide(sim, key, DecideBranches.Chances(e)),
                T.Decide when e.Choice("decideMode") == DecideBranches.Condition => new FormulaDecide(sim, key,
                    [.. DecideBranches.Lines(e).Select((line, i) => formulas.Numeric($"{e.DisplayName}, condition {i + 1}", line, $"{key}/condition {i + 1}"))]),
                T.Decide when e.Choice("decideMode") == "shift" => new FormulaDecide(sim, key,
                    _ => sim.Clock?.ShiftId == e.Choice("shiftMember") ? 1 : 0),
                T.Decide when e.Choice("decideMode") == "hour" => new FormulaDecide(sim, key,
                    _ => ShiftSet.InHourRange(sim.Clock!.Value.Hour, (int)e.Number("hourStart"), (int)e.Number("hourEnd")) ? 1 : 0),
                T.Decide => new Decide(sim, key, e.Number("yes") / 100),
                T.Hold => new Hold(sim, key, AdvancedBlocks.Rule(e, key, formulas)),
                T.Signal => AdvancedBlocks.Signal(sim, e, key, formulas),
                T.Search => AdvancedBlocks.Search(sim, e, key, formulas, structure),
                T.Remove => AdvancedBlocks.Remove(sim, e, key, formulas, structure),
                T.Match => AdvancedBlocks.Match(sim, e, key, formulas),
                T.Pickup => AdvancedBlocks.Pickup(sim, e, key, formulas, structure),
                T.Dropoff => AdvancedBlocks.Dropoff(sim, e, key, formulas),
                T.ReadWrite => ReadWriteBlock.Build(sim, e, key, formulas, fileDirectory ?? Environment.CurrentDirectory),
                T.Store => VariableBlocks.BuildStore(sim, e, key),
                T.Unstore => VariableBlocks.BuildUnstore(sim, e, key),
                T.AdjustVariable => VariableBlocks.BuildAdjust(sim, e, key, formulas),
                T.Dispose => new Dispose(sim, key),
                T.Travel when RouteBlock.UsesDistance(e) => new Travel(sim, key, RouteBlock.Seconds(e)!.Value),
                T.Travel => new Travel(sim, key, Time("travelTime", "travelTimeVaries"), FormulaTime("travelTime")),
                T.Location => new Location(sim, key, e.To[0] == null ? 0 : 1),
                // A place for transporter units only, or on a conveyor's path only, where no part arrives.
                T.Enter when e.To[0] == null => new Location(sim, key, 0),
                // As Arena's Enter: the station, the unload time, then what brought the part is given back.
                T.Enter => Chain(new Location(sim, key), Pause(EnterLeaveBlocks.Unload, "unload"), e.Choice(EnterLeaveBlocks.TransferIn) switch
                {
                    T.Free => new Free(sim, key + "/free", transporters[e.Choice(TransporterBlocks.Carrier)]),
                    T.Exit => new Exit(sim, key + "/exit", conveyors[e.Choice(ConveyorBlocks.Belt)]),
                    T.Release => new Release(sim, key + "/release", new(resources[e.Choice(EnterLeaveBlocks.Resource)])),
                    _ => (Node?)null
                }),
                // As Arena's Leave: what will carry the part, the load time, then the move.
                T.Leave => Chain(e.Choice(EnterLeaveBlocks.TransferOut) switch
                {
                    T.Seize => new Seize(sim, key, new(resources[e.Choice(EnterLeaveBlocks.Resource)]), Priority()),
                    T.Request => TransporterBlocks.BuildRequest(sim, e, key, transporters[e.Choice(TransporterBlocks.Carrier)], formulas),
                    T.Access => ConveyorBlocks.BuildAccess(sim, e, key, conveyors[e.Choice(ConveyorBlocks.Belt)], formulas),
                    _ => (Node)new Assign(sim, key, _ => { })
                }, Pause(EnterLeaveBlocks.Load, "load"), !EnterLeaveBlocks.Moves(e) ? null : e.Choice(EnterLeaveBlocks.ConnectType) switch
                {
                    T.Transport => new Transport(sim, key + "/move", transporters[e.Choice(TransporterBlocks.Carrier)], WhereTo()),
                    T.Convey => new Convey(sim, key + "/move", conveyors[e.Choice(ConveyorBlocks.Belt)], WhereTo()),
                    _ => (Node)TransferBlocks.Build(sim, e, key + "/move", doc, structure, formulas, sequences,
                        Time(TransferBlocks.RouteTime, TransferBlocks.RouteTimeVaries), FormulaTime(TransferBlocks.RouteTime))
                }),
                T.Request => TransporterBlocks.BuildRequest(sim, e, key, transporters[e.Choice(TransporterBlocks.Carrier)], formulas),
                T.Transport => new Transport(sim, key, transporters[e.Choice(TransporterBlocks.Carrier)],
                    TransferBlocks.WhereTo(sim, e, key, doc, structure, formulas, sequences)),
                T.Free => new Free(sim, key, transporters[e.Choice(TransporterBlocks.Carrier)]),
                T.Access => ConveyorBlocks.BuildAccess(sim, e, key, conveyors[e.Choice(ConveyorBlocks.Belt)], formulas),
                T.Convey => new Convey(sim, key, conveyors[e.Choice(ConveyorBlocks.Belt)],
                    TransferBlocks.WhereTo(sim, e, key, doc, structure, formulas, sequences)),
                T.Exit => new Exit(sim, key, conveyors[e.Choice(ConveyorBlocks.Belt)]),
                T.StartConveyor or T.StopConveyor => new ConveyorSwitch(sim, key, conveyors[e.Choice(ConveyorBlocks.Belt)], e.Type == T.StartConveyor),
                T.Route or T.PickStation => TransferBlocks.Build(sim, e, key, doc, structure, formulas, sequences,
                    Time(TransferBlocks.RouteTime, TransferBlocks.RouteTimeVaries), FormulaTime(TransferBlocks.RouteTime)),
                T.Buffer => new PartBuffer(sim, key, (int)e.Number("holds")),
                T.Station => new Station(sim, key, new(Time("cycle", "cycleVaries"),
                    e.Breakdowns && !IsFormula("breakdownEvery") ? Seconds("breakdownEvery") : 0,
                    e.Breakdowns && !IsFormula("repair") ? new(Seconds("repair"), e.Choice("repairVaries") != T.Same) : default,
                    e.Changeovers ? (int)e.Number("changeoverEvery") : 0, e.Changeovers ? Time("changeover", "changeoverVaries") : default,
                    TimeAllocations.Of(e))
                {
                    // Old models have no choice for breakdowns, which were always random.
                    RegularBreakdowns = e.Choice("breakdownEveryVaries") == T.Same,
                    TimeToBreakdown = e.Breakdowns ? WithoutPart(FormulaTime("breakdownEvery")) : null,
                    RepairTime = e.Breakdowns ? WithoutPart(FormulaTime("repair")) : null,
                    ChangeoverTime = e.Changeovers ? FormulaTime("changeover") : null
                }, FormulaTime("cycle")),
                _ => throw new InvalidOperationException($"No engine element for {e.Type}.")
            };
        }
        // Every exit is connected, except that of a place for transporter units only.
        foreach (var e in structure.InOrder)
            for (int i = 0; i < e.To.Length; i++)
                if (e.To[i] is { } to) exits.GetValueOrDefault(e.Id, nodes[e.Id]).To(nodes[to], i);
        foreach (var e in structure.InOrder.Where(e => e.Type == T.Statistic)) StatisticBlock.Build(sim, e, structure.KeyOf(e.Id), formulas);
        foreach (var e in structure.InOrder.Where(e => e.Type == T.Failure))
            FailureBlock.Build(e, structure.KeyOf(e.Id), resources[e.Choice(FailureBlock.Resource)], formulas);
        sim.StopWhen = formulas.StopWhen();
        return sim;
    }

    // ---------------------------------------------------------------- running
    internal static void CheckRunnable(ModelDoc doc, string? csvDirectory)
    {
        if (Checker.Check(doc, csvDirectory) is [var first, ..]) throw new RunProblemException(new("The model is not finished", $"{first.Name}: {first.Faults[0].Fix}", []));
        if (doc.Elements.Count == 0) throw new RunProblemException(new("The model is empty", "Add elements before running it.", []));
    }

    /// <param name="limits">Also find what limits output, by running the model again with each candidate 10% faster.
    /// Scenarios to compare leave it out.</param>
    public static RunResult Run(ModelDoc doc, Action<RunProgress>? progress = null, CancellationToken stop = default, string? csvStaging = null,
        string? csvDirectory = null, bool limits = true)
    {
        CheckRunnable(doc, csvDirectory);
        var structure = new Structure(doc);
        var csvErrors = new System.Collections.Concurrent.ConcurrentDictionary<string,string>();
        int repeats = (int)doc.Setting("repeats");
        double hours = doc.Setting("hours"), warmup = doc.Setting("warmup");

        // Step 1: the unchanged model, and everything that could limit it 10% shorter.
        var candidates = repeats == 1 || !limits ? [] : Candidates(structure);
        var baseRuns = new Detail[repeats];
        var hourly = new HourlyObservations[repeats];
        AnimationTrace? animationTrace = null;
        var cases = RunCases([null, .. candidates.Select(c => c.Change)], 1);
        var baseline = cases[0].Output;
        var output = Estimate.Of(baseline);
        var tested = candidates.Select((c, i) => (c.Kind, c.Change, cases[i + 1].Output, Gain: Estimate.Of(Gains(cases[i + 1].Output)))).ToList();

        // A run can start or end just before or after a part, so one part per run proves nothing. A run that ended early
        // measured less time, so one part counts for more there.
        double onePart = 1 / baseRuns.Min(r => r.MeasuredHours), smallest = Math.Max(onePart, SmallestGain * output.Mean);
        var limiting = new List<(LimitKind Kind, Change Change, double[] Output, Estimate Gain)>();
        bool clear = false;
        if (tested.Count > 0 && output.Mean > 0)
        {
            var best = tested.MaxBy(t => t.Gain.Mean);
            bool Beats(double[] other, double margin) =>
                Estimate.Of(Difference(best.Output, other), Confidence) is { } d && d.Low > 0 && d.Mean > margin;
            if (Beats(baseline, smallest))
            {
                limiting = [.. tested.Where(t => t.Change == best.Change || !Beats(t.Output, onePart))];
                clear = tested.All(t => t.Change == best.Change || Beats(t.Output, onePart));
            }
        }

        // Step 2: at the limiting element, or at each of those that tie, the other improvements that apply.
        var more = limiting.Where(l => l.Kind == LimitKind.Station).SelectMany(l => Extra(structure.ByKey(l.Change.Key)!, l.Change.Key)).ToList();
        var improvements = limiting.Select(l => new Case(l.Output, l.Change)).Concat(more.Count == 0 ? [] : RunCases([.. more], 2))
            .Select(c => (Case: c, Gain: Estimate.Of(Gains(c.Output)))).OrderByDescending(x => x.Gain.Mean).ToList();

        return new()
        {
            Signature = structure.Signature,
            AnimationTrace = animationTrace,
            HourlyResources = [.. hourly[0].Resources.Keys.SelectMany(key => Enumerable.Range(0,24).Select(h =>
                new HourlyResource(key,h,hourly.Sum(r=>r.Resources[key].ObservedHours[h]),
                    hourly.Sum(r=>r.Resources[key].BusyUnitHours[h]),hourly.Sum(r=>r.Resources[key].StaffedUnitHours[h]))))],
            HourlyWaits = [.. hourly[0].Waits.Keys.SelectMany(key => Enumerable.Range(0,24).Select(h =>
                new HourlyWait(key,h,hourly.Sum(r=>r.Waits[key][h].Count),hourly.Sum(r=>r.Waits[key][h].Seconds))))],
            CsvErrors = csvErrors.ToDictionary(),
            Visits = [.. hourly.SelectMany(r => r.Visits.Values).GroupBy(v => v.Key).Select(g =>
                new CompletedVisits(g.Key, g.Sum(v => v.Count), g.Sum(v => v.WaitSeconds), g.Sum(v => v.StaySeconds),
                    g.Sum(v => v.FirstContactCount), g.Sum(v => v.FirstContactSeconds)))],
            ResourceSeizures = baseRuns[0].Seizures.Keys.ToDictionary(key => key, key => baseRuns.Select(run => run.Seizures[key]).ToArray()),
            Statistics = RecordedStatistics(baseRuns),
            Responses = Responses(baseRuns, baseline),
            Frequencies = FrequencyStatistics(doc, baseRuns),
            Entities = EntityStatistics(baseRuns),
            Output = output, LowestRun = baseline.Min(), HighestRun = baseline.Max(),
            MeasuredHours = Estimate.Of([.. baseRuns.Select(r => r.MeasuredHours)]), EndedEarly = baseRuns.Count(r => r.EndedEarly),
            IsClear = clear, Limiting = [.. limiting.OrderByDescending(l => l.Gain.Mean).Select(l => l.Change.Key)],
            Candidates = [.. tested.Select(t => new Candidate(t.Change.Key, t.Kind, t.Gain))],
            Improvements = [.. improvements.Select(x => new Improvement(x.Case.Change!.Key, x.Case.Change.Kind, x.Gain, Estimate.Of(x.Case.Output),
                x == improvements[0] || Estimate.Of(Difference(improvements[0].Case.Output, x.Case.Output)).Low <= 0))],
            Stations = [.. baseRuns[0].Stations.Select((s, i) =>
            {
                double Mean(Func<StationTime, double> share) => baseRuns.Average(r => share(r.Stations[i]));
                return new StationTime(s.Key, Mean(x => x.Working), Mean(x => x.Down), Mean(x => x.Changeover), Mean(x => x.Waiting), Mean(x => x.Blocked));
            })],
            // A measure such as a waiting time does not exist in a repeat in which nothing waited there.
            Measures = [.. baseRuns[0].Measures.Select((m, i) => (m.Kind, m.Key, Values: baseRuns.Select(r => r.Measures[i].Value).OfType<double>().ToList()))
                .Where(m => m.Values.Count == repeats).Select(m => new Measure(m.Kind, m.Key, Estimate.Of(m.Values)))],
            PartsIn = baseRuns.Sum(r => r.In), PartsOut = baseRuns.Sum(r => r.Out), PartsInside = baseRuns.Sum(r => r.Inside),
            PartsEnded = baseRuns.Sum(r => r.Ended), PartsInBatches = baseRuns.Sum(r => r.InBatches)
        };

        double[] Gains(double[] changed) => Difference(changed, baseline);

        Case[] RunCases(Change?[] changes, int step)
        {
            int total = changes.Length * repeats, done = 0;
            var results = new double[total];
            var failed = new Exception?[total];
            var reporting = new Lock();
            progress?.Invoke(new(step, 0, total));
            // One processor is left free for the window.
            Parallel.For(0, total, new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, (k, loop) =>
            {
                int c = k / repeats, r = k % repeats;
                try
                {
                    using var recording = changes[c] == null && csvStaging != null ? new CollectionRepeat(csvStaging, csvErrors) : null;
                    var observation = changes[c] == null ? hourly[r] = new HourlyObservations() : null;
                    var sim = Build(doc, structure, changes[c], r, null, stop, recording, observation, csvDirectory);
                    if (changes[c] == null && r == 0)
                        animationTrace = sim.RunWithAnimationTrace(warmup * 3600, hours * 3600);
                    else
                        sim.Run(warmup * 3600, hours * 3600);
                    var detail = new Detail(sim, structure);
                    results[k] = detail.Good;
                    if (changes[c] == null) baseRuns[r] = detail;
                }
                // Break still finishes every earlier run, so the problem reported does not depend on timing.
                catch (Exception e) when (e is DeadlockException or EndlessLoopException or FormatException or NothingMeasuredException)
                {
                    failed[k] = e;
                    loop.Break();
                }
                lock (reporting) progress?.Invoke(new(step, ++done, total));
            });
            int bad = Array.FindIndex(failed, e => e != null);
            if (bad >= 0) throw new RunProblemException(Explain(failed[bad]!, structure, changes[bad / repeats], bad % repeats));
            return [.. changes.Select((change, c) => new Case(results[(c * repeats)..((c + 1) * repeats)], change))];
        }
    }

    private static double[] Difference(double[] a, double[] b) => [.. a.Zip(b, (x, y) => x - y)];

    /// Each response with a value in every repeat, in the order of the results.
    private static RunResponse[] Responses(Detail[] runs, double[] output)
    {
        var list = new List<RunResponse> { new("output", output) };
        void Add(string key, IEnumerable<double?> values)
        {
            double?[] each = [.. values];
            if (each.All(v => v is { } x && double.IsFinite(x))) list.Add(new(key, [.. each.Select(v => v!.Value)]));
        }
        Add("parts/in", runs.Select(r => (double?)r.AllParts.In));
        Add("parts/out", runs.Select(r => (double?)r.AllParts.Out));
        Add("parts/inside", runs.Select(r => (double?)r.AllParts.WorkInProcess));
        Add("parts/time", runs.Select(r => r.AllParts.Total.Mean));
        Add("parts/waiting", runs.Select(r => r.AllParts.Total.Count > 0 ? r.AllParts.Waiting : null));
        for (int i = 0; i < runs[0].Measures.Count; i++)
        {
            var (kind, key, _) = runs[0].Measures[i];
            Add($"measure/{kind}/{key}", runs.Select(r => r.Measures[i].Value));
        }
        foreach (string name in runs[0].Counters.Keys.Order(StringComparer.OrdinalIgnoreCase)) Add($"counter/{name}", runs.Select(r => (double?)r.Counters[name]));
        foreach (string name in runs[0].Tallies.Keys.Order(StringComparer.OrdinalIgnoreCase)) Add($"tally/{name}", runs.Select(r => r.Tallies[name].Mean));
        foreach (string name in runs[0].Levels.Keys.Order(StringComparer.OrdinalIgnoreCase)) Add($"level/{name}", runs.Select(r => (double?)r.Levels[name].Mean));
        foreach (string name in runs[0].Outputs.Keys.Order(StringComparer.OrdinalIgnoreCase)) Add($"end/{name}", runs.Select(r => (double?)r.Outputs[name]));
        return [.. list];
    }

    /// Counters: the count in each repeat. Tallies: the average observation in each repeat that observed anything.
    private static RecordedStatistic[] RecordedStatistics(Detail[] runs) =>
    [
        .. runs[0].Counters.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            var counts = runs.Select(r => r.Counters[name]).ToList();
            return new RecordedStatistic(name, true, Estimate.Of(counts), counts.Min(), counts.Max(), runs.Length, runs.Length);
        }),
        .. runs[0].Tallies.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            var seen = runs.Select(r => r.Tallies[name]).Where(t => t.Count > 0).ToList();
            return new RecordedStatistic(name, false, seen.Count == 0 ? null : Estimate.Of([.. seen.Select(t => t.Mean!.Value)]),
                seen.Count == 0 ? null : seen.Min(t => t.Minimum), seen.Count == 0 ? null : seen.Max(t => t.Maximum), seen.Sum(t => t.Count), seen.Count);
        }),
        // Time-persistent: the average over the measured time in each repeat, and the extremes it held in any.
        .. runs[0].Levels.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(name => new RecordedStatistic(name, false,
            Estimate.Of([.. runs.Select(r => r.Levels[name].Mean)]), runs.Min(r => r.Levels[name].Minimum), runs.Max(r => r.Levels[name].Maximum), 0, runs.Length)
            { Kind = StatisticKind.TimePersistent }),
        // Output: the value at the end of each repeat.
        .. runs[0].Outputs.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            var values = runs.Select(r => r.Outputs[name]).ToList();
            return new RecordedStatistic(name, false, Estimate.Of(values), values.Min(), values.Max(), 0, runs.Length) { Kind = StatisticKind.Output };
        })
    ];

    /// Each value that a frequency statistic held in any repeat. A repeat in which it never held a value spent none of its time there.
    private static FrequencyStatistic[] FrequencyStatistics(ModelDoc doc, Detail[] runs) =>
    [
        .. runs[0].Frequencies.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            var statistic = doc.Elements.FirstOrDefault(e => e.Type == T.Statistic && StatisticBlock.NameOf(e).Equals(name, StringComparison.OrdinalIgnoreCase)
                && StatisticBlock.ReadsState(e));
            var values = runs.SelectMany(r => r.Frequencies[name].Keys).Distinct().Order().ToList();
            // A resource's states: those of its state set in the set's order, then Arena's: idle, busy, inactive, failed.
            var states = statistic == null ? null : StatisticBlock.StateNames(doc, statistic);
            if (states != null) values = [.. states.Select(s => s.Value).Where(values.Contains), .. values.Where(v => !states.Any(s => s.Value == v))];
            var names = states?.ToDictionary(s => s.Value, s => s.Name);
            (long Time, long Stays) At(Detail r, double value) => r.Frequencies[name].GetValueOrDefault(value);
            return new FrequencyStatistic(name, [.. values.Select(v =>
            {
                var shares = runs.Select(r => (double)At(r, v).Time / r.Frequencies[name].Values.Sum(x => x.Time)).ToList();
                var stays = runs.Select(r => (double)At(r, v).Stays).ToList();
                return new FrequencyValue(v, names?.GetValueOrDefault(v), Estimate.Of(shares), Estimate.Of(stays),
                    runs.Sum(r => At(r, v).Time) / 1e6 / stays.Sum());
            })]);
        })
    ];

    /// All parts first, then each entity type by name if any part had one. A type that did not appear in a repeat counts
    /// as none in and none out there.
    private static EntityStatistic[] EntityStatistics(Detail[] runs)
    {
        var types = runs.SelectMany(r => r.EntityTypes.Keys).Distinct().Order(StringComparer.OrdinalIgnoreCase).ThenBy(t => t, StringComparer.Ordinal).ToList();
        EntityStatistic Of(string? type, Func<Detail, EntityFigures?> figures)
        {
            var all = runs.Select(figures).ToList();
            var left = all.OfType<EntityFigures>().Where(f => f.Total.Count > 0).ToList();
            Estimate? Mean(Func<EntityFigures, double?> value) => left.Count == 0 ? null : Estimate.Of([.. left.Select(f => value(f)!.Value)]);
            return new(type, Estimate.Of([.. all.Select(f => (double)(f?.In ?? 0))]), Estimate.Of([.. all.Select(f => (double)(f?.Out ?? 0))]),
                Estimate.Of([.. all.Select(f => f?.WorkInProcess ?? 0)]), Mean(f => f.Total.Mean), Mean(f => f.Working), Mean(f => f.Waiting), Mean(f => f.Blocked),
                left.Count == 0 ? null : left.Min(f => f.Total.Minimum), left.Count == 0 ? null : left.Max(f => f.Total.Maximum))
            {
                ValueAddedSeconds = Mean(f => f.Working - f.NonValueAdded), NonValueAddedSeconds = Mean(f => f.NonValueAdded), TransferSeconds = Mean(f => f.Transfer),
                OtherSeconds = Mean(f => Math.Max(0, f.Total.Mean!.Value - f.Working!.Value - f.Waiting!.Value - f.Transfer!.Value - f.Blocked!.Value))
            };
        }
        return [Of(null, r => r.AllParts), .. types.Any(t => t != "") ? types.Select(t => Of(t, r => r.EntityTypes.GetValueOrDefault(t))) : []];
    }

    private static List<(LimitKind Kind, Change Change)> Candidates(Structure s)
    {
        var list = new List<(LimitKind, Change)>();
        foreach (var e in s.InOrder)
        {
            string key = s.KeyOf(e.Id);
            if (e.Type == T.Station) list.Add((LimitKind.Station, new(key, ChangeKind.ShorterTime, [e.Id], "cycle", Shorter)));
            if (e.Cyclic) list.Add((LimitKind.Process,new(key,ChangeKind.ShorterTime,[e.Id],"work",Shorter)));
            if (e.Type != T.Resource) continue;
            // People shared by several processes are one limit: all the work they do counts.
            var users = s.InOrder.Where(p => p.Type == T.Process && !p.Cyclic && ProcessActions.UsesResource(p) && p["resource"].Text == e.Id).ToList();
            if (users.Count == 0) continue;
            list.Add((users.Count == 1 ? LimitKind.Process : LimitKind.Resource,
                new(users.Count == 1 ? s.KeyOf(users[0].Id) : key, ChangeKind.ShorterTime, [.. users.Select(u => u.Id)], "work", Shorter)));
        }
        var random = s.InOrder.Where(e => e.Type == T.Create && e.Choice("arrivals") != T.Always).Select(e => e.Id).ToHashSet();
        if (random.Count > 0) list.Add((LimitKind.Arrivals, new(Arrivals, ChangeKind.MoreArrivals, random, "interval", Shorter)));
        return list;
    }

    private static IEnumerable<Change> Extra(Element station, string key)
    {
        if (station.Breakdowns) yield return new(key, ChangeKind.ShorterRepair, [station.Id], "repair", Half);
        if (station.Changeovers) yield return new(key, ChangeKind.ShorterChangeover, [station.Id], "changeover", Half);
    }

    /// One repeat's entity statistics for one type, or for all parts, without the simulation.
    private sealed record EntityFigures(long In, long Out, double WorkInProcess, Observations Total, double? Working, double? Waiting, double? Blocked,
        double? NonValueAdded, double? Transfer)
    {
        public static EntityFigures Of(EntityTypeStatistics s) => new(s.In, s.Out, s.WorkInProcess.Mean, s.TotalSeconds,
            s.WorkingSeconds.Mean, s.WaitingSeconds.Mean, s.BlockedSeconds.Mean, s.NonValueAddedSeconds.Mean, s.TransferSeconds.Mean);
    }

    /// What one repeat of the unchanged model showed.
    private sealed class Detail
    {
        public readonly double Good;
        public readonly long In, Out, Inside, Ended, InBatches;
        public readonly List<StationTime> Stations = [];
        public readonly Dictionary<string,long> Seizures = [];
        public readonly List<(MeasureKind Kind, string Key, double? Value)> Measures = [];
        public readonly Dictionary<string, double> Counters;
        public readonly Dictionary<string, Observations> Tallies;
        public readonly Dictionary<string, (double Mean, double Minimum, double Maximum)> Levels;
        public readonly Dictionary<string, double> Outputs;
        /// For each frequency statistic, the time in microseconds at each value it held, and the stays.
        public readonly Dictionary<string, Dictionary<double, (long Time, long Stays)>> Frequencies;
        /// After the warm-up, up to the end of the run: less than the run setting if it ended early.
        public readonly double MeasuredHours;
        public readonly bool EndedEarly;
        public readonly EntityFigures AllParts;
        public readonly Dictionary<string, EntityFigures> EntityTypes;

        public Detail(Simulation sim, Structure structure)
        {
            if (sim.Now <= sim.Warmup) throw new NothingMeasuredException(sim.Seconds, sim.Ending == RunEnding.StopCondition, sim.Warmup / 1e6);
            double hours = MeasuredHours = (sim.Now - sim.Warmup) / 3.6e9;
            EndedEarly = sim.EndedEarly;
            (In, Out, Inside, Ended, InBatches) = (sim.Created, sim.Disposed, sim.Inside, sim.Consumed, sim.Stored);
            AllParts = EntityFigures.Of(sim.Entities.All);
            EntityTypes = sim.Entities.Types.ToDictionary(t => t.Key, t => EntityFigures.Of(t.Value));
            Counters = sim.Statistics.Counters.ToDictionary(StringComparer.OrdinalIgnoreCase);
            Tallies = sim.Statistics.Tallies.ToDictionary(StringComparer.OrdinalIgnoreCase);
            Levels = sim.Statistics.Levels.ToDictionary(l => l.Key, l => (l.Value.Mean, l.Value.Minimum, l.Value.Maximum), StringComparer.OrdinalIgnoreCase);
            Outputs = sim.Statistics.Outputs.ToDictionary(StringComparer.OrdinalIgnoreCase);
            Frequencies = sim.Statistics.Frequencies.ToDictionary(f => f.Key, f => f.Value.Values.ToDictionary(), StringComparer.OrdinalIgnoreCase);
            foreach (var node in sim.Nodes)
                switch (node)
                {
                    case Dispose d:
                        string countAs = structure.ByKey(d.Key)!.Choice("countAs");
                        if (countAs == T.Output) Good += d.Counted / hours;
                        else Measures.Add((countAs == T.Scrap ? MeasureKind.ScrapPerHour : MeasureKind.NotCountedPerHour, d.Key, d.Counted / hours));
                        break;
                    case Station s:
                        Stations.Add(new(s.Key, s.Share(StationState.Working), s.Share(StationState.Down), s.Share(StationState.Changeover),
                            s.Share(StationState.Waiting), s.Share(StationState.Blocked)));
                        break;
                    case Process p:
                        Measures.Add((MeasureKind.WaitSeconds, p.Key, p.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, p.Key, p.PartsWaiting.Mean));
                        break;
                    case Seize hold:
                        Measures.Add((MeasureKind.WaitSeconds, hold.Key, hold.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, hold.Key, hold.PartsWaiting.Mean));
                        break;
                    case Hold h:
                        Measures.Add((MeasureKind.HeldSeconds, h.Key, h.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, h.Key, h.PartsWaiting.Mean));
                        break;
                    case Request r:
                        Measures.Add((MeasureKind.UnitWaitSeconds, r.Key, r.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, r.Key, r.PartsWaiting.Mean));
                        break;
                    case Access a:
                        Measures.Add((MeasureKind.SpaceWaitSeconds, a.Key, a.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, a.Key, a.PartsWaiting.Mean));
                        break;
                    case Match m:
                        Measures.Add((MeasureKind.MatchSeconds, m.Key, m.WaitSeconds.Mean));
                        Measures.Add((MeasureKind.PartsWaiting, m.Key, m.PartsWaiting.Mean));
                        break;
                    case Release:
                        break;
                    case Batch batch:
                        Measures.Add((MeasureKind.PartsInBuffer, batch.Key, batch.Content.Mean));
                        if (batch.HasMaximumWait)
                        {
                            Measures.Add((MeasureKind.BatchesReleasedBySize, batch.Key, batch.ReleasedBySize));
                            Measures.Add((MeasureKind.BatchesReleasedByMaximumWait, batch.Key, batch.ReleasedByMaximumWait));
                        }
                        break;
                    case Create c:
                        if (structure.ByKey(c.Key)!.Choice("arrivals") != T.Always) Measures.Add((MeasureKind.PartsWaitingToEnter, c.Key, c.Content.Mean));
                        break;
                    case PartBuffer b:
                        Measures.Add((MeasureKind.PartsInBuffer, b.Key, b.Content.Mean));
                        break;
                }
            foreach (var r in sim.Resources)
            {
                Measures.Add((MeasureKind.ResourceInUse, r.Key, r.InUse.Mean / r.Capacity));
                Measures.Add((MeasureKind.ResourceBusy, r.Key, r.InUse.Mean));
                if (r.IsScheduled) Measures.Add((MeasureKind.ScheduledCapacity,r.Key,r.MeanStaffedCapacity));
                Seizures.Add(r.Key,r.Seizures);
                Measures.Add((MeasureKind.ResourceSeizures,r.Key,r.Seizures));
                if (r.CanFail)
                {
                    Measures.Add((MeasureKind.ResourceDown, r.Key, r.Failed.Mean));
                    Measures.Add((MeasureKind.ResourceFailures, r.Key, r.Failures));
                }
            }
            foreach (var t in sim.Transporters)
            {
                Measures.Add((MeasureKind.TransporterBusy, t.Key, t.BusyUnits.Mean));
                Measures.Add((MeasureKind.TransporterInUse, t.Key, t.BusyUnits.Mean / t.Units.Count));
            }
            foreach (var c in sim.Conveyors)
            {
                Measures.Add((MeasureKind.ConveyorParts, c.Key, c.PartsOn.Mean));
                Measures.Add((MeasureKind.ConveyorUse, c.Key, c.CellsTaken.Mean / c.TotalCells));
            }
        }
    }

    // ---------------------------------------------------------------- problems
    /// A repeat ended before any time was measured: at the start, or during the warm-up.
    private sealed class NothingMeasuredException(double seconds, bool stopped, double warmupSeconds) : Exception("Nothing was measured.")
    {
        public double Seconds => seconds;
        /// By the stop condition. Otherwise nothing was left to happen.
        public bool Stopped => stopped;
        public double WarmupSeconds => warmupSeconds;
    }

    // An element built as several engine elements names the others after its own key, as in "enter 1/unload".
    private static readonly System.Text.RegularExpressions.Regex EngineKey = new(@"\b[a-z][A-Za-z]* [0-9]+(?:/(?:unload|free|exit|release|load|move)\b)?\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static RunProblem Explain(Exception problem, Structure s, Change? change, int replication)
    {
        string Name(string key) => s.ByKey(key)!.DisplayName;
        static string Show(double seconds) => seconds < 120 ? $"{seconds:0.#} s" : seconds < 7200 ? $"{seconds / 60:0.#} min" : $"{seconds / 3600:0.#} h";
        string Testing() => change == null ? "" : $", while testing a change at {(change.Key == Arrivals ? "the arrivals" : Name(change.Key))}";
        string When(double seconds) => $"after {Show(seconds)} of simulated time, in repeat {replication + 1}" + Testing();

        // The engine names elements by their keys, such as "resource 1": the model's names are shown instead.
        if (problem is FormatException)
            return new("Formula error", $"{EngineKey.Replace(problem.Message, m => s.ByKey(m.Value)?.DisplayName ?? m.Value)} (repeat {replication+1})", []);
        if (problem is NothingMeasuredException nothing)
        {
            string when = (nothing.Seconds == 0 ? $"at the start of repeat {replication + 1}{Testing()}" : When(nothing.Seconds))
                + (nothing.WarmupSeconds > 0 ? $", before the warm-up of {Show(nothing.WarmupSeconds)} was over" : "");
            string warmup = nothing.WarmupSeconds > 0 ? ", or shorten the warm-up" : "";
            return new("Nothing was measured", nothing.Stopped
                ? $"The stop condition was true {when}, so the repeat ended without measuring anything. Change the stop condition{warmup}."
                : $"Nothing was left to happen {when}, so the repeat ended without measuring anything. Make sure parts keep arriving, "
                    + $"for example that no Create stops after 0 arrivals{warmup}.", []);
        }
        if (problem is EndlessLoopException loop)
            return new("Parts go round without end", $"Parts keep moving through {Name(loop.Element)} without any time passing, {When(loop.Seconds)}. Make sure the loop has a Station or Process in it and a way out.", [loop.Element]);

        var d = (DeadlockException)problem;
        var back = d.Waits.FirstOrDefault(w => s.IsBefore(s.ByKey(w.WaitsFor)!, s.ByKey(w.Element)!), d.Waits[0]);
        string[] keys = [.. d.Waits.Select(w => s.KeyOf(s.ByKey(w.Element)!.Id)).Distinct()];
        string fix = s.ByKey(back.Element)!.Type == T.Buffer
            ? $"Let {Name(back.Element)} hold more parts."
            : $"Add a Buffer on the connection from {Name(back.Element)} back to {Name(back.WaitsFor)}, so that parts can wait there.";
        string waits = string.Join(", and ", d.Waits.Select(w => w.Element == w.WaitsFor
            ? $"{Name(w.Element)} holds a part that must go back into {Name(w.Element)} itself" : $"{Name(w.Element)} waits for space in {Name(w.WaitsFor)}"));
        return new($"Parts are stuck at {List(keys.Select(Name))}", $"{waits}. These parts can never move again. It happened {When(d.Seconds)}. {fix}", keys);
    }

    /// "A", "A and B" or "A, B and C".
    public static string List(IEnumerable<string> names, string last = "and")
    {
        var n = names.ToList();
        return n.Count < 2 ? string.Concat(n) : $"{string.Join(", ", n.SkipLast(1))} {last} {n[^1]}";
    }
}
