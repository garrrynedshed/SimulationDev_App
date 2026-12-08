using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LineSimulator.App;
using LineSimulator.Model;

internal static class Program
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, uint message, nint state, nint position);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine(message);
    }

    private static IEnumerable<GlyphRunDrawing> Glyphs(Drawing drawing)
    {
        if (drawing is GlyphRunDrawing run) yield return run;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var glyph in Glyphs(child)) yield return glyph;
    }

    private static IEnumerable<Rect> Rectangles(Drawing drawing)
    {
        if (drawing is GeometryDrawing { Geometry: RectangleGeometry rectangle }) yield return rectangle.Rect;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var rect in Rectangles(child))
                    yield return rect;
    }

    [STAThread]
    private static void Main()
    {
        var app = new LineSimulator.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var workspace = new Workspace(LineSimulator.App.App.WorkerPath);
        string id = workspace.Editor.Add(ElementTypes.Create, 32, 52)!;
        string target = workspace.Editor.Add(ElementTypes.Dispose, 400, 100)!;
        workspace.Editor.Rename(id, "Receive incoming orders from the factory");
        var window = new MainWindow(workspace) { ShowInTaskbar = false, Topmost = true, Left = 0, Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual, AskToSave = () => SaveChoice.DontSave };
        window.Show();
        window.Activate();
        var view = window.Simulation;
        var canvas = view.Canvas;
        var host = (HwndSource)PresentationSource.FromVisual(canvas)!;
        GetCursorPos(out var originalPointer);
        void Pump() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Element Current() => workspace.Doc.Find(id)!;
        Rect Bounds() => ModelCanvas.BoxOf(Current());
        void Mouse(uint message, int state, Point model)
        {
            var screen = canvas.PointToScreen(canvas.ToView(model));
            SetCursorPos((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
            Point point = canvas.TranslatePoint(canvas.ToView(model), (UIElement)host.RootVisual);
            point = host.CompositionTarget.TransformToDevice.Transform(point);
            SendMessage(host.Handle, message, state, ((int)Math.Round(point.Y) << 16) | ((int)Math.Round(point.X) & 65535));
            Pump();
        }
        void Drag(Point from, Point to)
        {
            Mouse(0x200, 0, from);
            Mouse(0x201, 1, from);
            Mouse(0x200, 1, from + (to - from) * .5);
            Mouse(0x200, 1, to);
            Mouse(0x202, 0, to);
        }
        void Toggle()
        {
            var check = (CheckBox)view.Properties.Input("autoFit")!;
            var peer = new CheckBoxAutomationPeer(check);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
            Pump();
        }
        try
        {
            Pump();
            view.Select(id);
            var original = Bounds();
            Check(original.Height > ModelCanvas.NodeHeight, "Long name increases rendered block height.");
            var rendered = Glyphs(VisualTreeHelper.GetDrawing(canvas)).Where(g => g.GlyphRun.Characters != null &&
                new string(g.GlyphRun.Characters.ToArray()).Contains("factory")).ToList();
            Check(rendered.Count == 1 && original.Contains(rendered[0].Bounds), "Final word is rendered inside the fitted shape.");
            var legacy = ModelFile.Write(workspace.Doc);
            Check(!legacy.Contains("\"canvas\"") && ModelFile.Read(legacy).Find(id)!.Layout.AutoFit, "Legacy file uses auto-fit.");
            string signature = workspace.Structure.Signature;
            canvas.ZoomBy(1.25 / canvas.Zoom, new(0, 0));
            Toggle();
            Check(!Current().Layout.AutoFit && Bounds() == original, "WPF checkbox freezes current dimensions.");
            var handle = Bounds().BottomRight - new Vector(6, 6);
            Drag(handle, handle + new Vector(80, 32));
            Check(Math.Abs(Bounds().Width - original.Width - 80) <= 1 && Math.Abs(Bounds().Height - original.Height - 32) <= 1,
                $"Native mouse drag at 125% resized {original.Size} to {Bounds().Size}.");
            var resized = Current().Layout;
            workspace.Editor.Undo();
            Check(Bounds() == original && !Current().Layout.AutoFit, "One undo reverses the complete drag.");
            workspace.Editor.Redo();
            Check(Current().Layout == resized, "Redo restores resized dimensions.");
            var width = (TextBox)view.Properties.Input("width")!;
            width.Text = "240";
            width.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, host, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Check(Bounds().Width == 240, "Properties width changes actual geometry.");
            Toggle();
            Check(Current().Layout.AutoFit && Bounds().Height < original.Height, "Wide block reflows and shrinks on auto-fit.");
            workspace.Editor.Undo();
            var model = ModelFile.Read(ModelFile.Write(workspace.Doc with { Animation = "{}" }));
            Check(model.Find(id)!.Layout == Current().Layout && model.Find(target)!.Layout == BlockLayout.Default,
                "Per-block sizes and fit mode survive native round-trip.");
            Check(model.Animation == "{}", "Canvas layout and animation payload coexist.");
            Check(workspace.Structure.Signature == signature &&
                JsonNode.DeepEquals(JsonNode.Parse(legacy)!["simulation"], JsonNode.Parse(ModelFile.Write(model))!["simulation"]),
                "Layout changes preserve simulation signature and full simulation JSON.");
            var port = ModelCanvas.PortOf(Current(), 0);
            Check(port == new Point(Bounds().Right, Bounds().Top + Bounds().Height / 2), "Port follows resized edge.");
            var sink = ModelCanvas.BoxOf(workspace.Doc.Find(target)!);
            var inlet = new Point(sink.Left, sink.Top + sink.Height / 2);
            Check(ModelCanvas.InletOf(workspace.Doc.Find(target)!) == inlet && ModelCanvas.InletOf(Current()) == null,
                "Dispose has a left inlet and Create has none.");
            Pump();
            var socket = new Rect(inlet - new Vector(5, 5), new Size(10, 10));
            Check(Rectangles(VisualTreeHelper.GetDrawing(canvas)).Count(r => r == socket) == 1,
                "Canvas renders the square socket at the eligible inlet.");
            Drag(port, inlet - new Vector(8, 0));
            Check(Current().To[0] == target, "Native mouse drag connects within the inlet halo outside the block.");
            workspace.Editor.Undo();
            Drag(port, sink.TopLeft + new Vector(20, 20));
            Check(Current().To[0] == target, "Native mouse drag still connects to the block body at zoom.");
            var b = Bounds();
            var point = new Point(b.Right - 25, b.Bottom - 8);
            view.Select(target);
            Mouse(0x201, 1, point);
            Mouse(0x202, 0, point);
            Check(view.Selected == id, "Expanded block area participates in hit testing.");
            var folder = Directory.CreateTempSubdirectory("block-layout-");
            try
            {
                string path = Path.Combine(folder.FullName, "layout.model");
                workspace.Save(path);
                workspace.New();
                workspace.Open(path);
                view.Select(null);
                canvas.Fit();
                Check(Bounds() == b && ModelCanvas.PortOf(Current(), 0) == port && Current().To[0] == target,
                    "Saving and reopening the file restores block bounds, port and destination.");
                var start = port + new Vector(5, 0);
                var end = inlet - new Vector(5, 0);
                var mid = start + (end - start) / 2;
                Mouse(0x201, 1, mid);
                Mouse(0x202, 0, mid);
                Check(view.Selected == id && view.SelectedExit == 0, "Reopened connector is selectable on its drawn path.");
            }
            finally { folder.Delete(true); }
        }
        finally { window.Close(); SetCursorPos(originalPointer.X, originalPointer.Y); }
    }
}
