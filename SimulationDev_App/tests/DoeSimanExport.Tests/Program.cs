using LineSimulator.App;

static void Check(bool ok, string label)
{
    if (!ok) throw new Exception(label);
}

static void Reject<T>(Action operation, string message = "") where T : Exception
{
    try { operation(); }
    catch (T e) when (e.Message.Contains(message, StringComparison.OrdinalIgnoreCase)) { return; }
    throw new Exception($"Expected {typeof(T).Name} containing '{message}'.");
}

var temp = Directory.CreateTempSubdirectory("DoeSimanExportTests-");
try
{
    string mod = Path.Combine(temp.FullName, "working.mod");
    string exp = Path.ChangeExtension(mod, ".exp");
    string doe = Path.ChangeExtension(mod, ".doe");
    File.WriteAllText(mod, "model A");
    Reject<FileNotFoundException>(() => DoeSimanExport.ReadPair(mod));
    File.WriteAllBytes(exp, [0x63, 0x61, 0x66, 0xe9]);
    Check(DoeSimanExport.ReadPair(mod) == new DoeSimanExport.Pair("model A", "café"), "External text");
    using (File.Open(exp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Reject<IOException>(() => DoeSimanExport.ReadPair(mod), "busy");
    Reject<InvalidDataException>(() => DoeSimanExport.ReadPair(exp), ".mod");
    File.WriteAllBytes(exp, [65, 0, 66]);
    Reject<InvalidDataException>(() => DoeSimanExport.ReadPair(mod), "text");
    File.WriteAllBytes(exp, []);
    Reject<InvalidDataException>(() => DoeSimanExport.ReadPair(mod), "nonempty");
    File.WriteAllText(doe, "unverified");
    Reject<InvalidDataException>(() => DoeSimanExport.ReadVerified(doe, mod), "No verified");
    Console.WriteLine("Passed standalone pair, encoding, missing file, busy file, invalid input and unknown DOE checks.");

    using (var large = File.Create(doe)) large.SetLength(64L * 1024 * 1024 + 1);
    Reject<InvalidDataException>(() => DoeSimanExport.CacheModPath(doe), "64 MiB");
    bool install = args.Length == 3 && args[2] == "--install";
    if (args.Length == 2 || install)
    {
        foreach (string name in new[] { "Resource Sets", "Select Member of Resource Set", "Set Hierarchy", "Using Resource Sets" })
        {
            string original = Path.Combine(args[0], name + ".doe");
            string export = Path.Combine(args[1], name + " SIMAN", "test.mod");
            var pair = DoeSimanExport.ReadVerified(original, export);
            string cached = DoeSimanExport.CacheModPath(original);
            using (var stream = File.OpenRead(original))
            {
                string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                Check(cached == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LineSimulator", "ArenaExports", digest, "test.mod"), "Cache path");
            }
            if (install)
            {
                string folder = Path.GetDirectoryName(cached)!;
                if (!Directory.Exists(folder))
                {
                    string staging = folder + "." + Guid.NewGuid().ToString("N");
                    Directory.CreateDirectory(staging);
                    try
                    {
                        string stagedMod = Path.Combine(staging, "test.mod");
                        File.Copy(export, stagedMod);
                        File.Copy(Path.ChangeExtension(export, ".exp"), Path.ChangeExtension(stagedMod, ".exp"));
                        DoeSimanExport.ReadVerified(original, stagedMod);
                        Directory.Move(staging, folder);
                    }
                    finally
                    {
                        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                    }
                }
                Check(DoeSimanExport.ReadVerified(original, cached) == pair, "Installed cache");
                Console.WriteLine("Verified cache: " + cached);
            }
            Check(pair.ModelText == File.ReadAllText(export), name + " model text");
            Check(pair.ExperimentText == File.ReadAllText(Path.ChangeExtension(export, ".exp")), name + " experiment text");
            File.Copy(original, doe, true);
            File.Copy(export, mod, true);
            File.Copy(Path.ChangeExtension(export, ".exp"), exp, true);
            Check(DoeSimanExport.ReadVerified(doe, mod) == pair, "Renamed pair");
            File.AppendAllText(exp, " ");
            Reject<InvalidDataException>(() => DoeSimanExport.ReadVerified(doe, mod), "does not match");
            File.Copy(Path.ChangeExtension(export, ".exp"), exp, true);
            File.AppendAllText(mod, " ");
            Reject<InvalidDataException>(() => DoeSimanExport.ReadVerified(doe, mod), "does not match");
            File.AppendAllText(doe, " ");
            Reject<InvalidDataException>(() => DoeSimanExport.ReadVerified(doe, export), "No verified");
            Console.WriteLine($"Verified installed {name}.doe, exported bytes, and three tamper checks.");
        }
    }
    else if (args.Length != 0)
        throw new ArgumentException("Supply both the installed Smarts Resources directory and the recorded SIMAN evidence root.");
}
finally
{
    // This directory was created uniquely by this test and contains only its own fixtures.
    temp.Delete(recursive: true);
}
