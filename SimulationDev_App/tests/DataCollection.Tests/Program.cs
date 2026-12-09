using System.Text.Json;
using System.IO;
using LineSimulator.Model;

var folder = Directory.CreateTempSubdirectory("collection-check-");
try
{
    var root = folder.FullName;
    string PathIn(string name) => Path.Combine(root,name);
    string sample = PathIn("sample.model");
    string package = args.TakeWhile(a => a != "--picture").FirstOrDefault(a => a != "--excel") is string path ? Path.GetFullPath(path) : AppContext.BaseDirectory;
    File.Copy(Path.Combine(package,"Samples","data-collection.model"),sample);
    var workspace = new Workspace(Path.Combine(package,"LineSimulator.Worker.exe"));
    workspace.Open(sample);
    var editor = workspace.Editor;
    var blocks = editor.Doc.Elements.Where(e => e.Type == "collection").ToArray();
    var first = blocks[0];
    var last = blocks[1];
    void Set(string id, string key, string text) => editor.SetValue(id,key,Value.Choice(text));
    void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    async Task<RunResult> Run()
    {
        Require(workspace.Problems.Count == 0,string.Join("\n", workspace.Problems.SelectMany(p => p.Faults)));
        await workspace.RunAsync();
        Require(workspace.ResultIsCurrent,workspace.Failure?.Text ?? "No current result");
        return workspace.Finished!.Result;
    }

    string firstCsv = PathIn(first.Choice("csvFile")), lastCsv = PathIn(last.Choice("csvFile"));
    var result = await Run();
    Require(result.CsvErrors.Count == 0,string.Join("\n",result.CsvErrors.Values));
    Require(File.ReadLines(firstCsv).Skip(1).Select(l => l.Split(',')[1]).SequenceEqual("30 60 90 130 180 230 280 330 380 430".Split()),"S1 departures");
    var expected = new[] { "80,1,3,0,0,0,80","130,2,4,30,0,20,100","180,3,5,60,0,40,120","230,4,6,90,10,50,140",
        "280,5,7,130,20,50,150","330,6,8,180,20,50,150","380,7,9,230,20,50,150","430,8,10,280,20,50,150" };
    string[] ExpectedRows(int repeat, int skip) => expected.Skip(skip).Select(s =>
    {
        var fields = s.Split(',');
        return $"{repeat},{fields[0]},{fields[1]}," + string.Join(',',fields.Skip(1));
    }).ToArray();
    Require(File.ReadLines(lastCsv).Skip(1).SequenceEqual(ExpectedRows(1,0)),"Finished rows");
    var plain = new Editor();
    plain.Load(editor.Doc);
    foreach (var block in blocks)
    {
        var before = plain.Doc.Elements.Single(e => e.To.Contains(block.Id));
        plain.Connect(before.Id,0,block.To[0]);
        plain.Remove(block.Id);
    }
    var without = Experiment.Run(plain.Doc);
    Require(JsonSerializer.Serialize(without with { Signature = result.Signature, AnimationTrace = null }) == JsonSerializer.Serialize(result with { AnimationTrace = null }),"Recording changed results");
    Console.WriteLine("File Open sample: 10 S1 rows and 8 finished rows, all expected values; identical simulation results.");

    string customFolder = Directory.CreateDirectory(PathIn("custom recording folder")).FullName;
    string customFile = Path.Combine(customFolder, "chosen recording.csv");
    Set(last.Id, "csvFile", customFile);
    workspace.Save(sample);
    workspace.Open(sample);
    var custom = await Run();
    Require(custom.CsvErrors.Count == 0 && File.ReadLines(customFile).Skip(1).SequenceEqual(ExpectedRows(1, 0)), "Selected absolute output path");
    Set(last.Id, "csvFile", last.Choice("csvFile"));
    Console.WriteLine("Selected absolute destination survives save/reopen and receives all 8 finished rows.");

    Set(last.Id,"csvRepeats","all");
    editor.SetValue(Editor.SettingsId,"warmup",new(180.0/3600));
    editor.SetValue(Editor.SettingsId,"hours",new(252.0/3600));
    workspace.Save(sample);
    workspace.Open(sample);
    await Run();
    var rows = File.ReadAllLines(lastCsv);
    Require(rows[0] == "Repeat,Time (s),Part,Serial,Count,EnterTime,Blocked,BufferWait,Time in line (s)", "Column headers");
    Require(rows.Skip(1).SequenceEqual(ExpectedRows(1,3).Concat(ExpectedRows(2,3))),"Warm-up or repeat order");
    Console.WriteLine("Save/reopen: 5 rows per repeat after 180 s; boundary excluded, order and columns preserved.");

    Set(Editor.SettingsId,"declarations",editor.Doc.Settings["declarations"].Text + "\nattribute Unset text\nattribute Label text");
    Set("e2","lines",editor.Doc.Find("e2")!.Choice("lines") + "\nLabel = \"=item,\"\"x\"\"\"");
    Set(last.Id,"csvStyle","excel");
    Set(last.Id,"columns","Unset\nSerial | Number | | 2\nLabel");
    await Run();
    var culture = System.Globalization.CultureInfo.CurrentCulture;
    string separator = culture.TextInfo.ListSeparator;
    string[] fields = ["1","230","4","","4" + culture.NumberFormat.NumberDecimalSeparator + "00", ""];
    fields[^1] = "\"'=item,\"\"x\"\"\"";
    Require(File.ReadAllBytes(lastCsv).Take(3).SequenceEqual(new byte[]{239,187,191}) &&
        File.ReadLines(lastCsv).Skip(1).First() == string.Join(separator,fields),"Excel style, blanks, decimals or text quoting");
    Console.WriteLine("Excel-style output: regional separator, BOM, decimals, blank attribute and quoted formula-like text verified.");
    if (args.Contains("--excel"))
    {
        dynamic excel = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application", true)!)!;
        try
        {
            excel.DisplayAlerts = false;
            dynamic book = excel.Workbooks.Open(lastCsv, UpdateLinks: 0, ReadOnly: true, Local: true);
            try
            {
                dynamic sheet = book.Worksheets[1];
                Require(sheet.UsedRange.Columns.Count == 6 && sheet.UsedRange.Rows.Count == 11 &&
                    sheet.Cells[2,5].Value2 == 4 && sheet.Cells[2,6].HasFormula == false &&
                    ((string)sheet.Cells[2,6].Value2).Contains("=item,"), "Excel cell import");
            }
            finally { book.Close(false); }
        }
        finally { excel.Quit(); }
        Console.WriteLine("Desktop Excel opened the CSV read-only: 6 columns, 10 data rows, numeric value and inert text verified.");
    }
    workspace.Open(sample);

    File.WriteAllText(lastCsv,"previous");
    using (File.Open(lastCsv, FileMode.Open, FileAccess.Read, FileShare.Read))
        Require((await Run()).CsvErrors.ContainsKey(last.Id),"Locked file warning");
    Require(File.ReadAllText(lastCsv)=="previous","Locked file changed");
    Set(last.Id,"csvFile","missing/parts.csv");
    Require((await Run()).CsvErrors.ContainsKey(last.Id),"Missing directory warning");
    Set(last.Id,"csvFile","./S1-DEPARTURES.csv");
    Require(workspace.Problems.Any(p => p.Id == last.Id),"Duplicate path accepted");
    Set(last.Id,"csvFile",last.Choice("csvFile"));
    Set(last.Id,"columns","Unknown");
    Require(workspace.Problems.Any(p => p.Id == last.Id),"Unknown column accepted");
    workspace.Open(sample);
    Set("e2","lines","Count = 1 / (PartNumber - 2)");
    await workspace.RunAsync();
    Require(workspace.State == RunState.Failed && File.ReadAllText(lastCsv)=="previous","Failed run replaced CSV");
    workspace.Open(sample);
    editor.SetValue(Editor.SettingsId,"hours",new(100000));
    workspace.Changed += CancelAtProgress;
    void CancelAtProgress() { if (workspace.State == RunState.Running && workspace.Progress != null) workspace.StopRun(); }
    await workspace.RunAsync();
    Require(workspace.State == RunState.Stopped && File.ReadAllText(lastCsv)=="previous","Cancelled run replaced CSV");
    Console.WriteLine("Locked/missing destinations kept results; duplicate paths and unknown columns refused; failed and stopped runs preserved prior CSV.");
    await QueueAcceptance.Run(root);
    await EntriesCheck.Model(root);
    CollectionWindow.Check(sample, args.SkipWhile(a => a != "--picture").ElementAtOrDefault(1));
}
finally { folder.Delete(true); }
