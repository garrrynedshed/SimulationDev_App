using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckLayoutStudy(MainWindow window, Workspace ws, string model, string path)
    {
        Must(window.OpenFile(model, () => true, _ => throw new Exception("Native layout model sent to preview")), "Open ED layout model");
        Pump();
        if (!Controls<AnimationWorkspace>(window).Any()) Click(window,"Animation");
        var view = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(view,"Animation workspace view").SelectedItem = "Animation only";
        Controls<Expander>(view).Single(e=>Equals(e.Header,"Layout study")).IsExpanded = true;
        Pump();
        var original = ws.Doc;
        string signature = ws.Structure.Signature;
        bool dirty = ws.HasUnsavedWork;
        view.LoadLayoutStudy(path);
        Pump();
        var scores = Named<TextBlock>(view,"Layout study scores");
        var status = Named<TextBlock>(view,"Layout study status");
        Must(scores.Text.StartsWith("Current") && scores.Text.Contains("trip·plan-units"),"Initial layout score missing");
        Must(Controls<Border>(view).Any(b=>AutomationProperties.GetName(b).StartsWith("Current: ")),"Current rectangles missing");
        Click(view,"Compare layouts");
        Until(() => Button(view,"Show proposed").IsEnabled);
        Must(scores.Text.Contains("Proposed") && scores.Text.Contains("Reduction") &&
            status.Text.Contains("Best assignment proved"),"Search status or comparison not displayed");
        Must(Controls<Border>(view).Any(b=>AutomationProperties.GetName(b).StartsWith("Proposed: ")) &&
            Named<ListBox>(view,"Major directed trip costs").Items.Count > 0,"Proposed overlay or directed contributions missing");
        Click(view,"Show current");
        Must(Controls<Border>(view).Any(b=>AutomationProperties.GetName(b).StartsWith("Current: ")),"Current overlay could not be restored");
        Click(view,"Hide overlay");
        Must(!Controls<Border>(view).Any(b=>AutomationProperties.GetName(b).StartsWith("Current: ")) &&
            !Controls<Border>(view).Any(b=>AutomationProperties.GetName(b).StartsWith("Proposed: ")) &&
            ReferenceEquals(original,ws.Doc) && signature==ws.Structure.Signature && dirty==ws.HasUnsavedWork,
            "Hiding overlay modified the model or left study shapes behind");
        Console.WriteLine($"Native ED layout study: {scores.Text}. Current/proposed overlays reversible; model and saved status unchanged.");
    }
}
