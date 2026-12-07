#:property PublishAot=false
#:project ../../../../src/LineSimulator.Model/LineSimulator.Model.csproj

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LineSimulator.Model;

var directory = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
var sourcePath = Path.Combine(directory, "ed-year-5.layout-study.json");
var sourceHash = HashOf(sourcePath);
var expectedPath = Path.Combine(directory, "ed-layout-alternatives-expected.json");
var fixturePath = Path.Combine(directory, "ed-year-5.layout-alternatives.json");
var savedPath = Path.Combine(directory, "ed-year-5.native-verified.layout-alternatives.json");
var outputPath = Path.Combine(directory, "ed-layout-alternatives-native-evidence.json");
var originalEdModel = Path.Combine(directory, "..", "annual-shifts", "ed-shifts-year-5.model");
var modelHash = HashOf(originalEdModel);
using var expected = JsonDocument.Parse(File.ReadAllText(expectedPath));
var root = expected.RootElement;
var expectedBaseline = ReadDecimal(root.GetProperty("baseline_score"));
var checks = new List<string>();
var originalText = File.ReadAllText(sourcePath);
var project = LayoutAlternatives.Read(originalText);

Check(project.Alternatives.Length == 0 && project.Active is null, "Version 1 study opens to its protected baseline");
var baseSolver = Solver(project.Study);
Check(baseSolver.Current.Cost == expectedBaseline, "Native baseline matches independently calculated score");
var manual = new LayoutAlternative("manual-east", "Manual east",
    new(StringComparer.Ordinal) { ["internal_wait"]="wait_east" }, []);
project = project.Put(manual);
Check(baseSolver.EvaluateAssignment(manual.Assignments).Cost == ExpectedScore(manual.Id),
    "Manual east creates a separately scored assignment");
Check(Solver(project.Study).Current.Cost == expectedBaseline, "Manual edit leaves the baseline assignment and score intact");
Reject(() => baseSolver.EvaluateAssignment(new Dictionary<string,string> { ["triage"]="wait_east" }),
    "A fixed triage location cannot be reassigned");
Reject(() => baseSolver.EvaluateAssignment(new Dictionary<string,string> { ["exam"]="wait_east" }),
    "An unapproved exam footprint is rejected");

var examPinned = new LayoutAlternative("exam-pinned", "Exam pinned", new(StringComparer.Ordinal), ["exam"]);
var restricted = Suggest(project,examPinned);
Check(restricted.Result.Proposed.Placements.Single(p=>p.Department.Id=="exam").Slot.Id == "exam_current" &&
    restricted.Result.Proposed.Cost == ExpectedScore(examPinned.Id) && restricted.Result.ProvedOptimal,
    "Native search respects the pin and proves the best seating slot within that domain");
project = project.Put(restricted.Option);
var optimumSeed = new LayoutAlternative("centroid-optimum", "Centroid optimum", new(StringComparer.Ordinal), []);
var unrestricted = Suggest(project,optimumSeed);
Check(unrestricted.Result.Proposed.Cost == ExpectedScore(optimumSeed.Id) && unrestricted.Result.ProvedOptimal,
    "Unrestricted solver creates and scores a separate suggestion");
project = project.Put(unrestricted.Option);

var tooSmall = new LayoutSlot("exam_area_below_minimum","Exam at minimum linear dimensions",41.7m,30.2m,9.0m,22.0m);
var invalid = project.ApproveFootprint("exam",tooSmall);
Reject(() => Solver(invalid.Study).EvaluateAssignment(new Dictionary<string,string> { ["exam"]=tooSmall.Id }),
    "At 1.98% of the plan the footprint fails the 2.0% area rule despite meeting width and height");
Reject(() => project.ApproveFootprint("xray",new LayoutSlot("bad","Prohibited X-ray move",42,28,9,22)),
    "A new footprint cannot be approved for the fixed X-ray suite");

var clear = new LayoutSlot("exam_south_clearance","Exam module with more south clearance",41.7m,30.2m,9.1m,22.0m);
project = project.ApproveFootprint("exam",clear);
var expandedSolver = Solver(project.Study);
Check(expandedSolver.ApprovedSlots("exam").Count == 4 && expandedSolver.ApprovedSlots("internal_wait").Count == 3,
    "The approved resize adds a fourth exam option and leaves seating's allowed list unchanged");
Check(project.Alternatives.Where(a=>a.Source=="solver").All(a=>a.ProvedOptimal is null),
    "Approving geometry invalidates older optimality claims");
restricted = Suggest(project,examPinned);
unrestricted = Suggest(project,optimumSeed);
Check(restricted.Result.Proposed.Cost == ExpectedScore(examPinned.Id) && restricted.Result.ProvedOptimal &&
    unrestricted.Result.Proposed.Cost == ExpectedScore(optimumSeed.Id) && unrestricted.Result.ProvedOptimal,
    "Both solver suggestions remain optimal after rerunning on the expanded study");
project = project.Put(restricted.Option).Put(unrestricted.Option);
var clearance = new LayoutAlternative("south-clearance","South clearance",
    new(StringComparer.Ordinal) { ["internal_wait"]="wait_northeast", ["exam"]=clear.Id }, ["exam"]);
project = project.Put(clearance) with { ActiveId = clearance.Id };
Check(expandedSolver.EvaluateAssignment(clearance.Assignments).Cost == ExpectedScore(clearance.Id),
    "The traced and resized 2.002% exam footprint is feasible and has the independently calculated score");

var renamed = manual with { Name = "Seat module east", Archived = true };
project = project.Put(renamed);
var archiveTest = LayoutAlternatives.Read(project.Write());
Check(archiveTest.Alternatives.Single(a=>a.Id==manual.Id) is { Name:"Seat module east", Archived:true },
    "Rename and archive survive serialization under the same option ID");
project = project.Put(renamed with { Name=manual.Name, Archived=false });
File.WriteAllText(savedPath,project.Write());
var reopened = LayoutAlternatives.Read(File.ReadAllText(savedPath));
Check(reopened.Active?.Id == clearance.Id && reopened.Active.Pins.SequenceEqual(clearance.Pins),
    "Native save and reopen restore the active option and its pin");
Check(reopened.Study.Flows.SequenceEqual(project.Study.Flows) &&
    reopened.Study.Flows.SequenceEqual(LayoutStudy.Read(originalText).Flows),
    "Native save and reopen preserve every directed trip count");
Check(reopened.Study.Departments.Select(d=>d.CurrentSlot).SequenceEqual(
    LayoutStudy.Read(originalText).Departments.Select(d=>d.CurrentSlot)),
    "Native save and reopen preserve all protected baseline assignments");
Check(Solver(reopened.Study).Current.Cost==expectedBaseline, "Protected baseline rescored after reopen");
var byId = reopened.Alternatives.ToDictionary(a=>a.Id,StringComparer.Ordinal);
var readyFixture = LayoutAlternatives.Read(File.ReadAllText(fixturePath));
Check(readyFixture.Alternatives.Length==4 && byId.Count==4, "Both the prepared and native-authored files contain four options");
var scores = new List<object>();
foreach (var alternative in reopened.Alternatives)
{
    var result = Solver(reopened.Study).EvaluateAssignment(alternative.Assignments);
    var fixedBefore = Solver(reopened.Study).Current.Placements.Where(p=>p.Department.Fixed).Select(p=>p.Slot.Id);
    var fixedAfter = result.Placements.Where(p=>p.Department.Fixed).Select(p=>p.Slot.Id);
    var fixtureOption = readyFixture.Alternatives.Single(a=>a.Id==alternative.Id);
    var checkFixture = Solver(readyFixture.Study).EvaluateAssignment(fixtureOption.Assignments);
    Check(result.Cost==ExpectedScore(alternative.Id) && result.Cost==checkFixture.Cost &&
        alternative.Name==fixtureOption.Name && alternative.Pins.SequenceEqual(fixtureOption.Pins) &&
        fixedBefore.SequenceEqual(fixedAfter), $"{alternative.Name} is reproducible after native reopen");
    scores.Add(new { alternative.Id,alternative.Name,alternative.Source,alternative.Pins,alternative.ProvedOptimal,
        alternative.Assignments,cost=result.Cost,reduction=expectedBaseline-result.Cost,
        reductionPercent=(expectedBaseline-result.Cost)*100/expectedBaseline });
}
Check(HashOf(sourcePath)==sourceHash && HashOf(originalEdModel)==modelHash,
    "Original layout-study fixture and ED simulation model bytes are preserved");

File.WriteAllText(outputPath, JsonSerializer.Serialize(new
{
    verification = "Native LineSimulator.Model public API",
    scoringAssemblySha256 = HashOf(typeof(LayoutStudySolver).Assembly.Location),
    sourceStudySha256 = sourceHash,
    sourceModelSha256 = modelHash,
    savedProjectSha256 = HashOf(savedPath),
    baselineScore = expectedBaseline,
    costUnit = expandedSolver.Metric.CostUnit,
    commonTrips = reopened.Study.Flows.Sum(f=>f.Trips),
    commonDirectedPairs = reopened.Study.Flows.Length,
    activeOption = reopened.Active?.Id,
    scores,
    unrestrictedSearch = new { unrestricted.Result.Explored,unrestricted.Result.Limit,unrestricted.Result.ProvedOptimal },
    pinnedSearch = new { restricted.Result.Explored,restricted.Result.Limit,restricted.Result.ProvedOptimal },
    checks,
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"All {checks.Count} native ED alternative checks passed.");
foreach (var option in scores) Console.WriteLine(JsonSerializer.Serialize(option));

void Check(bool passed,string name)
{
    if (!passed) throw new InvalidOperationException(name);
    checks.Add(name);
}

void Reject(Action rejected, string name)
{
    try { rejected(); }
    catch (FormatException) { checks.Add(name); return; }
    throw new InvalidOperationException(name);
}

static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

static LayoutStudySolver Solver(LayoutStudy study) => new(study, LayoutMetric.Resolve(study));

decimal ExpectedScore(string id) => ReadDecimal(root.GetProperty("options").GetProperty(id).GetProperty("score"));

static decimal ReadDecimal(JsonElement value) => decimal.Parse(value.GetString()!,CultureInfo.InvariantCulture);

static (LayoutAlternative Option,LayoutSearchResult Result) Suggest(LayoutAlternatives workspace, LayoutAlternative initial)
{
    var search = Solver(workspace.SearchStudy(initial)).Optimize();
    var baseline = workspace.Study.Departments.ToDictionary(d=>d.Id,d=>d.CurrentSlot,StringComparer.Ordinal);
    var changes = search.Proposed.Placements.Where(p=>p.Slot.Id!=baseline[p.Department.Id])
        .ToDictionary(p=>p.Department.Id,p=>p.Slot.Id,StringComparer.Ordinal);
    return (initial with { Assignments=changes,Source="solver",ProvedOptimal=search.ProvedOptimal },search);
}
