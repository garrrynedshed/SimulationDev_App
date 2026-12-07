using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace LineSimulator.App;

internal static class DoePreview
{
    public static void Show(Window owner, string text)
    {
        new Window
        {
            Owner = owner, Title = "Arena import · Read-only preview",
            Width = 690, Height = 490, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox
            {
                Text = text, IsReadOnly = true, Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        }.ShowDialog();
    }

    internal static string Describe(string path, Action<DoeSetRecords.Definition>? found = null)
    {
        using var file = File.OpenRead(path);
        var output = new StringBuilder().AppendLine(Path.GetFileName(path)).AppendLine($"{file.Length} bytes")
            .AppendLine().AppendLine("Read-only preview. No runnable model imported.")
            .AppendLine("Only manual resource-set membership is interpreted. Selection rules, process logic and run settings are outside this preview. Embedded objects and macros are never activated.")
            .AppendLine();
        Span<byte> header = stackalloc byte[8];
        if (file.ReadAtLeast(header, header.Length, false) < header.Length ||
            !header.SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }))
            return output.Append("Unsupported file form. Only file name and size are available.").ToString();

        // STGM_READ | STGM_SHARE_DENY_WRITE. Open storage only, never instantiate its CLSID.
        try
        {
            StgOpenStorage(path, IntPtr.Zero, 0x20, IntPtr.Zero, 0, out var storage);
            try
            {
                storage.EnumElements(0, IntPtr.Zero, 0, out var entries);
                try
                {
                    string sets = "No supported set definitions found in the inspected directory.";
                    var directory = new StringBuilder().AppendLine("Compound document directory (top level)")
                        .AppendLine("Each row represents a stored item. Stream sizes are in bytes.").AppendLine();
                    for (int i = 0; i <= 512; i++)
                    {
                        int hr = entries.Next(1, out var item, out int fetched);
                        Marshal.ThrowExceptionForHR(hr);
                        if (fetched == 0) break;
                        if (i == 512) { directory.AppendLine("Additional entries omitted."); break; }
                        string kind = item.type switch { 1 => "Storage", 2 => $"Stream ({item.cbSize} bytes)", _ => "Other" };
                        var name = string.Concat(item.pwcsName.Select(c => char.IsControl(c) ? $"\\u{(int)c:X4}" : c.ToString()));
                        directory.AppendLine($"{name}   ·   {kind}");
                        if (item.type == 2 && string.Equals(name, "Contents", StringComparison.OrdinalIgnoreCase))
                            sets = ReadSets(storage, item, found);
                    }
                    output.AppendLine(sets).AppendLine().Append(directory);
                }
                finally { Marshal.ReleaseComObject(entries); }
            }
            finally { Marshal.ReleaseComObject(storage); }
        }
        catch (COMException ex)
        {
            return output.Append($"Could not read the complete compound directory (0x{ex.HResult:X8}).").ToString();
        }
        return output.ToString();
    }

    private static string ReadSets(IStorage storage, STATSTG item, Action<DoeSetRecords.Definition>? found)
    {
        if (item.cbSize is < 0 or > 4 * 1024 * 1024)
            return "Set preview skipped. Contents exceeds the 4 MiB inspection limit.";
        storage.OpenStream(item.pwcsName, IntPtr.Zero, 0x10, 0, out var stream);
        try
        {
            byte[] data = new byte[(int)item.cbSize];
            var count = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                stream.Read(data, data.Length, count);
                if (Marshal.ReadInt32(count) != data.Length) return "Incomplete Contents stream. Set definitions unavailable.";
            }
            finally { Marshal.FreeCoTaskMem(count); }
            return DoeSetRecords.Describe(data, found);
        }
        finally { Marshal.ReleaseComObject(stream); }
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void StgOpenStorage(string path, IntPtr priority, uint mode, IntPtr exclude, uint reserved, out IStorage storage);

    // IStorage vtable through EnumElements. Earlier slots are unused.
    [ComImport, Guid("0000000B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream();
        void OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr reserved1, uint mode, uint reserved2, out IStream stream);
        void CreateStorage();
        void OpenStorage();
        void CopyTo();
        void MoveElementTo();
        void Commit();
        void Revert();
        void EnumElements(uint reserved1, IntPtr reserved2, uint reserved3, out IEnumStatStg entries);
    }

    [ComImport, Guid("0000000D-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumStatStg
    {
        [PreserveSig] int Next(uint count, out STATSTG item, out int fetched);
    }
}
