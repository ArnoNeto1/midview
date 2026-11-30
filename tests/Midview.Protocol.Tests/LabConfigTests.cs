using Midview.Protocol;
using Xunit;

public class LabConfigTests
{
    [Fact]
    public void EncodeThenDecode_AllOn_RoundTrips()
    {
        var config = new LabConfig(1739000000, true, true, true, true, true, true, true);

        Assert.True(LabConfig.TryDecode(config.Encode(), out var decoded));
        Assert.Equal(config, decoded);
        Assert.True(decoded.IsAnyOn);
    }

    [Fact]
    public void EncodeThenDecode_Off_RoundTrips()
    {
        var off = LabConfig.Off(42);

        Assert.True(LabConfig.TryDecode(off.Encode(), out var decoded));
        Assert.Equal(off, decoded);
        Assert.False(decoded.IsAnyOn);
    }

    [Fact]
    public void EncodeThenDecode_OneFlag_KeepsOnlyThatFlag()
    {
        var config = LabConfig.Off(7) with { BlockEdge = true };

        Assert.True(LabConfig.TryDecode(config.Encode(), out var decoded));
        Assert.True(decoded.BlockEdge);
        Assert.False(decoded.Lockdown);
        Assert.Equal(7, decoded.SavedAt);
    }

    [Theory]
    [InlineData(0)]   // empty
    [InlineData(9)]   // one byte short
    [InlineData(11)]  // one byte long
    public void Decode_WrongLength_IsFalse(int length)
    {
        Assert.False(LabConfig.TryDecode(new byte[length], out _));
    }

    [Fact]
    public void Decode_WrongFormatVersion_IsFalse()
    {
        var payload = LabConfig.Off(1).Encode();
        payload[0] = 2;

        Assert.False(LabConfig.TryDecode(payload, out _));
    }

    [Fact]
    public void EncodeThenDecode_AllOnWithTheDesktopLock_RoundTrips()
    {
        var config = new LabConfig(1739000000, true, true, true, true, true, true, true, LockDesktop: true);

        Assert.True(LabConfig.TryDecode(config.Encode(), out var decoded));
        Assert.Equal(config, decoded);
        Assert.Equal(0xFF, config.Encode()[9]);
    }

    // The last bit of the flags byte (128): an Agent from before refuses it as
    // a bit it doesn't know, rather than applying the rest without it.
    [Fact]
    public void TheDesktopLock_IsTheLastFlagBit()
    {
        var config = LabConfig.Off(1) with { LockDesktop = true };

        Assert.Equal(0b1000_0000, config.Encode()[9]);
        Assert.True(config.IsAnyOn);
        Assert.True(LabConfig.TryDecode(config.Encode(), out var decoded));
        Assert.True(decoded.LockDesktop);
        Assert.False(decoded.LockTaskbar);
    }

    // "Modo anônimo" no longer fits the flags byte: it goes in a second one,
    // in format 2, which an Agent from before refuses as a request it
    // doesn't know ("Midview antigo nesta máquina").
    [Fact]
    public void Incognito_GoesInTheNewFormat_AndRoundTrips()
    {
        var config = new LabConfig(1739000000, true, true, true, false, true, true, true, LockDesktop: true, ForceIncognito: true);

        var payload = config.Encode();

        Assert.Equal(11, payload.Length);
        Assert.Equal(2, payload[0]);
        Assert.True(LabConfig.TryDecode(payload, out var decoded));
        Assert.Equal(config, decoded);
        Assert.True((LabConfig.Off(1) with { ForceIncognito = true }).IsAnyOn);
    }

    // Without it, nothing changes on the wire: every Agent, old or new, takes it.
    [Fact]
    public void WithoutIncognito_StaysTheOldFormat()
    {
        var payload = new LabConfig(1739000000, true, true, true, true, true, true, true, LockDesktop: true).Encode();

        Assert.Equal(10, payload.Length);
        Assert.Equal(1, payload[0]);
    }

    [Fact]
    public void NewFormat_WithABitItDoesntKnow_IsRefused()
    {
        var payload = (LabConfig.Off(1) with { ForceIncognito = true }).Encode();
        payload[10] |= 0b10;

        Assert.False(LabConfig.TryDecode(payload, out _));
    }

    [Fact]
    public void SameLockdownsAs_SeesIncognito() =>
        Assert.False(LabConfig.Off(1).SameLockdownsAs(LabConfig.Off(1) with { ForceIncognito = true }));

    [Fact]
    public void SameLockdownsAs_IgnoresSavedAt()
    {
        var a = new LabConfig(100, true, false, true, false, false, false, false);
        var b = new LabConfig(999, true, false, true, false, false, false, false);
        var c = b with { ForceGuest = true };

        Assert.True(a.SameLockdownsAs(b));
        Assert.False(a.SameLockdownsAs(c));
        Assert.False(a.SameLockdownsAs(b with { LockDesktop = true }));
    }
}
