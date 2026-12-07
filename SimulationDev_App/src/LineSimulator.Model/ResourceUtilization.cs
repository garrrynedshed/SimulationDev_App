using System.Text.RegularExpressions;

namespace LineSimulator.Model;

public static class ResourceUtilization
{
    public static double? Percent(double busyUnitHours, double staffedUnitHours) =>
        staffedUnitHours > 0 ? 100 * busyUnitHours / staffedUnitHours : null;

    public static HourlyResource[] Summarize(IEnumerable<HourlyResource> observations) =>
        [.. observations.GroupBy(row => row.Key).Select(group => new HourlyResource(group.Key, -1,
            group.Sum(row => row.ObservedHours), group.Sum(row => row.BusyUnitHours), group.Sum(row => row.StaffedUnitHours)))];

    internal static readonly Regex Reference = new("""\bResourceUtilization\s*\(\s*"((?:[^"]|"")*)"\s*""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static IEnumerable<(string Expression, string Heading)> CollectionColumns(Element block) =>
        CollectionBlock.Columns(block).Where(c => Reference.IsMatch(c.Name)).Select(c => (c.Name, c.Heading));

    internal static Element? Find(ModelDoc doc, string name) =>
        doc.Elements.FirstOrDefault(e => e.Type == ElementTypes.Resource && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? doc.Elements.FirstOrDefault(e => e.Type == ElementTypes.Resource && e.Id.Equals(name, StringComparison.OrdinalIgnoreCase));
}
