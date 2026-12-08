using System.Diagnostics;

namespace LineSimulator.Tests;

/// Runs every test. Exit code 0: all passed. 1: at least one failed.
/// Options: --seed N (default 1), --pictures FOLDER (saves pictures of the window).
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        int seed = int.Parse(Option("--seed") ?? "1");
        var clock = Stopwatch.StartNew();
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"Seed {seed}. [a, b] is a 95% confidence range. Random checks pass only if the whole range is within the tolerance.");
        try
        {
            ResourceShiftTests.Run();
            ShiftClockTests.Run();
            if (!args.Contains("--shifts-only"))
            {
                ResourceSetTests.Run();
                PriorityResourceTests.Run();
                AssignTests.Run();
                ArenaExpressionTests.Run();
                FormulaTimeTests.Run();
                ArenaNamesTests.Run();
                BasicProcessTests.Run();
                MaximumWaitTests.Run();
                RunSetupTests.Run();
                ReportTests.Run();
                AdvancedProcessTests.Run();
                AdvancedTransferTests.Run();
                EnterLeaveTests.Run();
                SetTests.Run();
                ModuleTableTests.Run();
                InputAnalyzerTests.Run();
                OutputAnalyzerTests.Run();
                ProcessAnalyzerTests.Run();
                EngineTests.Run(seed);
                ModelTests.Run(seed);
                WindowTests.Run(Option("--pictures"));
            }
        }
        catch (Exception e) { Check.That("No unexpected error", false, e.ToString()); }
        Console.WriteLine($"\n{(Check.Failures == 0 ? $"ALL {Check.Count} CHECKS PASSED" : $"{Check.Failures} OF {Check.Count} CHECKS FAILED")} in {clock.Elapsed.TotalSeconds:F0} s");
        return Check.Failures == 0 ? 0 : 1;
    }
}
