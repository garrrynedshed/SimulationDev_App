using LineSimulator.Engine;

namespace LineSimulator.Model;

/// A detached preview without comparison runs, result publication, or collection output.
public static class AnimationPreview
{
    public static AnimationTrace Capture(ModelDoc doc, CancellationToken stop = default)
    {
        stop.ThrowIfCancellationRequested();
        Experiment.CheckRunnable(doc, null);
        var sim = Experiment.Build(doc, 0, stop: stop);
        return sim.RunWithAnimationTrace(doc.Setting("warmup") * 3600, doc.Setting("hours") * 3600,
            stopWhenFull: true)!;
    }
}
