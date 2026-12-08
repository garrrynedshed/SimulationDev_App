using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

internal static class Program
{
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root,i);
            if (child is T t) yield return t;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }
    private static T Named<T>(DependencyObject root, string name) where T : DependencyObject =>
        Find<T>(root).Single(c => AutomationProperties.GetName(c) == name);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidDataException(message);
    }
    private static void Click(Button button)
    {
        Check(button.IsEnabled, "Control disabled: " + AutomationProperties.GetName(button));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
    private static void KeyPress(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        Check(args.Handled, "Key ignored: " + key);
    }

    // WPF only constructs drag event args inside its OLE loop. Dispatch the same routed event
    // at a known client position without taking the desktop mouse away from its user.
    private static DragDropEffects Drop(AnimationCanvas canvas, IDataObject data, Point pixel)
    {
        var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy, canvas, pixel], null)!;
        args.RoutedEvent = DragDrop.DropEvent;
        canvas.RaiseEvent(args);
        return args.Effects;
    }

    [STAThread]
    private static void Main()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var ws = new Workspace(App.WorkerPath);
        var main = new MainWindow(ws) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000,
            Top = 0, Width = 1100, ShowInTaskbar = false, AskToSave = () => SaveChoice.DontSave };
        var temp = Directory.CreateTempSubdirectory("animation-toolbox-");
        try
        {
            main.Show(); Pump();
            main.New();
            Click(Find<Button>(main).Single(b => Equals(b.Content,"Animation")));
            var view = Find<AnimationWorkspace>(main).Single();
            var box = Find<AnimationToolbox>(view).Single();
            var canvas = Find<AnimationCanvas>(view).Single();
            var filter = Named<TextBox>(box, "Filter animation tools");
            var layout = () => AnimationLayout.Read(ws.Doc.Animation);
            Button Tile(string name) => Named<Button>(box,name);
            var views = Named<ComboBox>(view,"Animation workspace view");
            views.SelectedItem = "Split right";
            Pump();
            Check(canvas.ActualWidth > 100 && canvas.ActualHeight >= 100, "No usable split floor");
            // Split ratio can already be wide. Narrow the hosting animation region independently.
            view.MaxWidth = 510; Pump();
            Check(DockPanel.GetDock(box) == Dock.Bottom, "Narrow split should put toolbox below floor");
            Click(Tile("Artwork: Station"));
            var previousBlank = box.DragData(box.Active!);
            main.New(); Pump();
            Check(box.Active == null && Drop(canvas, previousBlank, new(10,10)) == DragDropEffects.None, "File New reused a pending blank-model tool");
            filter.Text = "fork"; Pump();
            Click(Tile("Artwork: Forklift"));
            KeyPress(canvas,Key.Right); KeyPress(canvas,Key.Enter);
            Check(layout().Items.Single().Symbol == "Forklift" && layout().Items.Single().ElementId == null, "Keyboard independent artwork placement");
            Check(box.Active == null, "One-shot placement still armed");
            Click(Tile("Artwork: Forklift"));
            filter.Text = "unmatched";
            Check(box.Active == null && Find<TextBlock>(box).Any(b => b.Text == "No matching tools."), "Hidden tool remained active");
            Click(Tile("Clear animation tool filter"));
            KeyPress(Tile("Artwork: Operator"),Key.Enter);
            KeyPress(canvas, Key.Escape);
            Check(box.Active == null && layout().Items.Length == 1, "Escape changed layout");
            Click(Tile("Artwork: Part"));
            var mouse = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
            canvas.RaiseEvent(mouse);
            Check(mouse.Handled && layout().Items.Count(i => i.Symbol == "Part") == 1, "Canvas click did not place artwork");

            Click(Tile("Paths: Draw path"));
            var pathDrag = box.DragData(box.Active!);
            Point vertex = new(canvas.ActualWidth * .2,canvas.ActualHeight * .3);
            Check(Drop(canvas, pathDrag, vertex) == DragDropEffects.Copy, "Path drop");
            KeyPress(canvas,Key.Right); KeyPress(canvas,Key.Enter);
            Click(Find<Button>(view).Single(b => Equals(b.Content, "Finish path")));
            var path = layout().Paths.Single();
            Check(path.Points.Length == 2 && Math.Abs(path.Points[0].X-20)<.01 &&
                Math.Abs(path.Points[0].Y-30)<.01 && path.Points[1].X>path.Points[0].X, "Path vertex transform or keyboard continuation");
            Click(Tile("Paths: Bind to Route…"));
            Check(Find<Expander>(view).Any(e => e.IsExpanded && e.Header?.ToString()?.Contains("Route") == true), "Path binding not revealed");
            Console.WriteLine("Blank model, narrow split: filtered icon tiles, click and keyboard artwork placement, Escape and two-vertex path passed.");

            string legacySample = Path.Combine(temp.FullName,"legacy-five-station.model");
            ModelFile.Save(ModelFile.OpenSample() with { Animation = null }, legacySample);
            ws.Open(legacySample); Pump();
            Check(layout().Items.Length == 0 && box.Active == null && Drop(canvas,pathDrag,vertex)==DragDropEffects.None, "Stale tool crossed models");
            var station = ws.Doc.Elements.First(e=>e.Type=="station");
            var create = ws.Doc.Elements.First(e=>e.Type=="create");
            Check(Tile("Entity pictures: " + create.DisplayName + "…").IsEnabled && Tile("Entity pictures: Default picture…").IsEnabled, "Source-specific and default moving picture options missing");
            Click(Tile("Linked objects: " + station.DisplayName));
            var payload = box.DragData(box.Active!);
            Point drop = new(canvas.ActualWidth*.33,canvas.ActualHeight*.4);
            var expected = canvas.ToolboxPosition(drop,false);
            Check(Drop(canvas,payload,drop)==DragDropEffects.Copy && layout().Items.Single().ElementId==station.Id &&
                layout().Items.Single().Position==expected, "Linked tile drop did not use canvas placement geometry");
            Click(Tile("Linked objects: " + station.DisplayName));
            KeyPress(canvas,Key.Left); KeyPress(canvas,Key.Enter);
            Check(layout().Items.Length==1 && layout().Items[0].Position!=expected, "Linked tool duplicated its model object");
            ws.Editor.Undo();
            Check(layout().Items[0].Position==expected, "Linked move was not one undo");
            Click(Tile("Select and move animation objects"));
            Check(box.Active == null && Named<ComboBox>(view,"Animation objects and unplaced elements").SelectedIndex < 0, "Select did not clear");
            view.MaxWidth = double.PositiveInfinity;
            views.SelectedItem = "Detach"; Pump();
            var detached = app.Windows.Cast<Window>().Single(w => w.Title=="Animation");
            Check(Find<AnimationToolbox>(detached).Single()==box && DockPanel.GetDock(box)==Dock.Left, "Detached toolbox");
            Click(Tile("Artwork: Conveyor"));
            var detachedDrop = box.DragData(box.Active!);
            Check(Drop(canvas,detachedDrop,new(20,20))==DragDropEffects.Copy && layout().Items.Any(i=>i.Symbol=="Conveyor" && i.ElementId==null), "Detached drag placement");
            Check(Drop(canvas,new DataObject(DataFormats.Text,"station"),new(30,30))==DragDropEffects.None,"Foreign drag accepted");
            string saved = Path.Combine(temp.FullName,"scene.model");
            ws.Save(saved);
            Check(AnimationLayout.Read(ModelFile.Open(saved).Animation).Items.Length==2, "Round trip");
            detached.Close(); Pump();
            Console.WriteLine("Sample and detached window: linked move and undo, named source pictures, drop coordinates, foreign/stale drags, save/reopen passed.");
        }
        finally { main.Close(); temp.Delete(true); }
    }
}
