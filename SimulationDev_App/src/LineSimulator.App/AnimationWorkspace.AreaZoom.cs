using System.Windows;
using System.Windows.Controls;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private readonly ComboBox areaZoom = new() { MinWidth = 130, MaxWidth = 210, Margin = new(3, 2, 3, 2) };
    private bool refreshingAreas;

    private void InstallAreaZoom(Panel header)
    {
        var label = Ui.Say("Zoom to area", 12);
        label.Foreground = Ui.White;
        label.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(label.With(new(8, 0, 3, 0)));
        NameControl(areaZoom, "Zoom to floor area");
        header.Children.Add(areaZoom);
        areaZoom.SelectionChanged += (_, _) =>
        {
            if (refreshingAreas) return;
            ApplyAreaZoom();
            if (areaZoom.SelectedItem is Choice choice)
                workspace.RecordActivity(choice.Id == "" ? "Returned to the full floor plan." : $"Zoomed to {choice.Name}.");
        };
    }

    private void RefreshAreaZoom()
    {
        string? id = (areaZoom.SelectedItem as Choice)?.Id;
        refreshingAreas = true;
        Choice[] areas = [new("", "Full floor plan"), ..scene.Areas.Select(a => new Choice(a.Id, a.Name))];
        areaZoom.ItemsSource = areas;
        areaZoom.SelectedItem = areas.FirstOrDefault(a => a.Id == id) ?? areas[0];
        areaZoom.IsEnabled = areas.Length > 1;
        refreshingAreas = false;
        ApplyAreaZoom();
    }

    private void ApplyAreaZoom()
    {
        canvas.FocusArea(scene.Areas.FirstOrDefault(a => a.Id == (areaZoom.SelectedItem as Choice)?.Id));
    }
}
