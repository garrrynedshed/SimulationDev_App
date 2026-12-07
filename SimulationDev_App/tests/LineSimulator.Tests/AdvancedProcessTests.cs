using System.Globalization;
using System.IO;
using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.Tests;

/// Arena's Advanced Process modules.
internal static class AdvancedProcessTests
{
    internal static void Run()
    {
        Check.Title("Advanced Process: Hold and Signal");
        HoldAndSignal();
        Check.Title("Advanced Process: Hold until a condition is true");
        Scan();
        Check.Title("Advanced Process: Search and Remove");
        SearchAndRemove();
        SearchValuesAndBatches();
        Check.Title("Advanced Process: Match");
        Match();
        Check.Title("Advanced Process: Pickup and Dropoff");
        PickupAndDropoff();
        Check.Title("Advanced Process: Statistic");
        Statistics();
        Frequencies();
        Check.Title("Advanced Process: Failure");
        Failures();
        FailuresWhileBusyAndByUses();
        Check.Title("Advanced Process: ReadWrite");
        ReadWrite();
        Check.Title("Advanced Process: Store, Unstore and Adjust Variable");
        StoreAndUnstore();
        StorageProblems();
        AdjustVariable();
        Check.Title("Advanced Process: StateSet");
        StateSets();
        StateSetProblems();
    }

    /// Parts every so many seconds, the first after one interval.
    private static string Every(ModelTests.Builder b, string name, double seconds, string type = "")
    {
        string id = b.Add("create", name, ("arrivals", "distribution", ""), ("interval", seconds, "s"));
        if (type != "") b.Editor.SetValue(id, CreateArrivals.EntityType, Value.Choice(type));
        return id;
    }
    private static string Output(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "output", ""));
    private static string Neither(ModelTests.Builder b, string name) => b.Add("dispose", name, ("countAs", "neither", ""));
    private static T Node<T>(Simulation sim, ModelDoc doc, string id) where T : Node => (T)sim[new Structure(doc).KeyOf(id)];
    private static long Out(Simulation sim, ModelDoc doc, string id) => Node<Dispose>(sim, doc, id).Counted;
    private static bool Ready(ModelDoc doc, string what)
    {
        var problems = Checker.Check(doc);
        return Check.That(what, problems.Count == 0, string.Join("; ", problems.SelectMany(p => p.Faults.Select(f => $"{p.Name}: {f.Fix}"))));
    }
    /// One hour, without warm-up.
    private static Simulation Hour(ModelDoc doc)
    {
        var sim = Experiment.Build(doc, 0);
        sim.Run(0, 3600);
        return sim;
    }
    private static bool Faulted(ModelDoc doc, string id, string field, bool missing) =>
        Checker.Check(doc).Any(p => p.Id == id && p.Faults.Any(f => f.Field == field && f.Missing == missing));

    private static void HoldAndSignal()
    {
        // A part every minute waits for a signal sent every 10 minutes.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60), clock = Every(b, "Clock", 600);
        string hold = b.Add("hold", "Wait");
        Check.That("A new Hold waits for a signal, and asks for the value", Faulted(b.Editor.Doc, hold, AdvancedBlocks.WaitFor, missing: true));
        b.Editor.SetValue(hold, AdvancedBlocks.WaitFor, Value.Choice("1"));
        string signal = b.Add("signal", "Go", (AdvancedBlocks.SignalValue, "1", ""));
        string output = Output(b, "Out");
        b.Line(parts, hold, output);
        b.Line(clock, signal, Neither(b, "Ticks"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Hold and Signal model is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Hold and Signal survive saving and opening", reopened.Find(hold)!.Choice(AdvancedBlocks.WaitFor) == "1"
            && new Structure(reopened).Signature == new Structure(doc).Signature);

        var sim = Hour(doc);
        var held = Node<Hold>(sim, doc, hold);
        // The signal at 10 min comes before the part due then, which waits for the next one.
        Check.That("Each signal releases every part waiting for it: 9, then 10 at each later signal; the last part waits",
            Out(sim, doc, output) == 59 && held.Queued == 1, $"{Out(sim, doc, output)} out, {held.Queued} waiting");
        Check.That("Waiting in the Hold: 19,200 s for 59 parts", Math.Abs(held.WaitSeconds.Mean!.Value - 19200.0 / 59) < 1e-6 && held.WaitSeconds.Count == 59,
            $"{held.WaitSeconds.Mean} s, {held.WaitSeconds.Count} parts");
        Check.That("Parts waiting at any moment: 19,200 part-seconds in an hour", Math.Abs(held.PartsWaiting.Mean - 19200.0 / 3600) < 1e-9, $"{held.PartsWaiting.Mean}");
        var result = Experiment.Run(doc);
        string key = new Structure(doc).KeyOf(hold);
        Check.That("The report has the Hold's wait and queue", result.Measures.Any(m => m.Kind == MeasureKind.HeldSeconds && m.Key == key && Math.Abs(m.Value.Mean - 19200.0 / 59) < 1e-6)
            && result.Measures.Any(m => m.Kind == MeasureKind.PartsWaiting && m.Key == key));
        // 65 parts left: the 59 that waited, and the 6 that sent the signals without waiting.
        Check.That("Time in the Hold counts as waiting time", result.Entities[0].WaitingSeconds is { } w && Math.Abs(w.Mean - 19200.0 / 65) < 1e-6,
            $"{result.Entities[0].WaitingSeconds?.Mean}");

        b.Editor.SetValue(hold, AdvancedBlocks.Limit, Value.Choice("4"));
        Check.That("The Hold's limit changes the results' signature", new Structure(b.Doc(1, 0, 1)).Signature != new Structure(doc).Signature);
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("The Hold's limit: each signal releases 4 parts here", Out(sim, b.Editor.Doc, output) == 24, $"{Out(sim, b.Editor.Doc, output)}");
        b.Editor.SetValue(hold, AdvancedBlocks.Limit, Value.Blank);
        b.Editor.SetValue(signal, AdvancedBlocks.SignalLimit, Value.Choice("2.9"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("The Signal's limit, with the fraction cut off: each signal releases 2 parts", Out(sim, b.Editor.Doc, output) == 12, $"{Out(sim, b.Editor.Doc, output)}");
        b.Editor.SetValue(signal, AdvancedBlocks.SignalLimit, Value.Blank);
        b.Editor.SetValue(hold, AdvancedBlocks.WaitFor, Value.Choice("2"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("Parts that wait for another value stay", Out(sim, b.Editor.Doc, output) == 0 && Node<Hold>(sim, b.Editor.Doc, hold).Queued == 60);
        b.Editor.SetValue(hold, AdvancedBlocks.WaitFor, Value.Choice("1.9"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("Signal values are whole numbers: 1.9 waits for 1", Out(sim, b.Editor.Doc, output) == 59);

        // A second Hold that waits for the same value: one signal releases at most 5 in all, Hold by Hold.
        b.Editor.SetValue(hold, AdvancedBlocks.WaitFor, Value.Choice("1"));
        string more = Every(b, "More parts", 60), second = b.Add("hold", "Wait too", (AdvancedBlocks.WaitFor, "1", "")), output2 = Output(b, "Out too");
        b.Line(more, second, output2);
        b.Editor.SetValue(signal, AdvancedBlocks.SignalLimit, Value.Choice("5"));
        doc = b.Doc(1, 0, 1);
        sim = Hour(doc);
        long first = Out(sim, doc, output), other = Out(sim, doc, output2);
        Check.That("The Signal's limit counts parts from all Holds, taken Hold by Hold", first + other == 30 && Math.Min(first, other) == 0, $"{first} and {other}");

        // Released parts that cannot move on wait in the Hold, in the order they were released.
        b = new ModelTests.Builder();
        parts = Every(b, "Parts", 60);
        clock = Every(b, "Clock", 600);
        hold = b.Add("hold", "Wait", (AdvancedBlocks.WaitFor, "1", ""));
        output = Output(b, "Out");
        b.Line(parts, hold, b.Station("Slow", 100), output);
        b.Line(clock, b.Add("signal", "Go", (AdvancedBlocks.SignalValue, "1", "")), Neither(b, "Ticks"));
        doc = b.Doc(1, 0, 1);
        sim = Hour(doc);
        held = Node<Hold>(sim, doc, hold);
        Check.That("Released parts wait in the Hold for room: 30 out, 29 still in the Hold and 1 of them waiting for a signal",
            Out(sim, doc, output) == 30 && held.Inside == 29 && held.Queued == 1, $"{Out(sim, doc, output)} out, {held.Inside} in the Hold, {held.Queued} waiting");
    }

    private static void Scan()
    {
        // A gate lets the next part go only when the machine is free, so parts wait at the gate instead of in the queue.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60), machine = b.Add("resource", "Machine", ("count", 1, ""));
        string gate = b.Add("hold", "Gate", (AdvancedBlocks.Kind, AdvancedBlocks.ForCondition, ""));
        Check.That("A Hold that waits for a condition asks for it", Faulted(b.Editor.Doc, gate, AdvancedBlocks.Condition, missing: true));
        b.Editor.SetValue(gate, AdvancedBlocks.Condition, Value.Choice("NR(Machine) == 0"));
        string work = b.Add("process", "Work", ("resource", machine, ""), ("work", 150, "s")), output = Output(b, "Out");
        b.Line(parts, gate, work, output);
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Gate model is ready");
        var sim = Hour(doc);
        var held = Node<Hold>(sim, doc, gate);
        var process = Node<Process>(sim, doc, work);
        Check.That("The first part finds the machine free and goes at once; each later one goes as the part before it leaves",
            Out(sim, doc, output) == 23 && process.WaitSeconds.Mean == 0 && process.PartsWaiting.Mean == 0,
            $"{Out(sim, doc, output)} out, wait at the machine {process.WaitSeconds.Mean} s");
        Check.That("Parts wait at the gate instead: 90 s more for each part than for the one before",
            held.WaitSeconds.Count == 24 && Math.Abs(held.WaitSeconds.Mean!.Value - 1035) < 1e-6, $"{held.WaitSeconds.Count} parts, {held.WaitSeconds.Mean} s");

        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("NQ(Gate) >= 10"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "A formula can read the Hold's queue");
        sim = Hour(doc);
        Check.That("NQ reads the parts waiting in a Hold", sim.Ending == RunEnding.StopCondition && Node<Hold>(sim, doc, gate).Queued == 10,
            $"{sim.Ending}, {Node<Hold>(sim, doc, gate).Queued} waiting");
    }

    private static void SearchAndRemove()
    {
        // Orders wait on a shelf. Every 5 minutes a picker looks for a rush order and ships it.
        var b = new ModelTests.Builder();
        string normal = Every(b, "Normal", 60, "Normal"), rush = Every(b, "Rush", 600, "Rush"), picker = Every(b, "Picker", 300);
        string shelf = b.Add("hold", "Shelf", (AdvancedBlocks.Kind, AdvancedBlocks.ForRemove, ""));
        b.Line(normal, shelf, Neither(b, "Never"));
        b.Editor.Connect(rush, 0, shelf);
        string search = b.Add("search", "Find rush");
        Check.That("A Search asks for the Hold and the condition", Faulted(b.Editor.Doc, search, AdvancedBlocks.Queue, missing: true)
            && Faulted(b.Editor.Doc, search, AdvancedBlocks.SearchCondition, missing: true));
        b.Editor.SetValue(search, AdvancedBlocks.Queue, Value.Choice(shelf));
        b.Editor.SetValue(search, AdvancedBlocks.SearchCondition, Value.Choice("Entity.Type == \"Rush\""));
        string place = b.Add("record", "Place", ("recordType", RecordBlock.Expression, ""), ("expression", "J", ""));
        string remove = b.Add("remove", "Take", (AdvancedBlocks.Queue, shelf, ""), (AdvancedBlocks.Place, "J", ""));
        string shipped = Output(b, "Shipped"), pickers = Neither(b, "Pickers"), idle = Neither(b, "Idle");
        b.Line(picker, search, place, remove, pickers);
        b.Editor.Connect(search, 1, idle);
        b.Editor.Connect(remove, 1, shipped);
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Shelf model is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Search and Remove survive saving and opening", new Structure(reopened).Signature == new Structure(doc).Signature);

        var sim = Hour(doc);
        var held = Node<Hold>(sim, doc, shelf);
        // Each rush order arrives just before a picker looks, so it is found at once, behind the normal orders.
        Check.That("Every rush order is found and shipped; the other pickers find none", Out(sim, doc, shipped) == 6 && Out(sim, doc, pickers) == 6
            && Out(sim, doc, idle) == 6 && held.Queued == 60, $"{Out(sim, doc, shipped)} shipped, {Out(sim, doc, idle)} found none, {held.Queued} on the shelf");
        Check.That("J is the rush order's place on the shelf: 10, 20, ... 60", sim.Statistics.Tally("Place") is { Count: 6, Mean: 35 },
            $"{sim.Statistics.Tally("Place")?.Count} times, {sim.Statistics.Tally("Place")?.Mean} on average");

        b.Editor.SetValue(remove, AdvancedBlocks.Place, Value.Choice("J + 100"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("Where no part waits at that place, nothing is removed", Out(sim, b.Editor.Doc, shipped) == 0 && Node<Hold>(sim, b.Editor.Doc, shelf).Queued == 66);
        b.Editor.SetValue(remove, AdvancedBlocks.Place, Value.Blank);
        sim = Hour(b.Doc(1, 0, 1));
        // The oldest order goes instead, so the rush orders stay and every picker after the first finds one.
        Check.That("Without a place, Remove takes the first part", Out(sim, b.Editor.Doc, shipped) == 11 && Node<Hold>(sim, b.Editor.Doc, shelf).Queued == 55,
            $"{Out(sim, b.Editor.Doc, shipped)} shipped, {Node<Hold>(sim, b.Editor.Doc, shelf).Queued} on the shelf");

        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable J text = \"none\""));
        Check.That("J declared as text is refused, because a Search sets it to a number", Faulted(b.Editor.Doc, search, AdvancedBlocks.SearchType, missing: false));
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable J number = 0"));
        Check.That("J declared as a number is fine", Checker.Check(b.Editor.Doc).Count == 0);
        b.Editor.Remove(shelf);
        Check.That("Deleting the Hold leaves the Search and Remove asking for one", Faulted(b.Editor.Doc, search, AdvancedBlocks.Queue, missing: true)
            && Faulted(b.Editor.Doc, remove, AdvancedBlocks.Queue, missing: true));
    }

    private static void SearchValuesAndBatches()
    {
        // Values of J: the first whose square is over 50.
        var b = new ModelTests.Builder();
        string ask = Every(b, "Ask", 600);
        string search = b.Add("search", "Square", (AdvancedBlocks.SearchType, AdvancedBlocks.ForValues, ""), (AdvancedBlocks.SearchCondition, "J * J > 50", ""));
        Check.That("A search of values asks for the last one", Faulted(b.Editor.Doc, search, AdvancedBlocks.To, missing: true));
        b.Editor.SetValue(search, AdvancedBlocks.To, Value.Choice("10"));
        string found = b.Add("record", "Found", ("recordType", RecordBlock.Expression, ""), ("expression", "J", ""));
        string missed = b.Add("record", "Missed", ("recordType", RecordBlock.Expression, ""), ("expression", "J", ""));
        b.Line(ask, search, found, Output(b, "Out"));
        b.Editor.Connect(search, 1, missed);
        b.Editor.Connect(missed, 0, Neither(b, "None"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Search of values is ready");
        var sim = Hour(doc);
        Check.That("J goes up from 1 and stops at 8", sim.Statistics.Tally("Found") is { Count: 6, Mean: 8 }, $"{sim.Statistics.Tally("Found")?.Mean}");
        b.Editor.SetValue(search, AdvancedBlocks.From, Value.Choice("10"));
        b.Editor.SetValue(search, AdvancedBlocks.To, Value.Choice("1"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("From a higher value to a lower one, J goes down: 10", sim.Statistics.Tally("Found") is { Mean: 10 });
        b.Editor.SetValue(search, AdvancedBlocks.SearchCondition, Value.Choice("J > 10"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("When nothing is found, J is 0 and the part takes Not found", sim.Statistics.Tally("Missed") is { Count: 6, Mean: 0 }
            && sim.Statistics.Tally("Found") is { Count: 0 });

        // The parts in a temporary batch of 3: the first one after the first.
        b = new ModelTests.Builder();
        string item = Every(b, "Item", 60);
        string batch = b.Add("batch", "Box", ("batchType", "temporary", ""), ("batchSize", 3, ""));
        search = b.Add("search", "Look", (AdvancedBlocks.SearchType, AdvancedBlocks.InBatch, ""), (AdvancedBlocks.SearchCondition, "J >= 2", ""));
        found = b.Add("record", "Found", ("recordType", RecordBlock.Expression, ""), ("expression", "J", ""));
        b.Line(item, batch, search, found, b.Add("separate", "Unbox", ("separateType", "split", "")), Output(b, "Out"));
        b.Editor.Connect(search, 1, Neither(b, "None"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "Search of a batch is ready");
        sim = Hour(doc);
        Check.That("A batch search looks through the parts in the batch", sim.Statistics.Tally("Found") is { Count: 20, Mean: 2 },
            $"{sim.Statistics.Tally("Found")?.Count} batches, J = {sim.Statistics.Tally("Found")?.Mean}");
    }

    private static void Match()
    {
        // A base every minute and a lid every 1.5 minutes: each lid takes the base that has waited longest.
        var b = new ModelTests.Builder();
        string bases = Every(b, "Bases", 60, "Base"), lids = Every(b, "Lids", 90, "Lid");
        string pair = b.Add("match", "Pair");
        Check.That("A new Match has two queues, and asks for each part's queue", b.Editor.Doc.Find(pair)!.ExitLabels.SequenceEqual(["Queue 1", "Queue 2"])
            && Faulted(b.Editor.Doc, pair, AdvancedBlocks.MatchQueue, missing: true));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchQueue, Value.Choice("1 + (Entity.Type == \"Lid\")"));
        string basesOut = Output(b, "Bases out"), lidsOut = Neither(b, "Lids out");
        b.Line(bases, pair, basesOut);
        b.Editor.Connect(lids, 0, pair);
        b.Editor.Connect(pair, 1, lidsOut);
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Match model is ready");
        var sim = Hour(doc);
        var match = Node<Engine.Match>(sim, doc, pair);
        Check.That("Each lid leaves with a base, each by its own exit; 20 bases are left waiting",
            Out(sim, doc, basesOut) == 40 && Out(sim, doc, lidsOut) == 40 && match.Queued == 20, $"{Out(sim, doc, basesOut)} bases, {Out(sim, doc, lidsOut)} lids, {match.Queued} waiting");
        Check.That("The bases wait 30 s longer each time; the lids not at all", match.WaitSeconds.Count == 80 && Math.Abs(match.WaitSeconds.Mean!.Value - 307.5) < 1e-9,
            $"{match.WaitSeconds.Count} parts, {match.WaitSeconds.Mean} s");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Match survives saving and opening", reopened.Find(pair)!.To.SequenceEqual(doc.Find(pair)!.To) && new Structure(reopened).Signature == new Structure(doc).Signature);

        b.Editor.SetValue(pair, AdvancedBlocks.MatchCount, new(3));
        var three = b.Editor.Doc.Find(pair)!;
        Check.That("A third queue adds a third exit, and the first two keep their connections",
            three.ExitLabels.Length == 3 && three.To.SequenceEqual([basesOut, lidsOut, null]) && Faulted(b.Editor.Doc, pair, "to2", missing: true));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchCount, new(6));
        Check.That("A Match takes 2 to 5 queues", Faulted(b.Editor.Doc, pair, AdvancedBlocks.MatchCount, missing: false));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchCount, new(2));
        Check.That("Back to two queues", b.Editor.Doc.Find(pair)!.To.SequenceEqual([basesOut, lidsOut]));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchQueue, Value.Choice("3"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("A part whose queue does not exist stops the run, and says why", problem?.Problem.Text.Contains("numbered 1 to 2") == true, problem?.Message ?? "no problem");

        // Only parts of the same order match: every third base is for order 1, and every lid is.
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Order number"));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchQueue, Value.Choice("1 + (Entity.Type == \"Lid\")"));
        b.Editor.SetValue(lids, "interval", new(60, "", "s"));
        string baseOrder = b.Add("assign", "Base order", ("lines", "Order = MOD(TNOW / 60, 3)", "")), lidOrder = b.Add("assign", "Lid order", ("lines", "Order = 1", ""));
        b.Line(bases, baseOrder, pair);
        b.Line(lids, lidOrder, pair);
        b.Editor.SetValue(pair, AdvancedBlocks.MatchType, Value.Choice(AdvancedBlocks.SameValue));
        Check.That("Matching by value asks for the value", Faulted(b.Editor.Doc, pair, AdvancedBlocks.MatchBy, missing: true));
        b.Editor.SetValue(pair, AdvancedBlocks.MatchBy, Value.Choice("Order"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "Match by value is ready");
        sim = Hour(doc);
        Check.That("Only parts with the same order leave together: 20 pairs, 80 parts left waiting",
            Out(sim, doc, basesOut) == 20 && Out(sim, doc, lidsOut) == 20 && Node<Engine.Match>(sim, doc, pair).Queued == 80,
            $"{Out(sim, doc, basesOut)} pairs, {Node<Engine.Match>(sim, doc, pair).Queued} waiting");
    }

    private static void PickupAndDropoff()
    {
        // Boxes wait at a dock. A truck every 10 minutes picks up 5, drives for 100 s and drops them off.
        var b = new ModelTests.Builder();
        string boxes = Every(b, "Boxes", 60, "Box"), trucks = Every(b, "Trucks", 600, "Truck");
        string dock = b.Add("hold", "Dock", (AdvancedBlocks.Kind, AdvancedBlocks.ForRemove, ""));
        b.Line(boxes, dock, Neither(b, "Never"));
        string pickup = b.Add("pickup", "Load", (AdvancedBlocks.PickupCount, "5", ""));
        Check.That("A Pickup asks for the Hold", Faulted(b.Editor.Doc, pickup, AdvancedBlocks.Queue, missing: true));
        b.Editor.SetValue(pickup, AdvancedBlocks.Queue, Value.Choice(dock));
        string drop = b.Add("dropoff", "Unload", (AdvancedBlocks.DropCount, "5", ""));
        string kind = b.Add("record", "Truck type", ("recordType", RecordBlock.Expression, ""), ("expression", "Entity.Type == \"Truck\"", ""));
        string delivered = Output(b, "Delivered");
        b.Line(trucks, pickup, b.Add("travel", "Drive", ("travelTime", 100, "s")), drop, Neither(b, "Trucks out"));
        b.Line(drop, kind, delivered);
        b.Editor.Connect(drop, 1, kind);
        b.Editor.Connect(drop, 0, b.Editor.Doc.Elements.Single(e => e.Name == "Trucks out").Id);
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Pickup and Dropoff model is ready");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Pickup and Dropoff survive saving and opening", new Structure(reopened).Signature == new Structure(doc).Signature);
        var sim = Hour(doc);
        Check.That("Each truck delivers 5 boxes; the last is still driving with its 5 when the hour ends",
            Out(sim, doc, delivered) == 25 && Node<Hold>(sim, doc, dock).Queued == 30 && sim.Stored == 5,
            $"{Out(sim, doc, delivered)} delivered, {Node<Hold>(sim, doc, dock).Queued} at the dock, {sim.Stored} on the way");
        Check.That("The boxes keep their own type", sim.Statistics.Tally("Truck type") is { Count: 25, Mean: 0 });
        b.Editor.SetValue(drop, AdvancedBlocks.DropValues, Value.Choice(AdvancedBlocks.Take));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("Or take the truck's", sim.Statistics.Tally("Truck type") is { Count: 25, Mean: 1 });
        b.Editor.SetValue(drop, AdvancedBlocks.DropCount, Value.Choice("2"));
        sim = Hour(b.Doc(1, 0, 1));
        Check.That("Dropping off 2 of 5: the other 3 leave with the truck", Out(sim, b.Editor.Doc, delivered) == 10 && sim.Consumed == 15,
            $"{Out(sim, b.Editor.Doc, delivered)} delivered, {sim.Consumed} left with the trucks");
        b.Editor.SetValue(drop, AdvancedBlocks.DropCount, Value.Choice("50"));
        b.Editor.SetValue(pickup, AdvancedBlocks.PickupCount, Value.Choice("100"));
        sim = Hour(b.Doc(1, 0, 1));
        // 9 boxes for the first truck, 10 for each later one, and the last truck is on the way with 10.
        Check.That("Asking for more than there are takes them all", Out(sim, b.Editor.Doc, delivered) == 49 && Node<Hold>(sim, b.Editor.Doc, dock).Queued == 1
            && sim.Stored == 10, $"{Out(sim, b.Editor.Doc, delivered)} delivered, {Node<Hold>(sim, b.Editor.Doc, dock).Queued} at the dock, {sim.Stored} on the way");
    }

    private static void Statistics()
    {
        // As in HoldAndSignal: parts every minute wait in a Hold for a signal every 10 minutes.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60), clock = Every(b, "Clock", 600);
        string hold = b.Add("hold", "Wait", (AdvancedBlocks.WaitFor, "1", ""));
        b.Line(parts, hold, Output(b, "Out"));
        b.Line(clock, b.Add("signal", "Go", (AdvancedBlocks.SignalValue, "1", "")), Neither(b, "Ticks"));
        string waiting = b.Add("statistic", "Waiting");
        Check.That("A new Statistic collects an average over time, and asks for the formula",
            b.Editor.Doc.Find(waiting)!.Choice(StatisticBlock.Kind) == StatisticBlock.OverTime && Faulted(b.Editor.Doc, waiting, StatisticBlock.Formula, missing: true));
        b.Editor.SetValue(waiting, StatisticBlock.Formula, Value.Choice("NQ(Wait)"));
        string average = b.Add("statistic", "Average", (StatisticBlock.Kind, StatisticBlock.AtEnd, ""), (StatisticBlock.Formula, "DAVG(Waiting)", ""));
        string left = b.Add("statistic", "Left", (StatisticBlock.Kind, StatisticBlock.AtEnd, ""), (StatisticBlock.Formula, "NQ(Wait) + TNOW / 3600", ""));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Statistic model is ready, with nothing connected to the statistics");
        Check.That("Formulas can name DAVG of an average over time, and only of one",
            ModelFormulas.Names(doc).Contains("DAVG(Waiting)") && !ModelFormulas.Names(doc).Any(n => n.StartsWith("DAVG(Left", StringComparison.Ordinal)));
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("Statistics survive saving and opening", reopened.Find(average)!.Choice(StatisticBlock.Kind) == StatisticBlock.AtEnd
            && reopened.Find(average)!.Choice(StatisticBlock.Formula) == "DAVG(Waiting)" && new Structure(reopened).Signature == new Structure(doc).Signature);

        var sim = Hour(doc);
        var level = sim.Statistics.LevelOf("Waiting")!;
        // None wait for the first minute; later, up to 10 wait just before each signal after the first.
        Check.That("An average over time: 19,200 part-seconds in an hour, from 0 to 10 parts",
            Math.Abs(level.Mean - 19200.0 / 3600) < 1e-9 && level.Minimum == 0 && level.Maximum == 10, $"{level.Mean}, {level.Minimum} to {level.Maximum}");
        Check.That("It agrees with the Hold's own figure", Math.Abs(level.Mean - Node<Hold>(sim, doc, hold).PartsWaiting.Mean) < 1e-9);
        Check.That("Outputs are worked out at the end: DAVG reads the average, and one part waits at 1 h",
            Math.Abs(sim.Statistics.Outputs["Average"] - 19200.0 / 3600) < 1e-9 && sim.Statistics.Outputs["Left"] == 2,
            $"{sim.Statistics.Outputs.GetValueOrDefault("Average")}, {sim.Statistics.Outputs.GetValueOrDefault("Left")}");
        sim = Experiment.Build(doc, 0);
        sim.Run(600, 3000);
        level = sim.Statistics.LevelOf("Waiting")!;
        // A value held for no time does not count: at 10 min the signal empties the Hold and the part due then comes in.
        Check.That("After a 10-minute warm-up: 16,500 part-seconds in 50 minutes, from 1 to 10 parts",
            Math.Abs(level.Mean - 5.5) < 1e-9 && level.Minimum == 1 && level.Maximum == 10, $"{level.Mean}, {level.Minimum} to {level.Maximum}");

        var twice = b.Doc(1, 0, 2);
        var result = Experiment.Run(twice);
        var over = result.Statistics.SingleOrDefault(s => s.Name == "Waiting");
        var end = result.Statistics.SingleOrDefault(s => s.Name == "Left");
        Check.That("The report has the average over time, with the smallest and largest values",
            over is { Kind: StatisticKind.TimePersistent, Minimum: 0, Maximum: 10, Repeats: 2 } && Math.Abs(over.Value!.Mean - 19200.0 / 3600) < 1e-9, $"{over}");
        Check.That("And the value at the end of each repeat", end is { Kind: StatisticKind.Output, Minimum: 2, Maximum: 2, Repeats: 2 } && end.Value!.Mean == 2, $"{end}");
        var sent = WorkerMessage.FromLine(new WorkerMessage(Result: result).ToLine()).Result!;
        Check.That("The kinds survive the trip from the worker", sent.Statistics.Select(s => s.Kind).SequenceEqual(result.Statistics.Select(s => s.Kind)));
        var rows = ResultsWorkbook.Sheets(twice, result).Single(s => s.Name == "Recorded statistics").Rows;
        Check.That("The workbook names each kind, and counts observations only for tallies",
            rows.Any(r => r[0] as string == "Waiting" && r[1] as string == "Time-persistent" && r[6] == null)
            && rows.Any(r => r[0] as string == "Left" && r[1] as string == "Output" && r[6] == null));

        string record = b.Add("record", "Count parts", ("recordType", RecordBlock.Count, ""), ("statistic", "left", ""));
        Check.That("A Record that collects a statistic of the same name is refused", Faulted(b.Editor.Doc, left, "name", missing: false));
        b.Editor.Remove(record);
        b.Editor.SetValue(average, StatisticBlock.Formula, Value.Choice("DAVG(Left)"));
        Check.That("DAVG reads only an average over time", Faulted(b.Editor.Doc, average, StatisticBlock.Formula, missing: false));
        b.Editor.SetValue(average, StatisticBlock.Formula, Value.Choice("DAVG(Nothing)"));
        Check.That("Or a statistic that does not exist", Faulted(b.Editor.Doc, average, StatisticBlock.Formula, missing: false));
        b.Editor.SetValue(average, StatisticBlock.Formula, Value.Choice("DAVG(Waiting)"));
        string before = new Structure(b.Doc(1, 0, 1)).Signature;
        b.Editor.Rename(left, "Remaining");
        Check.That("Renaming a statistic changes the results' signature, since the results go by its name", new Structure(b.Doc(1, 0, 1)).Signature != before);
        b.Editor.Rename(left, "Left");
        b.Editor.SetValue(left, StatisticBlock.Formula, Value.Choice("NQ(Wait)"));
        Check.That("So does changing its formula", new Structure(b.Doc(1, 0, 1)).Signature != before);
        b.Editor.SetValue(left, StatisticBlock.Formula, Value.Choice("NQ(Wait) + TNOW / 3600"));
        Check.That("Putting both back gives the same signature", new Structure(b.Doc(1, 0, 1)).Signature == before);

        // As in Arena, during the warm-up DAVG counts from the start. The run stops at 20 min, inside a warm-up of an hour.
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("TNOW >= 1200"));
        sim = Experiment.Build(b.Doc(1, 0, 1), 0);
        sim.Run(3600, 3600);
        Check.That("During the warm-up the average counts from the start: 6,000 part-seconds in 20 minutes",
            sim.Seconds == 1200 && Math.Abs(sim.Statistics.LevelOf("Waiting")!.Mean - 5) < 1e-9 && Math.Abs(sim.Statistics.Outputs["Average"] - 5) < 1e-9,
            $"{sim.Seconds} s, {sim.Statistics.LevelOf("Waiting")!.Mean}, DAVG {sim.Statistics.Outputs.GetValueOrDefault("Average")}");
    }

    private static void Frequencies()
    {
        // As in Statistics: parts every minute wait in a Hold for a signal every 10 minutes. 0 wait for the first minute;
        // after that, 1 to 9 wait for a minute each in every 10 minutes, and 10 for the last minute before each signal after the first.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60), clock = Every(b, "Clock", 600);
        string hold = b.Add("hold", "Wait", (AdvancedBlocks.WaitFor, "1", ""));
        b.Line(parts, hold, Output(b, "Out"));
        b.Line(clock, b.Add("signal", "Go", (AdvancedBlocks.SignalValue, "1", "")), Neither(b, "Ticks"));
        string queue = b.Add("statistic", "Queue", (StatisticBlock.Kind, StatisticBlock.Frequency, ""), (StatisticBlock.Formula, "NQ(Wait)", ""));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A frequency statistic is ready");
        Check.That("A frequency survives saving and opening", ModelFile.Read(ModelFile.Write(doc)).Find(queue)!.Choice(StatisticBlock.Kind) == StatisticBlock.Frequency
            && StatisticBlock.Summary(doc.Find(queue)!) == "Frequency");
        Check.That("Formulas cannot read a frequency with DAVG", !ModelFormulas.Names(doc).Contains("DAVG(Queue)"));

        var values = Hour(doc).Statistics.Frequencies["Queue"].Values;
        Check.That("A frequency of a queue: 0 parts for 60 s, 1 to 9 parts for 360 s each in 6 stays, 10 parts for 300 s in 5",
            values.Count == 11 && values[0] == (60_000_000, 1) && Enumerable.Range(1, 9).All(n => values[n] == (360_000_000, 6)) && values[10] == (300_000_000, 5),
            string.Join(", ", values.Select(v => $"{v.Key}: {v.Value.Time / 1e6} s in {v.Value.Stays}")));
        var sim = Experiment.Build(doc, 0);
        sim.Run(600, 3000);
        values = sim.Statistics.Frequencies["Queue"].Values;
        // A value held for no time does not count: at each signal, the Hold empties and the part due then comes in.
        Check.That("After a 10-minute warm-up, only the measured time counts: 1 to 10 parts for 300 s each in 5 stays",
            values.Count == 10 && Enumerable.Range(1, 10).All(n => values[n] == (300_000_000, 5)), string.Join(", ", values.Select(v => $"{v.Key}: {v.Value.Time / 1e6} s in {v.Value.Stays}")));
        var result = Experiment.Run(b.Doc(1, 0, 2));
        var report = result.Frequencies.Single();
        Check.That("The report lists the values from the smallest, as numbers", report.Values.Select(v => v.Value).SequenceEqual(Enumerable.Range(0, 11).Select(n => (double)n))
            && report.Values.All(v => v.State == null) && Math.Abs(report.Values[1].Share.Mean - 0.1) < 1e-12 && report.Values[1].Share.HasInterval);

        b.Editor.SetValue(queue, StatisticBlock.Formula, Value.Choice("TNOW"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(2, 0, 1)));
        Check.That("A formula that takes more than 100 values stops the run, and says why", problem?.Problem.Text.Contains("took more than 100 values") == true,
            problem?.Message ?? "no problem");
    }

    /// Parts out, failures and the share of the hour the machine was down, in a one-hour run of the model.
    private static (long Out, long Failures, double Down, double Ended) FailureHour(ModelTests.Builder b, string output)
    {
        var sim = Hour(b.Doc(1, 0, 1));
        var machine = sim.Resources.Single();
        return (Out(sim, b.Editor.Doc, output), machine.Failures, machine.Failed.Mean, sim.Seconds);
    }

    private static void Failures()
    {
        // A machine that never runs out of work: 100 parts come at 1 min, and each takes 100 s. It fails 650 s after the
        // start and after each repair, and is down for 170 s.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60);
        b.Editor.SetValue(parts, CreateArrivals.PerArrival, Value.Choice("100"));
        b.Editor.SetValue(parts, CreateArrivals.Max, Value.Choice("1"));
        string machine = b.Add("resource", "Machine", ("count", 1, ""));
        string output = Output(b, "Out");
        b.Line(parts, b.Add("process", "Work", ("resource", machine, ""), ("work", 100, "s")), output);
        string failure = b.Add("failure", "Wear");
        Check.That("A new Failure asks for the resource, the up time and the down time", Faulted(b.Editor.Doc, failure, FailureBlock.Resource, missing: true)
            && Faulted(b.Editor.Doc, failure, FailureBlock.UpTime, missing: true) && Faulted(b.Editor.Doc, failure, FailureBlock.DownTime, missing: true));
        b.Editor.SetValue(failure, FailureBlock.Resource, Value.Choice(machine));
        b.Editor.SetValue(failure, FailureBlock.UpTime, Value.Choice("650"));
        b.Editor.SetValue(failure, FailureBlock.UpUnit, Value.Choice("s"));
        b.Editor.SetValue(failure, FailureBlock.DownTime, Value.Choice("170 / 60"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "Failure model is ready, with nothing connected to the failure");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("A Failure survives saving and opening", reopened.Find(failure)!.Choice(FailureBlock.Resource) == machine
            && reopened.Find(failure)!.Choice(FailureBlock.DownUnit) == "min" && new Structure(reopened).Signature == new Structure(doc).Signature);

        // From the end of each repair: 7 parts, the failure 650 s on during the 7th, and 170 s down.
        var ignore = FailureHour(b, output);
        Check.That("Ignore, the first rule: the down time starts at once and the part at work finishes; 6 + 3 × 7 + 3 parts",
            ignore is { Out: 30, Failures: 4 } && Math.Abs(ignore.Down - 680.0 / 3600) < 1e-9, $"{ignore}");
        b.Editor.SetValue(failure, FailureBlock.Rule, Value.Choice(FailureBlock.Wait));
        Check.That("The rule changes the results' signature", new Structure(b.Doc(1, 0, 1)).Signature != new Structure(doc).Signature);
        // The down time starts 50 s later, when the 7th part is done.
        var wait = FailureHour(b, output);
        Check.That("Wait: the part at work finishes before the down time starts; 6 + 3 × 7 + 1 parts",
            wait is { Out: 28, Failures: 4 } && Math.Abs(wait.Down - 680.0 / 3600) < 1e-9, $"{wait}");
        b.Editor.SetValue(failure, FailureBlock.Rule, Value.Choice(FailureBlock.Preempt));
        // The part at work stops with 10 s or 60 s left, and finishes them first after the repair.
        var preempt = FailureHour(b, output);
        Check.That("Preempt: the part at work stops, and finishes after the repair; 5 + 7 + 6 + 7 + 3 parts",
            preempt is { Out: 28, Failures: 4 } && Math.Abs(preempt.Down - 680.0 / 3600) < 1e-9, $"{preempt}");

        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("STATE(Machine) == FAILED_RES"));
        Ready(b.Doc(1, 0, 1), "A formula can read the resource's state");
        double preemptStops = FailureHour(b, output).Ended;
        b.Editor.SetValue(failure, FailureBlock.Rule, Value.Choice(FailureBlock.Wait));
        double waitStops = FailureHour(b, output).Ended;
        Check.That("STATE reads FAILED_RES from the moment the machine is down: at 650 s, or at 660 s when it waits for the part",
            preemptStops == 650 && waitStops == 660, $"{preemptStops} s and {waitStops} s");
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Blank);
        b.Add("statistic", "Down", (StatisticBlock.Formula, "STATE(Machine) == FAILED_RES", ""));
        var sim = Hour(b.Doc(1, 0, 1));
        Check.That("An average over time of STATE(Machine) == FAILED_RES is the share of the time down",
            Math.Abs(sim.Statistics.LevelOf("Down")!.Mean - sim.Resources.Single().Failed.Mean) < 1e-12, $"{sim.Statistics.LevelOf("Down")!.Mean}");
        // Idle until the parts come at 1 min. Down 170 s from 660 s, 1,530 s, 2,400 s and 3,270 s, once the part at work is done; busy otherwise.
        b.Add("statistic", "States", (StatisticBlock.Kind, StatisticBlock.Frequency, ""), (StatisticBlock.Formula, "STATE(Machine)", ""));
        sim = Hour(b.Doc(1, 0, 1));
        var states = sim.Statistics.Frequencies["States"].Values;
        Check.That("A frequency of STATE(Machine): idle 60 s, busy 2,860 s in 5 stays, failed 680 s in 4",
            states.Count == 3 && states[-1] == (60_000_000, 1) && states[-2] == (2_860_000_000, 5) && states[-4] == (680_000_000, 4),
            string.Join(", ", states.Select(v => $"{v.Key}: {v.Value.Time / 1e6} s in {v.Value.Stays}")));

        var result = Experiment.Run(b.Doc(1, 0, 2));
        string key = new Structure(b.Editor.Doc).KeyOf(machine);
        Check.That("The report has the share of the time down and the failures per repeat",
            result.Measures.Any(m => m.Kind == MeasureKind.ResourceDown && m.Key == key && Math.Abs(m.Value.Mean - 680.0 / 3600) < 1e-9)
            && result.Measures.Any(m => m.Kind == MeasureKind.ResourceFailures && m.Key == key && m.Value.Mean == 4)
            && ResultsWorkbook.Describe(MeasureKind.ResourceDown) == "Down for failures, share of the time");
        var shares = result.Frequencies.SingleOrDefault(f => f.Name == "States")?.Values ?? [];
        Check.That("The report names the states in Arena's order, with each share of the time, the stays and the average stay",
            shares.Select(v => v.State).SequenceEqual(["Idle", "Busy", "Failed"]) && shares.Select(v => v.Stays.Mean).SequenceEqual([1.0, 5, 4])
            && Math.Abs(shares[1].Share.Mean - 2860.0 / 3600) < 1e-12 && shares[1].Share.HasInterval && shares[1].AverageSeconds == 572 && shares[2].AverageSeconds == 170,
            string.Join("; ", shares.Select(v => $"{v.State} {v.Share.Mean} {v.Stays.Mean} {v.AverageSeconds}")));
        var sent = WorkerMessage.FromLine(new WorkerMessage(Result: result).ToLine()).Result!;
        Check.That("The frequencies survive the trip from the worker", sent.Frequencies.Single().Values.Select(v => (v.Value, v.State, v.Share, v.Stays, v.AverageSeconds))
            .SequenceEqual(shares.Select(v => (v.Value, v.State, v.Share, v.Stays, v.AverageSeconds))));
        var frequencyRows = ResultsWorkbook.Sheets(b.Doc(1, 0, 2), result).Single(s => s.Name == "Frequencies").Rows;
        Check.That("The workbook has a row for each value, with the state's name beside it",
            frequencyRows.Count == 3 && frequencyRows[0][0] as string == "States" && frequencyRows[0][1] is -1.0 && frequencyRows[0][2] as string == "Idle");

        b.Editor.SetValue(failure, FailureBlock.UpTime, Value.Choice("0"));
        b.Editor.SetValue(failure, FailureBlock.DownTime, Value.Choice("0"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("An up time and a down time of 0 stop the run, and say why, naming the resource", problem?.Problem.Text.Contains("again and again") == true
            && problem.Problem.Text.StartsWith("Machine: ", StringComparison.Ordinal), problem?.Message ?? "no problem");
        b.Editor.SetValue(failure, FailureBlock.DownTime, Value.Choice("-1"));
        problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("So does a negative down time", problem?.Problem.Text.Contains("cannot be negative") == true, problem?.Message ?? "no problem");
        b.Editor.SetValue(failure, FailureBlock.Kind, Value.Choice(FailureBlock.AfterUses));
        Check.That("A failure after a number of uses asks for it", Faulted(b.Editor.Doc, failure, FailureBlock.Uses, missing: true));
        b.Editor.Remove(machine);
        Check.That("Deleting the resource leaves the Failure asking for one", Faulted(b.Editor.Doc, failure, FailureBlock.Resource, missing: true));
    }

    private static void FailuresWhileBusyAndByUses()
    {
        // A part every minute takes 30 s, so the machine is busy half the time. It is down for 2 min each time it fails.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 60), machine = b.Add("resource", "Machine", ("count", 1, "")), output = Output(b, "Out");
        b.Line(parts, b.Add("process", "Work", ("resource", machine, ""), ("work", 30, "s")), output);
        string failure = b.Add("failure", "Wear", (FailureBlock.Resource, machine, ""), (FailureBlock.UpTime, "290", ""), (FailureBlock.UpUnit, "s", ""),
            (FailureBlock.DownTime, "2", ""));
        Ready(b.Doc(1, 0, 1), "Failure every 290 s is ready");
        var always = FailureHour(b, output);
        // Every 410 s from 290 s; the last, at 3,570 s, lasts to the end.
        Check.That("An up time that counts all the time: 9 failures, down 990 s", always.Failures == 9 && Math.Abs(always.Down - 990.0 / 3600) < 1e-9, $"{always}");
        b.Editor.SetValue(failure, FailureBlock.Counts, Value.Choice(FailureBlock.WhileBusy));
        // 290 s of work: during the 10th part at first, and 600 s apart after that, as the queue clears after each repair.
        var busy = FailureHour(b, output);
        Check.That("An up time that counts only while busy: 5 failures, down 600 s, 59 parts", busy is { Failures: 5, Out: 59 } && Math.Abs(busy.Down - 600.0 / 3600) < 1e-9,
            $"{busy}");
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("STATE(Machine) == FAILED_RES"));
        Check.That("The first failure comes 20 s into the 10th part's work", FailureHour(b, output).Ended == 620, $"{FailureHour(b, output).Ended} s");

        b.Editor.SetValue(failure, FailureBlock.Kind, Value.Choice(FailureBlock.AfterUses));
        b.Editor.SetValue(failure, FailureBlock.Uses, Value.Choice("10.9"));
        Check.That("Or as the 10th part gives the machine back: the number of uses is a whole number", FailureHour(b, output).Ended == 630,
            $"{FailureHour(b, output).Ended} s");
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Blank);
        var uses = FailureHour(b, output);
        Check.That("After every 10 uses: 5 failures, down 600 s, 59 parts", uses is { Failures: 5, Out: 59 } && Math.Abs(uses.Down - 600.0 / 3600) < 1e-9, $"{uses}");
        b.Editor.SetValue(failure, FailureBlock.Uses, Value.Choice("0"));
        var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
        Check.That("Fewer than 1 use stops the run, and says why", problem?.Problem.Text.Contains("1 or more") == true, problem?.Message ?? "no problem");
    }

    private static void ReadWrite()
    {
        // Ten orders, a minute apart, each read the next line of a file: a size into an attribute, a lot into a variable and
        // a kind into Entity.Type. The file has headings, Windows line ends, a comma, a line break and doubled quotes in
        // quoted values, and an empty line at the end.
        var folder = Directory.CreateTempSubdirectory("read-write-test-");
        try
        {
            string path = Path.Combine(folder.FullName, "orders.csv");
            const string Orders = "Size,Lot,Kind\r\n2,\"A, first\",Small\r\n5,\"B\r\non two lines\",Large\r\n3.5,\"C \"\"quoted\"\", with a comma\",Small\r\n\r\n";
            File.WriteAllText(path, Orders);
            const string LastLot = "C \"quoted\", with a comma";
            var b = new ModelTests.Builder();
            b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("attribute Size number\nvariable Lot text = \"none\""));
            string orders = Every(b, "Orders", 60);
            b.Editor.SetValue(orders, CreateArrivals.Max, Value.Choice("10"));
            string read = b.Add("readWrite", "Read order");
            var fresh = b.Editor.Doc.Find(read)!;
            Check.That("A new ReadWrite asks for the file and the names, skips a line of headings, and sends parts out by File ended at the end",
                Faulted(b.Editor.Doc, read, ReadWriteBlock.File, missing: true) && Faulted(b.Editor.Doc, read, ReadWriteBlock.Into, missing: true)
                && fresh.Choice(ReadWriteBlock.Headings) == "yes" && fresh.ExitLabels.SequenceEqual(["Read", "File ended"]));
            b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice(path));
            b.Editor.SetValue(read, ReadWriteBlock.Into, Value.Choice("Size\nLot\nEntity.Type"));
            string sizes = b.Add("record", "Sizes", ("recordType", RecordBlock.Expression, ""), ("expression", "Size", ""));
            string small = b.Add("record", "Small", ("recordType", RecordBlock.Expression, ""), ("expression", "Entity.Type == \"Small\"", ""));
            string output = Output(b, "Out"), ended = Neither(b, "Ended");
            b.Line(orders, read, sizes, small, output);
            b.Editor.Connect(read, 1, ended);
            var doc = b.Doc(1, 0, 1);
            Ready(doc, "ReadWrite model is ready");
            var reopened = ModelFile.Read(ModelFile.Write(doc));
            Check.That("A ReadWrite survives saving and opening", reopened.Find(read)!.Choice(ReadWriteBlock.Into) == "Size\nLot\nEntity.Type"
                && reopened.Find(read)!.Choice(ReadWriteBlock.File) == path && new Structure(reopened).Signature == new Structure(doc).Signature);

            var sim = Hour(doc);
            Check.That("Three orders read a line each, and the other seven leave by File ended", Out(sim, doc, output) == 3 && Out(sim, doc, ended) == 7
                && Node<ReadLines>(sim, doc, read).Read == 3, $"{Out(sim, doc, output)} out, {Out(sim, doc, ended)} ended");
            Check.That("The sizes 2, 5 and 3.5 go into the attribute", sim.Statistics.Tally("Sizes") is { Count: 3, Mean: 3.5 }, $"{sim.Statistics.Tally("Sizes")?.Mean}");
            Check.That("The kinds go into Entity.Type: the comma in quotes stays in its value", sim.Statistics.Tally("Small") is { Count: 3, Mean: { } share }
                && Math.Abs(share - 2.0 / 3) < 1e-12, $"{sim.Statistics.Tally("Small")?.Mean}");
            Check.That("The variable holds the last lot read, with its doubled quotes read as one", sim.Variables.GetValueOrDefault("Lot") as string == LastLot,
                $"{sim.Variables.GetValueOrDefault("Lot")}");

            // Starting again: Small, Large, Small, three times, and Small once more.
            b.Editor.SetValue(read, ReadWriteBlock.AtEnd, Value.Choice(ReadWriteBlock.Rewind));
            Check.That("Starting again from the first line leaves one exit, still connected", b.Editor.Doc.Find(read)!.To is [var next] && next == sizes);
            sim = Hour(b.Doc(1, 0, 1));
            Check.That("Starting again from the first line: all ten orders read, 3.35 on average and seven of them Small",
                Out(sim, b.Editor.Doc, output) == 10 && sim.Statistics.Tally("Sizes") is { Count: 10, Mean: { } mean } && Math.Abs(mean - 3.35) < 1e-12
                && Math.Abs(sim.Statistics.Tally("Small")!.Mean!.Value - 0.7) < 1e-12, $"{Out(sim, b.Editor.Doc, output)} out, {sim.Statistics.Tally("Sizes")?.Mean}");
            b.Editor.SetValue(read, ReadWriteBlock.AtEnd, Value.Choice(ReadWriteBlock.Exit));
            Check.That("Back to leaving by File ended, the new exit waits for a connection", b.Editor.Doc.Find(read)!.To is [_, null]
                && Checker.Check(b.Editor.Doc).Any(p => p.Id == read));
            b.Editor.Connect(read, 1, ended);

            b.Editor.SetValue(read, ReadWriteBlock.Headings, Value.Choice("no"));
            var problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That("Read as values, the headings stop the run: the message gives the line and the column",
                problem?.Problem.Text.Contains("Read order: line 1 of orders.csv, column 1: 'Size' is not a number, which Size needs.") == true, problem?.Message ?? "no problem");
            b.Editor.SetValue(read, ReadWriteBlock.Headings, Value.Choice("yes"));
            File.WriteAllText(path, Orders.Replace("3.5,", "x,", StringComparison.Ordinal));
            problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That("Lines are counted as in the file, with the line break in quotes", problem?.Problem.Text.Contains("line 5 of orders.csv, column 1: 'x' is not a number") == true,
                problem?.Message ?? "no problem");
            File.WriteAllText(path, Orders);

            b.Editor.SetValue(read, ReadWriteBlock.Into, Value.Choice("Size\n-\nEntity.Type"));
            sim = Hour(b.Doc(1, 0, 1));
            Check.That("- skips a column: the lot is never read", !sim.Variables.ContainsKey("Lot") && sim.Statistics.Tally("Sizes") is { Count: 3, Mean: 3.5 });
            b.Editor.SetValue(read, ReadWriteBlock.Into, Value.Choice("Size\nLot\nEntity.Type\nNope"));
            Check.That("A name that is not declared is refused", Checker.Check(b.Editor.Doc).Any(p => p.Id == read
                && p.Faults.Any(f => f.Field == ReadWriteBlock.Into && !f.Missing && f.Fix.Contains("Unknown name 'Nope'", StringComparison.Ordinal))));
            b.Editor.SetValue(read, ReadWriteBlock.Into, Value.Choice("-\n-"));
            Check.That("Only columns to skip leaves the names to fill in", Faulted(b.Editor.Doc, read, ReadWriteBlock.Into, missing: true));
            b.Editor.SetValue(read, ReadWriteBlock.Into, Value.Choice("Size\nLot\nEntity.Type"));
            b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice("orders.xlsx"));
            Check.That("Only .csv and .txt files can be read", Faulted(b.Editor.Doc, read, ReadWriteBlock.File, missing: false));

            // A file named without its folder is found in the model's folder.
            b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice("orders.csv"));
            var elsewhere = Directory.CreateTempSubdirectory("read-write-elsewhere-");
            try
            {
                Check.That("A file named without its folder is looked for in the model's folder",
                    Checker.Check(b.Editor.Doc, folder.FullName).Count == 0 && Checker.Check(b.Editor.Doc, elsewhere.FullName).Any(p => p.Id == read
                        && p.Faults.Any(f => f.Field == ReadWriteBlock.File && f.Fix.StartsWith("There is no file", StringComparison.Ordinal))));
            }
            finally { elsewhere.Delete(true); }
            var result = Experiment.Run(b.Doc(1, 0, 2), csvDirectory: folder.FullName);
            Check.That("Each repeat reads the file from its first line", result.Statistics.SingleOrDefault(s => s.Name == "Sizes") is { Repeats: 2, Value.Mean: 3.5 },
                $"{result.Statistics.SingleOrDefault(s => s.Name == "Sizes")}");
            var trace = AnimationPreview.Capture(b.Doc(1, 0, 1), fileDirectory: folder.FullName);
            Check.That("The animation preview finds the file in the model's folder too", trace != null);

            // The list separator and decimal sign of the region, and the apostrophe the Data collection block puts before
            // values that look like formulas to a spreadsheet.
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new("fr-CA");
                string separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
                File.WriteAllText(Path.Combine(folder.FullName, "region.csv"),
                    string.Join(separator, "Size", "Lot", "Kind") + "\n" + string.Join(separator, "\"2,5\"", "A", "Small") + "\n" + string.Join(separator, "'-7", "'=x", "Large") + "\n");
                b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice(Path.Combine(folder.FullName, "region.csv")));
                b.Editor.SetValue(read, ReadWriteBlock.Style, Value.Choice("excel"));
                sim = Hour(b.Doc(1, 0, 1));
                Check.That("Excel style reads with the region's separator and decimal comma, and takes off the protecting apostrophe",
                    sim.Statistics.Tally("Sizes") is { Count: 2, Mean: -2.25 } && sim.Variables.GetValueOrDefault("Lot") as string == "=x",
                    $"{sim.Statistics.Tally("Sizes")?.Mean}, {sim.Variables.GetValueOrDefault("Lot")}");
            }
            finally { CultureInfo.CurrentCulture = culture; }

            // With one exit, nothing leaves by File ended.
            b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice(path));
            b.Editor.SetValue(read, ReadWriteBlock.Style, Value.Choice("standard"));
            b.Editor.Remove(ended);
            b.Editor.SetValue(read, ReadWriteBlock.AtEnd, Value.Choice(ReadWriteBlock.Error));
            problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That("Stop the run: the fourth order stops it, and the message names the ReadWrite",
                problem?.Problem.Text.StartsWith("Read order: part 4 found no line left to read. The file has 3.", StringComparison.Ordinal) == true, problem?.Message ?? "no problem");

            // Reading nothing: the orders that find no line left keep their values. They have no size, so the sizes are not recorded.
            b.Editor.SetValue(read, ReadWriteBlock.AtEnd, Value.Choice(ReadWriteBlock.Ignore));
            b.Editor.Remove(sizes);
            b.Editor.Connect(read, 0, small);
            sim = Hour(b.Doc(1, 0, 1));
            Check.That("Reading nothing: all ten orders go on; seven of them have no kind, and the lot stays the last one read",
                Out(sim, b.Editor.Doc, output) == 10 && Node<ReadLines>(sim, b.Editor.Doc, read).Read == 3
                && Math.Abs(sim.Statistics.Tally("Small")!.Mean!.Value - 0.2) < 1e-12 && sim.Variables.GetValueOrDefault("Lot") as string == LastLot,
                $"{Out(sim, b.Editor.Doc, output)} out, {sim.Statistics.Tally("Small")?.Mean}");

            File.WriteAllText(Path.Combine(folder.FullName, "short.csv"), "Size,Lot\n1,X\n");
            b.Editor.SetValue(read, ReadWriteBlock.File, Value.Choice(Path.Combine(folder.FullName, "short.csv")));
            problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That("A line with fewer values than names stops the run", problem?.Problem.Text.Contains("line 2 of short.csv has 2 values, but there are 3 names to read into") == true,
                problem?.Message ?? "no problem");
            File.WriteAllText(Path.Combine(folder.FullName, "short.csv"), "Size,Lot,Kind\n");
            b.Editor.SetValue(read, ReadWriteBlock.AtEnd, Value.Choice(ReadWriteBlock.Rewind));
            problem = Check.Throws<RunProblemException>(() => Experiment.Run(b.Doc(1, 0, 1)));
            Check.That("A file with nothing to read again and again stops the run", problem?.Problem.Text.Contains("short.csv has no lines to read again and again") == true,
                problem?.Message ?? "no problem");
        }
        finally { folder.Delete(true); }
    }

    private static string Stopped(ModelDoc doc) => Check.Throws<RunProblemException>(() => Experiment.Run(doc))?.Problem.Text ?? "no problem";
    private static string Tallied(ModelTests.Builder b, string name, string expression) =>
        b.Add("record", name, ("recordType", RecordBlock.Expression, ""), ("expression", expression, ""));

    private static void StoreAndUnstore()
    {
        // A part every 10 s spends 25 s in the oven, so two or three are in it at any moment: 2.5 on average.
        var b = new ModelTests.Builder();
        string parts = Every(b, "Parts", 10);
        string store = b.Add("store", "Load");
        Check.That("A new Store asks for its storage", Faulted(b.Editor.Doc, store, VariableBlocks.Storage, missing: true));
        b.Editor.SetValue(store, VariableBlocks.Storage, Value.Choice("Oven"));
        string bake = b.Add("process", "Bake", (ProcessActions.Field, ProcessActions.Delay, ""), ("work", 25, "s"), ("workVaries", "same", ""));
        b.Line(parts, store, bake, b.Add("unstore", "Unload"), Output(b, "Out"));
        b.Add("statistic", "In oven", (StatisticBlock.Formula, "NSTO(Oven)", ""));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A Store and an Unstore are ready, with a Statistic of NSTO");
        Check.That("Formulas can name NSTO of each storage a Store uses", ModelFormulas.Names(doc).Contains("NSTO(Oven)"));
        var sim = Experiment.Build(doc, 0);
        sim.Run(60, 3600);
        var oven = sim.Statistics.LevelOf("In oven")!;
        Check.That("NSTO counts the parts in a storage: 2.5 on average, from 2 to 3", Math.Abs(oven.Mean - 2.5) < 1e-9 && oven.Minimum == 2 && oven.Maximum == 3,
            $"{oven.Mean}, {oven.Minimum} to {oven.Maximum}");
        Check.That("A storage only counts: the parts are in the Process", sim.Storages.Count("Oven") == Node<LineSimulator.Engine.Element>(sim, doc, bake).Inside
            && sim.Storages.Count("Oven") > 0);

        // Two storages. An Unstore without a storage takes the part out of the last one it entered.
        b = new ModelTests.Builder();
        string rack = b.Add("store", "Rack it", (VariableBlocks.Storage, "Rack", ""));
        string shelf = b.Add("store", "Shelve it", (VariableBlocks.Storage, "Shelf", ""));
        string last = b.Add("unstore", "Take the last");
        string fromRack = b.Add("unstore", "Off the rack", (VariableBlocks.Storage, "Rack", ""));
        const string Both = "NSTO(Rack) * 10 + NSTO(Shelf)";
        b.Line(Every(b, "Parts", 10), rack, shelf, Tallied(b, "Stored", Both), last, Tallied(b, "Then", Both), fromRack, Tallied(b, "At the end", Both),
            Output(b, "Out"));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "A part in two storages is ready");
        sim = Hour(doc);
        Check.That("A part can be in two storages; without a storage named, Unstore takes the last one it entered",
            sim.Statistics.Tally("Stored") is { Count: 360, Mean: 11 } && sim.Statistics.Tally("Then") is { Count: 360, Mean: 10 }
            && sim.Statistics.Tally("At the end") is { Count: 360, Mean: 0 }, $"{sim.Statistics.Tally("Then")?.Mean}");
        Check.That("Store and Unstore survive saving and opening", ModelFile.Read(ModelFile.Write(doc)).Find(fromRack)!.Choice(VariableBlocks.Storage) == "Rack"
            && ModelFile.Read(ModelFile.Write(doc)).Find(last)![VariableBlocks.Storage].IsBlank);
    }

    private static void StorageProblems()
    {
        // Parts every 10 s pass the steps given, then leave.
        ModelDoc Model(params (string Type, string Storage)[] steps)
        {
            var b = new ModelTests.Builder();
            var way = new List<string> { Every(b, "Parts", 10) };
            int n = 0;
            foreach (var (type, storage) in steps)
                way.Add(storage == "" ? b.Add(type, $"Step {++n}") : b.Add(type, $"Step {++n}", (VariableBlocks.Storage, storage, "")));
            way.Add(Output(b, "Out"));
            b.Line([.. way]);
            return b.Doc(1, 0, 1);
        }
        (string What, ModelDoc Doc, string Says)[] runs = [
            ("A part that leaves the model in a storage stops the run", Model(("store", "Oven")),
                "Out: part 1 left while still in the storage Oven. Add an Unstore on this route."),
            ("So does storing a part twice in one storage", Model(("store", "Oven"), ("store", "Oven"), ("unstore", "")),
                "Step 2: part 1 is already in the storage Oven"),
            ("And taking a part out of a storage it is not in", Model(("store", "Rack"), ("unstore", "Shelf"), ("store", "Shelf"), ("unstore", "")),
                "Step 2: part 1 is not in the storage Shelf. It is in Rack."),
            ("Or out of any storage, when it is in none", Model(("unstore", "")), "Step 1: part 1 is in no storage, so it cannot leave one")];
        foreach (var (what, doc, says) in runs)
        {
            Ready(doc, what.Replace(" stops the run", "") + ": the model is ready");
            string problem = Stopped(doc);
            Check.That(what, problem.Contains(says), problem);
        }
        var unknown = Model(("store", "Rack"), ("unstore", "Shelf"));
        Check.That("An Unstore must name a storage that a Store uses", Checker.Check(unknown).Any(p => p.Faults.Any(f => f.Fix == "No Store puts parts in a storage named Shelf.")));
        var b = new ModelTests.Builder();
        b.Line(Every(b, "Parts", 10), Output(b, "Out"));
        b.Add("statistic", "Nothing", (StatisticBlock.Formula, "NSTO(Nowhere)", ""));
        Check.That("NSTO must name a storage that a Store uses", Checker.Check(b.Doc(1, 0, 1)).Any(p => p.Faults.Any(f =>
            f.Fix.Contains("NSTO(Nowhere): no Store element puts parts in a storage named 'Nowhere'"))));
    }

    private static void AdjustVariable()
    {
        // One part fills a tank from 0 to 100 at 10 a minute, updated every minute; then drains it to 40 at 2 a second,
        // updated every 7 s.
        var b = new ModelTests.Builder();
        string part = b.Add("create", "Part", ("arrivals", "distribution", ""), ("interval", 3600, "s"), ("firstArrival", "zero", ""));
        b.Editor.SetValue(part, CreateArrivals.Max, Value.Choice("1"));
        string fill = b.Add("adjustVariable", "Fill");
        Check.That("A new Adjust Variable asks for the variable, the value, the rate and the update interval",
            Faulted(b.Editor.Doc, fill, VariableBlocks.Target, true) && Faulted(b.Editor.Doc, fill, VariableBlocks.To, true)
            && Faulted(b.Editor.Doc, fill, VariableBlocks.Rate, true) && Faulted(b.Editor.Doc, fill, VariableBlocks.Every, true)
            && b.Editor.Doc.Find(fill)!.Choice(VariableBlocks.RateUnit) == "s");
        foreach (var (field, value) in new[] { (VariableBlocks.Target, "Level"), (VariableBlocks.To, "100"), (VariableBlocks.Rate, "10"), (VariableBlocks.RateUnit, "min") })
            b.Editor.SetValue(fill, field, Value.Choice(value));
        b.Editor.SetValue(fill, VariableBlocks.Every, new(1, "", "min"));
        string drain = b.Add("adjustVariable", "Drain", (VariableBlocks.Target, "Tanks(Which)", ""), (VariableBlocks.To, "Level - 60", ""),
            (VariableBlocks.Rate, "2", ""), (VariableBlocks.Every, 7, "s"));
        string assign = b.Add("assign", "Which tank");
        b.Editor.SetValue(assign, "lines", Value.Choice("Which = 2"));
        b.Line(part, fill, Tallied(b, "Full", "TNOW"), assign, drain, Tallied(b, "Drained", "TNOW"), Output(b, "Out"));
        b.Add("statistic", "Tank", (StatisticBlock.Formula, "Level", ""));
        b.Add("statistic", "Second tank", (StatisticBlock.Formula, "Tanks(2)", ""));
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Level number = 0\nvariable Tanks(2) number = 0, 100\nattribute Which number"));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "The tank model is ready");
        var sim = Hour(doc);
        var tank = sim.Statistics.LevelOf("Tank")!;
        var second = sim.Statistics.LevelOf("Second tank")!;
        // The run ends at 630 s, when nothing is left. The level steps up by 10 each minute: 27,000 in 600 s, then holds 100.
        Check.That("The part waits until the variable reaches the value: 10 minutes to fill, then 30 s to drain",
            sim.Statistics.Tally("Full") is { Count: 1, Mean: 600 } && sim.Statistics.Tally("Drained") is { Count: 1, Mean: 630 },
            $"{sim.Statistics.Tally("Full")?.Mean} and {sim.Statistics.Tally("Drained")?.Mean}");
        Check.That("The variable moves in steps, one each update interval: 0, 10, ... 90 for a minute each, then 100",
            Math.Abs(tank.Mean - (27_000 + 100 * 30) / 630.0) < 1e-9 && tank.Minimum == 0 && tank.Maximum == 100, $"{tank.Mean}, {tank.Minimum} to {tank.Maximum}");
        // From 100 at 600 s: 86 at 607 s, 72, 58 and 44, then 40 at 630 s.
        Check.That("An array element drains at its rate, with a shorter last step: 100, 86, 72, 58, 44, then 40",
            Math.Abs(second.Mean - (100 * 607 + 86 * 7 + 72 * 7 + 58 * 7 + 44 * 2) / 630.0) < 1e-9 && second.Minimum == 44 && second.Maximum == 100
            && (double)sim.Variables["TANKS(2)"] == 40, $"{second.Mean}, {second.Minimum} to {second.Maximum}");

        b.Editor.SetValue(drain, VariableBlocks.Rate, Value.Choice("Level - 100"));
        string problem = Stopped(b.Editor.Doc);
        Check.That("A rate that is not above 0 stops the run", problem.Contains("Drain: the rate came out as 0 per second. It must be above 0."), problem);
        (string Target, string Says)[] targets = [("Height", "Unknown variable 'Height'"), ("Which", "Which must be a variable that holds a number"),
            ("Tanks", "Tanks is an array"), ("Tanks(3)", "Tanks: row 3 is not from 1 to 2"), ("Twice", "Twice is an expression")];
        b.Editor.SetValue(Editor.SettingsId, "declarations", Value.Choice("variable Level number = 0\nvariable Tanks(2) number = 0, 100\nattribute Which number\n"
            + "expression Twice = 2"));
        foreach (var (target, says) in targets)
        {
            b.Editor.SetValue(fill, VariableBlocks.Target, Value.Choice(target));
            string? fix = Checker.Check(b.Editor.Doc).FirstOrDefault(p => p.Id == fill)?.Faults.FirstOrDefault(f => f.Field == VariableBlocks.Target)?.Fix;
            Check.That($"Adjusting {target} is refused", fix?.Contains(says) == true, fix ?? "accepted");
        }
    }

    private static void StateSets()
    {
        // A part every 100 s takes the machine for a 20 s setup and gives it back. Then the machine works on it for 30 s,
        // as busy, and cleans it for 10 s.
        var b = new ModelTests.Builder();
        string machine = b.Add("resource", "Machine", ("count", 1, ""));
        string set = b.Add("stateSet", "Machine states");
        Check.That("A new StateSet asks for its states", Faulted(b.Editor.Doc, set, StateSetBlock.States, missing: true));
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Waiting = Idle\nSetup\nRunning = busy\n\nCleaning"));
        Check.That("A resource needs no state set", Checker.Check(b.Editor.Doc).All(p => p.Id != machine));
        b.Editor.SetValue(machine, StateSetBlock.Set, Value.Choice(set));
        string clean = b.Add("process", "Clean", ("resource", machine, ""), ("work", 10, "s"), ("workVaries", "same", ""),
            (StateSetBlock.ResourceState, "cleaning", ""));
        b.Line(Every(b, "Parts", 100), b.Add("seize", "Set up", ("resource", machine, ""), (StateSetBlock.ResourceState, "Setup", "")),
            b.Add("process", "Setup time", (ProcessActions.Field, ProcessActions.Delay, ""), ("work", 20, "s"), ("workVaries", "same", "")),
            b.Add("release", "Set", ("resource", machine, "")),
            b.Add("process", "Run", ("resource", machine, ""), ("work", 30, "s"), ("workVaries", "same", "")),
            clean, Output(b, "Out"));
        b.Add("statistic", "States", (StatisticBlock.Kind, StatisticBlock.Frequency, ""), (StatisticBlock.Formula, "STATE(Machine)", ""));
        b.Add("statistic", "Setting up", (StatisticBlock.Formula, "STATE(Machine) == 2", ""));
        var doc = b.Doc(1, 0, 1);
        Ready(doc, "A machine with a state set is ready");
        Check.That("The canvas counts the states", StateSetBlock.Summary(doc.Find(set)!) == "4 states");
        var reopened = ModelFile.Read(ModelFile.Write(doc));
        Check.That("The set, the resource's set and the state named survive saving and opening",
            reopened.Find(machine)!.Choice(StateSetBlock.Set) == set && reopened.Find(clean)!.Choice(StateSetBlock.ResourceState) == "cleaning"
            && StateSetBlock.Parse(reopened.Find(set)!).Length == 4 && new Structure(reopened).Signature == new Structure(doc).Signature);
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Waiting = Idle\nSetup\nCleaning\nRunning = busy"));
        Check.That("The order of the states changes the results' signature", new Structure(b.Doc(1, 0, 1)).Signature != new Structure(doc).Signature);
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Waiting = Idle\nSetup\nRunning = busy\n\nCleaning"));

        // Waiting until the first part comes at 100 s, and for 40 s after each; 35 parts in the hour.
        var sim = Hour(doc);
        var held = sim.Statistics.Frequencies["States"].Values;
        Check.That("STATE gives a state of the set its place in it: waiting 1,500 s in 36 stays; setup (2) 700 s, running 1,050 s and cleaning (4) 350 s, in 35 each",
            held.Count == 4 && held[-1] == (1_500_000_000, 36) && held[2] == (700_000_000, 35) && held[-2] == (1_050_000_000, 35) && held[4] == (350_000_000, 35),
            string.Join(", ", held.Select(v => $"{v.Key}: {v.Value.Time / 1e6} s in {v.Value.Stays}")));
        Check.That("A Seize's state lasts until the part gives the resource back: STATE(Machine) == 2 for 700 s of the hour",
            Math.Abs(sim.Statistics.LevelOf("Setting up")!.Mean - 700.0 / 3600) < 1e-12, $"{sim.Statistics.LevelOf("Setting up")!.Mean}");
        var result = Experiment.Run(b.Doc(1, 0, 2));
        var shares = result.Frequencies.Single(f => f.Name == "States").Values;
        Check.That("The report names the states as the set does, in its order",
            shares.Select(v => v.State).SequenceEqual(["Waiting", "Setup", "Running", "Cleaning"]) && shares.Select(v => v.Value).SequenceEqual([-1.0, 2, -2, 4])
            && Math.Abs(shares[1].Share.Mean - 700.0 / 3600) < 1e-12 && shares[1].AverageSeconds == 20,
            string.Join("; ", shares.Select(v => $"{v.State} {v.Value} {v.Share.Mean} {v.AverageSeconds}")));
        b.Editor.SetValue(Editor.SettingsId, ElementTypes.StopWhen, Value.Choice("STATE(Machine) == 4"));
        double cleaning = Hour(b.Doc(1, 0, 1)).Seconds;
        Check.That("A stop condition can wait for a state: the first cleaning starts at 150 s", cleaning == 150, $"{cleaning} s");

        // A set of two machines whose sets list Running in different places. Parts take them in turn.
        b = new ModelTests.Builder();
        string first = b.Add("resource", "First", ("count", 1, "")), second = b.Add("resource", "Second", ("count", 1, ""));
        b.Editor.SetValue(first, StateSetBlock.Set, Value.Choice(b.Add("stateSet", "Older", (StateSetBlock.States, "Ready = idle\nWarm\nRunning", ""))));
        b.Editor.SetValue(second, StateSetBlock.Set, Value.Choice(b.Add("stateSet", "Newer", (StateSetBlock.States, "Running\nWarm", ""))));
        b.Line(Every(b, "Parts", 100), b.Add("process", "Work", ("resourceMode", "cyclic", ""), ("resourceMembers", $"{first}\n{second}", ""),
            ("work", 50, "s"), ("workVaries", "same", ""), (StateSetBlock.ResourceState, "Running", "")), Output(b, "Out"));
        b.Add("statistic", "First states", (StatisticBlock.Kind, StatisticBlock.Frequency, ""), (StatisticBlock.Formula, "STATE(First)", ""));
        b.Add("statistic", "Second states", (StatisticBlock.Kind, StatisticBlock.Frequency, ""), (StatisticBlock.Formula, "STATE(Second)", ""));
        doc = b.Doc(1, 0, 1);
        Ready(doc, "A set of resources with state sets is ready");
        sim = Hour(doc);
        var older = sim.Statistics.Frequencies["First states"].Values;
        var newer = sim.Statistics.Frequencies["Second states"].Values;
        Check.That("Each member goes into the state by its place in its own set: Running is 3 for the first, 900 s, and 1 for the second, 850 s",
            older.Count == 2 && older[3] == (900_000_000, 18) && newer.Count == 2 && newer[1] == (850_000_000, 17),
            string.Join(", ", older.Concat(newer).Select(v => $"{v.Key}: {v.Value.Time / 1e6} s in {v.Value.Stays}")));
        shares = Experiment.Run(b.Doc(1, 0, 2)).Frequencies.Single(f => f.Name == "Second states").Values;
        Check.That("A state the set does not name keeps its own name, after the set's", shares.Select(v => v.State).SequenceEqual(["Running", "Idle"]),
            string.Join(", ", shares.Select(v => v.State)));
    }

    private static void StateSetProblems()
    {
        var b = new ModelTests.Builder();
        string machine = b.Add("resource", "Machine", ("count", 1, ""));
        string set = b.Add("stateSet", "Machine states", (StateSetBlock.States, "Setup", ""));
        string take = b.Add("seize", "Take", ("resource", machine, ""), (StateSetBlock.ResourceState, "Setup", ""));
        b.Line(Every(b, "Parts", 100), take, b.Add("release", "Give back", ("resource", machine, "")), Output(b, "Out"));
        string? Fix(string id, string field) => Checker.Check(b.Editor.Doc).FirstOrDefault(p => p.Id == id)?.Faults.FirstOrDefault(f => f.Field == field)?.Fix;
        Check.That("A Seize can only name a state of the resource's set", Fix(take, StateSetBlock.ResourceState)
            == "Machine has no state set. Choose one for it, or leave the state blank for Busy.", Fix(take, StateSetBlock.ResourceState) ?? "accepted");
        b.Editor.SetValue(machine, StateSetBlock.Set, Value.Choice(set));
        Ready(b.Doc(1, 0, 1), "With the set, it is ready");
        b.Editor.SetValue(take, StateSetBlock.ResourceState, Value.Choice("Cleaning"));
        Check.That("A state the set does not have is refused, and the set's states are listed",
            Fix(take, StateSetBlock.ResourceState) == "Machine states has no state named Cleaning. Its states are Setup.", Fix(take, StateSetBlock.ResourceState) ?? "accepted");
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Setup\nCleaning = Idle"));
        Check.That("So is a name the set gives to idle, inactive or failed", Fix(take, StateSetBlock.ResourceState)?.StartsWith("Cleaning is the name in Machine states for Idle") == true,
            Fix(take, StateSetBlock.ResourceState) ?? "accepted");
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Setup\nCleaning = Busy"));
        Ready(b.Doc(1, 0, 1), "The set's name for Busy can be named, and means busy");
        Check.That("Its place is 0, for busy", StateSetBlock.Place(b.Editor.Doc, b.Editor.Doc.Find(take)!, machine) == 0);

        (string States, string Says)[] sets = [
            ("Setup\n= Busy", "Line 2, = Busy: Enter the state's name before =."),
            ("Setup\nWaiting = Asleep", "Line 2, Waiting = Asleep: After =, write Idle, Busy, Inactive or Failed."),
            ("Waiting = Idle\nResting = idle", "Line 2, Resting = idle: Waiting already names Idle. Give it one name."),
            ("Setup\nFailed", "Line 2, Failed: Failed is already one of the states of every resource. Give this one another name."),
            ("Setup\n\nsetup", "Line 3, setup: Another state has this name. Give each its own.")];
        foreach (var (states, says) in sets)
        {
            b.Editor.SetValue(set, StateSetBlock.States, Value.Choice(states));
            Check.That($"The set {states.Replace("\n", "; ")} is refused", Fix(set, StateSetBlock.States) == says, Fix(set, StateSetBlock.States) ?? "accepted");
        }
        b.Editor.SetValue(set, StateSetBlock.States, Value.Choice("Setup"));
        b.Editor.Remove(set);
        Check.That("Removing the set leaves the resource without one", b.Editor.Doc.Find(machine)![StateSetBlock.Set].IsBlank
            && Fix(take, StateSetBlock.ResourceState)?.StartsWith("Machine has no state set") == true);
    }
}
