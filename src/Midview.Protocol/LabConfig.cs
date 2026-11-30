using System.Buffers.Binary;

namespace Midview.Protocol;

// The lab-configuration panel's state: which of the browser and Windows
// lockdowns the teacher turned on (docs/superpowers/specs/
// 2026-10-08-lab-configuration-design.md). Each is independent; the console
// shows one button each. SavedAt (Unix seconds on the teacher's PC) decides
// between two versions, as AppBlockPolicy and the power schedule do: the
// newest wins, so two teachers' Masters don't keep overwriting each other.
//
// Also the payload of MessageType.SetLabConfig and LabConfigStatus
// (big-endian): format version (1 byte), SavedAt (int64), flags (1 byte).
// LockDesktop took the flags byte's last bit, so "Modo anônimo"
// (ForceIncognito) goes in a second flags byte, in format version 2. Only a
// configuration with it on is written in format 2: without it the payload
// stays format 1, which every Agent, old or new, takes; an Agent from before
// refuses format 2 as a request it doesn't know.
public sealed record LabConfig(
    long SavedAt,
    bool CleanOnExit,
    bool Lockdown,
    bool BlockDownloads,
    bool ForceGuest,
    bool Adblock,
    bool BlockEdge,
    bool LockTaskbar,
    bool LockDesktop = false,
    bool ForceIncognito = false)
{
    public const byte FormatVersion = 1;
    private const int PayloadLength = 10;

    // Format 2: the same, and a second flags byte (Flag2).
    public const byte FormatVersionWithMore = 2;
    private const int PayloadLengthWithMore = 11;

    // One bit per lockdown, in the flags byte.
    [Flags]
    private enum Flag : byte
    {
        CleanOnExit = 1,
        Lockdown = 2,
        BlockDownloads = 4,
        ForceGuest = 8,
        Adblock = 16,
        BlockEdge = 32,
        LockTaskbar = 64,
        LockDesktop = 128,
    }

    private const Flag KnownFlags =
        Flag.CleanOnExit | Flag.Lockdown | Flag.BlockDownloads | Flag.ForceGuest
        | Flag.Adblock | Flag.BlockEdge | Flag.LockTaskbar | Flag.LockDesktop;

    // The second flags byte, format 2 only.
    [Flags]
    private enum Flag2 : byte
    {
        ForceIncognito = 1,
    }

    private const Flag2 KnownFlags2 = Flag2.ForceIncognito;

    // Nothing on: the default, and what a reset leaves.
    public static LabConfig Off(long savedAt) => new(savedAt, false, false, false, false, false, false, false);

    public bool IsAnyOn =>
        CleanOnExit || Lockdown || BlockDownloads || ForceGuest || Adblock || BlockEdge || LockTaskbar || LockDesktop
        || ForceIncognito;

    public byte[] Encode()
    {
        var more = Flags2();
        var buffer = new byte[more == 0 ? PayloadLength : PayloadLengthWithMore];
        buffer[0] = more == 0 ? FormatVersion : FormatVersionWithMore;
        BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(1), SavedAt);
        buffer[9] = (byte)Flags();
        if (more != 0)
        {
            buffer[10] = (byte)more;
        }
        return buffer;
    }

    public static bool TryDecode(byte[] payload, out LabConfig config)
    {
        config = Off(0);
        var formatOne = payload.Length == PayloadLength && payload[0] == FormatVersion;
        var formatTwo = payload.Length == PayloadLengthWithMore && payload[0] == FormatVersionWithMore;
        if (!formatOne && !formatTwo)
        {
            return false;
        }

        var flags = (Flag)payload[9];
        var flags2 = formatTwo ? (Flag2)payload[10] : 0;
        if ((flags & ~KnownFlags) != 0 || (flags2 & ~KnownFlags2) != 0)
        {
            // A bit this version doesn't know: a newer Master against an
            // older Agent shouldn't apply a half-understood policy.
            return false;
        }

        var savedAt = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(1));
        config = new LabConfig(
            savedAt,
            flags.HasFlag(Flag.CleanOnExit),
            flags.HasFlag(Flag.Lockdown),
            flags.HasFlag(Flag.BlockDownloads),
            flags.HasFlag(Flag.ForceGuest),
            flags.HasFlag(Flag.Adblock),
            flags.HasFlag(Flag.BlockEdge),
            flags.HasFlag(Flag.LockTaskbar),
            flags.HasFlag(Flag.LockDesktop),
            flags2.HasFlag(Flag2.ForceIncognito));
        return true;
    }

    // Same lockdowns on, in any SavedAt.
    public bool SameLockdownsAs(LabConfig other) => Flags() == other.Flags() && Flags2() == other.Flags2();

    private Flag2 Flags2() => ForceIncognito ? Flag2.ForceIncognito : 0;

    private Flag Flags()
    {
        var flags = default(Flag);
        if (CleanOnExit) flags |= Flag.CleanOnExit;
        if (Lockdown) flags |= Flag.Lockdown;
        if (BlockDownloads) flags |= Flag.BlockDownloads;
        if (ForceGuest) flags |= Flag.ForceGuest;
        if (Adblock) flags |= Flag.Adblock;
        if (BlockEdge) flags |= Flag.BlockEdge;
        if (LockTaskbar) flags |= Flag.LockTaskbar;
        if (LockDesktop) flags |= Flag.LockDesktop;
        return flags;
    }
}
