using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LineSimulator.App;
using LineSimulator.Model;

internal static class CollectionWindow
{
    public static void Check(string sample, string? picture)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                var workspace = new Workspace(App.WorkerPath);
                workspace.Open(sample);
                var window = new MainWindow(workspace) { Left = -20000, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                window.UpdateLayout();
                var tool = Children(window).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Data collection");
                tool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var view = window.Simulation;
                var block = workspace.Doc.Find(view.Selected);
                if (block?.Type != "collection") throw new Exception("Toolbox failed to add a collection block");
                ((TextBox)view.Properties.Input("csvFile")!).Text = "edited.csv";
                ((TextBox)view.Properties.Input("columns search")!).Text = "Serial";
                ((Button)view.Properties.Input("columns add")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((TextBox)view.Properties.Input("columns heading")!).Text = "Serial number";
                ((ComboBox)view.Properties.Input("csvRepeats")!).SelectedIndex = 1;
                ((ComboBox)view.Properties.Input("csvStyle")!).SelectedIndex = 1;
                block = workspace.Doc.Find(block.Id)!;
                if (block.Choice("csvFile") != "edited.csv" || block.Choice("columns") != "Serial | Serial number" ||
                    block.Choice("csvRepeats") != "all" || block.Choice("csvStyle") != "standard")
                    throw new Exception("Collection properties did not update the model");
                EntriesCheck.Window(window, workspace, Path.GetDirectoryName(sample)!, picture);
                workspace.New();
                window.Close();
                Console.WriteLine("Windows toolbox and properties: added a block and edited file, columns, repeats and style.");
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Data collection window check failed", failure);
    }

    private static IEnumerable<DependencyObject> Children(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent,i);
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }
}
