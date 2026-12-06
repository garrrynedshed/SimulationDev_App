using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.App;
using LineSimulator.Engine;
using LineSimulator.Model;

internal static class Program
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static string Png(byte blue, byte red)
    {
        var pixels = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { blue, 0, red, 255 }, 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return Convert.ToBase64String(stream.ToArray());
    }

    private static Color ColorOf(Image sprite)
    {
        var image = new FormatConvertedBitmap((BitmapSource)sprite.Source, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        image.CopyPixels(pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    [STAThread]
    private static void Main()
    {
        var curve = new AnimationMotionPath([new(0,0), new(3,4), new(3,4), new(3,12), new(-9,12)]);
        Require(curve.At(10,35,15) == new Point(3,4) && curve.At(10,35,19) == new Point(3,8) &&
            curve.At(10,35,23) == new Point(3,12) && curve.At(10,35,29) == new Point(-3,12), "Polyline interpolation");
        Require(curve.At(10,35,0) == new Point(0,0) && curve.At(10,35,70) == new Point(-9,12) &&
            curve.At(10,10,10) == new Point(-9,12) && new AnimationMotionPath([new(4,2),new(4,2)]).At(0,3,2) == new Point(4,2),
            "Clamped and degenerate paths");
        Console.WriteLine("Arc length: diagonal, repeated vertices, unequal segments, endpoint and zero-duration checks passed.");

        var app = new LineSimulator.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var editor = new Editor();
        string Source(string name, double interval, string first)
        {
            string id = editor.Add(ElementTypes.Create, 0, 0)!;
            editor.Rename(id, name);
            editor.SetValue(id,"arrivals",Value.Choice("distribution"));
            editor.SetValue(id,"interval",new(interval, "", "s"));
            editor.SetValue(id,"firstArrival",Value.Choice(first));
            return id;
        }
        string east = Source("East",30,"zero"), west = Source("West",3,"interval");
        string route = editor.Add(ElementTypes.Travel,100,0)!;
        editor.SetValue(route,"travelTime",new(4,"","s"));
        string station = editor.Add(ElementTypes.Station,200,0)!;
        editor.SetValue(station,"cycle",new(4,"","s"));
        string sink = editor.Add(ElementTypes.Dispose,300,0)!;
        editor.Connect(east,0,route);
        editor.Connect(west,0,route);
        editor.Connect(route,0,station);
        editor.Connect(station,0,sink);
        editor.SetValue(Editor.SettingsId,"warmup",new(0));
        editor.SetValue(Editor.SettingsId,"hours",new(.003));
        var layout = new AnimationLayout
        {
            Items = [new("press","Press","Station",new(75,0),station)],
            Paths = [new("aisle","Aisle",[new(10,10),new(10,50),new(70,50)],route)],
            DefaultEntityImage = Png(255,0), SourceImages = new() { [east] = Png(0,255) }
        };
        var doc = ModelFile.Read(ModelFile.Write(editor.Doc with { Animation = layout.Write(null) }));
        var structure = new Structure(doc);
        var trace = AnimationPreview.Capture(doc);
        long Id(string source) => trace.Frames.SelectMany(f => f.Movements)
            .First(m => m.CreateKey == structure.KeyOf(source) && m.Kind == AnimationMovementKind.Created).EntityId;
        long a = Id(east), b = Id(west);
        var canvas = new AnimationCanvas { Width = 400, Height = 200 };
        var window = new Window { Content = canvas, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            canvas.SetScene(AnimationLayout.Read(doc.Animation),doc,null,[]);
            canvas.SetPlayback(trace,structure);
            void Seek(long us) => canvas.ShowFrame(trace.Frames.Last(f => f.Microseconds <= us),structure,us);
            Image? Sprite(long id) => canvas.Children.OfType<Image>()
                .SingleOrDefault(i => AutomationProperties.GetAutomationId(i) == "EntitySprite." + id);
            Point PointOf(long id)
            {
                var image = Sprite(id) ?? throw new InvalidOperationException("Missing entity " + id);
                return new(Canvas.GetLeft(image) + image.Width/2, Canvas.GetTop(image) + image.Height/2);
            }
            Seek(1_000_000);
            Require(PointOf(a) == new Point(40,100),"First path vertex at one second");
            Seek(2_000_000);
            Require(PointOf(a) == new Point(120,100),"Halfway by pixel distance on rectangular canvas");
            Seek(3_500_000);
            Require(PointOf(a) == new Point(240,100) && PointOf(b) == new Point(40,60), "Concurrent, independently timed entities");
            Require(ColorOf(Sprite(a)!) == Colors.Red && ColorOf(Sprite(b)!) == Colors.Blue,"Per-source and default images");
            Console.WriteLine("3.5 s: East red at (240,100), West blue at (40,60) on a 400 x 200 floor.");
            Seek(4_000_000);
            var press = PointOf(a);
            Require(press == new Point(272,20),"Arrival snaps to station");
            Seek(7_750_000);
            Require(PointOf(a) == press && PointOf(b) == new Point(280,100),"Working and blocked entities hold");
            Seek(8_000_000);
            Require(Sprite(a) == null && PointOf(b) == press && ColorOf(Sprite(b)!) == Colors.Blue,"Dispose and instantaneous release");
            Seek(2_000_000);
            Require(PointOf(a) == new Point(120,100) && Sprite(b) == null,"Reverse seek restores earlier entities");
            Seek(7_750_000);
            Require(PointOf(a) == press && PointOf(b) == new Point(280,100),"Forward seek reproduces positions");
            canvas.Width = 600;
            window.UpdateLayout();
            Require(PointOf(b) == new Point(420,100),"Resize preserves endpoint and paused clock");
            canvas.Width = 400;
            window.UpdateLayout();
            editor.SetValue(west,"firstArrival",Value.Choice("zero"));
            doc = editor.Doc;
            structure = new Structure(doc);
            trace = AnimationPreview.Capture(doc);
            canvas.SetScene(layout,doc,null,[]);
            canvas.SetPlayback(trace,structure);
            Seek(2_000_000);
            a = Id(east);
            b = Id(west);
            var left = PointOf(a);
            var right = PointOf(b);
            Require(Math.Abs(left.X - right.X) == Sprite(a)!.Width && left.Y == right.Y &&
                left + (right-left)/2 == new Point(120,100), "Two entities moving together have distinct pictures around the same path point");
            Require(ColorOf(Sprite(a)!) == Colors.Red && ColorOf(Sprite(b)!) == Colors.Blue, "Coincident source identities");
            Console.WriteLine("Two simultaneous departures keep distinct pictures centered on the same recorded position.");
            // A bounded recording can end mid-trip. It cannot establish any later position.
            var prefix = new AnimationTrace([trace.Frames[0]],true) { PlaybackEndMicroseconds = 0 };
            canvas.SetPlayback(prefix,structure);
            canvas.ShowFrame(prefix.Frames[0],structure,2_000_000);
            Require(PointOf(a) + (PointOf(b)-PointOf(a))/2 == new Point(40,20), "No motion beyond the published trace prefix");
            canvas.SetPlayback(null,null);
            Require(!canvas.Children.OfType<Image>().Any(),"Clearing playback removes sprites");
            Console.WriteLine("Working, blocked arrival, simultaneous exit/release, seek, paused resize and reset passed.");
        }
        finally { window.Close(); }
    }
}
