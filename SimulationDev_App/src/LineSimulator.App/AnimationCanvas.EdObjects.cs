using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LineSimulator.Engine;
using LineSimulator.Model;

namespace LineSimulator.App;

internal sealed partial class AnimationCanvas
{
    private ResourceDictionary? clinicalArt;
    private ClinicalActivity? clinicalActivity;
    private AnimationFrame? clinicalFrame;
    private Dictionary<string,AnimationNode> clinicalNodes = [];
    private readonly Dictionary<string, ClinicalMarker> clinicalMarkers = [];

    private ImageSource ClinicalImage(string name)
    {
        clinicalArt ??= new ResourceDictionary { Source = new Uri("/LineSimulator;component/EdArtwork.xaml", UriKind.Relative) };
        return (ImageSource)clinicalArt[name];
    }

    private void BindPatientPicture(string? source, string artwork)
    {
        if (!string.IsNullOrEmpty(source)) sourcePictures[source] = ClinicalImage(artwork);
    }

    private sealed record ClinicalMarker(Border Container, Image Icon, TextBlock Label);

    private void DrawClinicalObjects()
    {
        if (layout.EdObjects is not {} bindings) return;
        if (!ReferenceEquals(frame, clinicalFrame))
        {
            clinicalFrame = frame;
            clinicalNodes = frame?.Nodes.ToDictionary(n => n.Key) ?? [];
        }
        var bed = doc.Find(bindings.BedResourceId);
        AnimationNode? Observation(LineSimulator.Model.Element? element) =>
            frame != null && structure != null && element != null
                ? clinicalNodes.GetValueOrDefault(structure.KeyOf(element.Id)) : null;
        var observedBed = Observation(bed);
        string bedLabel = observedBed?.Busy is int busy
            ? $"Beds: {busy} occupied / {observedBed.Staffed ?? (int)bed!.Number("count")}"
            : frame == null ? "ED beds" : "Beds: unavailable";
        Marker("Beds", bindings.BedAnchorId, observedBed?.Busy > 0 ? "bed-occupied" : "bed-empty", bedLabel);

        bool scanObserved = Observation(doc.Find(bindings.ScanProcessId)) != null;
        var scan = scanObserved ? clinicalActivity?.At(structure!.KeyOf(bindings.ScanProcessId), playbackClock) : null;
        Marker("Xray", bindings.ScanProcessId, scan?.Active > 0 ? "xray-active" : "xray-idle",
            frame == null ? "X-ray" : !scanObserved ? "X-ray: unavailable" : scan?.Active > 0 ? "X-ray: scanning" : "X-ray: idle");

        bool bloodObserved = Observation(doc.Find(bindings.BloodProcessId)) != null;
        var blood = bloodObserved ? clinicalActivity?.At(structure!.KeyOf(bindings.BloodProcessId), playbackClock) : null;
        bool collecting = blood?.Active > 0;
        int complete = blood?.Completed ?? 0;
        string bloodLabel = collecting ? $"Blood draw: {blood!.Value.Active} active" + (complete > 0 ? $" · {complete} complete" : "")
            : complete > 1 ? $"Blood draw: {complete} complete" : "Blood draw: collection complete";
        if (frame != null && !bloodObserved)
            Marker("Bloodwork", bindings.BloodProcessId, null, "Blood draw: unavailable");
        else if (collecting || complete > 0)
            Marker("Bloodwork", bindings.BloodProcessId, collecting ? "bloodwork-active" : "bloodwork-complete", bloodLabel);
        else if (clinicalMarkers.TryGetValue("Bloodwork", out var specimen))
            specimen.Container.Visibility = Visibility.Collapsed;
    }

    private void Marker(string key, string anchor, string? artwork, string text)
    {
        if (string.IsNullOrEmpty(anchor) || !locations.TryGetValue(anchor, out var center)) return;
        if (!clinicalMarkers.TryGetValue(key, out var marker))
        {
            var icon = new Image { Width = 27, Height = 27, Stretch = Stretch.Uniform };
            var label = Ui.Say("", 11, Ui.Ink, true);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(icon);
            row.Children.Add(label);
            var container = new Border { Child = row, Background = Ui.White, BorderBrush = Ui.Line, BorderThickness = new(1),
                CornerRadius = new(4), Padding = new(3, 0, 4, 0), IsHitTestVisible = false };
            AutomationProperties.SetAutomationId(label, "EdObject." + key);
            Children.Add(container);
            marker = clinicalMarkers[key] = new(container, icon, label);
        }
        marker.Container.Visibility = Visibility.Visible;
        if (focusedArea != null && !new Rect(0, 0, ActualWidth, ActualHeight).Contains(center))
        {
            marker.Container.Visibility = Visibility.Collapsed;
            return;
        }
        marker.Label.Text = text;
        marker.Icon.Source = artwork == null ? null : ClinicalImage(artwork);
        marker.Container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = marker.Container.DesiredSize;
        // Keep the anchor accessible and the patient token visible directly below its activity marker.
        SetLeft(marker.Container, Math.Clamp(center.X - 15, 0, Math.Max(0, ActualWidth - size.Width)));
        SetTop(marker.Container, Math.Clamp(center.Y - size.Height - 12, 0, Math.Max(0, ActualHeight - size.Height)));
    }

    // Only service starts and ends affect these two clinical indicators. Index them once so
    // paused playback, arbitrary seeks and jumping back to a completed collection agree.
    private sealed class ClinicalActivity
    {
        private sealed record Change(long Time, int Active, int Completed);
        private readonly Dictionary<string, List<Change>> changes = [];
        internal ClinicalActivity(AnimationTrace trace)
        {
            var working = new HashSet<(string Key,long Entity)>();
            foreach (var frame in trace.Frames)
            foreach (var movement in frame.Movements)
            {
                bool ending = movement.Kind == AnimationMovementKind.WorkEnded;
                var job = (movement.Key,movement.EntityId);
                int change;
                if (movement.Kind == AnimationMovementKind.WorkStarted && working.Add(job)) change = 1;
                else if ((ending || movement.Kind == AnimationMovementKind.Queued) && working.Remove(job)) change = -1;
                else continue;
                if (!changes.TryGetValue(movement.Key, out var series)) changes.Add(movement.Key, series = []);
                var prior = series.LastOrDefault();
                series.Add(new(movement.Microseconds, (prior?.Active ?? 0) + change,
                    (prior?.Completed ?? 0) + (ending ? 1 : 0)));
            }
        }

        internal (int Active, int Completed) At(string key, long time)
        {
            if (!changes.TryGetValue(key, out var series)) return (0, 0);
            Change? BeforeOrAt(long clock)
            {
                int lo = 0, hi = series.Count;
                while (lo < hi)
                {
                    int middle = lo + (hi - lo) / 2;
                    if (series[middle].Time <= clock) lo = middle + 1;
                    else hi = middle;
                }
                return lo == 0 ? null : series[lo - 1];
            }
            var now = BeforeOrAt(time);
            return now == null ? (0, 0) : (now.Active, now.Completed - (BeforeOrAt(time - 1_000_000)?.Completed ?? 0));
        }
    }
}
