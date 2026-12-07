using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed partial class AnimationCanvas
{
    private LayoutScore? studyOverlay;
    private LayoutScore? baselineOverlay;
    private string? studyOverlayName;
    private bool proposedStudy;
    internal bool IsProposedStudy => studyOverlayName == "Proposed";
    private double? studyAspect;
    private static readonly Brush CurrentStudyFill = Ui.Brush("#5F82C6E8");
    private static readonly Brush ProposedStudyFill = Ui.Brush("#686EE7B7");
    private static readonly Brush ProposedStudyEdge = Ui.Brush("#176455");

    internal void ShowLayoutStudy(LayoutScore? score,bool proposed,double? aspect,LayoutScore? baseline = null,string? name = null)
    {
        (studyOverlay,proposedStudy,studyAspect) = (score,proposed,aspect);
        (baselineOverlay,studyOverlayName) = (baseline,name);
        Draw();
    }

    private void DrawLayoutStudy()
    {
        if (studyOverlay == null) return;
        Brush edge = proposedStudy ? ProposedStudyEdge : Ui.Action;
        Brush fill = proposedStudy ? ProposedStudyFill : CurrentStudyFill;
        string mode = studyOverlayName ?? (proposedStudy ? "Proposed" : "Current");
        foreach (var placement in studyOverlay.Placements)
        {
            var slot = placement.Slot;
            var corner = FloorPoint(new((double)slot.X,(double)slot.Y));
            var farEdge = FloorPoint(new((double)(slot.X+slot.Width),(double)(slot.Y+slot.Height)));
            var label = Ui.Say(placement.Department.Name,12,bold:true);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            label.Margin = new(2);
            label.Background = Ui.White;
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.VerticalAlignment = VerticalAlignment.Top;
            var border = new Border { Width = farEdge.X-corner.X, Height = farEdge.Y-corner.Y,
                Child = label, ClipToBounds = true, IsHitTestVisible = false };
            var box = new Rectangle { Width = border.Width, Height = border.Height, Stroke = edge,
                StrokeDashArray = placement.Department.Fixed ? [3,2] : [], StrokeThickness = 2, Fill = fill, IsHitTestVisible = false };
            AutomationProperties.SetName(border,$"{mode}: {placement.Department.Name} in {slot.Name}");
            SetLeft(box,corner.X); SetTop(box,corner.Y);
            SetLeft(border,corner.X); SetTop(border,corner.Y);
            SetZIndex(box,1); SetZIndex(border,2);
            Children.Add(box);
            Children.Add(border);
        }
        if (baselineOverlay != null)
            foreach (var placement in baselineOverlay.Placements)
            {
                var slot = placement.Slot;
                var selected = studyOverlay.Placements.First(p=>p.Department.Id==placement.Department.Id);
                if (selected.Slot.Id==slot.Id) continue;
                var corner = FloorPoint(new((double)slot.X,(double)slot.Y));
                var farEdge = FloorPoint(new((double)(slot.X+slot.Width),(double)(slot.Y+slot.Height)));
                var outline = new Rectangle { Width = farEdge.X-corner.X, Height = farEdge.Y-corner.Y, Stroke = Ui.Action,
                    StrokeDashArray = [3,2], StrokeThickness = 2, IsHitTestVisible = false };
                SetLeft(outline,corner.X); SetTop(outline,corner.Y); SetZIndex(outline,2);
                Children.Add(outline);
            }
        var legend = new Border { Background = Ui.White, BorderBrush = edge, BorderThickness = new(1), Padding = new(7,3,7,3),
            Child = Ui.Say($"{mode} layout study · dashed { (baselineOverlay == null ? "outlines are fixed" : "blue outlines show baseline footprints")}",12,edge,true), IsHitTestVisible = false };
        SetLeft(legend,6); SetBottom(legend,6); SetZIndex(legend,3);
        Children.Add(legend);
    }
}
