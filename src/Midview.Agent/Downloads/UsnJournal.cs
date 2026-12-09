using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Midview.Agent;

// One change the journal reported for a file, its path resolved by file ID (null
// when the file is already gone).
public readonly record struct UsnRecord(long FileId, string? Path, uint Reason);

// An NTFS volume's change journal, opened for reading. Needs administrator rights
// (the Agent runs as SYSTEM).
internal sealed class UsnVolume : IDisposable
{
    public UsnVolume(string root, SafeFileHandle handle, ulong journalId, long nextUsn)
    {
        Root = root;
        Handle = handle;
        JournalId = journalId;
        NextUsn = nextUsn;
    }

    public string Root { get; }
    public SafeFileHandle Handle { get; }
    public ulong JournalId { get; set; }
    public long NextUsn { get; set; }
    // The one read buffer of this volume, reused on every read.
    public byte[] Buffer { get; } = new byte[UsnJournal.ReadBufferBytes];
    // Why the last read jumped to the journal's end, for the log; null otherwise.
    public string? Resynced { get; set; }

    public void Dispose() => Handle.Dispose();
}

// The NTFS change journal (FSCTL_READ_USN_JOURNAL) and the Mark-of-the-Web stream.
internal static class UsnJournal
{
    public const uint ReasonNamedDataOverwrite = 0x00000010;
    public const uint ReasonNamedDataExtend = 0x00000020;
    public const uint ReasonRenameNewName = 0x00002000;
    public const uint ReasonStreamChange = 0x00200000;
    public const uint ReasonClose = 0x80000000;

    private const uint ReasonsOfADownload =
        ReasonNamedDataOverwrite | ReasonNamedDataExtend | ReasonRenameNewName | ReasonStreamChange;

    private const int ErrorJournalEntryDeleted = 1181;

    private const uint AttributeDirectory = 0x10;
    private const int MaxZoneIdentifierBytes = 64 * 1024;
    internal const int ReadBufferBytes = 64 * 1024;

    // A file closed after a stream was added or rewritten (the browser's
    // Zone.Identifier) or after it got its final name. The close record carries
    // every reason since the file was opened, so the stream is complete by then.
    public static bool IsInteresting(uint reason, uint attributes) =>
        (attributes & AttributeDirectory) == 0
        && (reason & ReasonClose) != 0
        && (reason & ReasonsOfADownload) != 0;

    // Opens the volume ("C:\") and its journal at the current end, so nothing
    // from before is reported. Null, with the reason, when it can't.
    public static UsnVolume? TryOpen(string volume, out string? error)
    {
        var device = @"\\.\" + volume.TrimEnd('\\');
        var handle = CreateFileW(device, GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            handle.Dispose();
            return null;
        }

        if (!TryQuery(handle, out var data, out error))
        {
            handle.Dispose();
            return null;
        }
        return new UsnVolume(volume, handle, data.UsnJournalID, data.NextUsn);
    }

    // The interesting records since the last read, one per file, paths resolved
    // when resolvePaths says so (asked once, only when there are records; the
    // paths are null otherwise). Moves volume.NextUsn on; more is true when the
    // buffer filled up and more records are waiting. Throws IOException when the
    // journal is gone.
    public static List<UsnRecord> Read(UsnVolume volume, Func<bool> resolvePaths, out bool more)
    {
        more = false;
        var input = new ReadUsnJournalDataV0
        {
            StartUsn = volume.NextUsn,
            // CLOSE must be in the mask too, or close records never come back.
            ReasonMask = ReasonsOfADownload | ReasonClose,
            ReturnOnlyOnClose = 1,
            UsnJournalID = volume.JournalId,
        };
        var buffer = volume.Buffer;
        if (!DeviceIoControl(volume.Handle, FsctlReadUsnJournal, ref input, Marshal.SizeOf<ReadUsnJournalDataV0>(),
                buffer, buffer.Length, out var returned, IntPtr.Zero))
        {
            var code = Marshal.GetLastWin32Error();
            var queried = TryQuery(volume.Handle, out var data, out var error);
            if (ShouldResync(code, volume.JournalId, queried ? data.UsnJournalID : null))
            {
                volume.Resynced = $"error {code} ({new Win32Exception(code).Message}), journal {volume.JournalId:X} -> {data.UsnJournalID:X}";
                volume.JournalId = data.UsnJournalID;
                volume.NextUsn = data.NextUsn;
                return new List<UsnRecord>();
            }
            throw new IOException($"error {code} ({new Win32Exception(code).Message}){(queried ? "" : "; " + error)}");
        }

        var raw = Decode(buffer.AsSpan(0, returned), out var next);
        if (returned >= 8) volume.NextUsn = next;
        more = returned > ReadBufferBytes - 1024;

        var result = new List<UsnRecord>();
        var seen = new HashSet<long>();
        bool? resolve = null;
        for (var i = raw.Count - 1; i >= 0; i--)
        {
            var r = raw[i];
            if (!IsInteresting(r.Reason, r.Attributes) || !seen.Add(r.FileId)) continue;
            resolve ??= resolvePaths();
            result.Add(new UsnRecord(r.FileId, resolve.Value ? PathOf(volume, r.FileId) : null, r.Reason));
        }
        result.Reverse();
        return result;
    }

    // After a failed read: jump to the journal's current end only when we fell
    // behind (entries deleted) or the journal was recreated (another ID). Any
    // other error, or a journal that can't be queried, means it can't be read.
    internal static bool ShouldResync(int error, ulong journalId, ulong? currentJournalId) =>
        currentJournalId is { } current && (error == ErrorJournalEntryDeleted || current != journalId);

    internal readonly record struct RawRecord(long FileId, uint Reason, uint Attributes, string Name);

    // The output of FSCTL_READ_USN_JOURNAL: the next USN, then USN_RECORD_V2
    // records. A record that doesn't fit, or another version, ends the list.
    internal static List<RawRecord> Decode(ReadOnlySpan<byte> buffer, out long nextUsn)
    {
        var records = new List<RawRecord>();
        nextUsn = buffer.Length >= 8 ? BinaryPrimitives.ReadInt64LittleEndian(buffer) : 0;
        var offset = 8;
        while (offset + 60 <= buffer.Length)
        {
            var r = buffer[offset..];
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(r);
            if (length < 60 || offset + length > buffer.Length) break;
            if (BinaryPrimitives.ReadUInt16LittleEndian(r[4..]) == 2)
            {
                var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(r[56..]);
                var nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(r[58..]);
                var name = nameOffset + nameLength <= length
                    ? Encoding.Unicode.GetString(r.Slice(nameOffset, nameLength))
                    : "";
                records.Add(new RawRecord(
                    BinaryPrimitives.ReadInt64LittleEndian(r[8..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(r[40..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(r[52..]),
                    name));
            }
            offset += length;
        }
        return records;
    }

    // The file's full path now ("C:\..."), or null when it is gone.
    public static string? PathOf(UsnVolume volume, long fileId)
    {
        var descriptor = new FileIdDescriptor { Size = (uint)Marshal.SizeOf<FileIdDescriptor>(), Type = 0, FileId = fileId };
        using var file = OpenFileById(volume.Handle, ref descriptor, FileReadAttributes,
            FileShareReadWrite | FileShareDelete, IntPtr.Zero, FileFlagBackupSemantics);
        return file.IsInvalid ? null : FinalPathOf(file);
    }

    // The file's ID (as in the journal), or null when it can't be opened.
    public static long? FileIdOf(string path)
    {
        using var file = CreateFileW(path, FileReadAttributes, FileShareReadWrite | FileShareDelete,
            IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (file.IsInvalid || !GetFileInformationByHandle(file, out var info)) return null;
        return ((long)info.FileIndexHigh << 32) | info.FileIndexLow;
    }

    // The text of path:Zone.Identifier, a byte order mark skipped, or null when
    // the file has none (or it can't be read).
    public static string? ReadZoneIdentifier(string path)
    {
        // Most files have no mark: asking first costs one call, where a failed
        // open would cost an exception per file.
        if (!File.Exists(path + ":Zone.Identifier")) return null;
        try
        {
            using var stream = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxZoneIdentifierBytes) return null;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd().TrimStart('\uFEFF');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool TryQuery(SafeFileHandle handle, out UsnJournalDataV0 data, out string? error)
    {
        if (DeviceIoControl(handle, FsctlQueryUsnJournal, IntPtr.Zero, 0, out data,
                Marshal.SizeOf<UsnJournalDataV0>(), out _, IntPtr.Zero))
        {
            error = null;
            return true;
        }
        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        return false;
    }

    private static string? FinalPathOf(SafeFileHandle file)
    {
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(file, buffer, (uint)buffer.Length, 0);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetFinalPathNameByHandleW(file, buffer, (uint)buffer.Length, 0);
        }
        if (length == 0 || length > buffer.Length) return null;

        var path = new string(buffer, 0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return null;
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    private const uint FsctlQueryUsnJournal = 0x000900F4;
    private const uint FsctlReadUsnJournal = 0x000900BB;
    private const uint GenericRead = 0x80000000;
    private const uint FileReadAttributes = 0x80;
    private const uint FileShareReadWrite = 0x1 | 0x2;
    private const uint FileShareDelete = 0x4;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct UsnJournalDataV0
    {
        public ulong UsnJournalID;
        public long FirstUsn;
        public long NextUsn;
        public long LowestValidUsn;
        public long MaxUsn;
        public ulong MaximumSize;
        public ulong AllocationDelta;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReadUsnJournalDataV0
    {
        public long StartUsn;
        public uint ReasonMask;
        public uint ReturnOnlyOnClose;
        public ulong Timeout;
        public ulong BytesToWaitFor;
        public ulong UsnJournalID;
    }

    // FILE_ID_DESCRIPTOR with a 64-bit FileId (the union is 16 bytes).
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct FileIdDescriptor
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public int Type;
        [FieldOffset(8)] public long FileId;
    }

    // FILETIMEs are two DWORDs: 4-byte packing keeps the longs where Windows puts them.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize,
        out UsnJournalDataV0 output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref ReadUsnJournalDataV0 input,
        int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle volumeHint, ref FileIdDescriptor id,
        uint access, uint share, IntPtr security, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, char[] path, uint size, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation info);
}
