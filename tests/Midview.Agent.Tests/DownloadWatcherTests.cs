using System.Buffers.Binary;
using System.Text;
using Midview.Agent;
using Midview.Protocol;
using Xunit;

public class DownloadWatcherTests : IDisposable
{
    private const string Mark = "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://s.test/x.exe\r\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "dw-" + Guid.NewGuid().ToString("N"));
    private readonly string _profile;
    private readonly DownloadLog _log;
    private readonly List<string> _warnings = new();
    private DownloadWatcher? _watcher;

    public DownloadWatcherTests()
    {
        _profile = Path.Combine(_root, "profile");
        Directory.CreateDirectory(Path.Combine(_profile, "Downloads"));
        Directory.CreateDirectory(Path.Combine(_profile, "Desktop"));
        Directory.CreateDirectory(Path.Combine(_root, "state"));
        _log = new DownloadLog(Path.Combine(_root, "state", "downloads.json"), () => DateTime.Now);
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Downloads => Path.Combine(_profile, "Downloads");

    private StudentFolders Folders => new(
        Path.Combine(_profile, "Desktop"), Downloads, Path.Combine(_profile, "Documents"), null);

    private void StartOn(params string[] volumes)
    {
        _watcher = new DownloadWatcher(_log, () => ("aluno", Folders), volumes, m => { lock (_warnings) _warnings.Add(m); });
        _watcher.Start();
    }

    private void StartOnTheTempVolume() => StartOn(ProfileVolume);

    private string ProfileVolume => Path.GetPathRoot(_root)!;

    // Every journal fails to open, as on a volume without one.
    private void StartWithNoJournalOn(params string[] volumes)
    {
        _watcher = new DownloadWatcher(_log, () => ("aluno", Folders), volumes,
            m => { lock (_warnings) _warnings.Add(m); },
            (string volume, out string? error) => { error = "no journal"; return null; });
        _watcher.Start();
    }

    // Only events from this test's folder: on a real volume other files may come by.
    private List<DownloadEvent> Mine() =>
        _log.Since(0).Where(e => e.Folder.StartsWith(_root, StringComparison.OrdinalIgnoreCase)).ToList();

    private List<DownloadEvent> WaitFor(int count, int ms = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until && Mine().Count < count) Thread.Sleep(100);
        return Mine();
    }

    private static void WriteDownload(string path)
    {
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        File.WriteAllText(path + ":Zone.Identifier", Mark);
    }

    [AdministratorFact]
    public void AFileWithAnInternetMarkIsLoggedWithin5Seconds()
    {
        StartOnTheTempVolume();
        WriteDownload(Path.Combine(Downloads, "x.exe"));

        var events = WaitFor(1);
        var ev = Assert.Single(events);
        Assert.Equal("x.exe", ev.FileName);
        Assert.Equal("s.test", ev.Site);
        Assert.Equal("Downloads", ev.FolderLabel);
        Assert.Equal("aluno", ev.User);
        Assert.Equal(4, ev.Size);
    }

    [AdministratorFact]
    public void TheCrdownloadRenamedIsOneEventWithTheFinalName()
    {
        StartOnTheTempVolume();
        var partial = Path.Combine(Downloads, "y.exe.crdownload");
        WriteDownload(partial);
        File.Move(partial, Path.Combine(Downloads, "y.exe"));

        WaitFor(2, 3000);
        var ev = Assert.Single(Mine());
        Assert.Equal("y.exe", ev.FileName);
    }

    [AdministratorFact]
    public void AFileWithoutMarkIsNotLogged()
    {
        StartOnTheTempVolume();
        File.WriteAllBytes(Path.Combine(Downloads, "plain.exe"), new byte[] { 1 });
        WriteDownload(Path.Combine(Downloads, "marked.exe"));

        WaitFor(2, 3000);
        var ev = Assert.Single(Mine());
        Assert.Equal("marked.exe", ev.FileName);
    }

    [AdministratorFact]
    public void ACopyOfADownloadIsNotLoggedAgain()
    {
        StartOnTheTempVolume();
        var original = Path.Combine(Downloads, "z.exe");
        WriteDownload(original);
        Assert.Single(WaitFor(1));

        File.Copy(original, Path.Combine(_profile, "Desktop", "z.exe"));

        WaitFor(2, 3000);
        var ev = Assert.Single(Mine());
        Assert.Equal(Downloads, ev.Folder);
    }

    [Fact]
    public void FallbackWatcherLogsInTheProfileWhenTheJournalCantOpen()
    {
        StartWithNoJournalOn(ProfileVolume);
        Thread.Sleep(300);
        WriteDownload(Path.Combine(Downloads, "f.exe"));

        var ev = Assert.Single(WaitFor(1));
        Assert.Equal("f.exe", ev.FileName);
        Assert.Equal("s.test", ev.Site);
        lock (_warnings) Assert.Single(_warnings, w => w.Contains(ProfileVolume, StringComparison.Ordinal));
    }

    [Fact]
    public void FallbackWatcherIgnoresAFileWithoutMark()
    {
        StartWithNoJournalOn(ProfileVolume);
        Thread.Sleep(300);
        File.WriteAllBytes(Path.Combine(Downloads, "plain.exe"), new byte[] { 1 });

        Assert.Empty(WaitFor(1, 2000));
    }

    [Fact]
    public void NoFallbackWhenOnlyAnotherVolumeHasNoJournal()
    {
        StartWithNoJournalOn(@"NoSuchVolume:\");
        Thread.Sleep(300);
        WriteDownload(Path.Combine(Downloads, "g.exe"));

        Assert.Empty(WaitFor(1, 2000));
        lock (_warnings) Assert.Single(_warnings, w => w.Contains("NoSuchVolume", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1181, 5ul, 5ul, true)]    // fell behind: entries deleted
    [InlineData(87, 5ul, 6ul, true)]      // journal recreated: another ID
    [InlineData(87, 5ul, 5ul, false)]     // a wrong request: can't be read
    [InlineData(1, 5ul, 5ul, false)]      // ERROR_INVALID_FUNCTION
    [InlineData(5, 5ul, 5ul, false)]      // access denied
    [InlineData(1181, 5ul, null, false)]  // the journal can't even be queried
    public void AFailedReadSkipsAheadOnlyWhenBehindOrRecreated(int error, ulong id, ulong? current, bool expected) =>
        Assert.Equal(expected, UsnJournal.ShouldResync(error, id, current));

    [Theory]
    [InlineData(UsnJournal.ReasonClose | UsnJournal.ReasonNamedDataExtend, true)]
    [InlineData(UsnJournal.ReasonClose | UsnJournal.ReasonNamedDataOverwrite, true)]
    [InlineData(UsnJournal.ReasonClose | UsnJournal.ReasonStreamChange, true)]
    [InlineData(UsnJournal.ReasonClose | UsnJournal.ReasonRenameNewName, true)]
    [InlineData(UsnJournal.ReasonNamedDataExtend, false)]
    [InlineData(UsnJournal.ReasonClose, false)]
    [InlineData(UsnJournal.ReasonClose | 0x00000002u /* DATA_EXTEND */, false)]
    public void OnlyAClosedFileWithANewStreamOrNameIsInteresting(uint reason, bool expected) =>
        Assert.Equal(expected, UsnJournal.IsInteresting(reason, attributes: 0));

    [Fact]
    public void ADirectoryIsNeverInteresting() =>
        Assert.False(UsnJournal.IsInteresting(UsnJournal.ReasonClose | UsnJournal.ReasonRenameNewName, attributes: 0x10));

    [Fact]
    public void DecodeReadsTheNextUsnAndEachRecord()
    {
        var buffer = new byte[8 + 2 * 72];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, 9999);
        WriteRecord(buffer.AsSpan(8), fileId: 0x0001_0000_0000_0042, reason: UsnJournal.ReasonClose | UsnJournal.ReasonNamedDataExtend, attributes: 0x20, "a.exe");
        WriteRecord(buffer.AsSpan(8 + 72), fileId: 7, reason: UsnJournal.ReasonClose, attributes: 0x10, "dir");

        var records = UsnJournal.Decode(buffer, out var next);

        Assert.Equal(9999, next);
        Assert.Equal(2, records.Count);
        Assert.Equal(0x0001_0000_0000_0042, records[0].FileId);
        Assert.Equal(UsnJournal.ReasonClose | UsnJournal.ReasonNamedDataExtend, records[0].Reason);
        Assert.Equal(0x20u, records[0].Attributes);
        Assert.Equal("a.exe", records[0].Name);
        Assert.Equal("dir", records[1].Name);
    }

    [Fact]
    public void DecodeStopsAtATruncatedRecord()
    {
        var buffer = new byte[8 + 72 + 20];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, 5);
        WriteRecord(buffer.AsSpan(8), 1, UsnJournal.ReasonClose, 0, "a.exe");
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8 + 72), 500); // claims more than is there

        Assert.Single(UsnJournal.Decode(buffer, out _));
    }

    [Fact]
    public void ReadZoneIdentifierSkipsAByteOrderMark()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "bom.exe");
        File.WriteAllBytes(path, new byte[] { 1 });
        File.WriteAllText(path + ":Zone.Identifier", Mark, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var text = UsnJournal.ReadZoneIdentifier(path);

        Assert.NotNull(text);
        Assert.Equal(3, ZoneIdentifier.Parse(text!).ZoneId);
    }

    [Fact]
    public void ReadZoneIdentifierIsNullWithoutAMark()
    {
        var path = Path.Combine(_root, "none.exe");
        File.WriteAllBytes(path, new byte[] { 1 });
        Assert.Null(UsnJournal.ReadZoneIdentifier(path));
    }

    // A USN_RECORD_V2 of 72 bytes (60 fixed + up to 12 of name).
    private static void WriteRecord(Span<byte> span, long fileId, uint reason, uint attributes, string name)
    {
        var nameBytes = Encoding.Unicode.GetBytes(name);
        BinaryPrimitives.WriteUInt32LittleEndian(span, 72);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteInt64LittleEndian(span[8..], fileId);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], reason);
        BinaryPrimitives.WriteUInt32LittleEndian(span[52..], attributes);
        BinaryPrimitives.WriteUInt16LittleEndian(span[56..], (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[58..], 60);
        nameBytes.CopyTo(span[60..]);
    }
}
