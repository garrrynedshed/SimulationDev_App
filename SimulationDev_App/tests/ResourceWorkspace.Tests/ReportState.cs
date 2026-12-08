using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using LineSimulator.App;
using LineSimulator.Model;

internal static partial class Program
{
    private static void ReportState(Workspace workspace, SimulationView view)
    {
        var folder = Directory.CreateTempSubdirectory("report-test-");
        string output = Path.Combine(folder.FullName, "draft.docx");
        try
        {
            var source = new Element("a", ElementTypes.Create, "Entry & arrival", 0, 0) { To = ["b"] };
            var branch = new Element("b", ElementTypes.Decide, "Inspection", 1, 0) { To = ["c", "b"] };
            var exit = new Element("c", ElementTypes.Dispose, "Finish", 2, 0);
            var orphan = new Element("d", ElementTypes.Travel, "Disconnected cycle", 2, 1) { To = ["d"], Values = System.Collections.Immutable.ImmutableDictionary<string, Value>.Empty
                .Add("moveBy", Value.Choice("distance")).Add("distance", new(30, "", "m")).Add("speed", new(2, "", "m/s")) };
            workspace.Import(new ModelDoc { Elements = [orphan, source, branch, exit] }, "Flow report test");
            view.ExportReport(output);
            using (var zip = ZipFile.OpenRead(output))
            {
                using var stream = zip.GetEntry("word/document.xml")!.Open();
                var body = XDocument.Load(stream);
                var text = body.Root!.Value;
                foreach (var label in new[] { "Entry & arrival", "Yes → Finish", "No → Inspection", "Disconnected cycle", "30 m at 2 m/s", "Time per trip (s)", "Run the current model" })
                    Must(text.Contains(label), "Report handles branch, cycle or unrun model: " + label);
                Must(!zip.Entries.Any(part => part.FullName.StartsWith("word/media/")), "No results yields no figures");
            }
            byte[] original = File.ReadAllBytes(output);
            using (var locked = File.Open(output, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { view.ExportReport(output); throw new Exception("Unexpected overwrite of locked file"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            Must(File.ReadAllBytes(output).SequenceEqual(original), "Failed export preserves previous Word report");
            Must(Directory.GetFiles(folder.FullName).Length == 1, "Failed export removes temporary file");
            workspace.New();
            try { view.ExportReport(output); throw new Exception("Unexpected export of empty model"); }
            catch (InvalidOperationException) { }
            Console.WriteLine("PASS Word draft flow with branches, disconnected cycles, XML escaping, empty model and atomic locked-file handling.");
        }
        finally { folder.Delete(true); }
    }
}
