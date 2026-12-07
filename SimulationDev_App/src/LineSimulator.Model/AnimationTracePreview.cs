using LineSimulator.Engine;

namespace LineSimulator.Model;

/// A detached preview without comparison runs, result publication, or collection output.
public static class AnimationPreview
{
    /// <param name="fileDirectory">Where relative files that the model reads are found: the model's folder. Null: the current folder.</param>
    public static AnimationTrace Capture(ModelDoc doc, CancellationToken stop = default, string? fileDirectory = null)
    {
        stop.ThrowIfCancellationRequested();
        Experiment.CheckRunnable(doc, fileDirectory);
        var sim = Experiment.Build(doc, 0, stop: stop, fileDirectory: fileDirectory);
        return sim.RunWithAnimationTrace(doc.Setting("warmup") * 3600, doc.Setting("hours") * 3600,
            stopWhenFull: true)!;
    }
}
