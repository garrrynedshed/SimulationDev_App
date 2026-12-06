namespace LineSimulator.Model;

/// Canvas dimensions in device-independent pixels at 100% zoom.
public sealed record BlockLayout(bool AutoFit = true, double? Width = null, double? Height = null)
{
    public const double MinWidth = 76, MinHeight = 80, MaxDimension = 4096;
    public static readonly BlockLayout Default = new();
    public bool IsValid => (Width is null or >= MinWidth and <= MaxDimension) &&
        (Height is null or >= MinHeight and <= MaxDimension);
}
