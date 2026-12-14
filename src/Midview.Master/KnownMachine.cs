using System.Text.Json.Serialization;
using Midview.Protocol;

namespace Midview.Master;

// One machine in the teacher's classroom list. AgentThumbprint is optional:
// a machine can be saved for screen viewing before its Agent's thumbprint
// is known (site-blocking just won't work for it until it's filled in).
// MacAddress ("AA-BB-CC-DD-EE-FF") is what turns it on over the network
// (MainWindow's "Ligar"); it comes from the installer's machine file or from the
// Agent itself, the first time Master sees the machine on.
// Hidden: kept out of the grid by "Esconder da sala" (a notebook a teacher
// took away): still paired and saved, but out of sight and out of every
// button's reach until "Telas" > "Escondidas" shows it again. Written only
// when true, so the file of a room with none hidden stays as it was.
// Room: the name of the room ("sala") the teacher put it in; null is "sem
// sala". Written only when set, so a list from before rooms is unchanged.
public sealed record KnownMachine(
    string Name, string HostAddress, string SessionThumbprint, string? AgentThumbprint, string? MacAddress = null,
    DeviceKind Kind = DeviceKind.Windows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Hidden = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Room = null)
{
    // An Android phone, not a Windows PC. Not saved: it follows from Kind.
    [JsonIgnore]
    public bool IsPhone => Kind == DeviceKind.Android;

    // For a new version of the same entry (edited by hand, or imported
    // again) that doesn't know the network card: keeps the one known
    // before, as long as the entry still points to the same host.
    public KnownMachine KeepingMacAddressOf(KnownMachine previous) =>
        MacAddress is null && string.Equals(HostAddress, previous.HostAddress, StringComparison.OrdinalIgnoreCase)
            ? this with { MacAddress = previous.MacAddress }
            : this;

    // For the entry edited by hand ("Editar a máquina"), which can't say
    // what kind of device it is: a phone stays a phone, as long as the entry
    // still points to the same host (a new PC that only shares the name is not it).
    public KnownMachine KeepingKindOf(KnownMachine previous) =>
        Kind == DeviceKind.Windows && string.Equals(HostAddress, previous.HostAddress, StringComparison.OrdinalIgnoreCase)
            ? this with { Kind = previous.Kind }
            : this;

    // For the entry edited by hand or paired again, which can't say what
    // room it is in: it stays in its room, as long as the entry still
    // points to the same host.
    public KnownMachine KeepingRoomOf(KnownMachine previous) =>
        Room is null && string.Equals(HostAddress, previous.HostAddress, StringComparison.OrdinalIgnoreCase)
            ? this with { Room = previous.Room }
            : this;

    // The same roster entry, whether or not its MAC address was learned in
    // the meantime.
    public bool IsSameEntryAs(KnownMachine? other) =>
        other is not null && this with { MacAddress = null } == other with { MacAddress = null };
}
