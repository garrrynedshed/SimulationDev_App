using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

internal sealed class PublishedWindow : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    private readonly Process process;
    private readonly AutomationElement window;

    internal PublishedWindow(string directory)
    {
        process = Process.Start(new ProcessStartInfo(Path.Combine(directory,"LineSimulator.exe")) { UseShellExecute = false })!;
        try
        {
            window = Wait("main window", () =>
            {
                process.Refresh();
                return process.MainWindowHandle == 0 ? null : AutomationElement.FromHandle(process.MainWindowHandle);
            });
        }
        catch { Dispose(); throw; }
    }

    // Scope all interactions to the test process, including native modal file pickers.
    private AutomationElement Wait(string description, Func<AutomationElement?> find)
    {
        Console.WriteLine($"Published app {process.Id}: waiting for {description}.");
        var timer = Stopwatch.StartNew();
        while (!process.HasExited && timer.Elapsed < TimeSpan.FromSeconds(25))
        {
            try { if (find() is { } found) return found; }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(100);
        }
        var dialogs = window?.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Window))
            .Cast<AutomationElement>().Select(d => d.Current.Name.Split('\n')[0]);
        throw new TimeoutException($"Published app {process.Id} did not show {description}. Title: {process.MainWindowTitle}. Dialogs: {string.Join(", ", dialogs ?? [])}.");
    }

    private static AutomationElement? Find(AutomationElement parent, ControlType type, string name) =>
        parent.FindFirst(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,type),
            new PropertyCondition(AutomationElement.NameProperty,name)));

    private void Menu(string group, string command)
    {
        var menu = Wait(group, () => Find(window,ControlType.MenuItem,group));
        ((ExpandCollapsePattern)menu.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        var item = Wait(command, () => Find(window,ControlType.MenuItem,command));
        // Opening a modal dialog blocks the WPF dispatcher until this test answers it.
        var invoke = (InvokePattern)item.GetCurrentPattern(InvokePattern.Pattern);
        Task.Run(invoke.Invoke);
    }

    private void FileDialog(string path,string button)
    {
        var dialog = Wait(button + " dialog",() => window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ClassNameProperty,"#32770")));
        var edit = Wait("file name control",() => dialog.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit)).Cast<AutomationElement>()
            .FirstOrDefault(e => e.Current.Name.StartsWith("File name",StringComparison.OrdinalIgnoreCase) ||
                e.Current.AutomationId == "1148" || e.Current.AutomationId == "FileNameControlHost"));
        var accept = Wait(button,() => Find(dialog,ControlType.Button,button) ??
            dialog.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"1")));
        var fileName = (ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern);
        fileName.SetValue(path);
        if (fileName.Current.Value != path) throw new IOException("The file picker did not retain the selected path.");
        // Submit IDOK to this native dialog. Split-button UIA implementations also expose a dropdown action.
        if (!PostMessage(dialog.Current.NativeWindowHandle,0x0111,1,accept.Current.NativeWindowHandle))
            throw new IOException("Could not confirm the file picker.");
    }

    internal void OpenAndRun(string source, double expectedThroughput)
    {
        Menu("File","Open...");
        FileDialog(source,"Open");
        Wait("imported model title",() => window.Current.Name.Contains("(imported)",StringComparison.OrdinalIgnoreCase) ? window : null);
        var button = Wait("Run simulation",() => Find(window,ControlType.Button,"Run simulation"));
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Wait("Results match the model",() => Find(window,ControlType.Text,"Results match the model"));
        Wait("expected displayed throughput",() => Find(window,ControlType.Text,$"{expectedThroughput:F1} good parts/h"));
    }

    public void Dispose()
    {
        if (!process.HasExited)
        {
            process.CloseMainWindow();
            if (!process.WaitForExit(1500)) process.Kill(true);
            process.WaitForExit();
        }
        process.Dispose();
    }
}
