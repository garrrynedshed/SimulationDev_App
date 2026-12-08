using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace LineSimulator.Model;

/// One line of JSON from the worker. Exactly one part is filled in.
public sealed record WorkerMessage(RunProgress? Progress = null, RunResult? Result = null, RunProblem? Problem = null)
{
    public string ToLine() => JsonSerializer.Serialize(this);
    public static WorkerMessage FromLine(string line) => JsonSerializer.Deserialize<WorkerMessage>(line)!;
}

/// Runs a model in a separate process, so that a fault there cannot close the application or lose the model.
/// The model is sent as one line of text. The worker ends by itself if this process disappears.
public sealed class WorkerClient(string workerPath)
{
    /// The worker that is running now, for tests.
    public Process? Current { get; private set; }

    /// Throws RunProblemException if there is no result, and OperationCanceledException if it was stopped.
    /// <param name="findLimits">Also find what limits output. Scenarios to compare leave it out, and run faster.</param>
    public async Task<RunResult> RunAsync(ModelDoc doc, Action<RunProgress> progress, CancellationToken stop, string? csvDirectory = null, bool exportCsv = true,
        bool findLimits = true)
    {
        var errors = new StringBuilder();
        using var worker = new Process
        {
            StartInfo = new(workerPath)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            }
        };
        using var export = exportCsv && doc.Elements.Any(e => e.Type == CollectionBlock.Key)
            ? new CollectionExport(doc, csvDirectory ?? Environment.CurrentDirectory) : null;
        if (export != null)
        {
            export.Prepare();
            worker.StartInfo.Environment["LINESIM_CSV_STAGING"] = export.Staging;
            worker.StartInfo.Environment["LINESIM_CSV_DIRECTORY"] = csvDirectory ?? Environment.CurrentDirectory;
        }
        if (!findLimits) worker.StartInfo.Environment["LINESIM_LIMITS"] = "off";
        worker.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (errors) errors.AppendLine(e.Data); };
        try { worker.Start(); }
        catch (System.ComponentModel.Win32Exception)
        {
            throw Failed($"The simulation could not be started. {Path.GetFileName(workerPath)} is missing from the application's folder, or blocked.");
        }
        Current = worker;
        worker.BeginErrorReadLine();
        // Stopping ends the process, so it also works when the worker no longer answers.
        using var registration = stop.Register(() => Kill(worker));
        try
        {
            RunResult? result = null;
            try
            {
                string request = JsonSerializer.Serialize(ModelFile.Write(doc)); // a JSON string has no line breaks
                await worker.StandardInput.WriteLineAsync(request);
                await worker.StandardInput.FlushAsync(CancellationToken.None);
                while (await worker.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    var message = WorkerMessage.FromLine(line);
                    if (message.Problem != null) throw new RunProblemException(message.Problem);
                    if (message.Progress != null && !stop.IsCancellationRequested) progress(message.Progress);
                    result ??= message.Result;
                }
            }
            catch (Exception e) when (e is IOException or JsonException) { } // the worker ended early: reported below
            stop.ThrowIfCancellationRequested();
            if (result == null) Kill(worker);
            await worker.WaitForExitAsync(CancellationToken.None);
            stop.ThrowIfCancellationRequested();
            if (result != null && worker.ExitCode == 0)
            {
                export?.Publish(result, stop);
                return result;
            }
            string why;
            lock (errors) why = errors.ToString().Split('\n')[0].Trim();
            throw Failed($"The simulation ended unexpectedly (code {worker.ExitCode}{(why == "" ? "" : ": " + why)}).");
        }
        finally
        {
            Kill(worker);
            await worker.WaitForExitAsync(CancellationToken.None);
            Current = null;
        }
    }

    private static RunProblemException Failed(string what) =>
        new(new("The run failed", $"{what} Your model is safe, and no results were kept from this run. Run it again.", []));

    private static void Kill(Process worker)
    {
        try { worker.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // already gone
    }
}
