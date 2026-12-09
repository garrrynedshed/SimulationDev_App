using LineSimulator.Engine;

namespace LineSimulator.Model;

/// The Process or Station whose completions the animation charts, and the saved formula that gives each value.
public sealed record InspectionChartBinding(string ElementId, string Formula)
{
    public static bool Supports(Element? element) => element?.Type is ElementTypes.Process or ElementTypes.Station;

    /// A formula set has several values, so it cannot be charted itself. A formula can read one, such as Rates(2).
    public static string[] Formulas(ModelDoc doc) => [.. doc.Elements.Where(e => e.Type == ElementTypes.Formulas)
        .SelectMany(DefinitionBlocks.Read).Where(row => row.Type != DefinitionBlocks.FormulaSet)
        .Select(row => row.Name.Trim()).Where(name => name.Length > 0)];
}

/// A detached preview without comparison runs, result publication, or collection output.
public static class AnimationPreview
{
    /// <param name="fileDirectory">Where relative files that the model reads are found: the model's folder. Null: the current folder.</param>
    public static AnimationTrace Capture(ModelDoc doc, CancellationToken stop = default, string? fileDirectory = null,
        InspectionChartBinding? inspection = null)
    {
        stop.ThrowIfCancellationRequested();
        Experiment.CheckRunnable(doc, fileDirectory);
        var sim = Experiment.Build(doc, 0, stop: stop, fileDirectory: fileDirectory);
        if (inspection != null)
        {
            if (!InspectionChartBinding.Supports(doc.Find(inspection.ElementId)))
                throw new FormatException("Choose an available Process or Station for the inspection chart.");
            var structure = new Structure(doc);
            // Its own formulas and random streams, so that charting never uses up the model's random numbers.
            var formulas = new ModelFormulas(doc, sim, structure, "inspection chart/");
            sim.AnimationInspection = (structure.KeyOf(inspection.ElementId), formulas.InspectionValue(inspection.Formula));
        }
        return sim.RunWithAnimationTrace(doc.Setting("warmup") * 3600, doc.Setting("hours") * 3600,
            stopWhenFull: true)!;
    }
}
