using Midview.Session;
using Xunit;

public class WindowsWebsiteOpenerTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1155)]
    public void ABrokenDefaultBrowserLink_FallsBackToAnInstalledBrowser(int nativeErrorCode)
    {
        Assert.True(WindowsWebsiteOpener.IsBrokenDefaultBrowser(nativeErrorCode));
    }

    [Theory]
    [InlineData(5)]     // access denied
    [InlineData(1223)]  // cancelled by the user
    public void OtherRefusals_AreNotRetried(int nativeErrorCode)
    {
        Assert.False(WindowsWebsiteOpener.IsBrokenDefaultBrowser(nativeErrorCode));
    }

    [Fact]
    public void Chrome_ComesBeforeEdgeAndFirefox()
    {
        var browsers = WindowsWebsiteOpener.InstalledBrowsers(_ => true).ToList();

        Assert.EndsWith("chrome.exe", browsers[0]);
        Assert.Contains(browsers, path => path.EndsWith("msedge.exe"));
        Assert.EndsWith("firefox.exe", browsers[^1]);
    }

    [Fact]
    public void OnlyBrowsersThatExist_AreOffered()
    {
        var browsers = WindowsWebsiteOpener.InstalledBrowsers(path => path.EndsWith("msedge.exe")).ToList();

        Assert.NotEmpty(browsers);
        Assert.All(browsers, path => Assert.EndsWith("msedge.exe", path));
    }

    [Fact]
    public void NoBrowserInstalled_OffersNothing()
    {
        Assert.Empty(WindowsWebsiteOpener.InstalledBrowsers(_ => false));
    }
}
