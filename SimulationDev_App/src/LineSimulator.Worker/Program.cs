// Runs one model and ends. Reads the model as one line of JSON, writes progress and then a result or a problem.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LineSimulator.Model;

var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
void Send(WorkerMessage message) => output.WriteLine(message.ToLine());

string? request = input.ReadLine();
if (request == null) return 2;
// The application keeps the input open while it wants the run. If it closes or crashes, the input ends.
new Thread(() => { while (input.ReadLine() != null) { } Environment.Exit(3); }) { IsBackground = true }.Start();
Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;

try
{
    var doc = ModelFile.Read(JsonSerializer.Deserialize<string>(request)!);
    var lastSent = Stopwatch.StartNew();
    var result = Experiment.Run(doc, p =>
    {
        if (p.Done != 0 && p.Done != p.Total && lastSent.ElapsedMilliseconds < 50) return;
        lastSent.Restart();
        Send(new(Progress: p));
    }, csvStaging: Environment.GetEnvironmentVariable("LINESIM_CSV_STAGING"),
       csvDirectory: Environment.GetEnvironmentVariable("LINESIM_CSV_DIRECTORY"),
       limits: Environment.GetEnvironmentVariable("LINESIM_LIMITS") != "off");
    Send(new(Result: result));
    return 0;
}
catch (RunProblemException e)
{
    Send(new(Problem: e.Problem));
    return 0;
}
// Anything else is a fault in the application. It ends the worker with an error, which the application reports.
catch (Exception e)
{
    var cause = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
    Console.Error.WriteLine($"{cause.GetType().Name}: {cause.Message.ReplaceLineEndings(" ")}");
    Console.Error.WriteLine(cause.StackTrace);
    return 1;
}
