namespace LineSimulator.Model;

public enum RunState { Idle, Running, Stopped, Failed }
public enum SaveChoice { Save, DontSave, Cancel }

/// A finished run, with the model as it was then.
public sealed record FinishedRun(RunResult Result, ModelDoc Doc);

/// The open model, its file and its run. It knows nothing about windows, so several windows can show the same one.
/// Use it from one thread: RunAsync returns to the caller's context.
public sealed class Workspace
{
    private readonly WorkerClient worker;
    private readonly string workerPath;
    private CancellationTokenSource? stopping;
    private string? savedText;
    private string? exampleOutputDirectory;
    private Structure? structure;
    private List<Problem>? problems;
    private readonly List<string> reportActivity = ["Started a new model."];
    public IReadOnlyList<string> ReportActivity => reportActivity.AsReadOnly();

    public void RecordActivity(string action)
    {
        if (reportActivity.LastOrDefault() != action) reportActivity.Add(action);
    }

    public Workspace(string workerPath)
    {
        this.workerPath = workerPath;
        worker = new(workerPath);
        savedText = ModelFile.Write(Editor.Doc);
        lastReportedDoc = Doc;
        Editor.Changed += () =>
        {
            if (Doc != lastReportedDoc) RecordActivity(DescribeEdit(lastReportedDoc, Doc));
            lastReportedDoc = Doc;
            structure = null;
            problems = null;
            if (State != RunState.Running) (State, Failure) = (RunState.Idle, null);
            Changed?.Invoke();
        };
    }

    private ModelDoc lastReportedDoc;

    private static string DescribeEdit(ModelDoc before, ModelDoc after)
    {
        if (before.Elements.Count < after.Elements.Count) return "Added model elements.";
        if (before.Elements.Count > after.Elements.Count) return "Removed model elements.";
        if (before.Settings != after.Settings) return "Changed the simulation run settings.";
        if (before.Notes != after.Notes) return "Edited model notes.";
        if (before.Animation != after.Animation) return "Edited the animation layout.";
        var changes = after.Elements.Where((e, i) => before.Elements[i] != e).Take(2).ToArray();
        return changes.Length == 1 ? $"Edited {changes[0].DisplayName}." : "Edited the model.";
    }

    /// Something a window shows has changed.
    public event Action? Changed;

    public Editor Editor { get; } = new();
    public ModelDoc Doc => Editor.Doc;
    public Structure Structure => structure ??= new(Doc);
    public string CsvDirectory => FilePath == null ? exampleOutputDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
    public IReadOnlyList<Problem> Problems => problems ??= Checker.Check(Doc, CsvDirectory);

    // ---------------------------------------------------------------- file
    public string? FilePath { get; private set; }
    public string Title { get; private set; } = "New model";
    public bool HasUnsavedWork => ModelFile.Write(Doc) != savedText;

    private void Load(ModelDoc doc, string? path, string title, bool imported = false, string? outputDirectory = null)
    {
        if (State == RunState.Running) return;
        exampleOutputDirectory = outputDirectory;
        (FilePath, Title, Finished, savedText) = (path, title, null, imported ? null : ModelFile.Write(doc));
        lastReportedDoc = doc;
        reportActivity.Clear();
        RecordActivity(title == "New model" && path == null && !imported ? "Started a new model." :
            imported ? $"Imported {title}." : $"Opened {title}.");
        Editor.Load(doc);
    }
    public void New() => Load(new(), null, "New model");
    public void Import(ModelDoc doc, string title) => Load(doc, null, title, imported: true);
    public void OpenSample() => Load(ModelFile.OpenSample(), null, "Five-station line (sample)");
    public void OpenExample(string path, string title)
    {
        if (State == RunState.Running) return;
        var doc = ModelFile.Open(path);
        var directory = Directory.CreateTempSubdirectory("LineSimulator-example-");
        Load(doc, null, title, outputDirectory: directory.FullName);
    }
    /// Throws ModelFileException or IOException and keeps the current model if the file cannot be opened.
    public void Open(string path) => Load(ModelFile.Open(path), path, Path.GetFileName(path));
    public void Save(string path)
    {
        ModelFile.Save(Doc, path);
        (FilePath, Title, savedText) = (path, Path.GetFileName(path), ModelFile.Write(Doc));
        RecordActivity($"Saved {Title}.");
        problems = null;
        Changed?.Invoke();
    }

    /// True if the current model may be closed: nothing is unsaved, or the user chose to save it or to lose it.
    public bool MayClose(Func<SaveChoice> ask, Func<bool> save) => !HasUnsavedWork || ask() switch
    {
        SaveChoice.Save => save(),
        SaveChoice.DontSave => true,
        _ => false
    };

    // ---------------------------------------------------------------- run
    public RunState State { get; private set; }
    public RunProgress? Progress { get; private set; }
    /// Set while State is Failed.
    public RunProblem? Failure { get; private set; }
    public FinishedRun? Finished { get; private set; }
    /// Moving or renaming elements keeps results current. So does undoing a change.
    public bool ResultIsCurrent => Finished != null && State != RunState.Running && Finished.Result.Signature == Structure.Signature;
    /// For tests.
    public WorkerClient Worker => worker;

    public async Task RunAsync()
    {
        if (State == RunState.Running || Doc.Elements.Count == 0 || Problems.Count > 0) return;
        var doc = Doc;
        using var stop = stopping = new();
        (State, Progress, Failure, Editor.Locked) = (RunState.Running, null, null, true);
        RecordActivity("Started the simulation.");
        Changed?.Invoke();
        var end = RunState.Idle;
        var context = SynchronizationContext.Current;
        void Show(RunProgress p) { Progress = p; Changed?.Invoke(); }
        try
        {
            // The worker's messages are read on another thread, so that a busy window cannot hold them up.
            var result = await Task.Run(() => worker.RunAsync(doc, p =>
            {
                if (context == null) Show(p);
                else context.Post(_ => { if (State == RunState.Running) Show(p); }, null);
            }, stop.Token, CsvDirectory));
            Finished = new(result, doc);
            RecordActivity($"Completed the simulation with seed {doc.Seed}.");
        }
        catch (OperationCanceledException) { end = RunState.Stopped; RecordActivity("Stopped the simulation."); }
        catch (RunProblemException e) { (end, Failure) = (RunState.Failed, e.Problem); RecordActivity("The simulation failed to complete."); }
        finally
        {
            stopping = null;
            (State, Editor.Locked) = (end, false);
            Changed?.Invoke();
        }
    }
    public Task<FinishedRun> CompareFileAsync(string path, CancellationToken stop) => Task.Run(async () =>
    {
        stop.ThrowIfCancellationRequested();
        var doc = ModelFile.Open(path);
        var problems = Checker.Check(doc, Path.GetDirectoryName(Path.GetFullPath(path)));
        if (problems.Count > 0)
            throw new ModelFileException(problems[0].Name + ": " + problems[0].Faults[0].Fix);
        var client = new WorkerClient(workerPath);
        var result = await client.RunAsync(doc, _ => { }, stop, exportCsv: false);
        return new FinishedRun(result, doc);
    }, stop);

    /// Runs one scenario of a model, as the Process Analyzer does, in a worker of its own, without looking for what limits
    /// output.
    public Task<RunResult> RunScenarioAsync(ModelDoc doc, CancellationToken stop) =>
        Task.Run(() => new WorkerClient(workerPath).RunAsync(doc, _ => { }, stop, exportCsv: false, findLimits: false), stop);

    public void StopRun() => stopping?.Cancel();
}
