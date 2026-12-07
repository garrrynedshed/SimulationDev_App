using System.IO;
using System.Text.RegularExpressions;
using LineSimulator.Model;

namespace LineSimulator.App;

internal static class DoeImporter
{
    internal static ModelDoc? Read(string path, out string preview)
    {
        bool doe = Path.GetExtension(path).Equals(".doe", StringComparison.OrdinalIgnoreCase);
        preview = "";
        try
        {
            var pair = doe
                ? DoeSimanExport.ReadVerified(path, DoeSimanExport.CacheModPath(path))
                : DoeSimanExport.ReadPair(path);
            return SimanTranslator.Translate(pair.ModelText, pair.ExperimentText);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            string detail = doe ? DoePreview.Describe(path) : Path.GetFileName(path);
            preview = "No runnable model imported." + Environment.NewLine + e.Message +
                Environment.NewLine + Environment.NewLine + detail;
            return null;
        }
    }
}
