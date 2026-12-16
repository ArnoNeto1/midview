using System.Net;
using System.Net.Sockets;
using Midview.Agent;
using Midview.Protocol;
using Xunit;

// "Ligar" for a teacher on another network: the Agent broadcasts the magic
// packets on its own network (MessageType.RelayWake).
public class RelayWakeTests
{
    private static readonly byte[] First = { 0x00, 0x1A, 0x2B, 0x3C, 0x4D, 0x5E };
    private static readonly byte[] Second = { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 };

    [Fact]
    public async Task A_trusted_teacher_has_the_packets_sent_for_its_machines()
    {
        IReadOnlyCollection<byte[]>? relayed = null;
        var (type, result) = await Ask(
            trusted: true, WakeOnLan.EncodeMacAddresses(new[] { First, Second }),
            macAddresses => { relayed = macAddresses; return (6, null); });

        Assert.Equal(MessageType.CommandAck, type);
        Assert.True(result.Succeeded);
        Assert.Equal("pedido para ligar repassado a 2 máquinas", result.Detail);
        Assert.Equal(new[] { First, Second }, relayed);
    }

    [Fact]
    public async Task Packets_that_could_not_go_out_are_a_failure()
    {
        var (_, result) = await Ask(trusted: true, WakeOnLan.EncodeMacAddresses(new[] { First }), _ => (0, "rede inalcançável"));

        Assert.False(result.Succeeded);
        Assert.Contains("rede inalcançável", result.Detail);
    }

    [Fact]
    public async Task A_payload_that_is_not_mac_addresses_sends_nothing()
    {
        var called = false;
        var (_, result) = await Ask(trusted: true, new byte[] { 1, 2, 3 }, _ => { called = true; return (1, null); });

        Assert.False(result.Succeeded);
        Assert.Equal("pedido inválido", result.Detail);
        Assert.False(called);
    }

    [Fact]
    public async Task A_teacher_the_machine_does_not_trust_gets_nothing_sent()
    {
        var called = false;
        await Ask(trusted: false, WakeOnLan.EncodeMacAddresses(new[] { First }), _ => { called = true; return (1, null); });

        Assert.False(called);
    }

    private static async Task<(MessageType Type, (bool Succeeded, string Detail) Result)> Ask(
        bool trusted, byte[] payload, Func<IReadOnlyCollection<byte[]>, (int Sent, string? LastError)> relayWake)
    {
        using var agentCert = SelfSignedCertificate.Create("agent-under-test");
        using var masterCert = SelfSignedCertificate.Create("master-under-test");
        using var strangerCert = SelfSignedCertificate.Create("stranger");
        var siteBlock = new SiteBlockCommandHandler(new SiteBlockState(), Path.GetTempFileName(), "unused-hosts-path", new FakeFirewallController());
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = new AgentServer(
            listener, agentCert, new TrustStore(new[] { masterCert.Thumbprint }), siteBlock, relayWake: relayWake);
        using var stopServer = new CancellationTokenSource();
        var serverTask = Task.Run(() => server.Run(stopServer.Token));
        try
        {
            return await Task.Run(() =>
            {
                using var tcpClient = new TcpClient();
                tcpClient.Connect(IPAddress.Loopback, port);
                using var channel = SecureChannel.AuthenticateAsClient(
                    tcpClient, "agent-under-test", trusted ? masterCert : strangerCert,
                    new TrustStore(new[] { agentCert.Thumbprint }));
                channel.Send(new Message(MessageType.RelayWake, payload));
                try
                {
                    var reply = channel.Receive();
                    return (reply.Type, CommandResult.Decode(reply.Payload));
                }
                catch (Exception) when (!trusted)
                {
                    // An untrusted teacher's connection is just closed.
                    return (MessageType.CommandAck, (false, string.Empty));
                }
            }).WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            stopServer.Cancel();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
