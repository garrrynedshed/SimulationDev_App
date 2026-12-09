using System.IO;
using System.Collections.Immutable;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;
using T = LineSimulator.Model.ElementTypes;

internal static partial class Program
{
    private static void CheckInspectionChart(MainWindow window, Workspace ws, string temp)
    {
        Element Source(string id, int second, string to, int count = 1) =>
            new(id, T.Create, id, 40, 20 + 60 * second)
            {
                To = [to],
                Values = ImmutableDictionary<string, Value>.Empty
                    .Add("arrivals", Value.Choice(CreateArrivals.Formula))
                    .Add("firstArrival", Value.Choice("interval"))
                    .Add("interval", new(null, second.ToString(System.Globalization.CultureInfo.InvariantCulture), "s"))
                    .Add(CreateArrivals.Max, Value.Choice("1"))
                    .Add(CreateArrivals.PerArrival, Value.Choice(count.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            };
        Element Duration(string id, int duration, double y) => new(id, T.Assign, id, 280, y)
        {
            Values = ImmutableDictionary<string, Value>.Empty.Add("lines",
                Value.Choice(FormattableString.Invariant($"InspectionSeconds = {duration}"))),
            To = ["inspection"]
        };
        Element Exit(string id, string name, double y) => new(id, T.Dispose, name, 790, y)
        {
            Values = ImmutableDictionary<string, Value>.Empty.Add("countAs", Value.Choice(T.Output))
        };
        var process = new Element("inspection", T.Process, "Inspection", 550, 120)
        {
            To = ["inspected"]
        };
        process = process with { Values = process.Values
            .Add(ProcessActions.Field, Value.Choice(ProcessActions.Delay))
            .Add(TimeAllocations.Field, Value.Choice(TimeAllocations.ValueAdded))
            .Add("workVaries", Value.Choice("formula"))
            .Add("work", new(null, "InspectionSeconds", "s")) };
        var formulas = new Element("formula", T.Formulas, "Chart formulas", 420, 440);
        formulas = formulas with { Values = formulas.Values.Add(DefinitionBlocks.Field,
            DefinitionBlocks.Write([new("Twice", "number", "2 * WorkingTime")])) };
        var doc = new ModelDoc
        {
            Elements = [
                Source("first-exit", 10, "exit"), Source("tied-exits", 25, "exit", 2), Source("other-source", 12, "other-exit"),
                Exit("exit", "Main exit", 290), Exit("other-exit", "Other exit", 420),
                Source("short", 1, "set5"), Source("long", 10, "set8"), Source("quick", 20, "set3"),
                Duration("set5", 5, 100), Duration("set8", 8, 230), Duration("set3", 3, 360), process,
                Exit("inspected", "Inspected exit", 120), formulas]
        };
        doc = doc with { Settings = doc.Settings.SetItem("hours", new(30 / 3600.0)).SetItem("warmup", new(0))
            .SetItem("declarations", Value.Choice("attribute InspectionSeconds number")).SetItem("repeats", new(2)) };
        var layout = new AnimationLayout
        {
            Items = [
                new("main", "Main exit", "Part", new(50, 40), ElementId: "exit"),
                new("other", "Other exit", "Part", new(25, 40), ElementId: "other-exit"),
                new("inspected", "Inspected exit", "Part", new(75, 40), ElementId: "inspected")]
        };
        var ids = doc.Elements.Select((element, i) => (element.Id, Id: $"e{i + 1}"))
            .ToDictionary(entry => entry.Item1, entry => entry.Id);
        doc = doc with
        {
            Elements = [.. doc.Elements.Select(e => e with { Id = ids[e.Id], To = [.. e.To.Select(to => ids[to!])] })],
            Animation = (layout with
            {
                Items = [.. layout.Items.Select(item => item with { ElementId = ids[item.ElementId!] })]
            }).Write(null)
        };
        ws.Import(doc, "Inspection acceptance"); Pump();
        Must(ws.Problems.Count == 0, string.Join(Environment.NewLine, ws.Problems.SelectMany(p => p.Faults).Select(f => f.Fix)));
        Click(window, "Animation");
        var animation = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(animation, "Animation workspace view").SelectedItem = "Animation only"; Pump();
        var expander = Controls<Expander>(animation).Single(e => Equals(e.Header, "Inspection chart"));
        expander.IsExpanded = true; Pump();
        Named<ComboBox>(animation, "Inspection source").SelectedIndex = 0;
        Named<ComboBox>(animation, "Inspection formula").SelectedItem = "Twice";
        Click(animation, "Apply chart");
        string path = Path.Combine(temp, "inspections.model");
        ws.Save(path);
        ws.Open(path); Pump();
        Must(ws.Problems.Count == 0, string.Join(Environment.NewLine, ws.Problems.SelectMany(p => p.Faults).Select(f => f.Fix)));
        var binding = new InspectionChartBinding(ids["inspection"], "Twice");
        Must(AnimationLayout.Read(ws.Doc.Animation).InspectionChart == binding,
            "Chart source and formula survive save/reopen.");
        var control = AnimationPreview.Capture(ws.Doc);
        var capture = AnimationPreview.Capture(ws.Doc, inspection: binding);
        var slider = Named<Slider>(animation, "Playback time (seconds)");
        var plot = Named<AnalysisPlot>(animation, "Completed inspections plot");
        void Seek(double time)
        {
            slider.Value = time; Pump();
        }
        void Badge(string name, string count, string gap)
        {
            var texts = Controls<TextBlock>(Named<Border>(animation, name)).Select(t => t.Text).ToArray();
            Must(texts.Contains(count) && texts.Contains(gap), $"{name} expected {count} / {gap}, got {string.Join(" / ", texts)}");
        }
        Click(animation, "Step");
        Until(() => slider.Maximum >= 25 || Controls<TextBlock>(animation).Any(t => t.Text.StartsWith("Preview stopped.")));
        Must(slider.Maximum >= 25, Controls<TextBlock>(animation).FirstOrDefault(t => t.Text.StartsWith("Preview stopped."))?.Text
            ?? "The recording ends before the expected Dispose events.");
        Seek(10);
        Badge("Main exit", "1 exited", "Gap —");
        Badge("Other exit", "0 exited", "Gap —");
        Must(plot.Values!.Points.SequenceEqual([new Point(6, 10)]), "Only observations through the current playback clock.");
        Seek(20);
        Badge("Inspected exit", "2 exited", "Gap 12 s");
        Seek(25);
        Badge("Main exit", "3 exited", "Gap 0 s");
        Badge("Other exit", "1 exited", "Gap —");
        Must(plot.Values!.Points.SequenceEqual([new Point(6, 10), new(18, 16), new(23, 6)]), "Chart plots saved formula at each completion.");
        Seek(0);
        Badge("Main exit", "0 exited", "Gap —");
        Must(plot.Values!.Points.Count == 0, "Rewind removes later chart observations.");
        Seek(25);
        Must(plot.Values!.Points.Count == 3, "Repeated seek does not duplicate observations.");
        Must(control.Frames.Length == capture.Frames.Length && control.Frames.Zip(capture.Frames).All(pair =>
            pair.First.Microseconds == pair.Second.Microseconds && pair.First.Movements.SequenceEqual(pair.Second.Movements)),
            "Chart recording leaves simulation movements and timing unchanged.");
        var repeat = AnimationPreview.Capture(ws.Doc, inspection: binding);
        Must(capture.Frames.SelectMany(f => f.InspectionValues ?? []).SequenceEqual(
            repeat.Frames.SelectMany(f => f.InspectionValues ?? [])), "A fresh repeat-1 preview starts with an empty chart.");
        var saved = ws.Doc.Find(ids["formula"])!;
        var inspected = ws.Doc.Find(binding.ElementId)!;
        var randomized = ws.Doc with { Elements = ws.Doc.Elements
            .Replace(saved, saved with { Values = saved.Values.SetItem(DefinitionBlocks.Field,
                DefinitionBlocks.Write([new("Draw", "number", "EXPO(1) + EXPO(1, 3)")])) })
            .Replace(inspected, inspected with { Values = inspected.Values.SetItem("work", new(null, "InspectionSeconds + Draw", "s")) }) };
        var plain = AnimationPreview.Capture(randomized);
        var charting = AnimationPreview.Capture(randomized, inspection: binding with { Formula = "Draw" });
        Must(plain.Frames.SelectMany(f => f.Movements).SequenceEqual(charting.Frames.SelectMany(f => f.Movements)),
            "Chart evaluation of a saved random formula does not advance the simulation's stream for that formula.");
        var sets = ws.Doc with { Elements = ws.Doc.Elements.Replace(saved, saved with { Values = saved.Values.SetItem(DefinitionBlocks.Field,
            DefinitionBlocks.Write([new("Twice", "number", "2 * WorkingTime"), new("Choices", DefinitionBlocks.FormulaSet, "Twice")])) }) };
        Must(InspectionChartBinding.Formulas(sets).SequenceEqual(["Twice"]), "A formula set is not offered as a chart formula.");
        Console.WriteLine("PASS per-Dispose counts, tied and untied gaps, rewind, saved inspection chart, and unchanged simulation trace.");
    }
}
