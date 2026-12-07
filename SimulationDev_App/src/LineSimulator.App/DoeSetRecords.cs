using System.Globalization;
using System.Text;

namespace LineSimulator.App;

internal static class DoeSetRecords
{
    internal sealed record Member(string Name, bool IsSet);
    internal sealed record Definition(string Name, List<Member> Members)
    {
        public override string ToString() => Name + Environment.NewLine + string.Join(Environment.NewLine,
            Members.Select((m, i) => $"  {i + 1}. {m.Name}" + (m.IsSet ? " (set reference)" : "")));
    }

    internal static string Describe(ReadOnlySpan<byte> contents, Action<Definition>? found = null)
    {
        var sets = new List<string>();
        int candidates = 0, unsupported = 0;
        ReadOnlySpan<byte> marker = "\fMODULEVALUES"u8;
        int offset;
        while ((offset = contents.IndexOf(marker)) >= 0)
        {
            contents = contents[(offset + marker.Length)..];
            if (++candidates > 4096 || sets.Count == 64)
                return "Set preview skipped. Module or set inspection limit reached.";
            var fields = contents[..Math.Min(contents.Length, 65536)];
            string? name = Field(ref fields);
            if (string.IsNullOrWhiteSpace(name) || Field(ref fields) != "Resource") continue;
            var definition = ParseDefinition(name, ref fields);
            if (definition is null) unsupported++;
            else
            {
                sets.Add(definition.ToString());
                found?.Invoke(definition);
            }
        }
        var text = new StringBuilder();
        if (sets.Count == 0) text.AppendLine("No supported manual resource-set definitions found.");
        else text.AppendLine("Manual resource sets · members in stored order").AppendJoin(Environment.NewLine, sets).AppendLine();
        if (unsupported > 0) text.AppendLine($"Skipped {unsupported} unfamiliar or incomplete resource record(s).");
        return text.Append("Other record layouts are outside this preview.").ToString();
    }

    private static Definition? ParseDefinition(string name, ref ReadOnlySpan<byte> fields)
    {
        ReadOnlySpan<byte> manualHeader = "\0\u00010\0\vManual List\0\0\0"u8;
        if (!fields.StartsWith(manualHeader)) return null;
        fields = fields[manualHeader.Length..];
        if (!int.TryParse(Field(ref fields), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count is < 1 or > 128) return null;

        var members = new List<Member>(count);
        for (int i = 1; i <= count; i++)
        {
            // In the verified layout five name fields precede the type and four follow it.
            string? member = Field(ref fields);
            if (string.IsNullOrWhiteSpace(member) || !Repeated(ref fields, member, 4)) return null;
            string? type = Field(ref fields);
            if (type is not ("Single Element" or "Element Set") || !Repeated(ref fields, member, 4)) return null;
            members.Add(new(member, type == "Element Set"));
        }
        return Field(ref fields) == "Set" && Field(ref fields) == "MODULEFOOTER" ? new(name, members) : null;
    }

    private static bool Repeated(ref ReadOnlySpan<byte> fields, string expected, int count)
    {
        for (int i = 0; i < count; i++)
            if (Field(ref fields) != expected) return false;
        return true;
    }

    private static string? Field(ref ReadOnlySpan<byte> fields)
    {
        if (fields.IsEmpty || fields[0] >= fields.Length) return null;
        var value = fields.Slice(1, fields[0]);
        fields = fields[(1 + value.Length)..];
        if (value.ContainsAnyExceptInRange((byte)32, (byte)126)) return null;
        return Encoding.ASCII.GetString(value);
    }
}
