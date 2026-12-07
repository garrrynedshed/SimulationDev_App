namespace LineSimulator.App;

internal enum AnalysisMeasure { Other, Timestamp, QueueWait, Elapsed, Working }

internal sealed record AnalysisFitSource(string Metric, bool Gaps, string Scope, AnalysisMeasure Meaning)
{
    internal static AnalysisMeasure Classify(string heading, string? modelSource)
    {
        // Model fields survive user-defined headings. With a standalone CSV use recognized headings.
        string name = modelSource ?? heading;
        int unitAt = name.LastIndexOf('(');
        if (unitAt >= 0 && name.EndsWith(')')) name = name[..unitAt];
        string key = string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return key switch
        {
            "time" or "timenow" or "lineentry" or "entertime" or "admissiontime" or "arrivaltime" or
                "entrytime" or "eventtime" or "timestamp" or "simulationtime" or "arrivaltimestamp" or
                "eventtimestamp" or "admissiontimestamp" or "departuretime" or "completiontime" => AnalysisMeasure.Timestamp,
            "waitingtime" or "queuewait" or "queuewaittime" or "waittime" or "wait" => AnalysisMeasure.QueueWait,
            "elapsedinline" or "timeinline" or "elapsedtime" or "timeinsystem" => AnalysisMeasure.Elapsed,
            "workingtime" or "servicetime" or "inspectionservice" => AnalysisMeasure.Working,
            _ => AnalysisMeasure.Other
        };
    }

    internal string Describe()
    {
        string description = Gaps ? "within-repeat differences" : Meaning switch
        {
            AnalysisMeasure.QueueWait => "queuing delay",
            AnalysisMeasure.Elapsed => "total elapsed time",
            AnalysisMeasure.Working => "recorded work duration",
            _ => "column values"
        };
        return $"{Metric} ({description}, {Scope})";
    }

    internal string Warning(string targetType) => (targetType, Gaps, Meaning) switch
    {
        ("process" or "station", false, AnalysisMeasure.QueueWait) => "Warning: queue wait measures delay before service. The model generates queue wait separately.",
        ("process" or "station", false, AnalysisMeasure.Elapsed) => "Warning: total elapsed time includes waiting. Using it as service can count waiting twice.",
        _ => ""
    };
}
