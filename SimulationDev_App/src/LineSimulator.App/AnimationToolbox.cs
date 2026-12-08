using System.ComponentModel;
using System.Diagnostics;
using Directory = System.IO.Directory;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LineSimulator.Model;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AnimationToolbox.Tests")]

namespace LineSimulator.App;

internal enum AnimationToolKind { Linked, Artwork, Image, LibraryImage, Path, EntityPicture, BindPath }
internal sealed record AnimationTool(AnimationToolKind Kind, string Key, string Label, string Group, Geometry Icon, string Hint);

internal sealed class AnimationToolbox : Border
{
    private const string DragFormat = "LineSimulator.AnimationTool";
    internal const string LibraryName = "Model-Designed Animation Objects";
    internal static string LibraryPath => System.IO.Path.Combine(AppContext.BaseDirectory, LibraryName);
    private readonly ResourceDictionary assets = new() { Source = new Uri("/LineSimulator;component/AnimationAssets.xaml", UriKind.Relative) };
    private readonly StackPanel groups = new();
    private readonly TextBox filter = new();
    private readonly Button resetFilter;
    private readonly Dictionary<AnimationTool, Button> buttons = [];
    private List<AnimationTool> tools = [];
    private AnimationTool? dragging;
    private string? dragToken;
    internal AnimationTool? Active { get; private set; }
    internal event Action<AnimationTool?>? Armed;

    internal AnimationToolbox()
    {
        Background = Ui.Panel;
        BorderBrush = Ui.Line;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(5);
        AutomationProperties.SetName(this, "Animation object toolbox");
        var select = Ui.Button("Select", () => Arm(null));
        AutomationProperties.SetName(select, "Select and move animation objects");
        select.ToolTip = "Return to selecting and moving placed objects (Esc)";
        var header = new DockPanel();
        DockPanel.SetDock(select, Dock.Right);
        header.Children.Add(select);
        header.Children.Add(Ui.Heading("Objects", 15));
        AutomationProperties.SetName(filter, "Filter animation tools");
        filter.ToolTip = "Filter by name, type or group. Down selects the first matching tool.";
        resetFilter = Ui.Button("×", () => { filter.Clear(); filter.Focus(); });
        AutomationProperties.SetName(resetFilter, "Clear animation tool filter");
        resetFilter.ToolTip = "Clear filter";
        var search = new DockPanel();
        DockPanel.SetDock(resetFilter, Dock.Right);
        search.Children.Add(resetFilter);
        search.Children.Add(filter);
        var browse = Ui.Button("Open artwork folder", BrowseLibrary);
        browse.IsEnabled = Directory.Exists(LibraryPath);
        browse.ToolTip = LibraryName;
        var top = Ui.Stack(header, browse.With(new(0, 3, 0, 5)), Ui.Say("Filter tools", 12), search);
        var panel = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        panel.Children.Add(new ScrollViewer { Content = groups, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Child = panel;
        filter.TextChanged += (_, _) => Rebuild();
        filter.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && buttons.Values.FirstOrDefault() is {} first) { first.Focus(); e.Handled = true; }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (filter.IsKeyboardFocused && filter.Text.Length > 0) filter.Clear();
            Arm(null);
            e.Handled = true;
        };
    }

    private void BrowseLibrary()
    {
        try { Process.Start(new ProcessStartInfo(LibraryPath) { UseShellExecute = true }); }
        catch (Win32Exception e) { MessageBox.Show(Window.GetWindow(this), e.Message, LibraryName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    internal void Populate(ModelDoc doc, AnimationLayout scene)
    {
        dragToken = null;
        tools = doc.Elements.Select(e => new AnimationTool(AnimationToolKind.Linked, e.Id, e.DisplayName, "Linked objects",
            Geometry.Parse(e.Kind.Icon), $"{e.Kind.Name} · {(scene.Items.Any(i => i.ElementId == e.Id) ? "Move existing placement" : "Place model element")}")).ToList();
        foreach (string symbol in new[] { "Station", "Buffer", "Part", "Conveyor", "Operator", "Forklift" })
            tools.Add(new(AnimationToolKind.Artwork, symbol, symbol, "Artwork", (Geometry)assets["Shiftloom." + symbol], "Place independent scene artwork"));
        tools.Add(new(AnimationToolKind.Image, "Image", "Image…", "Artwork",
            Geometry.Parse("M2 3H18V17H2ZM3 15L8 9L12 13L15 10L17 13"), "Place a PNG or JPEG on the floor plan"));
        var part = (Geometry)assets["Shiftloom.Part"];
        if (Directory.Exists(LibraryPath))
        {
            foreach (string file in Directory.EnumerateFiles(LibraryPath).Where(file =>
                System.IO.Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg").Order(StringComparer.OrdinalIgnoreCase))
                tools.Add(new(AnimationToolKind.LibraryImage, file, System.IO.Path.GetFileNameWithoutExtension(file), LibraryName, part,
                    "Embed this picture on the floor plan"));
        }
        tools.Add(new(AnimationToolKind.EntityPicture, "", "Default picture…", "Entity pictures", part, "Choose the default moving entity picture"));
        foreach (var source in doc.Elements.Where(e => e.Type == ElementTypes.Create))
            tools.Add(new(AnimationToolKind.EntityPicture, source.Id, source.DisplayName + "…", "Entity pictures", part, "Choose the moving entity picture for this Create source"));
        tools.Add(new(AnimationToolKind.Path, "Path", "Draw path", "Paths",
            Geometry.Parse("M2 15L7 7L12 11L18 3"), "Place vertices, then finish the path"));
        tools.Add(new(AnimationToolKind.BindPath, "Bind", "Bind to Route…", "Paths",
            Geometry.Parse("M2 8H9L13 4M8 15L12 10H18M6 13L14 6"), "Choose the drawn path and Route block"));
        Rebuild();
    }

    private void Rebuild()
    {
        groups.Children.Clear();
        buttons.Clear();
        string query = filter.Text.Trim();
        resetFilter.IsEnabled = filter.Text.Length > 0;
        var visible = tools.Where(t => $"{t.Group} {t.Label} {t.Hint}".Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (Active != null && !visible.Any(t => t.Key == Active.Key && t.Kind == Active.Kind)) Arm(null);
        string[] sections = tools.Any(t => t.Kind == AnimationToolKind.Linked)
            ? ["Linked objects", LibraryName, "Artwork", "Paths", "Entity pictures"] : [LibraryName, "Artwork", "Paths", "Entity pictures", "Linked objects"];
        foreach (var section in sections)
        {
            var items = visible.Where(t => t.Group == section).ToList();
            if (items.Count == 0 && (section != "Linked objects" || query != "")) continue;
            groups.Children.Add(Ui.Heading(section, 13).With(new(3, 5, 0, 2)));
            if (items.Count == 0) groups.Children.Add(Ui.Say("Add model elements in Simulation.", 12, Ui.Muted));
            var row = new WrapPanel();
            groups.Children.Add(row);
            foreach (var item in items)
            {
                var icon = new Path { Data = item.Icon, Width = 19, Height = 19, Stretch = Stretch.Uniform,
                    Stroke = Ui.Ink, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
                var name = Ui.Say(item.Label, 13);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var body = new DockPanel();
                DockPanel.SetDock(icon, Dock.Left);
                body.Children.Add(icon.With(new(1,0,5,0)));
                body.Children.Add(name);
                var button = Ui.Button("", () => Arm(item), "ToolButton");
                button.Width = 142;
                button.Content = body;
                button.ToolTip = item.Kind is AnimationToolKind.EntityPicture or AnimationToolKind.BindPath ? item.Hint :
                    $"{item.Label} · {item.Hint}. Click then place, or drag to the canvas.";
                AutomationProperties.SetName(button, $"{section}: {item.Label}");
                button.PreviewKeyDown += (_,e) =>
                {
                    if (e.Key != Key.Enter || e.IsRepeat) return;
                    Arm(item);
                    e.Handled = true;
                };
                Point? down = null;
                button.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(button);
                button.PreviewMouseLeftButtonUp += (_, _) => down = null;
                button.LostMouseCapture += (_, _) => down = null;
                button.PreviewMouseMove += (_, e) =>
                {
                    if (item.Kind is AnimationToolKind.EntityPicture or AnimationToolKind.BindPath || down is not {} start || e.LeftButton != MouseButtonState.Pressed) return;
                    Vector delta = e.GetPosition(button) - start;
                    if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    down = null;
                    button.ReleaseMouseCapture();
                    try { DragDrop.DoDragDrop(button, DragData(item), DragDropEffects.Copy); }
                    finally { dragToken = null; dragging = null; }
                    e.Handled = true;
                };
                buttons.Add(item, button);
                row.Children.Add(button);
            }
        }
        if (visible.Count == 0 && query != "") groups.Children.Add(Ui.Say("No matching tools.", 13));
        Highlight();
    }

    internal void Arm(AnimationTool? tool)
    {
        Active = tool;
        Highlight();
        Armed?.Invoke(tool);
    }

    internal void ReleaseTool()
    {
        Active = null;
        Highlight();
    }

    private void Highlight()
    {
        foreach (var (tool, button) in buttons)
        {
            bool picked = Active?.Kind == tool.Kind && Active.Key == tool.Key;
            button.Background = picked ? Ui.ActionSoft : Brushes.Transparent;
            button.BorderBrush = picked ? Ui.Action : Brushes.Transparent;
        }
    }

    internal IDataObject DragData(AnimationTool tool)
    {
        dragging = tool;
        dragToken = Guid.NewGuid().ToString("N");
        return new DataObject(DragFormat, dragToken);
    }

    internal AnimationTool? DragTool(IDataObject data) =>
        dragToken != null && data.GetDataPresent(DragFormat, false) && Equals(data.GetData(DragFormat, false), dragToken) ? dragging : null;
}
