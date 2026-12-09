using System.Text;

namespace Midview.Protocol;

// A file a student downloaded, as an Agent tells the teacher's Master. Seq is
// the Agent's own running number for the event (the Master asks "after this
// one" when it reconnects); Folder is where the file was saved, FolderLabel a
// friendly name for it (null: none), Site where it came from (null: unknown),
// TimeUtc when it finished (UTC), User the Windows account that saved it.
public sealed record DownloadEvent(
    long Seq, string FileName, string Folder, string? FolderLabel, long Size, string? Site, DateTime TimeUtc, string User);

// What WatchDownloads and DownloadEvents carry (big-endian).
//
// A since payload (WatchDownloads): format version (1 byte), the last event
// number the Master has (int64).
//
// A batch (DownloadEvents): format version (1 byte), event count (uint16),
// then per event: seq (int64), file name, folder, folder label, site (each a
// uint16 byte length then UTF-8; 0xFFFF is null), size (int64), time (int64
// UTC ticks), user (as the other strings, never null).
public static class DownloadEvents
{
    public const byte FormatVersion = 1;

    // The length that stands for a null string.
    private const int NullLength = 0xFFFF;

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static byte[] EncodeSince(long lastSeen)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(FormatVersion);
        ClassHomeWire.PutInt64(stream, lastSeen);
        return stream.ToArray();
    }

    public static bool TryDecodeSince(byte[] payload, out long lastSeen)
    {
        lastSeen = 0;
        var position = 0;
        return payload.Length > 0
            && payload[position++] == FormatVersion
            && ClassHomeWire.TryInt64(payload, ref position, out lastSeen)
            && position == payload.Length;
    }

    public static byte[] Encode(IReadOnlyList<DownloadEvent> batch)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(FormatVersion);
        ClassHomeWire.PutUInt16(stream, batch.Count);
        foreach (var item in batch)
        {
            ClassHomeWire.PutInt64(stream, item.Seq);
            PutText(stream, item.FileName);
            PutText(stream, item.Folder);
            PutText(stream, item.FolderLabel);
            PutText(stream, item.Site);
            ClassHomeWire.PutInt64(stream, item.Size);
            ClassHomeWire.PutInt64(stream, item.TimeUtc.Ticks);
            PutText(stream, item.User);
        }

        return stream.ToArray();
    }

    // False for a payload that isn't a batch (wrong version, cut short, bad
    // text, bytes left over); never throws.
    public static bool TryDecode(byte[] payload, out IReadOnlyList<DownloadEvent> batch)
    {
        batch = Array.Empty<DownloadEvent>();
        if (payload.Length == 0 || payload[0] != FormatVersion)
        {
            return false;
        }

        var position = 1;
        if (!ClassHomeWire.TryUInt16(payload, ref position, out var count))
        {
            return false;
        }

        var items = new List<DownloadEvent>();
        for (var i = 0; i < count; i++)
        {
            if (!ClassHomeWire.TryInt64(payload, ref position, out var seq)
                || !TryText(payload, ref position, out var fileName)
                || !TryText(payload, ref position, out var folder)
                || !TryText(payload, ref position, out var label)
                || !TryText(payload, ref position, out var site)
                || !ClassHomeWire.TryInt64(payload, ref position, out var size)
                || !ClassHomeWire.TryInt64(payload, ref position, out var ticks)
                || !TryText(payload, ref position, out var user)
                || fileName is null || folder is null || user is null
                || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
            {
                return false;
            }

            items.Add(new DownloadEvent(seq, fileName, folder, label, size, site, new DateTime(ticks, DateTimeKind.Utc), user));
        }

        if (position != payload.Length)
        {
            return false;
        }

        batch = items;
        return true;
    }

    private static void PutText(Stream stream, string? text)
    {
        if (text is null)
        {
            ClassHomeWire.PutUInt16(stream, NullLength);
            return;
        }

        var bytes = StrictUtf8.GetBytes(text);
        if (bytes.Length >= NullLength)
        {
            throw new InvalidOperationException("A download event text is too long to send.");
        }

        ClassHomeWire.PutUInt16(stream, bytes.Length);
        stream.Write(bytes);
    }

    private static bool TryText(byte[] payload, ref int position, out string? text)
    {
        text = null;
        var peek = position;
        if (ClassHomeWire.TryUInt16(payload, ref peek, out var length) && length == NullLength)
        {
            position = peek;
            return true;
        }

        if (!ClassHomeWire.TryText(payload, ref position, out var value))
        {
            return false;
        }

        text = value;
        return true;
    }
}
