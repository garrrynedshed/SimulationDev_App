using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    // The reference times come from the model's patient recording blocks, independently of the animation trace.
    private static void CheckStudentEdObjects(MainWindow window, Workspace ws, string temp, string source, string evidence)
    {
        var copy = Path.Combine(temp, Path.GetFileName(source));
        File.Copy(source, copy);
        Must(window.OpenFile(copy, () => true, _ => throw new Exception("Expected native Year 5 model")), "Open Year 5");
        var run = window.Simulation.RunOrStopAsync();
        Until(() => run.IsCompleted);
        run.GetAwaiter().GetResult();
        Must(ws.ResultIsCurrent && ws.Finished!.Result.CsvErrors.Count == 0, "Year 5 run and patient recordings completed");
        Dictionary<string,string>[] Rows(string collection)
        {
            var file = Directory.EnumerateFiles(temp, "*-" + collection + ".csv").Single();
            string[] lines = File.ReadAllLines(file);
            var headers = lines[0].Split(',');
            return lines.Skip(1).Select(line => headers.Zip(line.Split(',')).ToDictionary(pair => pair.First, pair => pair.Second)).ToArray();
        }
        static double Number(Dictionary<string,string> row, string column) => double.Parse(row[column], CultureInfo.InvariantCulture);
        var outcomes = Rows("outcomes");
        var draws = outcomes.Where(row => row["BloodStart"] != "").OrderBy(row => Number(row,"BloodStart")).ToArray();
        var scans = outcomes.Where(row => row["ScanStart"] != "").OrderBy(row => Number(row,"ScanStart")).ToArray();
        var collect = draws.First();
        var scan = scans.First();
        var bedEntry = Rows("bed_waitexit").First();
        var bedExit = outcomes.Single(row => row["Part"] == bedEntry["Part"]);
        var notes = new List<object>();

        Click(window,"Animation");
        var view = Controls<AnimationWorkspace>(window).Single();
        Named<ComboBox>(view,"Animation workspace view").SelectedItem = "Animation only";
        Pump();
        Click(view,"Step");
        var seek = Named<Slider>(view,"Playback time (seconds)");
        Until(() => seek.Maximum > 0);
        var canvas = Controls<AnimationCanvas>(view).Single();
        var art = new ResourceDictionary { Source = new Uri("/LineSimulator;component/EdArtwork.xaml", UriKind.Relative) };
        var pixels = new Dictionary<ImageSource,byte[]>();
        byte[] Render(ImageSource image)
        {
            if (pixels.TryGetValue(image,out var matching)) return matching;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen()) context.DrawImage(image,new Rect(0,0,48,48));
            var bitmap = new RenderTargetBitmap(48,48,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var data = new byte[48*48*4];
            bitmap.CopyPixels(data,48*4,0);
            return pixels[image] = data;
        }
        void Artwork(ImageSource? displayed,string key) =>
            Must(displayed != null && Render(displayed).SequenceEqual(Render((ImageSource)art[key])), $"Incorrect displayed artwork for {key}");
        const double tick = 0.000001;
        void Seek(double seconds)
        {
            Must(seconds <= seek.Maximum, $"Clock {seconds:F6} outside actual recorded horizon {seek.Maximum:F6}");
            seek.Value = seconds;
            Pump();
        }
        string Label(string id)
        {
            var label = Controls<TextBlock>(canvas).SingleOrDefault(t => t.IsVisible && AutomationProperties.GetAutomationId(t) == "EdObject." + id);
            if (label != null)
            {
                var key = id switch
                {
                    "Beds" => label.Text.StartsWith("Beds: 0 ") ? "bed-empty" : "bed-occupied",
                    "Bloodwork" => label.Text.Contains("active") ? "bloodwork-active" : "bloodwork-complete",
                    _ => label.Text.EndsWith("scanning") ? "xray-active" : "xray-idle"
                };
                Artwork(Controls<Image>(VisualTreeHelper.GetParent(label)).Single().Source,key);
            }
            return label?.Text ?? "";
        }
        void State(double seconds, string id, string expected)
        {
            Seek(seconds);
            var actual = Label(id);
            Must(actual == expected, $"{id} at {seconds:F6}s: expected '{expected}', displayed '{actual}'");
            notes.Add(new { Object = id, Seconds = seconds, Displayed = actual });
        }
        int Beds(double seconds)
        {
            Seek(seconds);
            var text = Label("Beds");
            var match = Regex.Match(text, @"Beds: (\d+) occupied / 16");
            Must(match.Success, $"Missing 16-bed occupancy label at {seconds:F6}: {text}");
            notes.Add(new { Object = "Beds", Seconds = seconds, Displayed = text });
            return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        void Route(string collection, string badge, string travelId)
        {
            var patient = Rows(collection).First();
            var id = patient["Part"];
            double start = Number(patient,"Time (s)");
            var path = AnimationLayout.Read(ws.Doc.Animation).Paths.Single(p => p.TravelId == travelId);
            var points = path.Points.Select(canvas.FloorPoint).ToArray();
            var element = ws.Doc.Find(travelId)!;
            double duration = element.Seconds("travelTime");
            var length = points.Zip(points.Skip(1), (a,b) => (b-a).Length).Sum();
            foreach (var fraction in new[]{0.0, 0.5})
            {
                Seek(start + fraction * duration);
                var sprite = Controls<Image>(canvas).Single(im => AutomationProperties.GetAutomationId(im) == "EntitySprite." + id);
                var center = new Point(Canvas.GetLeft(sprite) + sprite.Width / 2, Canvas.GetTop(sprite) + sprite.Height / 2);
                Artwork(sprite.Source, badge == "Walk-in patient" ? "patient-walkin" : "patient-ambulance");
                var remaining = length * fraction;
                var predicted = points[0];
                for (int j=1; j<points.Length; j++)
                {
                    var segment = points[j] - points[j-1];
                    if (segment.Length >= remaining)
                    {
                        predicted = points[j-1] + segment * (remaining / segment.Length);
                        break;
                    }
                    remaining -= segment.Length;
                }
                Must(AutomationProperties.GetItemStatus(sprite) == badge && (center - predicted).Length < 0.01,
                    $"Patient {id}, {badge}, route {travelId} at {seek.Value:F6}: actual {center}, expected {predicted}");
                notes.Add(new { Object = badge, Part = id, Seconds = seek.Value, Travel = travelId, Fraction = fraction, PositionErrorPixels = (center - predicted).Length });
            }
        }
        Route("Walkarrival","Walk-in patient","e18");
        var bedStart = Number(bedEntry,"Time (s)");
        Must(Beds(bedStart-tick) == 0 && Beds(bedStart) == 1, "First P3 bed acquisition");
        var first = Number(collect,"BloodStart");
        var end = Number(collect,"BloodEnd");
        State(first-tick,"Bloodwork","");
        State(first,"Bloodwork","Blood draw: 1 active");
        State(end-tick,"Bloodwork","Blood draw: 1 active");
        State(end,"Bloodwork","Blood draw: collection complete");
        State(end+1+tick,"Bloodwork","");
        Must(end+1+tick < Number(collect,"LabReady"),"Bloodwork cue cleared before lab result");
        first = Number(scan,"ScanStart"); end = Number(scan,"ScanEnd");
        State(Number(scan,"EscortStart"),"Xray","X-ray: idle");
        State(first-tick,"Xray","X-ray: idle");
        State(first,"Xray","X-ray: scanning");
        State(end-tick,"Xray","X-ray: scanning");
        State(end,"Xray","X-ray: idle");
        Route("Ambarrival","Ambulance patient","e25");
        var bedEnd = Number(bedExit,"Time (s)");
        var occupied = Beds(bedEnd-tick);
        Must(occupied > 0 && Beds(bedEnd) == occupied-1,"P3 outcome releases one pooled bed");
        State(first,"Xray","X-ray: scanning");
        State(Number(collect,"BloodStart"),"Bloodwork","Blood draw: 1 active");
        Must(Beds(bedStart-tick) == 0, "Rewind restored unoccupied beds");
        Route("Walkarrival","Walk-in patient","e18");
        var recording = ws.Finished!.Result.AnimationTrace!;
        // Check every service boundary available in this bounded recording against independent
        // patient intervals. Work in integer microseconds, including coincident completions.
        var horizon = (long)Math.Round(seek.Maximum * 1e6);
        var sweeps = new List<object>();
        foreach (var (records, startKey, endKey, id) in new[] {
            (draws,"BloodStart","BloodEnd","Bloodwork"), (scans,"ScanStart","ScanEnd","Xray") })
        {
            var intervals = records.Select(row => (
                Start:(long)Math.Round(Number(row,startKey)*1e6),
                End:(long)Math.Round(Number(row,endKey)*1e6))).Where(pair => pair.Start <= horizon).ToArray();
            var boundaries = intervals.SelectMany(pair => id == "Bloodwork"
                ? new[]{pair.Start,pair.End,pair.End+1_000_000} : new[]{pair.Start,pair.End})
                .SelectMany(t => new[]{t-1,t}).Where(t => t >= 0 && t <= horizon).Distinct().Order().ToArray();
            int maxActive = 0;
            foreach (long microseconds in boundaries)
            {
                int active = intervals.Count(pair => pair.Start <= microseconds && microseconds < pair.End);
                int complete = intervals.Count(pair => pair.End <= microseconds && microseconds < pair.End+1_000_000);
                maxActive = Math.Max(active,maxActive);
                string expected = id == "Xray" ? (active > 0 ? "X-ray: scanning" : "X-ray: idle")
                    : active > 0 ? $"Blood draw: {active} active" + (complete > 0 ? $" · {complete} complete" : "")
                    : complete == 0 ? "" : complete == 1 ? "Blood draw: collection complete" : $"Blood draw: {complete} complete";
                Seek(microseconds / 1e6);
                Must(Label(id) == expected,$"{id} expected '{expected}' at {microseconds} us, observed '{Label(id)}'");
            }
            sweeps.Add(new { Object = id, Started = intervals.Length, Completed = intervals.Count(p => p.End <= horizon),
                TimeChecks = boundaries.Length, PeakSimultaneouslyActive = maxActive });
        }
        var receipt = new {
            Model = Path.GetFileName(source), ModelSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source))),
            Run = new { Hours = ws.Doc.Settings["hours"].Number, Seed = ws.Doc.Seed, Outcomes = outcomes.Length,
                Draws = draws.Length, Scans = scans.Length, TraceFrames = recording.Frames.Length,
                PlaybackEndsSeconds = seek.Maximum, recording.Truncated },
            References = new { BloodPatient = collect["Part"], ScanPatient = scan["Part"], BedPatient = bedEntry["Part"] },
            RenderedChecks = notes, ServiceBoundarySweeps = sweeps
        };
        File.WriteAllText(evidence, JsonSerializer.Serialize(receipt,new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS: Year 5, {outcomes.Length} completed patients; {notes.Count} native state and position checks including exact boundaries and rewind.");
    }
}
