using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LineSimulator.App;

internal sealed partial class AnimationWorkspace
{
    private readonly AnimationToolbox toolbox = new();
    private Point toolCursor = new(.5, .5);
    private PlacementCursor? cursorVisual;
    private LineSimulator.Model.ModelDoc? toolboxDoc;

    private sealed class PlacementCursor(AnimationCanvas floor) : Adorner(floor)
    {
        internal Point CursorPoint { get; set; }
        protected override void OnRender(DrawingContext dc)
        {
            var p = CursorPoint;
            foreach (var pen in new[] { new Pen(Brushes.White, 4), new Pen(Ui.Action, 2) })
            {
                dc.DrawEllipse(null, pen, p, 6, 6);
                dc.DrawLine(pen, new(p.X-11,p.Y), new(p.X+11,p.Y));
                dc.DrawLine(pen, new(p.X,p.Y-11), new(p.X,p.Y+11));
            }
        }
    }

    private void InstallToolbox(DockPanel frame)
    {
        frame.Children.Add(toolbox);
        var divider = new System.Windows.Controls.Primitives.Thumb { Background = Ui.Line, ToolTip = "Resize animation toolbox" };
        frame.Children.Add(divider);
        double preferredWidth = 176;
        double? preferredHeight = null;
        divider.DragDelta += (_, change) =>
        {
            if (ActualWidth < 560)
                preferredHeight = Math.Clamp(toolbox.ActualHeight - change.VerticalChange, 80, Math.Max(80, ActualHeight / 2));
            else
                preferredWidth = Math.Clamp(toolbox.ActualWidth + change.HorizontalChange, 95, ActualWidth / 2);
            ArrangePalette();
        };
        void ArrangePalette()
        {
            bool narrow = ActualWidth < 560;
            DockPanel.SetDock(toolbox, narrow ? Dock.Bottom : Dock.Left);
            DockPanel.SetDock(divider, narrow ? Dock.Bottom : Dock.Left);
            divider.Width = narrow ? double.NaN : 5;
            divider.Height = narrow ? 5 : double.NaN;
            divider.Cursor = narrow ? Cursors.SizeNS : Cursors.SizeWE;
            toolbox.Width = narrow ? double.NaN : Math.Min(preferredWidth, ActualWidth / 2);
            toolbox.Height = narrow ? Math.Min(preferredHeight ?? Math.Clamp(ActualHeight * .25, 115, 180), Math.Max(80, ActualHeight / 2)) : double.NaN;
        }
        ArrangePalette();
        SizeChanged += (_,_) => ArrangePalette();
        toolbox.Armed += tool =>
        {
            CancelFloorTool();
            if (drawing) CancelPath();
            if (tool == null)
            {
                selected = null;
                rebuild = true;
                objects.SelectedIndex = -1;
                rebuild = false;
                ShowToolCursor(false);
                status.Text = "";
                Render();
                return;
            }
            if (tool.Kind is AnimationToolKind.EntityPicture or AnimationToolKind.BindPath)
            {
                toolbox.ReleaseTool();
                ShowToolCursor(false);
                if (tool.Kind == AnimationToolKind.EntityPicture)
                {
                    PickChoice(pictureSource, tool.Key);
                    ChooseEntityPicture();
                }
                else
                {
                    motionTools.IsExpanded = true;
                    travelChoice.Focus();
                    status.Text = scene.Paths.Length == 0 ? "Draw and finish a path first." : "Choose a drawn path and a Route block, then Bind path.";
                }
                return;
            }
            status.Text = $"{tool.Label}: click the floor, or use arrows and Enter. Esc cancels.";
            canvas.Focus();
            ShowToolCursor(true);
        };
        canvas.PreviewMouseLeftButtonDown += (_,e) =>
        {
            if (PlaceArmed(e.GetPosition(canvas))) e.Handled = true;
        };
        canvas.PreviewMouseMove += (_,e) =>
        {
            if (toolbox.Active == null) return;
            SetToolCursor(e.GetPosition(canvas));
            ShowToolCursor(true);
        };
        canvas.PreviewKeyDown += (_,e) =>
        {
            if (!editing.IsEnabled || toolbox.Active == null && !drawing) return;
            if (e.Key == Key.Escape)
            {
                toolbox.Arm(null);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                if (drawing && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) FinishPath();
                else if (!PlaceArmed(PixelCursor) && drawing)
                {
                    var vertex = canvas.ToolboxPosition(PixelCursor, true);
                    SetPosition(vertex);
                    AddPoint(vertex);
                }
            }
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .10 : .01;
                toolCursor = new(Math.Clamp(toolCursor.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0), 0, 1),
                    Math.Clamp(toolCursor.Y + (e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0), 0, 1));
                SetPosition(canvas.ToolboxPosition(PixelCursor, drawing || toolbox.Active?.Kind == AnimationToolKind.Path));
                ShowToolCursor(true);
            }
            else return;
            e.Handled = true;
        };
        canvas.LostKeyboardFocus += (_,_) => ShowToolCursor(false);
        canvas.Unloaded += (_,_) => ShowToolCursor(false);
        canvas.SizeChanged += (_,_) => { if (cursorVisual != null) ShowToolCursor(true); };
        canvas.AllowDrop = true;
        canvas.DragOver += (_,e) =>
        {
            e.Effects = editing.IsEnabled && toolbox.DragTool(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        canvas.Drop += (_,e) =>
        {
            e.Effects = DropTool(e.Data, e.GetPosition(canvas)) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
    }

    private Point PixelCursor => new(toolCursor.X * canvas.ActualWidth, toolCursor.Y * canvas.ActualHeight);
    private void SetToolCursor(Point pixel)
    {
        toolCursor = new(Math.Clamp(pixel.X / Math.Max(1, canvas.ActualWidth), 0, 1),
            Math.Clamp(pixel.Y / Math.Max(1, canvas.ActualHeight), 0, 1));
    }

    private void ShowToolCursor(bool show)
    {
        if (!show)
        {
            if (cursorVisual != null) (VisualTreeHelper.GetParent(cursorVisual) as AdornerLayer)?.Remove(cursorVisual);
            cursorVisual = null;
            return;
        }
        if (cursorVisual == null)
        {
            if (AdornerLayer.GetAdornerLayer(canvas) is not {} layer) return;
            cursorVisual = new PlacementCursor(canvas) { IsHitTestVisible = false };
            layer.Add(cursorVisual);
        }
        cursorVisual.CursorPoint = floorTool != null && floorPointer != null ? canvas.FloorPoint(floorPointer) : PixelCursor;
        cursorVisual.InvalidateVisual();
    }

    private void RefreshToolbox(bool refresh, bool modelChanged)
    {
        toolbox.IsEnabled = editing.IsEnabled;
        bool docChanged = !ReferenceEquals(toolboxDoc, workspace.Doc);
        toolboxDoc = workspace.Doc;
        if (docChanged || !toolbox.IsEnabled)
        {
            if (drawing)
            {
                drawing = false;
                points.Clear();
                Render();
            }
            toolbox.ReleaseTool();
            if (modelChanged || !refresh) toolCursor = new(.5,.5);
        }
        if (toolbox.Active == null && !drawing) ShowToolCursor(false);
        if (refresh || docChanged) toolbox.Populate(workspace.Doc, scene);
    }

    // Click, keyboard and drop share placement and both canvas coordinate transforms.
    internal bool PlaceArmed(Point pixel) => toolbox.Active is {} tool && PlaceTool(tool, pixel);
    internal bool DropTool(IDataObject data, Point pixel) => toolbox.DragTool(data) is {} tool && PlaceTool(tool, pixel);
    private bool PlaceTool(AnimationTool tool, Point pixel)
    {
        if (!editing.IsEnabled || workspace.Editor.Locked || readonlyLayout || disposed) return false;
        CancelFloorTool();
        if (tool.Kind == AnimationToolKind.Linked && workspace.Doc.Find(tool.Key) == null) return false;
        if (drawing) CancelPath();
        toolbox.ReleaseTool();
        ShowToolCursor(false);
        SetToolCursor(pixel);
        var position = canvas.ToolboxPosition(pixel, tool.Kind == AnimationToolKind.Path ||
            tool.Kind == AnimationToolKind.Linked && scene.Items.Any(i => i.Id == tool.Key && i.AnchorOnly));
        if (tool.Kind == AnimationToolKind.Linked) Select(tool.Key);
        SetPosition(position);
        status.Text = "";
        canvas.Focus();
        switch (tool.Kind)
        {
            case AnimationToolKind.Linked: Place(); break;
            case AnimationToolKind.Artwork: symbols.SelectedItem = tool.Key; AddArtwork(); break;
            case AnimationToolKind.Image: ImportImage(false); break;
            case AnimationToolKind.LibraryImage: ImportImageFile(tool.Key, false); return true;
            case AnimationToolKind.Path:
                drawing = true;
                points.Clear();
                AddPoint(position);
                status.Text = "Place another vertex or use arrows and Enter. Finish with Ctrl+Enter, then choose Bind to Route.";
                return true;
            default: return false;
        }
        if (tool.Kind != AnimationToolKind.Image) status.Text = $"Placed {tool.Label}.";
        return true;
    }
}
