using Midview.Master;
using Midview.Protocol;
using Xunit;

public class DownloadTextTests
{
    private static DownloadEvent Event(string file = "jogo-online.exe", string folder = @"C:\Users\a\Desktop",
        string? label = "Área de Trabalho", string? site = "site-de-jogos.com") =>
        new(1, file, folder, label, 100, site, DateTime.UtcNow, "aluno");

    [Fact]
    public void Title_OneFile_NamesIt_ManyFiles_CountsThem()
    {
        Assert.Equal("ALUNO-12 baixou jogo-online.exe", DownloadText.Title("ALUNO-12", [Event()]));
        Assert.Equal("ALUNO-12 baixou 3 arquivos", DownloadText.Title("ALUNO-12", [Event(), Event(), Event()]));
    }

    [Fact]
    public void Detail_WithSiteAndLabel()
    {
        Assert.Equal("de site-de-jogos.com · na Área de Trabalho · 14:32",
            DownloadText.Detail(Event(), new DateTime(2026, 12, 9, 14, 32, 0)));
    }

    [Fact]
    public void Detail_WithoutSite_SaysUnknown()
    {
        Assert.Equal("site desconhecido · na Área de Trabalho · 14:32",
            DownloadText.Detail(Event(site: null), new DateTime(2026, 12, 9, 14, 32, 0)));
    }

    [Theory]
    [InlineData(@"D:\jogos", @"em D:\jogos")]
    [InlineData(@"C:\Users\a\Videos\Aula", @"em Videos\Aula")]
    [InlineData(@"D:\", @"em D:\")]
    [InlineData(@"D:\jogos\", @"em D:\jogos")]
    public void Detail_WithoutLabel_ShortensThePath(string folder, string phrase)
    {
        Assert.Equal($"de x.com · {phrase} · 09:05",
            DownloadText.Detail(Event(folder: folder, label: null, site: "x.com"), new DateTime(2026, 12, 9, 9, 5, 0)));
    }

    [Theory]
    [InlineData("Downloads", "em Downloads")]
    [InlineData("Documentos", "em Documentos")]
    [InlineData("Pasta da turma", "na Pasta da turma")]
    [InlineData("Área de Trabalho", "na Área de Trabalho")]
    public void Detail_LabelPreposition(string label, string phrase)
    {
        Assert.Equal($"de x.com · {phrase} · 09:05",
            DownloadText.Detail(Event(label: label, site: "x.com"), new DateTime(2026, 12, 9, 9, 5, 0)));
    }

    [Fact]
    public void Site_IsTheSiteOrUnknown()
    {
        Assert.Equal("site-de-jogos.com", DownloadText.Site(Event()));
        Assert.Equal("site desconhecido", DownloadText.Site(Event(site: null)));
    }

    [Fact]
    public void Badge_IsEmptyForZero()
    {
        Assert.Equal("", DownloadText.Badge(0));
        Assert.Equal("⬇ 2", DownloadText.Badge(2));
    }

    [Theory]
    [InlineData("a.exe")] [InlineData("a.MSI")] [InlineData("a.bat")] [InlineData("a.Cmd")]
    [InlineData("a.zip")] [InlineData("a.RAR")] [InlineData("a.7z")] [InlineData("a.apk")]
    public void IsProgram_TrueForTheEight(string name) => Assert.True(DownloadText.IsProgram(name));

    [Theory]
    [InlineData("a.pdf")] [InlineData("exe")] [InlineData("")]
    public void IsProgram_FalseForOthers(string name) => Assert.False(DownloadText.IsProgram(name));

    [Fact]
    public void Alerts_FollowTheSetting()
    {
        var program = Event("a.exe");
        var doc = Event("a.pdf");
        Assert.True(DownloadText.Alerts(program, DownloadAlerts.All));
        Assert.True(DownloadText.Alerts(doc, DownloadAlerts.All));
        Assert.True(DownloadText.Alerts(program, DownloadAlerts.ProgramsOnly));
        Assert.False(DownloadText.Alerts(doc, DownloadAlerts.ProgramsOnly));
        Assert.False(DownloadText.Alerts(program, DownloadAlerts.Off));
    }
}
