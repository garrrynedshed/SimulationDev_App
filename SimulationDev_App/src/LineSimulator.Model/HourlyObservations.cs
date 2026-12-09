using LineSimulator.Engine;

namespace LineSimulator.Model;

internal sealed class HourlyObservations
{
    internal readonly Dictionary<string,HourlyResourceUsage> Resources = [];
    internal readonly Dictionary<string,(long Count,double Seconds)[]> Waits = [];
    internal readonly Dictionary<string,CompletedVisits> Visits = [];

    internal Action<Part>? Observe(Element element, string key, Simulation sim, ModelFormulas formulas, int clockStart)
    {
        string arrival = element.Choice("hourlyArrival").Trim(), wait = element.Choice("hourlyWait").Trim();
        if (arrival == "" && wait == "")
        {
            // Original ED attendance records predate explicit hourly field mappings. The later
            // outcomes collector has a different schema and must not count the same contact again.
            if (!CollectionBlock.Columns(element).Select(c => c.Name).SequenceEqual(
                new[] { "Arrived", "Acuity", "Ambulance", "UrgentReady", "DoctorFirst", "DoctorWait" })) return null;
            (arrival, wait) = ("Arrived", "DoctorWait");
        }
        var readArrival = formulas.Collected(arrival, numeric: true);
        var readWait = formulas.Collected(wait, numeric: true);
        bool completedVisit = element.Choice("completedVisit") == "yes";
        string contact = element.Choice("visitFirstContact").Trim();
        var readContact = completedVisit && contact.Length > 0 ? formulas.Collected(contact, numeric: true) : null;
        if (completedVisit) Visits.Add(key, new(key, 0, 0, 0, 0, 0));
        var buckets = new (long Count,double Seconds)[24];
        Waits.Add(key,buckets);
        return part =>
        {
            if (readArrival(part) is not double timestamp || readWait(part) is not double seconds ||
                !double.IsFinite(timestamp) || !double.IsFinite(seconds) || seconds < 0 ||
                timestamp < sim.Warmup / 1e6 || timestamp > sim.Seconds) return;
            int hour = (int)((timestamp + clockStart * 60) / 3600 % 24);
            buckets[hour].Count++;
            buckets[hour].Seconds += seconds;
            if (completedVisit)
            {
                var previous = Visits[key];
                double? timeToContact = readContact?.Invoke(part) is double first && first >= timestamp && first <= sim.Seconds
                    ? first - timestamp : null;
                Visits[key] = new(key, previous.Count + 1, previous.WaitSeconds + seconds,
                    previous.StaySeconds + (sim.Seconds - timestamp),
                    previous.FirstContactCount + (timeToContact.HasValue ? 1 : 0),
                    previous.FirstContactSeconds + timeToContact.GetValueOrDefault());
            }
        };
    }
}
