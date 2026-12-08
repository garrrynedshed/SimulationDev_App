using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LineSimulator.Model;

namespace LineSimulator.App;

internal static class DistributionCatalog
{
    internal static string Describe(SavedDistribution fit)
    {
        string labels = fit.Family switch
        {
            "FIXED" => "value", "EXPONENTIAL" => "mean", "UNIFORM" => "min, max", _ => "min, mode, max"
        };
        string values = string.Join(", ", fit.Seconds.Select(value => value.ToString("G", CultureInfo.CurrentCulture)));
        string family = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(fit.Family.ToLowerInvariant());
        return $"{family} ({labels}) · {values} s\n{fit.Source.Summary}";
    }

    internal static void Open(FrameworkElement owner, Workspace workspace)
    {
        var window = Dialog(owner, "Saved distributions");
        window.SizeToContent = SizeToContent.Manual;
        window.Height = 380;
        window.MinHeight = 290;
        window.ResizeMode = ResizeMode.CanResizeWithGrip;
        var close = Ui.Button("Close", window.Close).With(new(16, 0, 16, 10));
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        var content = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        content.Children.Add(close);
        content.Children.Add(Build(workspace));
        window.Content = content;
        window.ShowDialog();
    }

    internal static FrameworkElement Build(Workspace workspace)
    {
        var list = new ListBox { DisplayMemberPath = nameof(SavedDistribution.Name), MinHeight = 92, MaxHeight = 125 };
        AutomationProperties.SetName(list, "Saved distributions");
        var summary = Ui.Say("", 13, Ui.Muted);
        var status = Ui.Say("", 13, Ui.Error);
        var rename = Ui.Button("Rename…", () =>
        {
            if (list.SelectedItem is not SavedDistribution fit) return;
            long loadRevision = workspace.Editor.LoadRevision;
            EditName(list, "Rename distribution", "Rename", fit.Name, Describe(fit), name =>
                workspace.Editor.LoadRevision != loadRevision ? "The model changed. Choose a distribution from the current model." :
                    workspace.Editor.RenameDistribution(fit.Id, name));
        });
        var delete = Ui.Button("Delete", () =>
        {
            if (list.SelectedItem is not SavedDistribution fit) return;
            status.Text = workspace.Editor.DeleteDistribution(fit.Id) ?? "";
        });
        var content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = Ui.Stack(list, summary.With(new(0, 8, 0, 4)), status,
                Ui.Row(rename, delete.With(new(6, 0, 0, 0))).With(new(0, 8, 0, 0))).With(new(16))
        };
        list.SelectionChanged += (_, _) => ShowSelection();
        content.Loaded += (_, _) => { workspace.Changed += Refresh; Refresh(); };
        content.Unloaded += (_, _) => workspace.Changed -= Refresh;
        return content;

        void Refresh()
        {
            var selected = (list.SelectedItem as SavedDistribution)?.Id;
            var catalog = workspace.Doc.Distributions;
            list.ItemsSource = catalog;
            list.SelectedItem = catalog.FirstOrDefault(item => item.Id == selected) ?? catalog.FirstOrDefault();
            ShowSelection();
        }

        void ShowSelection()
        {
            var selection = list.SelectedItem as SavedDistribution;
            rename.IsEnabled = delete.IsEnabled = selection != null && !workspace.Editor.Locked;
            summary.Text = selection == null ? "Save a fit from the Distribution fit graph to add it here." : Describe(selection);
            status.Text = "";
        }
    }

    internal static void EditName(FrameworkElement owner, string title, string action, string initial, string details, Func<string, string?> commit)
    {
        var window = Dialog(owner, title);
        var name = new TextBox { Text = initial, Margin = new(0, 2, 0, 8) };
        AutomationProperties.SetName(name, "Distribution name");
        var status = Ui.Say("", 13, Ui.Error);
        var save = Ui.Button(action, () =>
        {
            string? error = commit(name.Text);
            if (error == null) window.DialogResult = true;
            else status.Text = error;
        });
        save.IsDefault = true;
        var cancel = Ui.Button("Cancel", window.Close);
        cancel.IsCancel = true;
        window.Content = Ui.Stack(Ui.Say(details, 13, Ui.Muted).With(new(0, 0, 0, 10)), Ui.Say("Name"), name, status,
            Ui.Row(save, cancel.With(new(6, 0, 0, 0))).With(new(0, 8, 0, 0))).With(new(16));
        window.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        window.ShowDialog();
    }

    private static Window Dialog(FrameworkElement owner, string title) => new()
    {
        Title = title, Owner = Window.GetWindow(owner), WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Width = 460, SizeToContent = SizeToContent.Height, MinHeight = 130,
        ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontFamily = Ui.Text, Background = Ui.Panel
    };
}
