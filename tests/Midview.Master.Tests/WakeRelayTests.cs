using Midview.Master;
using Midview.Protocol;
using Xunit;

public class WakeRelayTests
{
    private static readonly OtherNetwork Lab2 = Network("192.168.20.0/24");
    private static readonly OtherNetwork Lab3 = Network("192.168.30.0/24");

    [Fact]
    public void PlanFor_OnlyTheOtherNetworksWithMachinesToWake_EachWithItsMachinesOnThere()
    {
        var off = Pc("Aluno-21", "192.168.20.21", Mac(21));
        var here = Pc("Aluno-01", "192.168.0.1", Mac(1));
        var on = Pc("Aluno-22", "192.168.20.22", Mac(22));
        var phone = Pc("Celular", "192.168.20.40", null) with { Kind = DeviceKind.Android };
        var noAgent = Pc("Aluno-23", "192.168.20.23", Mac(23)) with { AgentThumbprint = null };
        var elsewhere = Pc("Aluno-02", "192.168.0.2", Mac(2));

        var plans = WakeRelay.PlanFor(
            new[] { Lab2, Lab3 },
            new[] { (off, Mac(21)!), (here, Mac(1)!) },
            new[] { phone, noAgent, elsewhere, on });

        var plan = Assert.Single(plans);
        Assert.Equal(Lab2, plan.Network);
        Assert.Equal(new[] { Mac(21) }, plan.MacAddresses);
        Assert.Equal(new[] { "Aluno-22" }, plan.Relays.Select(relay => relay.Name));
    }

    [Fact]
    public void PlanFor_AMachineBeingWoken_IsNoRelay_AndAtMostMaxTriesAreKept()
    {
        var waking = Pc("Aluno-21", "192.168.20.21", Mac(21));
        var online = Enumerable.Range(30, 6).Select(i => Pc($"Aluno-{i}", $"192.168.20.{i}", Mac(i))).Prepend(waking).ToList();

        var plan = Assert.Single(WakeRelay.PlanFor(new[] { Lab2 }, new[] { (waking, Mac(21)!) }, online));

        Assert.Equal(WakeRelay.MaxTries, plan.Relays.Count);
        Assert.DoesNotContain(plan.Relays, relay => relay.Name == "Aluno-21");
    }

    [Fact]
    public async Task RunAsync_TriesTheNextMachineUntilOneSendsThePackets()
    {
        var first = Pc("Aluno-30", "192.168.20.30", Mac(30));
        var second = Pc("Aluno-31", "192.168.20.31", Mac(31));
        var third = Pc("Aluno-32", "192.168.20.32", Mac(32));
        var asked = new List<string>();
        byte[]? sentPayload = null;
        var plan = new WakeRelay.Plan(Lab2, new[] { Mac(21)! }, new[] { first, second, third });

        var outcome = Assert.Single(await WakeRelay.RunAsync(new[] { plan }, (relay, payload) =>
        {
            lock (asked)
            {
                asked.Add(relay.Name);
            }
            sentPayload = payload;
            return relay == first ? throw new IOException("sem resposta") : (true, "pedido para ligar repassado a 1 máquina");
        }));

        Assert.Equal("Aluno-31", outcome.Relay);
        Assert.Equal(new[] { "Aluno-30", "Aluno-31" }, asked);
        Assert.True(WakeOnLan.TryDecodeMacAddresses(sentPayload!, out var macAddresses));
        Assert.Equal(new[] { Mac(21) }, macAddresses);
    }

    [Fact]
    public async Task RunAsync_NoMachineOn_SaysSo()
    {
        var plan = new WakeRelay.Plan(Lab2, new[] { Mac(21)! }, Array.Empty<KnownMachine>());

        var outcome = Assert.Single(await WakeRelay.RunAsync(new[] { plan }, (_, _) => throw new InvalidOperationException()));

        Assert.Null(outcome.Relay);
        Assert.Contains("nenhuma máquina dessa rede está ligada", outcome.Detail);
    }

    [Fact]
    public async Task RunAsync_AnOlderAgent_IsNamed()
    {
        var plan = new WakeRelay.Plan(Lab2, new[] { Mac(21)! }, new[] { Pc("Aluno-30", "192.168.20.30", Mac(30)) });

        var outcome = Assert.Single(await WakeRelay.RunAsync(new[] { plan }, (_, _) => (false, string.Empty)));

        Assert.Null(outcome.Relay);
        Assert.Equal("Aluno-30 tem o Midview antigo (atualize-a)", outcome.Detail);
    }

    [Fact]
    public void Relayed_SaysWhoPassedItOn_OrHowToGetItThere()
    {
        Assert.Equal(string.Empty, WakeText.Relayed(Array.Empty<WakeRelay.Outcome>()));
        Assert.Equal(
            " Na rede 192.168.20.0/24, Aluno-22 repassou o pedido.",
            WakeText.Relayed(new[] { new WakeRelay.Outcome(Lab2, 3, "Aluno-22", "ok") }));
        Assert.Equal(
            " Na rede 192.168.30.0/24, o pedido pode não chegar: nenhuma máquina dessa rede está ligada para repassar o pedido."
            + " Ligue uma máquina de lá à mão e clique em Ligar de novo.",
            WakeText.Relayed(new[] { new WakeRelay.Outcome(Lab3, 3, null, "nenhuma máquina dessa rede está ligada para repassar o pedido") }));
    }

    private static OtherNetwork Network(string text)
    {
        Assert.True(OtherNetwork.TryParse(text, out var network, out _));
        return network;
    }

    private static KnownMachine Pc(string name, string address, byte[]? mac) =>
        new(name, address, new string('5', 40), new string('A', 40), mac is null ? null : WakeOnLan.FormatMacAddress(mac));

    private static byte[]? Mac(int last) => new byte[] { 0x00, 0x1A, 0x2B, 0x3C, 0x4D, (byte)last };
}
