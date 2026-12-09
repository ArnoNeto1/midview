using System.IO;
using Midview.Master;
using Midview.Protocol;
using Xunit;

// Which download notices are on screen (DownloadNotices): at most three, one
// per machine, grouped, gone after a while, none for a backlog.
public class DownloadNoticesTests
{
    private static readonly DateTime Start = new(2026, 12, 9, 17, 0, 0, DateTimeKind.Utc);

    private DateTime _now = Start;
    private readonly List<string> _log = new();
    private readonly DownloadNotices _notices;

    public DownloadNoticesTests()
    {
        _notices = new DownloadNotices(
            show: n => _log.Add($"show {n.Machine}: {n.Title}"),
            update: n => _log.Add($"update {n.Machine}: {n.Title}"),
            hide: n => _log.Add($"hide {n.Machine}"),
            now: () => _now);
    }

    private static DownloadEvent Event(long seq, string file = "jogo.exe") =>
        new(seq, file, @"C:\Users\a\Desktop", "Área de Trabalho", 100, "site.com", Start, "aluno");

    [Fact]
    public void AFourthMachineWaitsUntilOneHides()
    {
        _notices.Arrived("A", [Event(1)], live: true);
        _notices.Arrived("B", [Event(1)], live: true);
        _notices.Arrived("C", [Event(1)], live: true);
        _now = Start.AddSeconds(2);
        _notices.Arrived("D", [Event(1)], live: true);

        Assert.Equal(["show A: A baixou jogo.exe", "show B: B baixou jogo.exe", "show C: C baixou jogo.exe"], _log);

        // A's time is up: D takes its place.
        _now = Start + DownloadNotices.DisplayTime;
        _notices.Tick();

        Assert.Equal(["hide A", "hide B", "hide C", "show D: D baixou jogo.exe"], _log.Skip(3));
    }

    [Fact]
    public void ANoticeClosedByTheTeacherLetsTheNextIn()
    {
        foreach (var machine in new[] { "A", "B", "C", "D" })
        {
            _notices.Arrived(machine, [Event(1)], live: true);
        }

        _notices.Dismiss("B");

        Assert.Equal(["hide B", "show D: D baixou jogo.exe"], _log.Skip(3));
    }

    // The rest stays only in the list: a notice that waited its whole time
    // away is never shown late.
    [Fact]
    public void AWaitingNoticeTooOldIsDropped()
    {
        foreach (var machine in new[] { "A", "B", "C", "D" })
        {
            _notices.Arrived(machine, [Event(1)], live: true);
        }

        _now = Start.AddSeconds(5);
        _notices.Hold("A", true);
        _notices.Hold("B", true);
        _notices.Hold("C", true);
        _now = Start.AddSeconds(30);
        _notices.Tick();
        _notices.Dismiss("A");

        Assert.Equal(["hide A"], _log.Skip(3));
    }

    [Fact]
    public void TheSameMachineUpdatesItsNotice()
    {
        _notices.Arrived("A", [Event(1)], live: true);
        _now = Start.AddSeconds(5);
        _notices.Arrived("A", [Event(2, "b.zip"), Event(3, "c.pdf")], live: true);

        Assert.Equal(["show A: A baixou jogo.exe", "update A: A baixou 3 arquivos"], _log);

        // Its time starts again with the news.
        _now = Start.AddSeconds(9);
        _notices.Tick();
        Assert.Equal(2, _log.Count);
        _now = Start.AddSeconds(5) + DownloadNotices.DisplayTime;
        _notices.Tick();
        Assert.Equal("hide A", _log[^1]);
    }

    [Fact]
    public void TheMouseOverANoticeKeepsIt()
    {
        _notices.Arrived("A", [Event(1)], live: true);
        _notices.Hold("A", true);
        _now = Start.AddMinutes(1);
        _notices.Tick();
        Assert.Single(_log);

        // Let go: a full time again from then.
        _notices.Hold("A", false);
        _now = Start.AddMinutes(1).AddSeconds(7);
        _notices.Tick();
        Assert.Single(_log);
        _now = Start.AddMinutes(1) + DownloadNotices.DisplayTime;
        _notices.Tick();
        Assert.Equal("hide A", _log[^1]);
    }

    [Fact]
    public void BacklogShowsNoNotice()
    {
        _notices.Arrived("A", [Event(1), Event(2)], live: false);

        Assert.Empty(_log);
    }

    [Fact]
    public void NoEventsShowNothing()
    {
        _notices.Arrived("A", [], live: true);

        Assert.Empty(_log);
    }

    // As MainWindow does: the list (DownloadDay) keeps every download, the
    // notice only those the setting lets through (DownloadText.Alerts).
    [Theory]
    [InlineData(DownloadAlerts.Off, 0)]
    [InlineData(DownloadAlerts.ProgramsOnly, 1)]
    [InlineData(DownloadAlerts.All, 2)]
    public void SettingOffShowsNothingButTheListGetsIt(DownloadAlerts setting, int noticed)
    {
        var path = Path.Combine(Path.GetTempPath(), $"downloads-{Guid.NewGuid():N}.json");
        try
        {
            var day = new DownloadDay(path, () => new DateTime(2026, 12, 9, 14, 0, 0));
            var added = day.Add("A", [Event(1, "jogo.exe"), Event(2, "trabalho.pdf")]);
            var alerting = added.Select(a => a.Event).Where(e => DownloadText.Alerts(e, setting)).ToList();

            _notices.Arrived("A", alerting, live: true);

            Assert.Equal(2, day.All.Count);
            Assert.Equal(noticed, day.Unseen("A", e => DownloadText.Alerts(e, setting)));
            Assert.Equal(noticed == 0 ? 0 : 1, _log.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
