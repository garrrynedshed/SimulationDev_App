// Run with the .NET 11 SDK: dotnet run --file Match.cs
// Synthetic feasibility fixture. Each input timestamp is in seconds.
var recipes = new Dictionary<string, int> { ["A"] = 2, ["B"] = 2 };
Console.WriteLine("Original 8-component example");
Verify(recipes, ["A-H1","A-H2","A-I1","B-I1","A-I2","A-I3","A-I4","B-H1"],
    ["4 A A-H1 A-I1 A-I2", "6 A A-H2 A-I3 A-I4"], ["B-H1","B-I1"]);
recipes["B"] = 1;
Console.WriteLine("Student 16-component example");
Verify(recipes, ["A-I1","B-H1","A-H1","B-I1","A-I2","A-I3","A-I4","A-I5",
    "A-H2","B-H2","B-I2","B-I3","A-H3","A-I6","A-H4","A-I7"],
    ["3 B B-H1 B-I1","4 A A-H1 A-I1 A-I2","8 A A-H2 A-I3 A-I4",
    "10 B B-H2 B-I2","13 A A-H3 A-I5 A-I6"], ["A-H4","A-I7","B-I3"]);

(int Second, string Id)[] simultaneous =
[
    (0, "A-H1"), (0, "A-H2"), (0, "A-I1"), (0, "B-H1"),
    (2, "B-I1"), (2, "A-I2"), (2, "A-I3"), (2, "A-I4"),
    (5, "B-I2"), (5, "A-I5"), (6, "B-H2"), (7, "A-H3")
];
string[] queued = ["B B-H1 B-I1", "A A-H1 A-I1 A-I2", "A A-H2 A-I3 A-I4", "B B-H2 B-I2"];
string[] formed = ["2 B B-H1 B-I1", "2 A A-H1 A-I1 A-I2", "2 A A-H2 A-I3 A-I4", "6 B B-H2 B-I2"];
string[] departed = ["8 B B-H1 B-I1", "8 A A-H1 A-I1 A-I2", "8 A A-H2 A-I3 A-I4", "8 B B-H2 B-I2"];
string[] unmatched = ["A-H3", "A-I5"];

Console.WriteLine("Full run with simultaneous arrivals and a blocked output");
VerifyTimeline(recipes, simultaneous, formed, unmatched, opensAt: 8, expectedDepartures: departed);
Console.WriteLine("Stop before the output opens");
VerifyTimeline(recipes, simultaneous, formed, unmatched, opensAt: 8, endsAt: 7,
    expectedDepartures: [], expectedPending: queued);
Console.WriteLine("Fresh run with no inputs after stopping the blocked run");
VerifyTimeline(recipes, [], [], [], opensAt: 8);
Console.WriteLine("Repeat the full run with the same component IDs");
VerifyTimeline(recipes, simultaneous, formed, unmatched, opensAt: 8, expectedDepartures: departed);

static void Verify(Dictionary<string,int> recipes, string[] arrivals, string[] expected, string[] leftovers)
    => VerifyTimeline(recipes, arrivals.Select((id, second) => (second, id)).ToArray(), expected, leftovers);

static void VerifyTimeline(Dictionary<string, int> recipes, (int Second, string Id)[] arrivals,
    string[] expected, string[] leftovers, int opensAt = 0, int endsAt = int.MaxValue,
    string[]? expectedDepartures = null, string[]? expectedPending = null)
{
    var inventory = new Dictionary<(string Product,char Role), Queue<string>>();
    var kits = new List<string>();
    var ready = new Queue<string>();
    var departures = new List<string>();
    var consumed = new HashSet<string>();
    foreach (var product in recipes.Keys)
        foreach (var role in "HI") inventory[(product, role)] = new();

    var arrivalsBySecond = arrivals.ToLookup(arrival => arrival.Second, arrival => arrival.Id);
    var seconds = arrivalsBySecond.Select(group => group.Key).Append(opensAt).Distinct().Order();
    int inputCount = 0;
    foreach (int second in seconds.TakeWhile(second => second <= endsAt))
    {
        foreach (var id in arrivalsBySecond[second])
        {
            inputCount++;
            var fields = id.Split('-');
            var product = fields[0];
            inventory[(product, fields[1][0])].Enqueue(id);
            var housings = inventory[(product, 'H')];
            var inserts = inventory[(product, 'I')];
            int required = recipes[product];
            if (housings.Count == 0 || inserts.Count < required) continue;
            var members = new List<string> { housings.Dequeue() };
            for (int slot = 0; slot < required; slot++) members.Add(inserts.Dequeue());
            foreach (var member in members)
                if (!consumed.Add(member)) throw new Exception("Reused component " + member);
            var kit = $"{product} {string.Join(" ", members)}";
            kits.Add($"{second} {kit}");
            ready.Enqueue(kit);
        }

        if (second >= opensAt)
            while (ready.TryDequeue(out var kit))
                departures.Add($"{second} {kit}");
    }

    string[] waiting = inventory.Values.SelectMany(q => q).Order().ToArray();
    Check("formed", expected, kits);
    Check("departed", expectedDepartures ?? expected, departures);
    Check("pending", expectedPending ?? [], ready);
    Check("waiting", leftovers.Order(), waiting);
    if (consumed.Count + waiting.Length != inputCount)
        throw new Exception("Component inventory does not balance");
    Console.WriteLine($"PASS {inputCount} inputs = {consumed.Count} assembled + {waiting.Length} waiting");
}

static void Check(string label, IEnumerable<string> expected, IEnumerable<string> observed)
{
    Console.WriteLine($"{label} expected [{string.Join(" | ", expected)}]");
    Console.WriteLine($"{label} observed [{string.Join(" | ", observed)}]");
    if (!expected.SequenceEqual(observed)) throw new Exception($"Unexpected {label}");
}
