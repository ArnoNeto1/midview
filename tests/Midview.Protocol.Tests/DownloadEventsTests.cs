using Midview.Protocol;
using Xunit;

public class DownloadEventsTests
{
    private static readonly DateTime Time = new(2026, 12, 9, 14, 30, 5, DateTimeKind.Utc);

    private static DownloadEvent[] TwoEvents() =>
    [
        new(1, "aula.zip", @"C:\Users\aluno\Downloads", "Downloads", 1_234_567, "https://escola.example/aula", Time, "aluno"),
        new(2, "relatório ção.pdf", @"D:\Turma", null, 0, null, Time.AddMinutes(3), "maria"),
    ];

    [Fact]
    public void RoundTripsABatchWithNullSiteAndLabel()
    {
        var batch = TwoEvents();

        Assert.True(DownloadEvents.TryDecode(DownloadEvents.Encode(batch), out var decoded));

        Assert.Equal(batch, decoded);
        Assert.Null(decoded[1].Site);
        Assert.Null(decoded[1].FolderLabel);
    }

    [Fact]
    public void EmptyBatchRoundTrips()
    {
        Assert.True(DownloadEvents.TryDecode(DownloadEvents.Encode(Array.Empty<DownloadEvent>()), out var decoded));

        Assert.Empty(decoded);
    }

    [Fact]
    public void TruncatedPayloadIsRefusedNotThrown()
    {
        var payload = DownloadEvents.Encode(TwoEvents());

        for (var length = 0; length < payload.Length; length++)
        {
            Assert.False(DownloadEvents.TryDecode(payload[..length], out _), $"prefix of {length} bytes");
        }
    }

    [Fact]
    public void UnknownVersionIsRefused()
    {
        var payload = DownloadEvents.Encode(TwoEvents());
        payload[0] = 2;

        Assert.False(DownloadEvents.TryDecode(payload, out _));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    public void SinceRoundTrips(long lastSeen)
    {
        Assert.True(DownloadEvents.TryDecodeSince(DownloadEvents.EncodeSince(lastSeen), out var decoded));

        Assert.Equal(lastSeen, decoded);
    }
}
