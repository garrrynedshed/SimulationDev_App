using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LineSimulator.Model;
using Microsoft.Win32;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DoeImporter.Tests")]

namespace LineSimulator.App;

/// The frame: title, menu and file commands. The content is a view of the workspace; a second view can be put beside it later.
public sealed class MainWindow : Window
{
    public const string ProductName = "Line simulator (working title)";
    private const string Filter = "Line simulator models (*.model)|*.model";
    private readonly Workspace workspace;
    private readonly MenuItem undo, redo, remove, run, settings;
    private readonly MenuItem[] fileItems;

    public SimulationView Simulation { get; }

    public MainWindow(Workspace workspace)
    {
        this.workspace = workspace;
        Simulation = new(workspace);
        var animation = new AnimationHost(this,Simulation,workspace);
        Simulation.AnimationRequested += () => animation.Show(AnimationMode.Split,Dock.Right);
        Simulation.WatchRequested += animation.Watch;
        (Width, Height, MinWidth, MinHeight) = (1440, 860, 1100, 620);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        (FontFamily, FontSize, Foreground, Background) = (Ui.Text, 14, Ui.Ink, Ui.Face);
        UseLayoutRounding = true;

        fileItems = [Item("_New", "Ctrl+N", New), Item("_Open...", "Ctrl+O", Open),
            Item($"Open example: _{StudentExample.FittedTitle}", "", OpenStudentExample),
            Item($"Open replay: {StudentExample.CurrentTitle}", "", OpenReplayExample)];
        MenuItem[] save = [Item("_Save", "Ctrl+S", () => Save()), Item("Save _as...", "", () => SaveAs())];
        undo = Item("_Undo", "Ctrl+Z", workspace.Editor.Undo);
        redo = Item("_Redo", "Ctrl+Y", workspace.Editor.Redo);
        remove = Item("Re_move", "Delete", Simulation.RemoveSelected);
        run = Item("_Run simulation", "F5", Simulation.RunOrStop);
        settings = Item("Run _settings", "", Simulation.ShowSettings);
        var menu = new Menu { Background = Ui.White };
        menu.Items.Add(Menu("_File", [.. fileItems, .. save, Item("E_xit", "Alt+F4", Close)]));
        menu.Items.Add(Menu("_Edit", [undo, redo, remove]));
        menu.Items.Add(Menu("_View", [
            Item("_Simulation", "", () => animation.Show(AnimationMode.Simulation)),
            Item("_Animation workspace", "", () => animation.Show(AnimationMode.Full)),
            Item("Split — animation on _right", "", () => animation.Show(AnimationMode.Split,Dock.Right)),
            Item("_Detach animation", "", () => animation.Show(AnimationMode.Detached))]));
        menu.Items.Add(Menu("_Run", [run, Item("Run & _watch repeat 1", "", animation.Watch), settings]));
        menu.Items.Add(Menu("_Analysis", [Item("Recording analysis…", "", () => new AnalysisWindow(workspace) { Owner = this }.Show()),
            Item("_Scenarios (Process Analyzer)…", "", () => new ScenarioWindow(workspace) { Owner = this }.Show())]));

        var frame = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        frame.Children.Add(menu);
        frame.Children.Add(animation);
        Content = frame;

        PreviewKeyDown += (_, e) => e.Handled = Shortcut(e.Key, Keyboard.Modifiers);
        Closing += (_, e) => { if (MayClose()) workspace.StopRun(); else e.Cancel = true; };
        workspace.Changed += Refresh;
        Simulation.SelectionChanged += Refresh;
        Refresh();
    }

    private static MenuItem Item(string text, string keys, Action action)
    {
        var item = new MenuItem { Header = text, InputGestureText = keys };
        item.Click += (_, _) => action();
        return item;
    }
    private static MenuItem Menu(string text, MenuItem[] items) => new() { Header = text, ItemsSource = items };

    public bool Shortcut(Key key, ModifierKeys modifiers)
    {
        bool running = workspace.State == RunState.Running;
        switch (modifiers, key)
        {
            case (ModifierKeys.Control, Key.Z): workspace.Editor.Undo(); return true;
            case (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z): workspace.Editor.Redo(); return true;
            case (ModifierKeys.Control, Key.S): Save(); return true;
            case (ModifierKeys.Control, Key.N): if (!running) New(); return true;
            case (ModifierKeys.Control, Key.O): if (!running) Open(); return true;
            case (ModifierKeys.None, Key.F5): if (!running) Simulation.RunOrStop(); return true;
            default: return false;
        }
    }

    private void Refresh()
    {
        bool running = workspace.State == RunState.Running;
        Title = $"{(workspace.HasUnsavedWork ? "*" : "")}{workspace.Title} - {ProductName}";
        foreach (var item in fileItems) item.IsEnabled = !running;
        undo.IsEnabled = !running && workspace.Editor.CanUndo;
        redo.IsEnabled = !running && workspace.Editor.CanRedo;
        remove.IsEnabled = !running && Simulation.CanRemove;
        settings.IsEnabled = !running;
        run.Header = running ? "_Stop run" : "_Run simulation";
        run.InputGestureText = running ? "" : "F5";
    }

    // ---------------------------------------------------------------- files
    /// Replaced by tests, which have nobody to answer.
    public Func<SaveChoice>? AskToSave { get; set; }

    private bool MayClose() => workspace.MayClose(AskToSave ?? (() => MessageBox.Show(this, $"Save the changes to \"{workspace.Title}\"?", ProductName,
        MessageBoxButton.YesNoCancel, MessageBoxImage.Warning) switch
    {
        MessageBoxResult.Yes => SaveChoice.Save,
        MessageBoxResult.No => SaveChoice.DontSave,
        _ => SaveChoice.Cancel
    }), Save);

    public void New()
    {
        if (!MayClose()) return;
        workspace.New();
        Simulation.Opened();
    }
    public void OpenSample()
    {
        if (!MayClose()) return;
        workspace.OpenSample();
        Simulation.Opened();
    }
    public void OpenStudentExample() => OpenExample(StudentExample.FittedPath, StudentExample.FittedTitle);

    public void OpenReplayExample() => OpenExample(StudentExample.CurrentPath, StudentExample.CurrentTitle);

    private void OpenExample(string path, string title)
    {
        if (!MayClose()) return;
        try
        {
            workspace.OpenExample(path, title);
            Simulation.Opened();
        }
        catch (Exception e) when (e is ModelFileException or IOException or UnauthorizedAccessException)
        {
            Tell($"The Year 5 ED example could not be opened.\n\n{e.Message}");
        }
    }
    private void Open()
    {
        var dialog = new OpenFileDialog { Filter = "Supported files (*.model, *.doe, *.mod)|*.model;*.doe;*.mod|" + Filter + "|Arena documents (*.doe)|*.doe|SIMAN model with sibling experiment (*.mod)|*.mod" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            OpenFile(dialog.FileName, MayClose, text => DoePreview.Show(this, text));
        }
        catch (Exception e) when (e is ModelFileException or IOException or UnauthorizedAccessException) { Tell($"{Path.GetFileName(dialog.FileName)} could not be opened.\n\n{e.Message}"); }
    }
    // Dialog-independent portion of File > Open. Inspect before asking to replace the active document.
    internal bool OpenFile(string path, Func<bool> mayClose, Action<string> preview)
    {
        if (workspace.State == RunState.Running) return false;
        if (Path.GetExtension(path).ToLowerInvariant() is ".doe" or ".mod")
        {
            var doc = DoeImporter.Read(path, out var description);
            if (doc == null)
            {
                preview(description);
                return false;
            }
            if (!mayClose()) return false;
            workspace.Import(doc, Path.GetFileNameWithoutExtension(path) + " (imported)");
        }
        else
        {
            if (!mayClose()) return false;
            workspace.Open(path);
        }
        Simulation.Opened();
        return true;
    }

    private bool Save() => workspace.FilePath is { } path ? SaveTo(path) : SaveAs();
    private bool SaveAs()
    {
        var dialog = new SaveFileDialog { Filter = Filter, DefaultExt = ".model", FileName = workspace.FilePath ?? "" };
        return dialog.ShowDialog(this) == true && SaveTo(dialog.FileName);
    }
    private bool SaveTo(string path)
    {
        try
        {
            SaveNative(workspace, path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell($"The model could not be saved. It is still open.\n\n{e.Message}");
            return false;
        }
    }
    internal static void SaveNative(Workspace workspace, string path)
    {
        if (!Path.GetExtension(path).Equals(".model", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a native .model file. Arena documents are read-only.");
        workspace.Save(path);
    }

    private void Tell(string text) => MessageBox.Show(this, text, ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
}
