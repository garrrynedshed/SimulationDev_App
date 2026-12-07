using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckAreaZoom(MainWindow window, Workspace workspace, string path)
    {
        Must(window.OpenFile(path, () => true, _ => throw new Exception("Expected native model")), "Open ED floor plan");
        if (!Controls<AnimationWorkspace>(window).Any()) Click(window, "Animation");
        var view = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(view, "Animation workspace view").SelectedItem = "Animation only";
        Pump();
        var selection = Named<ComboBox>(view, "Zoom to floor area");
        var canvas = Controls<AnimationCanvas>(view).Single();
        var seek = Named<Slider>(view, "Playback time (seconds)");
        Click(view, "Step");
        Until(() => seek.Maximum > 12858);
        seek.Value = 12858;
        Pump();
        var original = workspace.Doc;
        var full = canvas.PlanBounds;
        TextBlock Scanner() => Controls<TextBlock>(canvas).Single(t => AutomationProperties.GetAutomationId(t) == "EdObject.Xray");
        var normalScanner = Scanner();
        double normalWidth = normalScanner.ActualWidth;
        double normalHeight = normalScanner.ActualHeight;
        var areas = AnimationLayout.Read(original.Animation).Areas;
        string[] expected = ["Internal waiting", "External waiting", "Triage", "X-ray", "P4–P5", "P2–P3", "P1", "Resuscitation", "ED beds", "Ambulance dock"];
        Must(areas.Select(a => a.Name).ToHashSet().SetEquals(expected), "Year 5 area names");
        foreach (var area in areas)
        {
            selection.SelectedItem = selection.Items.Cast<object>().Single(x => x.ToString() == area.Name);
            Pump();
            Must(canvas.RenderTransform.Value.IsIdentity, "Zoom leaves overlays at their normal screen size");
            var first = canvas.FloorPoint(area.First);
            var second = canvas.FloorPoint(area.Second);
            var bounds = new Rect(first, second);
            var zoomed = canvas.PlanBounds;
            Must(zoomed.Width > full.Width && Math.Abs(zoomed.Width/full.Width - zoomed.Height/full.Height) < .001,
                area.Name + " magnifies uniformly");
            Must(Math.Abs((bounds.Left + bounds.Right) - canvas.ActualWidth) < .01 &&
                Math.Abs((bounds.Top + bounds.Bottom) - canvas.ActualHeight) < .01, area.Name + " centered");
            Must(bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= canvas.ActualWidth &&
                bounds.Bottom <= canvas.ActualHeight, area.Name + " fully visible");
            if (area.Name == "X-ray")
            {
                var label = Scanner();
                var marker = (Border)((StackPanel)label.Parent).Parent;
                var icon = Controls<Image>(marker).Single();
                var viewport = new Rect(canvas.RenderSize);
                foreach (FrameworkElement overlay in new FrameworkElement[] { label, icon })
                {
                    var box = overlay.TransformToAncestor(canvas).TransformBounds(new Rect(overlay.RenderSize));
                    Must(overlay.IsVisible && viewport.Contains(box) && box.Width > 0 && box.Height > 0,
                        "X-ray artwork and label fully visible at active scan");
                }
                Must(label.Text == "X-ray: scanning" && icon.Source != null, "Active scan state stays readable");
                Must(label.ActualWidth == normalWidth && label.ActualHeight == normalHeight && icon.ActualWidth == 27,
                    "X-ray label and scanner icon keep their original screen size");
            }
            Must(ReferenceEquals(workspace.Doc, original) && !workspace.HasUnsavedWork &&
                !workspace.Editor.CanUndo && seek.Value == 12858, area.Name + " preserves model, undo and playhead");
        }
        selection.SelectedIndex = 0;
        Pump();
        Must(canvas.PlanBounds == full && canvas.RenderTransform.Value.IsIdentity && seek.Value == 12858,
            "Return to full plan without changing time");
        Console.WriteLine($"PASS {Path.GetFileName(path)}: centered all {areas.Length} areas at playback 12858 s; full plan restored, model and undo preserved.");
    }
}
