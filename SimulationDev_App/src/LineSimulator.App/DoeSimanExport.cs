using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LineSimulator.App;

/// <summary>Reads SIMAN exports as data. Does not instantiate Arena, load a DOE in Arena,
/// or depend on the active Arena document.</summary>
public static class DoeSimanExport
{
    public sealed record Pair(string ModelText, string ExperimentText);

    public const string ExportInstructions =
        "To import a new model, copy the DOE to an empty folder. With Arena idle and VBA macros disabled, " +
        "open that copy, verify its full path, and write its SIMAN model and experiment files in Arena. " +
        "Then open the exported .mod directly with its same-name .exp beside it.";

    // Digest triples from the model-specific WriteSIMAN exports in project/arena-set-tests.md.
    // Only provenance is encoded here. All model settings come from the selected files.
    private static readonly Dictionary<string, (string Mod, string Exp)> Verified = new()
    {
        ["B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB"] =
            ("70B0463578534A9070C84F84A76B09BB2B8FFABD27CDE63A12408FCD932B73E2", "1837C5E2AB12D00D180109E80FC3499451FDD651D06E493D1EADE7999F6A81F6"),
        ["272B7D5022B5C147A40BD2D8194005F906F6A80B74310AC7407B2DCB989AF50B"] =
            ("C925331D3FC8B1F0E81E030FE95A305F73AB93CE1A6E30F1A57520DA311011BC", "6979EB3D3171C7A9473E14D366AA667C40816ABCED840366A7F7462E481F8AFF"),
        ["4770D4C17308F74BA6D2DB8AF2E212D8FE191C1D66888B6495E03DA3D077AE37"] =
            ("671F0510B3F2ED4C5B45826A0A1A3980117C7F37C9BA7A74B5ACC6FDC3A1A320", "E3047BDC6345F6A17F59107299E14636C6E4662FEA4B4990202690750B3EB032"),
        ["80AD65576DBE6675B0652BE2A17EA1D28F2073BEDDF199D1A007BBB8B2C144C4"] =
            ("9E423C99545136C556B1AD6713BC3F469CD48CE775721A019825D3739AD3BD77", "02AF8FED80368001BC954921C6C8749A5708E16AC796A94703216568808287C9")
    };

    /// <summary>Expected cache location; call ReadVerified before consuming either file.</summary>
    public static string CacheModPath(string doePath)
    {
        RequireExtension(doePath, ".doe");
        using var source = OpenRead(doePath);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LineSimulator", "ArenaExports", SourceIdentity(source), "test.mod");
    }

    private static string SourceIdentity(FileStream source)
    {
        if (source.Length is 0 or > 64 * 1024 * 1024)
            throw new InvalidDataException("Expected a nonempty DOE of at most 64 MiB for source-bound import. " + ExportInstructions);
        return Convert.ToHexString(SHA256.HashData(source));
    }

    public static Pair ReadVerified(string doePath, string modPath)
    {
        RequireExtension(doePath, ".doe");
        using var source = OpenRead(doePath);
        string identity = SourceIdentity(source);
        if (!Verified.TryGetValue(identity, out var expected))
            throw new InvalidDataException("No verified SIMAN export is registered for this DOE content. " + ExportInstructions);
        return Read(modPath, expected);
    }

    /// <summary>Imports an explicitly selected external pair without claiming any DOE provenance.</summary>
    public static Pair ReadPair(string modPath) => Read(modPath, null);

    private static Pair Read(string modPath, (string Mod, string Exp)? expected)
    {
        RequireExtension(modPath, ".mod");
        string fullPath = Path.GetFullPath(modPath);
        using var model = OpenRead(fullPath);
        using var experiment = OpenRead(Path.ChangeExtension(fullPath, ".exp"));
        return new Pair(ReadText(model, expected?.Mod), ReadText(experiment, expected?.Exp));
    }

    private static FileStream OpenRead(string path)
    {
        try { return File.OpenRead(path); }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
        {
            throw new IOException($"The file is busy. Finish writing the export and try again: {path}", ex);
        }
    }

    private static string ReadText(FileStream stream, string? expected)
    {
        if (stream.Length is 0 or > 32 * 1024 * 1024)
            throw new InvalidDataException($"Expected a nonempty SIMAN text file of at most 32 MiB: {stream.Name}");
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (expected != null && Convert.ToHexString(SHA256.HashData(bytes)) != expected)
            throw new InvalidDataException($"The selected export does not match this DOE: {stream.Name}");
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            throw new InvalidDataException($"Expected a SIMAN text file: {stream.Name}");

        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException)
        {
            // Legacy Arena exports on Western Windows can contain ANSI labels.
            return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
        }
    }

    private static void RequireExtension(string path, string extension)
    {
        if (!string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Select a {extension} file.");
    }
}
