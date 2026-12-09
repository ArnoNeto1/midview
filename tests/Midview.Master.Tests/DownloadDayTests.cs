using System.IO;
using Midview.Master;
using Midview.Protocol;
using Xunit;

public class DownloadDayTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "midview-dl-day-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 9, 10, 0, 0);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string FilePath => Path.Combine(_folder, "downloads-hoje.json");

    private DownloadDay Open() => new(FilePath, () => _now);

    private static DownloadEvent Event(long seq, string file = "a.pdf") =>
        new(seq, file, @"C:\Users\aluno\Downloads", "Downloads", 1234, "example.com", new DateTime(2026, 12, 9, 13, 0, 0, DateTimeKind.Utc), "aluno");

    [Fact]
    public void AddReturnsOnlyNew()
    {
        var day = Open();

        var first = day.Add("PC-1", new[] { Event(1), Event(2) });
        var again = day.Add("PC-1", new[] { Event(2), Event(3) });

        Assert.Equal(new long[] { 1, 2 }, first.Select(e => e.Event.Seq));
        Assert.Equal(new long[] { 3 }, again.Select(e => e.Event.Seq));
        Assert.All(again, e => Assert.Equal("PC-1", e.Machine));
        Assert.Equal(3, day.LastSeen("PC-1"));
        Assert.Equal(0, day.LastSeen("PC-2"));
        Assert.Equal(3, day.All.Count);
    }

    [Fact]
    public void ReopenedTheSameDayKeepsEventsAndNumbers()
    {
        Open().Add("PC-1", new[] { Event(1, "x.pdf"), Event(2) });

        _now = _now.AddHours(5);
        var reopened = Open();

        Assert.Equal(2, reopened.LastSeen("PC-1"));
        Assert.Equal(2, reopened.All.Count);
        Assert.Equal(event1(), reopened.All[0].Event);
        Assert.Empty(reopened.Add("PC-1", new[] { Event(2) }));

        static DownloadEvent event1() => Event(1, "x.pdf");
    }

    [Fact]
    public void NextDayStartsEmptyButKeepsNumbers()
    {
        var day = Open();
        day.Add("PC-1", new[] { Event(1), Event(2) });

        _now = _now.AddDays(1);

        Assert.Empty(day.All);
        Assert.Equal(2, day.LastSeen("PC-1"));
        Assert.Equal(0, day.Unseen("PC-1"));
        Assert.Empty(day.Add("PC-1", new[] { Event(2) }));
        Assert.Equal(new long[] { 3 }, day.Add("PC-1", new[] { Event(3) }).Select(e => e.Event.Seq));

        var reopened = Open();
        Assert.Equal(3, reopened.LastSeen("PC-1"));
        Assert.Single(reopened.All);
    }

    [Fact]
    public void UnseenCountsUntilMarkSeen()
    {
        var day = Open();
        day.Add("PC-1", new[] { Event(1), Event(2) });
        day.Add("PC-2", new[] { Event(1) });
        Assert.Equal(2, day.Unseen("PC-1"));
        Assert.Equal(1, day.Unseen("PC-2"));

        day.MarkSeen();
        Assert.Equal(0, day.Unseen("PC-1"));
        Assert.Equal(0, day.Unseen("PC-2"));

        day.Add("PC-1", new[] { Event(3) });
        Assert.Equal(1, day.Unseen("PC-1"));
        Assert.Equal(0, day.Unseen("PC-2"));
        Assert.Equal(0, Open().Unseen("PC-2"));
    }

    [Fact]
    public void ACorruptFileStartsEmptyAndAnUnwritableOneDoesNotThrow()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");
        var day = Open();
        Assert.Empty(day.All);

        // The file's place taken by a directory: writing fails, memory carries on.
        File.Delete(FilePath);
        Directory.CreateDirectory(FilePath);
        var added = day.Add("PC-1", new[] { Event(1) });

        Assert.Single(added);
        Assert.Equal(1, day.LastSeen("PC-1"));
        Assert.Single(day.All);
    }

    [Fact]
    public void EmptyEntriesInTheFileAreLeftOut()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath,
            "{\"Day\":\"2026-12-09\",\"LastSeen\":{\"PC-1\":2},\"Shown\":{},\"Events\":[null,{\"Machine\":\"PC-1\",\"Event\":null}]}");

        var day = Open();

        Assert.Empty(day.All);
        Assert.Equal(0, day.Unseen("PC-1"));
        Assert.Equal(2, day.LastSeen("PC-1"));
    }

    [Fact]
    public void TheDayIsWrittenTheSameWhateverTheCulture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // A Hijri calendar would write another year.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");
            Open().Add("PC-1", new[] { Event(1) });
            Assert.Contains("\"Day\":\"2026-12-09\"", File.ReadAllText(FilePath));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }
}
