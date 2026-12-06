using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void CheckEntityPath(MainWindow window,Workspace ws,string temp,bool demo)
    {
        string sample = Path.Combine(AppContext.BaseDirectory,"Samples","entity-path.model");
        Must(window.OpenFile(sample,() => true,_ => throw new Exception("Expected native sample.")),"File Open entity path sample");
        Click(window,"Run & watch");
        var workspace = Controls<AnimationWorkspace>(window).Single();
        var seek = Named<Slider>(workspace,"Playback time (seconds)");
        Until(() => seek.Value > .05);
        Click(workspace,"Pause");
        double paused = seek.Value;
        Thread.Sleep(100); Pump();
        Must(seek.Value == paused && ws.Finished == null,"Watch did not pause independently of results");

        var canvas = Controls<AnimationCanvas>(workspace).Single();
        Image Sprite(long id) => Controls<Image>(canvas).Single(i => AutomationProperties.GetAutomationId(i) == $"EntitySprite.{id}");
        Point Center(long id)
        {
            var image = Sprite(id);
            return new(Canvas.GetLeft(image) + image.Width/2,Canvas.GetTop(image) + image.Height/2);
        }
        void Seek(double seconds) { seek.Value = seconds; Pump(); }
        void Near(Point a,Point b,string message) => Must((a-b).Length < .001,message + $" ({a} vs {b})");
        var midpoint = new Point(canvas.ActualWidth*.5,canvas.ActualHeight*.5);
        var endpoint = new Point(canvas.ActualWidth*.8,canvas.ActualHeight*.7);
        var screenshots = new List<(BitmapSource Frame,string Label)>();
        void Capture(string caption)
        {
            if (!demo) return;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(canvas.ActualWidth),(int)Math.Ceiling(canvas.ActualHeight),96,96,PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            var bounds = new Rect(0,0,canvas.ActualWidth,canvas.ActualHeight);
            using (var context = visual.RenderOpen())
                context.DrawRectangle(new VisualBrush(canvas) { Stretch = Stretch.Fill },null,bounds);
            bitmap.Render(visual);
            screenshots.Add((bitmap,caption));
        }
        Seek(3); Capture("3 s   ·   Tote 1 enters the aisle");
        Seek(9);
        Near(Center(1),midpoint,"Tote 1 not exactly halfway along the bent route");
        Must(Center(1) != Center(2) && Center(2) != Center(3),"Concurrent totes collapsed into one picture");
        Must(Sprite(1).Source is BitmapSource png && png.PixelWidth == 42 && png.PixelHeight == 26 &&
            Sprite(1).Source == Sprite(2).Source,"Create-specific picture not used");
        Capture("9 s   ·   Tote 1 halfway; totes 2 and 3 follow");
        Seek(14.999999);
        Must((Center(1)-endpoint).Length < .001,"Tote 1 did not reach route end");
        Seek(15);
        var destination = Named<Border>(canvas,"Inspect");
        var station = new Point(Canvas.GetLeft(destination)+destination.Width/2,Canvas.GetTop(destination)+20);
        Near(Center(1),station,"Instantaneous transfer missed the first settled station clock");
        Seek(18); Near(Center(2),endpoint,"Second tote not held at the blocked endpoint");
        Seek(20); Near(Center(2),endpoint,"Blocked tote drifted beyond its endpoint");
        Capture("20 s   ·   Tote 2 held at the end; tote 1 in Inspect");
        Seek(24); Near(Center(2),station,"Second tote did not snap into Inspect at release");
        Must(!Controls<Image>(canvas).Any(i => AutomationProperties.GetAutomationId(i) == "EntitySprite.1"),"Disposed tote remained on the floor");
        Capture("24 s   ·   Tote 1 dispatched; tote 2 now in Inspect");
        Seek(9); Near(Center(1),midpoint,"Rewind did not reconstruct first tote");
        Console.WriteLine("File Open + Run & watch: three distinct source-picture sprites at 9 s; tote 1 exactly halfway; tote 2 held at the endpoint at 18 and 20 s, entered Inspect at 24 s. Pause and rewind verified.");
        if (demo) SaveDemonstration(screenshots);

        // Exercise the controls on an old-format blank scene, then save and reopen it.
        window.New();
        var ed = ws.Editor;
        string source = ed.Add("create",10,10)!, travel = ed.Add("travel",150,10)!;
        string imagePath = Path.Combine(temp,"tote.png");
        string encoded = AnimationLayout.Read(ModelFile.Open(sample).Animation).SourceImages.Single().Value;
        File.WriteAllBytes(imagePath,Convert.FromBase64String(encoded));
        var expander = Controls<Expander>(workspace).Single(c => Equals(c.Header,"Entity pictures and Travel paths"));
        expander.IsExpanded = true; Pump();
        var sources = Named<ComboBox>(workspace,"Entity picture source");
        sources.SelectedIndex = 0;
        workspace.ImportEntityPictureFile(imagePath);
        sources.SelectedIndex = 1;
        workspace.ImportEntityPictureFile(imagePath);
        Click(workspace,"Draw path");
        Named<TextBox>(workspace,"Horizontal position percent").Text = "10";
        Click(workspace,"Add point");
        Named<TextBox>(workspace,"Horizontal position percent").Text = "90";
        Click(workspace,"Add point"); Click(workspace,"Finish path");
        Named<ComboBox>(workspace,"Timed Travel block").SelectedIndex = 1;
        Click(workspace,"Bind path");
        string file = Path.Combine(temp,"authored.model");
        ws.Save(file); File.Delete(imagePath);
        window.OpenFile(file,() => true,_ => throw new Exception("Authored file sent to preview"));
        var authored = AnimationLayout.Read(ws.Doc.Animation);
        Must(authored.Paths.Single().TravelId == travel && authored.DefaultEntityImage == encoded &&
            authored.SourceImages[source] == encoded,"Authored assignments did not survive reopening");
        Named<ComboBox>(workspace,"Entity picture source").SelectedIndex = 1;
        Click(workspace,"Reset picture");
        Must(!AnimationLayout.Read(ws.Doc.Animation).SourceImages.ContainsKey(source) &&
            AnimationLayout.Read(ws.Doc.Animation).DefaultEntityImage == encoded,"Reset did not restore default inheritance");
        ed.Remove(travel);
        Must(AnimationLayout.Read(ws.Doc.Animation).Paths.Single().TravelId == null,"Deleted Travel remained bound");
        ed.Undo(); Must(AnimationLayout.Read(ws.Doc.Animation).Paths.Single().TravelId == travel,"Undo lost binding");
        Console.WriteLine("New scene: default and source pictures plus Travel binding survived Save/Open after deleting the source PNG; reset, deletion and undo verified.");
    }

    private static void SaveDemonstration(IReadOnlyList<(BitmapSource Frame,string Label)> frames)
    {
        const double width = 420;
        double height = width*frames[0].Frame.PixelHeight/frames[0].Frame.PixelWidth + 40;
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Background = Brushes.White };
        foreach (var (frame,label) in frames)
        {
            var tile = new DockPanel { Margin = new Thickness(5) };
            var caption = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(3,4,3,6), FontSize = 13 };
            DockPanel.SetDock(caption,Dock.Top);
            tile.Children.Add(caption);
            tile.Children.Add(new Image { Source = frame, Stretch = Stretch.Uniform });
            grid.Children.Add(tile);
        }
        var size = new Size(2*width,2*height);
        grid.Measure(size); grid.Arrange(new Rect(size)); grid.UpdateLayout();
        var result = new RenderTargetBitmap((int)size.Width,(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
        result.Render(grid);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(result));
        const string path = "build-evidence/entity-path/playback.png";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var output = File.Create(path); encoder.Save(output);
        Console.WriteLine(path);
    }
}
