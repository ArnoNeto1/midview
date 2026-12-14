using System.IO;
using System.Text.Json;

namespace Midview.Master;

// Rooms ("salas"): names the teacher gives to groups of machines. A machine's
// room is KnownMachine.Room (null is "sem sala"); names are compared trimmed
// and without regard to case.
public static class Rooms
{
    public const int MaxLength = 40;

    // Why a name can't be used for a new room (or a rename), or null if it can.
    public static string? Problem(string name, IReadOnlyList<string> existing)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "Escreva o nome da sala.";
        }
        if (trimmed.Length > MaxLength)
        {
            return "O nome da sala pode ter até 40 letras.";
        }
        if (existing.Any(room => Same(room, trimmed)))
        {
            return "Já existe uma sala com esse nome.";
        }
        return null;
    }

    // Why a room can't be renamed to "to", or null if it can: its own name
    // (in another case, say) is not a duplicate.
    public static string? RenameProblem(string to, string from, IReadOnlyList<string> existing) =>
        Problem(to, existing.Where(room => !Same(room, from)).ToList());

    // The rooms there are: the file's names, then any room a machine still
    // names that the file lacks (a lost or unreadable salas.json then loses
    // only empty rooms). The same name in another case is one room, spelled
    // as it came first.
    public static IReadOnlyList<string> Effective(IReadOnlyList<string> fromFile, IEnumerable<KnownMachine> machines)
    {
        var rooms = new List<string>();
        foreach (var name in fromFile.Concat(machines.Select(machine => machine.Room)))
        {
            if (!string.IsNullOrWhiteSpace(name) && !rooms.Any(room => Same(room, name)))
            {
                rooms.Add(name.Trim());
            }
        }
        return rooms;
    }

    // The list of rooms with "from" named "to", in the same place.
    public static IReadOnlyList<string> RenamedIn(IReadOnlyList<string> rooms, string from, string to) =>
        rooms.Select(room => Same(room, from) ? to.Trim() : room).ToList();

    public static IReadOnlyList<string> RemovedFrom(IReadOnlyList<string> rooms, string room) =>
        rooms.Where(each => !Same(each, room)).ToList();

    // The room chosen in "Telas" after a rename: the renamed one stays
    // chosen under its new name.
    public static string? AfterRename(string? current, string from, string to) =>
        SameRoom(current, from) ? to.Trim() : current;

    // After a delete: the deleted one chosen goes back to Todos (null).
    public static string? AfterDelete(string? current, string room) =>
        SameRoom(current, room) ? null : current;

    // The roster with the machines of room "from" moved to room "to".
    public static IReadOnlyList<KnownMachine> Renamed(IReadOnlyList<KnownMachine> roster, string from, string to) =>
        roster.Select(machine => InRoom(machine, from) ? machine with { Room = to.Trim() } : machine).ToList();

    // The roster with the machines of the room back to "sem sala"; none is removed.
    public static IReadOnlyList<KnownMachine> Removed(IReadOnlyList<KnownMachine> roster, string room) =>
        roster.Select(machine => InRoom(machine, room) ? machine with { Room = null } : machine).ToList();

    // The roster with the named machines (the same name is the same machine)
    // put in the room, or back to "sem sala" with null; the rest as they were.
    internal static IReadOnlyList<KnownMachine> MovedTo(
        IReadOnlyList<KnownMachine> roster, IReadOnlyCollection<string> names, string? room)
    {
        var moving = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var to = room?.Trim();
        return roster.Select(machine => moving.Contains(machine.Name) ? machine with { Room = to } : machine).ToList();
    }

    // A machine just paired while a room is chosen in "Telas" joins that
    // room, unless it already says which room it is in.
    internal static KnownMachine ForNewMachine(KnownMachine machine, string? currentRoom) =>
        machine.Room is null && currentRoom is not null ? machine with { Room = currentRoom } : machine;

    public static int CountIn(IEnumerable<KnownMachine> machines, string room) =>
        machines.Count(machine => InRoom(machine, room));

    private static bool InRoom(KnownMachine machine, string room) => SameRoom(machine.Room, room);

    // The one rule for "is this machine in that room": a machine with no room is never in one.
    internal static bool SameRoom(string? machineRoom, string? room) =>
        machineRoom is not null && room is not null && Same(machineRoom, room);

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

// Texts that change once rooms exist. Agendar and Pasta da turma stay one
// for every room: with a room chosen in "Telas", "da sala" would read as it.
public static class RoomsText
{
    public static string ScheduleForEveryone(bool roomChosen) => roomChosen
        ? "O agendamento vale para as máquinas de todas as salas."
        : "O agendamento vale para todas as máquinas da sala.";

    // Said in the status bar after "Mover para a sala" (room null: "Sem sala").
    public static string Moved(IReadOnlyList<string> names, string? room) => (names.Count, room) switch
    {
        (1, null) => $"{names[0]} ficou sem sala.",
        (1, _) => $"{names[0]} foi para a sala {room}.",
        (_, null) => $"{names.Count} máquinas ficaram sem sala.",
        _ => $"{names.Count} máquinas foram para a sala {room}.",
    };

    // "Salas" card (Máquinas da sala > Avançado).
    public const string CardHint =
        "Escolha a sala em Telas. Apagar uma sala não tira as máquinas do Midview: elas ficam sem sala.";

    public const string NoRooms = "Nenhuma sala criada. Crie uma em Telas › + Nova sala.";

    public static string DeleteQuestion(string room, int count) => count switch
    {
        0 => $"Apagar a sala {room}? Ela não tem máquinas.",
        1 => $"Apagar a sala {room}? A máquina dela fica sem sala.",
        _ => $"Apagar a sala {room}? As {count} máquinas dela ficam sem sala.",
    };

    // "Todos" in "Telas": with rooms, "a sala toda" would read as one of them.
    public static string TodosToolTip(bool anyRoom) => anyRoom
        ? "Mostra computadores, celulares e tablets; os botões valem para todas as máquinas."
        : "Mostra computadores, celulares e tablets; os botões valem para a sala toda.";
}

// The list of rooms, kept apart from the machines so a room with none in it
// can exist. Missing or unreadable is an empty list.
public static class RoomsFile
{
    public static string DefaultPath => Path.Combine(MasterData.Folder, "salas.json");

    public static IReadOnlyList<string> Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path))?
                .Where(name => !string.IsNullOrWhiteSpace(name)).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public static void Save(string path, IReadOnlyList<string> rooms)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(rooms));
        File.Move(tempPath, path, overwrite: true);
    }
}
