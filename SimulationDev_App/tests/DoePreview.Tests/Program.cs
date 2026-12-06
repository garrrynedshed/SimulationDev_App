using System.IO;
using System.Security.Cryptography;
using LineSimulator.App;

var smarts = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC")!, @"Documents\Rockwell Software\Arena\Smarts");
var temp = Directory.CreateTempSubdirectory("doe-preview-");
try
{
    foreach (string name in new[] { "Using Resource Sets.doe", "Resource Sets.doe", "Select Member of Resource Set.doe", "Set Hierarchy.doe", "Batch and Separate.doe", "Basic Accumulating.doe" })
    {
        string original = Directory.EnumerateFiles(smarts, name, SearchOption.AllDirectories).Single();
        string copy = Path.Combine(temp.FullName, name);
        File.Copy(original, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        string text = DoePreview.Describe(copy);
        void Check(string set, params string[] members)
        {
            string expected = set + Environment.NewLine + string.Join(Environment.NewLine,
                members.Select((member, i) => $"  {i + 1}. {member}")) + Environment.NewLine;
            if (!text.Contains(Environment.NewLine + expected) || text.Contains(expected + "  "))
                throw new InvalidDataException(text);
            Console.WriteLine($"{set} | {string.Join(", ", members)}");
        }
        switch (name)
        {
            case "Using Resource Sets.doe":
                Check("Order Entry Personnel", "Jane", "Sam", "Pete", "Mary", "Joe");
                break;
            case "Resource Sets.doe":
                Check("Loan Officers", "Loan Officer 1", "Loan Officer 2", "Loan Officer 3", "Loan Officer 4", "Loan Officer 5", "Senior Loan Officer 1", "Senior Loan Officer 2");
                Check("Senior Approval Officers", "Senior Loan Officer 1", "Senior Loan Officer 2");
                break;
            case "Select Member of Resource Set.doe":
                Check("Set 2", "Resource 3", "Resource 4", "Resource 2", "Resource 1", "Resource 5", "Resource 6");
                break;
            case "Set Hierarchy.doe":
                Check("All Staff Set 2", "Quality Team Set (set reference)", "Physician Set (set reference)", "Nurse Set (set reference)");
                break;
            default:
                if (!text.Contains("No supported manual resource-set definitions found.")) throw new InvalidDataException(text);
                break;
        }
        if (!text.Contains("Contents   ·   Stream (", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("No runnable model imported.") || text.Contains("Could not read") ||
            !before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(copy))))
            throw new InvalidDataException(text);
        Console.WriteLine($"{name} | {text.Split('\n').First(line => line.StartsWith("Contents   ", StringComparison.OrdinalIgnoreCase)).Trim()} | SHA-256 unchanged");
    }
    string invalid = Path.Combine(temp.FullName, "unsupported.doe");
    File.WriteAllText(invalid, "Example");
    if (!DoePreview.Describe(invalid).Contains("Unsupported file form")) throw new Exception("Unsupported form");
    File.WriteAllBytes(invalid, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);
    if (!DoePreview.Describe(invalid).Contains("Could not read")) throw new Exception("Truncated directory");
    Console.WriteLine("Unsupported and truncated forms reported.");
    var malformed = "\fMODULEVALUES\u0004Crew\bResource\0\u00010\0\vManual List\0\0\0\u00012\u0004Jane\u0004Jane"u8;
    string skipped = DoeSetRecords.Describe(malformed);
    if (!skipped.Contains("Skipped 1 unfamiliar or incomplete resource record") || skipped.Contains("Jane"))
        throw new InvalidDataException(skipped);
    Console.WriteLine("Incomplete manual list skipped without displaying partial members.");
}
finally { temp.Delete(true); }
