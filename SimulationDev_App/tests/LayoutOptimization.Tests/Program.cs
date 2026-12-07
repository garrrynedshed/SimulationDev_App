using System.Text.Json;
using LineSimulator.Model;

int checks = 0;
void Check(bool result,string context)
{
    if (!result) throw new InvalidOperationException(context);
    checks++;
}
void Reject(Action input,string context)
{
    try { input(); }
    catch (FormatException) { checks++; return; }
    throw new InvalidOperationException(context);
}

if (args.Length > 0)
{
    var input = LayoutStudy.Read(File.ReadAllText(args[0]));
    var metric = LayoutMetric.Resolve(input);
    var result = new LayoutStudySolver(input,metric).Optimize();
    Console.WriteLine(JsonSerializer.Serialize(new { Metric = metric, Result = result },new JsonSerializerOptions { WriteIndented = true }));
    return;
}

var study = new LayoutStudy(1,"Hand score",
    [new("left","Left",0,0,10,10),new("far","Far",50,0,10,10),new("near","Near",20,20,10,10)],
    [new("a","A","left",true),new("b","B","far",AllowedSlots:["far","near"],MinWidth:8,MinHeight:8,MinArea:.9m)],
    [new("a","b",40),new("a","b",5),new("b","a",10)],PlanAspectRatio:2);
var roundTrip = LayoutStudy.Read(study.Write());
var solver = new LayoutStudySolver(roundTrip,LayoutMetric.Resolve(roundTrip));
var exact = solver.Optimize();
Check(exact.ProvedOptimal && exact.Current.Cost == 2750 && exact.Proposed.Cost == 1650,"Exact directed-flow hand score");
Check(exact.Proposed.Placements[0].Slot.Id == "left" && exact.Proposed.Placements[1].Slot.Id == "near","Fixed entrance and allowed reassignment");
Check(exact.Contributions.Count == 2 && exact.Contributions[0].Trips == 45 &&
    exact.Contributions[0].ProposedDistance == 30,"Directed contributions combine duplicates but keep the reverse leg");
var bounded = solver.Optimize(1);
Check(!bounded.ProvedOptimal && bounded.Proposed.Cost <= bounded.Current.Cost &&
    bounded.Proposed.Placements[1].Slot.Id == "far","Limited search retains feasible current plan");
var measured = study with { PlanWidthMeters = 20, PlanHeightMeters = 10 };
var measuredMetric = LayoutMetric.Resolve(measured);
Check(measuredMetric.DistanceUnit == "m" && new LayoutStudySolver(measured,measuredMetric).Current.Cost == 550,"Calibrated score is in trip-meters");

Reject(() => new LayoutStudySolver(study with { Slots = [study.Slots[0] with { X = 95 },study.Slots[1],study.Slots[2]] },solver.Metric),
    "Reject a rectangle whose far edge is out of bounds");
Reject(() => new LayoutStudySolver(study with { Departments = [study.Departments[0],study.Departments[1] with { MinArea = 1.1m }] },solver.Metric),
    "Actual area is required even if both minimum dimensions pass");
Reject(() => new LayoutStudySolver(study with { Slots = [study.Slots[0],study.Slots[1] with { X = 9 },study.Slots[2]] },solver.Metric),
    "Current footprints may not overlap");
Reject(() => new LayoutStudySolver(study with { Departments = [study.Departments[0],study.Departments[1] with { AllowedSlots = ["near"] }] },solver.Metric),
    "Current assignment must satisfy whitelist");
Reject(() => LayoutMetric.Resolve(study with { PlanWidthMeters = 20 }),"Missing dimension should fail");
Reject(() => new LayoutStudySolver(study with { Flows = [new("a","missing",1)] },solver.Metric),"Unknown flow endpoint");
Reject(() => LayoutStudy.Read("""{"version":1,"typo":[] }"""),"Reject unknown schema members");

var overlap = study with { Slots = [study.Slots[0],study.Slots[1],study.Slots[2] with { X = 5, Y = 0 }] };
Check(new LayoutStudySolver(overlap,solver.Metric).Optimize().Proposed.Cost == 2750,
    "Reject a cheaper candidate footprint overlapping a fixed space");
var noTrips = study with { Flows = [] };
var zero = new LayoutStudySolver(noTrips,solver.Metric).Optimize();
Check(zero.ProvedOptimal && zero.Proposed.Cost == 0 && zero.Proposed.Placements[1].Slot.Id == "far",
    "Zero trips preserve current assignment");

var options = LayoutAlternatives.Start(study);
var pinned = new LayoutAlternative("pinned","Pinned far",new(){["b"]="far"},["b"],Archived:true);
var open = new LayoutAlternative("open","Manual near",new(){["b"]="near"},[]);
var document = options.Put(pinned).Put(open) with { ActiveId = open.Id };
var reopened = LayoutAlternatives.Read(document.Write());
Check(reopened.Active?.Name == "Manual near" && reopened.Alternatives[0].Archived &&
    reopened.Alternatives[0].Pins.SequenceEqual(new[]{"b"}),"Alternative names, selection, archive and pins survive serialization");
Check(new LayoutStudySolver(reopened.SearchStudy(pinned),solver.Metric).Optimize().Proposed.Cost == solver.Current.Cost,
    "Pinned placement does not move in solver");
Reject(()=>options.Put(open with { Assignments = new() { ["a"]="near" } }).Validate(),"Reject a moved fixed baseline department in a saved variant");
Reject(()=>options.SearchStudy(open with { Assignments = new() { ["a"]="near" } }),"Never search from a moved protected department");
var approved = reopened.ApproveFootprint("b",new("fourth","Approved fourth",10,0,10,10));
Check(approved.Study.Departments[1].AllowedSlots!.Contains("fourth") && approved.Study.Departments[1].CurrentSlot=="far" &&
    new LayoutStudySolver(approved.Study,solver.Metric).Current.Cost==solver.Current.Cost,"A new area extends the domain and preserves baseline");
Check(LayoutAlternatives.Read(study.Write()).Alternatives.Length == 0,"Legacy study still opens with a protected baseline");

var random = new Random(421);
for (int trial = 0; trial < 20; trial++)
{
    LayoutSlot[] slots = [..Enumerable.Range(0,7).Select(i =>
        new LayoutSlot("s"+i,"Slot "+i,(i%4)*20,(i/4)*30,15,20))];
    LayoutDepartment[] departments = [..Enumerable.Range(0,5).Select(i =>
        new LayoutDepartment("d"+i,"Department "+i,"s"+i,Fixed:i==0,AllowedSlots:i==1 ? ["s1","s2","s3"] : null))];
    LayoutTrip[] flows = [..departments.SelectMany(a => departments.Where(b=>b!=a).Select(b=>new LayoutTrip(a.Id,b.Id,random.Next(15))))];
    var test = new LayoutStudy(1,"Exhaustive cross-check",slots,departments,flows,PlanAspectRatio:2);
    var optimal = new LayoutStudySolver(test,LayoutMetric.Resolve(test)).Optimize();
    decimal expected = decimal.MaxValue;
    for (int a = 1; a <= 3; a++)
    for (int b = 1; b < 7; b++)
    for (int c = 1; c < 7; c++)
    for (int d = 1; d < 7; d++)
    {
        int[] placement = [0,a,b,c,d];
        if (placement.Distinct().Count()!=5) continue;
        decimal cost = flows.Sum(flow =>
        {
            var from = slots[placement[int.Parse(flow.From[1..])]];
            var to = slots[placement[int.Parse(flow.To[1..])]];
            return flow.Trips*(Math.Abs(from.X-to.X)+Math.Abs(from.Y-to.Y)/2);
        });
        expected = Math.Min(expected,cost);
    }
    Check(optimal.ProvedOptimal && optimal.Proposed.Cost == expected,$"Exhaustive enumeration mismatch in case {trial}");
}
Console.WriteLine($"ALL {checks} LAYOUT OPTIMIZATION CHECKS PASSED");
