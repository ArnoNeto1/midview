using System.Net;
using Midview.Master;
using Midview.Protocol;
using Xunit;

public class OtherNetworkTests
{
    [Theory]
    [InlineData("192.168.20.0/24", "192.168.20.0/24")]
    [InlineData(" 192.168.20.0 ", "192.168.20.0/24")]
    [InlineData("192.168.20.15/24", "192.168.20.0/24")]
    [InlineData("10.0.5.9/22", "10.0.4.0/22")]
    [InlineData("172.16.1.0/30", "172.16.1.0/30")]
    public void TryParse_GivesTheNetworksOwnAddress(string text, string expected)
    {
        Assert.True(OtherNetwork.TryParse(text, out var network, out var error), error);
        Assert.Equal(expected, network.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.20")]
    [InlineData("laboratorio")]
    [InlineData("192.168.20.0/abc")]
    [InlineData("192.168.0.0/16")] // too wide to ask address by address
    [InlineData("192.168.20.0/31")]
    [InlineData("8.8.8.0/24")] // not a school's network
    [InlineData("fe80::/64")]
    public void TryParse_Refuses_SayingWhy(string text)
    {
        Assert.False(OtherNetwork.TryParse(text, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Contains_TheAddressesOfTheNetworkOnly()
    {
        Assert.True(OtherNetwork.TryParse("192.168.20.0/24", out var network, out _));

        Assert.True(network.Contains("192.168.20.15"));
        Assert.True(network.Contains(IPAddress.Parse("192.168.20.15").MapToIPv6()));
        Assert.False(network.Contains("192.168.21.15"));
        Assert.False(network.Contains("aluno-15"));
        Assert.False(network.Contains((string?)null));
    }

    [Fact]
    public void Mask_IsThePrefix()
    {
        Assert.True(OtherNetwork.TryParse("10.0.4.0/22", out var network, out _));
        Assert.Equal(IPAddress.Parse("255.255.252.0"), network.Mask);
    }

    [Fact]
    public void File_KeepsTheNetworks_AndNoneDeletesIt()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Empty(OtherNetworksFile.Load(path));
            OtherNetwork.TryParse("192.168.20.0/24", out var first, out _);
            OtherNetwork.TryParse("10.0.4.0/22", out var second, out _);

            OtherNetworksFile.Save(new[] { first, second }, path);
            Assert.Equal(new[] { first, second }, OtherNetworksFile.Load(path));

            OtherNetworksFile.Save(Array.Empty<OtherNetwork>(), path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void File_ThatIsNotJson_ReadsAsEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "não é json");
            Assert.Empty(OtherNetworksFile.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DiscoveryTargets_CoverEveryAddressOfTheOtherNetwork()
    {
        OtherNetwork.TryParse("192.168.20.0/24", out var network, out _);
        var targets = WakeOnLanSender.DiscoveryTargets(new[]
        {
            (IPAddress.Parse("10.103.217.105"), IPAddress.Parse("255.255.255.0")),
            (network.Address, network.Mask),
        }, Discovery.Port);

        Assert.Contains(new IPEndPoint(IPAddress.Parse("192.168.20.1"), Discovery.Port), targets);
        Assert.Contains(new IPEndPoint(IPAddress.Parse("192.168.20.254"), Discovery.Port), targets);
        Assert.Contains(new IPEndPoint(IPAddress.Parse("192.168.20.255"), Discovery.Port), targets);
        Assert.DoesNotContain(new IPEndPoint(IPAddress.Parse("192.168.20.0"), Discovery.Port), targets);
        Assert.Equal(3 + 253 + 254, targets.Count);
    }
}
