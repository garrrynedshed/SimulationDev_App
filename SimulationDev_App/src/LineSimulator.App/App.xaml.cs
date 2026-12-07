using System.IO;
using System.Windows;
using LineSimulator.Model;

namespace LineSimulator.App;

public partial class App : Application
{
    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "LineSimulator.Worker.exe");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            MessageBox.Show($"Something went wrong in the application. Your model is still open. Save it under a new name before you continue.\n\n{x.Exception.Message}",
                LineSimulator.App.MainWindow.ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        };
        // The workspace belongs to the application, not to a window, so that other windows can show it too.
        var window = new MainWindow(new Workspace(WorkerPath));
        MainWindow = window;
        window.OpenStudentExample();
        window.Show();
    }
}
