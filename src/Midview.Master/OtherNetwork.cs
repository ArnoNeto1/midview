using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Midview.Master;

// A lab on another network of the school ("Laboratório em outra rede"): the
// teacher's PC reaches it through the school's router, which passes the
// Master's connections on but none of its broadcasts. So "Procurar na rede"
// asks each of its addresses in turn, as it does on the teacher's own
// network, and "Ligar" asks one of its machines that is on to send the
// packets there (MessageType.RelayWake). Address is the network's own
// address (192.168.20.0 for 192.168.20.0/24).
public sealed record OtherNetwork(IPAddress Address, int PrefixLength)
{
    // From a /22 (1022 addresses, asked one by one) to a /30. The usual lab
    // is a /24.
    public const int WidestPrefix = 22;
    public const int NarrowestPrefix = 30;
    public const int DefaultPrefix = 24;

    public IPAddress Mask
    {
        get
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, MaskBits(PrefixLength));
            return new IPAddress(bytes);
        }
    }

    // Whether address is on this network.
    public bool Contains(string? address) =>
        IPAddress.TryParse(address, out var parsed) && Contains(parsed);

    public bool Contains(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        var mask = MaskBits(PrefixLength);
        return (ToBits(address) & mask) == ToBits(Address);
    }

    // "192.168.20.0/24": as the teacher types it and as the file keeps it.
    public override string ToString() => $"{Address}/{PrefixLength}";

    // Accepts "192.168.20.0/24", "192.168.20.0" (a /24) and any address of
    // the network with its prefix ("192.168.20.15/24"). error: why not, in
    // the teacher's words.
    public static bool TryParse(string? text, out OtherNetwork network, out string error)
    {
        network = new OtherNetwork(IPAddress.Any, DefaultPrefix);
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            error = "Digite a faixa da outra rede, por exemplo 192.168.20.0/24.";
            return false;
        }

        var slash = trimmed.IndexOf('/');
        var addressText = slash < 0 ? trimmed : trimmed[..slash];
        var prefix = DefaultPrefix;
        if (slash >= 0 && !int.TryParse(trimmed[(slash + 1)..], out prefix))
        {
            error = "Depois da barra vem um número, como em 192.168.20.0/24.";
            return false;
        }
        if (addressText.Count(c => c == '.') != 3
            || !IPAddress.TryParse(addressText, out var address)
            || address.AddressFamily != AddressFamily.InterNetwork)
        {
            error = $"\"{addressText}\" não é um endereço de rede (o certo é algo como 192.168.20.0).";
            return false;
        }
        if (prefix < WidestPrefix || prefix > NarrowestPrefix)
        {
            error = $"Use de /{WidestPrefix} a /{NarrowestPrefix} (o comum num laboratório é /{DefaultPrefix}, 254 endereços).";
            return false;
        }
        if (!IsPrivate(address))
        {
            error = "Essa faixa não é de uma rede interna (10.x.x.x, 172.16.x.x a 172.31.x.x ou 192.168.x.x).";
            return false;
        }

        var networkBits = ToBits(address) & MaskBits(prefix);
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, networkBits);
        network = new OtherNetwork(new IPAddress(bytes), prefix);
        error = string.Empty;
        return true;
    }

    // The ranges a school's networks use (RFC 1918).
    private static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            || (bytes[0] == 192 && bytes[1] == 168);
    }

    private static uint ToBits(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    private static uint MaskBits(int prefix) => prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);

    public bool Equals(OtherNetwork? other) =>
        other is not null && other.PrefixLength == PrefixLength && other.Address.Equals(Address);

    public override int GetHashCode() => HashCode.Combine(Address, PrefixLength);
}

// The other networks the teacher added, in MasterData.Folder: a JSON list
// of "192.168.20.0/24". Entries that don't read as an OtherNetwork are left
// out.
public static class OtherNetworksFile
{
    public static string DefaultPath => Path.Combine(MasterData.Folder, "outras-redes.json");

    // Throws IOException or UnauthorizedAccessException if the file is there
    // but can't be read; a file that isn't JSON reads as empty.
    public static IReadOnlyList<OtherNetwork> Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
        {
            return Array.Empty<OtherNetwork>();
        }

        List<string>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return Array.Empty<OtherNetwork>();
        }
        return (entries ?? new List<string>())
            .Select(entry => OtherNetwork.TryParse(entry, out var network, out _) ? network : null)
            .OfType<OtherNetwork>()
            .Distinct()
            .ToList();
    }

    // For the searches and "Ligar": a file that can't be read adds nothing.
    public static IReadOnlyList<OtherNetwork> LoadOrEmpty(string? path = null)
    {
        try
        {
            return Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<OtherNetwork>();
        }
    }

    // Throws IOException or UnauthorizedAccessException.
    public static void Save(IReadOnlyList<OtherNetwork> networks, string? path = null)
    {
        path ??= DefaultPath;
        if (networks.Count == 0)
        {
            File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(networks.Select(network => network.ToString()).ToList()));
        File.Move(temporary, path, overwrite: true);
    }

    // The network of the list that address is on, if any.
    public static OtherNetwork? NetworkOf(IReadOnlyList<OtherNetwork> networks, string? address) =>
        networks.FirstOrDefault(network => network.Contains(address));
}
