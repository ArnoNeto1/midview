using Midview.Agent;
using Xunit;

public class DownloadFilterTests
{
    private static readonly StudentFolders Folders = new(
        @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\Documents",
        @"C:\Users\a\Desktop\Pasta da turma - 7A");

    private static ZoneMark Web(string host = "https://cdn.a.com/x.exe", string? referrer = null) =>
        new(3, host, referrer);

    [Fact]
    public void Parse_FullStream()
    {
        var m = ZoneIdentifier.Parse("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://a.com/p\r\nHostUrl=https://cdn.a.com/x.exe");
        Assert.Equal(3, m.ZoneId);
        Assert.Equal("https://a.com/p", m.ReferrerUrl);
        Assert.Equal("https://cdn.a.com/x.exe", m.HostUrl);
    }

    [Fact]
    public void Parse_LfAndCaseInsensitiveKeys()
    {
        var m = ZoneIdentifier.Parse("[ZoneTransfer]\nzoneid=4\nhosturl=https://b.com/f");
        Assert.Equal(4, m.ZoneId);
        Assert.Equal("https://b.com/f", m.HostUrl);
        Assert.Null(m.ReferrerUrl);
    }

    [Fact]
    public void Parse_MissingKeysAndGarbage_AreNull()
    {
        Assert.Equal(new ZoneMark(null, null, null), ZoneIdentifier.Parse("[ZoneTransfer]\r\n"));
        Assert.Equal(new ZoneMark(null, null, null), ZoneIdentifier.Parse("\0\u0001 not ini ===\r\n[x"));
        Assert.Equal(new ZoneMark(null, null, null), ZoneIdentifier.Parse(""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Decide_NotInternetZone_IsNull(int? zone) =>
        Assert.Null(DownloadFilter.Decide(@"C:\Users\a\Downloads\x.exe", new ZoneMark(zone, "https://a.com/x", null), Folders));

    [Theory]
    [InlineData("x.crdownload")]
    [InlineData("x.part")]
    [InlineData("x.partial")]
    [InlineData("x.tmp")]
    [InlineData("x.download")]
    [InlineData("X.CRDOWNLOAD")]
    public void Decide_IgnoredExtension_IsNull(string name) =>
        Assert.Null(DownloadFilter.Decide(@"C:\Users\a\Downloads\" + name, Web(), Folders));

    [Theory]
    [InlineData(@"C:\Users\a\AppData\Local\Google\Chrome\User Data\Default\Cache\f")]
    [InlineData(@"C:\Users\a\AppData\Local\Microsoft\Windows\INetCache\f")]
    [InlineData(@"C:\Windows\Temp\f")]
    [InlineData(@"C:\ProgramData\Midview\f")]
    public void Decide_IgnoredLocation_IsNull(string path) =>
        Assert.Null(DownloadFilter.Decide(path, Web(), Folders));

    [Theory]
    [InlineData("file:///C:/a/x.zip", null)]
    [InlineData(@"C:\a\x.zip", null)]
    [InlineData("https://a.com/x", "file:///C:/a/x.zip")]
    [InlineData("https://a.com/x", @"D:\a\x.zip")]
    public void Decide_LocalSource_IsNull(string host, string? referrer) =>
        Assert.Null(DownloadFilter.Decide(@"C:\Users\a\Downloads\x.exe", new ZoneMark(3, host, referrer), Folders));

    [Fact]
    public void Decide_SiteFromHostUrl()
    {
        var d = DownloadFilter.Decide(@"C:\Users\a\Downloads\x.exe", Web(referrer: "https://a.com/p"), Folders);
        Assert.NotNull(d);
        Assert.Equal("cdn.a.com", d!.Site);
        Assert.Equal("x.exe", d.FileName);
        Assert.Equal(@"C:\Users\a\Downloads", d.Folder);
        Assert.Equal("Downloads", d.FolderLabel);
        Assert.Equal("https://cdn.a.com/x.exe", d.HostUrl);
    }

    [Fact]
    public void Decide_SiteFromReferrerOnly()
    {
        var d = DownloadFilter.Decide(@"C:\Users\a\Downloads\x.exe", new ZoneMark(3, null, "https://a.com/p"), Folders);
        Assert.Equal("a.com", d!.Site);
    }

    [Fact]
    public void Decide_NoSite_IsNullSite()
    {
        var d = DownloadFilter.Decide(@"C:\Users\a\Downloads\x.exe", new ZoneMark(3, null, null), Folders);
        Assert.NotNull(d);
        Assert.Null(d!.Site);
    }

    [Theory]
    [InlineData(@"C:\Users\a\Desktop\x.exe", "Área de Trabalho")]
    [InlineData(@"C:\Users\a\Desktop\Pasta da turma - 7A\x.exe", "Pasta da turma")]
    [InlineData(@"C:\Users\a\Desktop\Pasta da turma - 7A\sub\x.exe", "Pasta da turma")]
    [InlineData(@"C:\Users\a\Documents\x.exe", "Documentos")]
    [InlineData(@"c:\users\A\downloads\x.exe", "Downloads")]
    [InlineData(@"D:\jogos\x.exe", null)]
    [InlineData(@"C:\Users\a\DesktopOther\x.exe", null)]
    public void Decide_FolderLabel(string path, string? label) =>
        Assert.Equal(label, DownloadFilter.Decide(path, Web(), Folders)!.FolderLabel);

    [Fact]
    public void Decide_NoClassFolder_DesktopStillLabelled()
    {
        var f = Folders with { ClassFolder = null };
        Assert.Equal("Área de Trabalho",
            DownloadFilter.Decide(@"C:\Users\a\Desktop\Pasta da turma - 7A\x.exe", Web(), f)!.FolderLabel);
    }

    [Theory]
    [InlineData("https://a.com/files/pack.zip", null)]
    [InlineData("https://a.com/files/Meu%20Pacote.RAR", null)]
    [InlineData("https://a.com/get?id=1", "https://a.com/files/pack.7z")]
    public void Decide_FileExtractedFromADownloadedArchive_IsNull(string host, string? referrer) =>
        Assert.Null(DownloadFilter.Decide(@"C:\Users\a\Downloads\pack\leia-me.txt", new ZoneMark(3, host, referrer), Folders));

    [Theory]
    [InlineData(@"C:\Users\a\Downloads\pack.zip", "https://a.com/files/pack.zip")]
    [InlineData(@"C:\Users\a\Downloads\PACK.ZIP", "https://a.com/files/pack.zip")]
    [InlineData(@"C:\Users\a\Downloads\pack (1).zip", "https://a.com/files/pack.zip")]
    [InlineData(@"C:\Users\a\Downloads\Meu Pacote.rar", "https://a.com/files/Meu%20Pacote.rar")]
    [InlineData(@"C:\Users\a\Downloads\x.exe", "https://a.com/files/x.exe")]
    public void Decide_TheArchiveItself_IsCounted(string path, string host) =>
        Assert.NotNull(DownloadFilter.Decide(path, new ZoneMark(3, host, null), Folders));

    [Fact]
    public void Decide_UnderTheWindowsFolderOfThisPc_IsNull() =>
        Assert.Null(DownloadFilter.Decide(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "f.exe"), Web(), Folders));

    [Theory]
    [InlineData(@"C:\Users\a\Downloads\x.exe", true)]
    [InlineData(@"C:\Users\a\Downloads\x.crdownload", false)]
    [InlineData(@"C:\Users\a\AppData\Local\Google\Chrome\User Data\Default\Cache\f", false)]
    [InlineData(@"C:\Windows\Temp\f", false)]
    [InlineData(@"C:\Users\a\Downloads\", false)]
    public void WorthReading_ByPathAlone(string path, bool expected) =>
        Assert.Equal(expected, DownloadFilter.WorthReading(path));
}
