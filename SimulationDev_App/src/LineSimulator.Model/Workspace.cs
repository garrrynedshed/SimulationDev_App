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
    private CancellationTokenSource? stopping;
    private string? savedText;
    private Structure? structure;
    private List<Problem>? problems;

    public Workspace(string workerPath)
    {
        worker = new(workerPath);
        savedText = ModelFile.Write(Editor.Doc);
        Editor.Changed += () => { structure = null; problems = null; if (State != RunState.Running) (State, Failure) = (RunState.Idle, null); Changed?.Invoke(); };
    }

    /// Something a window shows has changed.
    public event Action? Changed;

    public Editor Editor { get; } = new();
    public ModelDoc Doc => Editor.Doc;
    public Structure Structure => structure ??= new(Doc);
    private string CsvDirectory => FilePath == null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
    public IReadOnlyList<Problem> Problems => problems ??= Checker.Check(Doc, CsvDirectory);

    // ---------------------------------------------------------------- file
    public string? FilePath { get; private set; }
    public string Title { get; private set; } = "New model";
    public bool HasUnsavedWork => ModelFile.Write(Doc) != savedText;

    private void Load(ModelDoc doc, string? path, string title, bool imported = false)
    {
        if (State == RunState.Running) return;
        (FilePath, Title, Finished, savedText) = (path, title, null, imported ? null : ModelFile.Write(doc));
        Editor.Load(doc);
    }
    public void New() => Load(new(), null, "New model");
    public void Import(ModelDoc doc, string title) => Load(doc, null, title, imported: true);
    public void OpenSample() => Load(ModelFile.OpenSample(), null, "Five-station line (sample)");
    /// Throws ModelFileException or IOException and keeps the current model if the file cannot be opened.
    public void Open(string path) => Load(ModelFile.Open(path), path, Path.GetFileName(path));
    public void Save(string path)
    {
        ModelFile.Save(Doc, path);
        (FilePath, Title, savedText) = (path, Path.GetFileName(path), ModelFile.Write(Doc));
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
        }
        catch (OperationCanceledException) { end = RunState.Stopped; }
        catch (RunProblemException e) { (end, Failure) = (RunState.Failed, e.Problem); }
        finally
        {
            stopping = null;
            (State, Editor.Locked) = (end, false);
            Changed?.Invoke();
        }
    }
    public void StopRun() => stopping?.Cancel();
}
