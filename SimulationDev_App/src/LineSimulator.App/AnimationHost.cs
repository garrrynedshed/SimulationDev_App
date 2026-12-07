using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LineSimulator.Model;

namespace LineSimulator.App;

internal enum AnimationMode { Simulation, Split, Full, Detached }

internal sealed class AnimationHost : Grid
{
    private readonly MainWindow owner;
    private readonly SimulationView simulation;
    private readonly Workspace workspace;
    private AnimationWorkspace? animation;
    private Window? detached;
    private Dock side = Dock.Right;
    private double horizontalShare = .5, verticalShare = .5;
    private AnimationMode mode;

    internal AnimationHost(MainWindow owner, SimulationView simulation, Workspace workspace)
    {
        (this.owner,this.simulation,this.workspace) = (owner,simulation,workspace);
        Children.Add(simulation);
        owner.Closed += (_,_) => Show(AnimationMode.Simulation);
    }

    internal void Watch()
    {
        if (mode == AnimationMode.Simulation) Show(AnimationMode.Split,Dock.Right);
        if (mode == AnimationMode.Detached) detached?.Activate();
        animation!.Watch();
    }

    internal void Show(AnimationMode next, Dock? requestedSide = null)
    {
        if (next == mode && (requestedSide == null || requestedSide == side))
        {
            if (next == AnimationMode.Detached) detached?.Activate();
            return;
        }
        if (mode == AnimationMode.Split && ActualWidth > 0 && ActualHeight > 0)
        {
            if (side is Dock.Left or Dock.Right) horizontalShare = Math.Clamp(animation!.ActualWidth / ActualWidth,.20,.80);
            else verticalShare = Math.Clamp(animation!.ActualHeight / ActualHeight,.20,.80);
        }
        if (requestedSide != null) side = requestedSide.Value;
        if (mode == AnimationMode.Simulation && next != AnimationMode.Simulation)
            workspace.RecordActivity("Opened the Animation workspace.");
        mode = next;
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        Grid.SetRow(simulation,0);
        Grid.SetColumn(simulation,0);
        if (detached is { } old)
        {
            detached = null;
            old.Content = null;
            old.Close();
        }
        if (next != AnimationMode.Full) Children.Add(simulation);
        if (next == AnimationMode.Simulation)
        {
            animation?.Dispose();
            animation = null;
            return;
        }

        animation ??= new AnimationWorkspace(workspace,Show,DropGrip);
        Grid.SetColumn(animation,0);
        Grid.SetRow(animation,0);
        if (next == AnimationMode.Detached)
        {
            var window = new Window { Title = "Animation", Owner = owner, Content = animation, Width = 920, Height = 650,
                MinWidth = 400, MinHeight = 360, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            detached = window;
            window.Closed += (_,_) =>
            {
                if (detached != window) return;
                detached = null;
                window.Content = null;
                Show(AnimationMode.Simulation);
            };
            window.Show();
            return;
        }
        Children.Add(animation);
        if (next == AnimationMode.Full) return;
        bool columns = side is Dock.Left or Dock.Right;
        bool first = side is Dock.Left or Dock.Top;
        double share = columns ? horizontalShare : verticalShare;
        GridLength[] sizes = [new(first ? share : 1-share,GridUnitType.Star),new(8),new(first ? 1-share : share,GridUnitType.Star)];
        foreach (var size in sizes)
        {
            if (columns) ColumnDefinitions.Add(new ColumnDefinition { Width = size });
            else RowDefinitions.Add(new RowDefinition { Height = size });
        }
        var divider = new GridSplitter { Background = Ui.Control, Focusable = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, KeyboardIncrement = 12 };
        System.Windows.Automation.AutomationProperties.SetName(divider,"Resize simulation and animation");
        if (columns)
        {
            ColumnDefinitions[0].MinWidth = ColumnDefinitions[2].MinWidth = 200;
            SetColumn(simulation,first ? 2 : 0);
            SetColumn(animation,first ? 0 : 2);
            SetColumn(divider,1);
        }
        else
        {
            RowDefinitions[0].MinHeight = RowDefinitions[2].MinHeight = 160;
            SetRow(simulation,first ? 2 : 0);
            SetRow(animation,first ? 0 : 2);
            SetRow(divider,1);
        }
        Children.Add(divider);
    }

    private void DropGrip(Thumb grip, DragCompletedEventArgs e)
    {
        if (e.Canceled || Math.Abs(e.HorizontalChange) + Math.Abs(e.VerticalChange) < 40) return;
        Point p = PointFromScreen(grip.PointToScreen(Mouse.GetPosition(grip)));
        if (p.X < -24 || p.X > ActualWidth+24 || p.Y < -24 || p.Y > ActualHeight+24)
            Show(AnimationMode.Detached);
        else
        {
            var edge = new[] {(Dock.Left,p.X/ActualWidth),(Dock.Right,1-p.X/ActualWidth),
                (Dock.Top,p.Y/ActualHeight),(Dock.Bottom,1-p.Y/ActualHeight)}.MinBy(i => i.Item2);
            if (edge.Item2 < .30) Show(AnimationMode.Split,edge.Item1);
        }
    }
}
