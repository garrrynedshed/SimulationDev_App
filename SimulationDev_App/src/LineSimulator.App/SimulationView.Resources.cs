using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using LineSimulator.Model;

namespace LineSimulator.App;

public sealed partial class SimulationView
{
    private sealed record ResourceRow(string Id, string Name, string Capacity, string Shifts);

    private readonly DataGrid resourceList = new()
    {
        IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
        SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
        HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Ui.Line, BorderBrush = Ui.Line, Background = Ui.White, RowBackground = Ui.White,
        AlternatingRowBackground = Ui.Panel
    };
    private readonly TextBlock noResources = Ui.Say("No resources in this model. Use Add resource to create one.");
    private Button addResource = null!;
    private ResourceRow[] resourceRows = [];
    private bool updatingResources;

    private UIElement BuildResources()
    {
        AutomationProperties.SetName(resourceList, "Model resources");
        var cellText = new Style(typeof(TextBlock));
        cellText.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        cellText.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(6, 4, 6, 4)));
        void Column(string heading, string property, double width, double minimum)
        {
            resourceList.Columns.Add(new DataGridTextColumn
            {
                Header = heading, Binding = new Binding(property), Width = new(width, DataGridLengthUnitType.Star),
                MinWidth = minimum, ElementStyle = cellText
            });
        }
        Column("Name", nameof(ResourceRow.Name), 2, 105);
        Column("Always available", nameof(ResourceRow.Capacity), 1, 104);
        Column("Daily staffing shifts", nameof(ResourceRow.Shifts), 3, 150);

        addResource = Ui.Button("Add resource", () =>
        {
            if (workspace.Editor.Locked || AddElement(ElementTypes.Resource) is not { } id) return;
            Select(id);
            resourceList.ScrollIntoView(resourceList.SelectedItem);
            properties.FocusField("name");
        });
        addResource.HorizontalAlignment = HorizontalAlignment.Left;
        addResource.Margin = new(0, 7, 0, 12);
        resourceList.SelectionChanged += (_, _) =>
        {
            if (!updatingResources && resourceList.SelectedItem is ResourceRow row && row.Id != Selected)
            {
                workspace.RecordActivity($"Selected {row.Name} in Resources.");
                Select(row.Id);
            }
        };

        var intro = Ui.Stack(Ui.Heading("Resources", 18),
            Ui.Say("Select a resource to edit its capacity or shifts in Properties.", 13, Ui.Muted), addResource);
        var resources = new DockPanel { Margin = new(14) };
        DockPanel.SetDock(intro, Dock.Top);
        resources.Children.Add(intro);
        var contents = new Grid();
        contents.Children.Add(resourceList);
        contents.Children.Add(noResources);
        resources.Children.Add(contents);
        return resources;
    }

    private void RefreshResources()
    {
        if (tabs.SelectedItem != resourcesTab) return;
        addResource.IsEnabled = !workspace.Editor.Locked && workspace.State != RunState.Running;
        ResourceRow[] current = workspace.Doc.Elements.Where(e => e.Type == ElementTypes.Resource).Select(e =>
        {
            string shifts = e.Choice("staffingSchedule").Trim();
            return new ResourceRow(e.Id, e.DisplayName,
                e["count"].Show(CultureInfo.CurrentCulture) is { Length: > 0 } capacity ? capacity : "Required",
                shifts.Length == 0 ? "No shifts configured" : shifts);
        }).ToArray();
        updatingResources = true;
        if (!current.SequenceEqual(resourceRows))
        {
            resourceRows = current;
            resourceList.ItemsSource = resourceRows;
        }
        resourceList.SelectedItem = resourceRows.FirstOrDefault(e => e.Id == Selected);
        updatingResources = false;
        resourceList.Visibility = resourceRows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        noResources.Visibility = resourceRows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
