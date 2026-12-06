using LineSimulator.Model;

namespace LineSimulator.App;

/// <summary>Translates a verified DOE export or a selected SIMAN model and sibling experiment
/// through the File > Open reader. Returns null when only a preview is available.</summary>
public static class DoeImport
{
    public static ModelDoc? TryRead(string path) => DoeImporter.Read(path, out _);
}
