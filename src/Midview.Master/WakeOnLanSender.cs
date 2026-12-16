using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Midview.Protocol;

namespace Midview.Master;

// Where the Master's packets go: the magic packets that turn machines on
// (WakeOnLanBroadcast, shared with the Agent) and the probes of "Procurar na
// rede". Both cover this PC's own networks and the other networks the teacher
// added ("Laboratório em outra rede", OtherNetworksFile): a lab behind the
// school's router, which no broadcast reaches.
public static class WakeOnLanSender
{
    // Maximum subnet size scanned host-by-host (a /22 = 1022 hosts). Wider
    // masks (like /16) scan the teacher's own /24 block.
    private const uint MaxDirectScanHostMask = 0x0000_03FFu;
    private const uint Slash24Mask = 0xFFFF_FF00u;

    // Broadcast addresses for Wake-on-LAN (and the first targets of network discovery).
    public static IReadOnlyList<IPEndPoint> BroadcastTargets(
        IEnumerable<(IPAddress Address, IPAddress Mask)> networks, int port = WakeOnLan.Port) =>
        WakeOnLanBroadcast.BroadcastTargets(networks, port);

    // Where "Procurar na rede" and "Entrar na sala de um colega" send their
    // UDP probes: the broadcast addresses first, followed by every unicast host
    // address on each local subnet (so discovery works even when a school Wi-Fi
    // access point drops broadcast traffic or Windows Firewall is on a Public
    // profile that blocks broadcast replies).
    public static IReadOnlyList<IPEndPoint> DiscoveryTargets(
        IEnumerable<(IPAddress Address, IPAddress Mask)> networks, int port = Discovery.Port)
    {
        var networkList = networks.ToList();
        var targets = new List<IPEndPoint>(BroadcastTargets(networkList, port));
        var seen = new HashSet<IPEndPoint>(targets);
        Span<byte> hostBytes = stackalloc byte[4];

        foreach (var (address, mask) in networkList)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
            {
                continue;
            }

            var ip = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
            var netmask = BinaryPrimitives.ReadUInt32BigEndian(mask.GetAddressBytes());
            var hostMask = ~netmask;
            if (hostMask <= 1)
            {
                continue;
            }

            if (hostMask > MaxDirectScanHostMask)
            {
                netmask = Slash24Mask;
                hostMask = ~netmask;
            }

            var network = ip & netmask;
            var broadcast = network | hostMask;
            for (var host = network + 1; host < broadcast; host++)
            {
                if (host == ip)
                {
                    continue;
                }

                BinaryPrimitives.WriteUInt32BigEndian(hostBytes, host);
                var endpoint = new IPEndPoint(new IPAddress(hostBytes), port);
                if (seen.Add(endpoint))
                {
                    targets.Add(endpoint);
                }
            }
        }

        return targets;
    }

    // This PC's IPv4 networks, from the cards that are up.
    public static IReadOnlyList<(IPAddress Address, IPAddress Mask)> LocalNetworks() =>
        WakeOnLanBroadcast.LocalNetworks();

    // This PC's networks and the other networks the teacher added, where
    // "Procurar na rede", the Master's own search for moved machines and
    // "Ligar" send their packets. A file that can't be read adds nothing.
    public static IReadOnlyList<(IPAddress Address, IPAddress Mask)> SearchNetworks() =>
        LocalNetworks().Concat(OtherNetworksFile.LoadOrEmpty().Select(network => (network.Address, network.Mask))).ToList();

    // Every packet to every target. Returns how many sends worked and the
    // last error: some targets can fail (a card that just went down) while
    // the rest still get the packets out.
    public static (int Sent, string? LastError) Send(IReadOnlyCollection<byte[]> macAddresses, IReadOnlyList<IPEndPoint> targets) =>
        WakeOnLanBroadcast.Send(macAddresses, targets);
}
