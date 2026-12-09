using Midview.Agent;
using Xunit;

public class DownloadLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dl-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 9, 10, 0, 0);
    private string Path_ => Path.Combine(_dir, "downloads.json");

    public DownloadLogTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private DownloadLog Make() => new(Path_, () => _now);

    private static DownloadCandidate C(string name = "a.exe", string? url = "https://x.com/a.exe") =>
        new(name, @"C:\Users\a\Downloads", "Downloads", "x.com", url);

    [Fact]
    public void NumbersGrowFromOne()
    {
        var log = Make();
        Assert.Equal(1, log.Add(C("a"), 1, 10, "u")!.Seq);
        Assert.Equal(2, log.Add(C("b", "https://x.com/b"), 2, 10, "u")!.Seq);
    }

    [Fact]
    public void SinceReturnsOnlyLater()
    {
        var log = Make();
        log.Add(C("a"), 1, 10, "u");
        log.Add(C("b", "https://x.com/b"), 2, 10, "u");
        var later = log.Since(1);
        Assert.Single(later);
        Assert.Equal("b", later[0].FileName);
    }

    [Fact]
    public void SameFileIdIsAddedOnce()
    {
        var log = Make();
        Assert.NotNull(log.Add(C("a.crdownload"), 7, 5, "u"));
        Assert.Null(log.Add(C("a.exe"), 7, 500, "u"));
    }

    [Fact]
    public void SameHostUrlNameAndSizeSameDayIsACopy()
    {
        var log = Make();
        Assert.NotNull(log.Add(C(), 1, 10, "u"));
        Assert.Null(log.Add(C(), 2, 10, "u"));
        Assert.NotNull(log.Add(C(), 3, 11, "u"));
    }

    [Fact]
    public void NullHostUrlIsNotTreatedAsACopy()
    {
        var log = Make();
        Assert.NotNull(log.Add(C(url: null), 1, 10, "u"));
        Assert.NotNull(log.Add(C(url: null), 2, 10, "u"));
    }

    [Fact]
    public void KeepsOnlyTodayAndAtMost500()
    {
        var log = Make();
        for (var i = 1; i <= DownloadLog.MaxEvents + 1; i++)
            log.Add(C("f" + i, null), i, 1, "u");
        var all = log.Since(0);
        Assert.Equal(DownloadLog.MaxEvents, all.Count);
        Assert.Equal(2, all[0].Seq);

        _now = _now.AddDays(1);
        Assert.Empty(log.Since(0));
    }

    [Fact]
    public void SequenceKeepsGrowingAcrossDaysAndRestarts()
    {
        var first = Make();
        first.Add(C("a", null), 1, 1, "u");
        var last = first.Add(C("b", null), 2, 1, "u")!.Seq;

        _now = _now.AddDays(1);
        var second = Make();
        Assert.Empty(second.Since(0));
        var next = second.Add(C("c", null), 1, 1, "u")!;
        Assert.Equal(last + 1, next.Seq);
        Assert.Equal(new[] { next.Seq }, second.Since(last).Select(e => e.Seq));

        var third = Make();
        Assert.Equal(next.Seq + 1, third.Add(C("d", null), 9, 1, "u")!.Seq);
    }

    [Fact]
    public void CorruptFileStartsEmptyButNeverReusesNumbers()
    {
        File.WriteAllText(Path_, "{\"LastSeq\": 41, \"Entries\": [ broken");
        var log = Make();
        Assert.Empty(log.Since(0));
        Assert.Equal(42, log.Add(C("a", null), 1, 1, "u")!.Seq);

        File.WriteAllText(Path_, "not json at all");
        var floor = DateTime.UtcNow.Ticks / 10_000_000;
        var log2 = Make();
        Assert.True(log2.Add(C("b", null), 1, 1, "u")!.Seq > floor - 5);
    }

    [Fact]
    public void AddedFiresOncePerNewEvent()
    {
        var log = Make();
        var seen = new List<long>();
        log.Added += e => { seen.Add(e.Seq); log.Since(0); };
        log.Add(C("a"), 1, 1, "u");
        log.Add(C("a"), 1, 1, "u");
        Assert.Equal(new long[] { 1 }, seen);
    }

    [Fact]
    public void LockedFileOnLoadNeverRestartsAtOne()
    {
        File.WriteAllText(Path_, "{\"LastSeq\": 41, \"Entries\": []}");
        var logged = new List<string>();
        using var held = new FileStream(Path_, FileMode.Open, FileAccess.Read, FileShare.None);
        var log = new DownloadLog(Path_, () => _now, logged.Add);
        var floor = DateTime.UtcNow.Ticks / 10_000_000;
        Assert.True(log.Add(C("a", null), 1, 1, "u")!.Seq > floor - 5);
        Assert.NotEmpty(logged);
    }

    [Fact]
    public void SaveFailureKeepsNumberingAndLogsOnce()
    {
        Directory.CreateDirectory(Path_); // the log path is a directory: every save fails
        var logged = new List<string>();
        var log = new DownloadLog(Path_, () => _now, logged.Add);
        Assert.Equal(1, log.Add(C("a", null), 1, 1, "u")!.Seq);
        Assert.Equal(2, log.Add(C("b", null), 2, 1, "u")!.Seq);
        Assert.Equal(2, log.Since(0).Count);
        Assert.Single(logged.Where(l => l.Contains("not saved")));
    }
}
