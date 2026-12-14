using System.IO;
using System.Windows;
using System.Windows.Controls;
using Midview.Protocol;

namespace Midview.Master;

// Rooms ("salas", Rooms): "Telas" > "+ Nova sala..." names one, the tile
// menu's "Mover para a sala" puts machines in it (or back to "Sem sala"),
// a machine paired while a room is chosen joins it (AddMachines), and
// Máquinas da sala > Avançado > Salas renames or deletes one.
public partial class MainWindow
{
    internal const string MoveToRoomUid = "mover-sala";

    // "+ Nova sala...": saved in the list of rooms, then chosen in "Telas".
    private void NewRoom()
    {
        var existing = EffectiveRooms();
        var window = new NewRoomWindow(existing) { Owner = this };
        if (window.ShowDialog() != true || window.RoomName is not { } name)
        {
            return;
        }
        try
        {
            RoomsFile.Save(RoomsFile.DefaultPath, existing.Append(name).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"A sala {name} não pôde ser gravada em disco: {ErrorText.Describe(ex)}");
            return;
        }
        ShowRoom(name);
    }

    // Built at each opening of the tile menu: hidden while no room exists.
    private void FillMoveToRoomItem(ContextMenu menu, MachineTile tile)
    {
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Uid == MoveToRoomUid) is not { } item)
        {
            return;
        }
        FillMoveToRoom(item, EffectiveRooms(), MachinesOf(tile), room => MoveToRoom(tile, room));
    }

    // One item per room, checked when every machine the menu acts on is in
    // it, then "Sem sala" (checked when none of them has a room).
    internal static void FillMoveToRoom(
        MenuItem item, IReadOnlyList<string> rooms, IReadOnlyList<KnownMachine> targets, Action<string?> move)
    {
        item.Items.Clear();
        item.Visibility = rooms.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (rooms.Count == 0)
        {
            return;
        }
        foreach (var room in rooms)
        {
            item.Items.Add(Choice(room, targets.All(machine => Rooms.SameRoom(machine.Room, room)), room));
        }
        item.Items.Add(new Separator());
        item.Items.Add(Choice("Sem sala", targets.All(machine => machine.Room is null), null));

        MenuItem Choice(string header, bool chosen, string? room)
        {
            var choice = new MenuItem { Header = header, IsCheckable = true, IsChecked = chosen };
            choice.Click += (_, _) => move(room);
            return choice;
        }
    }

    // The tile, or all the selected ones when it is part of the selection.
    // Their tiles stay (screen, lock and poller): only their room changes;
    // the list is saved once.
    private void MoveToRoom(MachineTile tile, string? room)
    {
        var names = TargetsOf(tile).Select(target => target.Machine.Name).ToList();
        if (names.Count == 0)
        {
            return;
        }
        ChangeRooms(roster => Rooms.MovedTo(roster, names, room));
        try
        {
            SaveRoster();
            StatusTextBlock.Text = RoomsText.Moved(names, room?.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Mudou de sala, mas a lista não pôde ser gravada em disco: {ErrorText.Describe(ex)}");
        }
    }

    // The rooms there are: salas.json's plus any a machine (hidden or not)
    // still names (Rooms.Effective).
    private IReadOnlyList<string> EffectiveRooms() =>
        Rooms.Effective(RoomsFile.Load(RoomsFile.DefaultPath), _tiles.Select(tile => tile.Machine).Concat(_hiddenMachines));

    // Each room with its number of machines; hidden ones are not tiles, so
    // they stay out of the count, as in "Telas".
    private IReadOnlyList<(string Name, int Count)> RoomsWithCounts()
    {
        var shown = _tiles.Select(tile => tile.Machine).ToList();
        return EffectiveRooms().Select(name => (name, Rooms.CountIn(shown, name))).ToList();
    }

    // For the delete question: hidden machines in the room lose it too.
    private int MachinesInRoom(string room) =>
        Rooms.CountIn(_tiles.Select(tile => tile.Machine).Concat(_hiddenMachines), room);

    // The machines' rooms changed by change, the hidden ones too. Their tiles
    // stay (screen, lock and poller): only their room changes. The caller
    // saves the list (SaveRoster) once.
    private void ChangeRooms(Func<IReadOnlyList<KnownMachine>, IReadOnlyList<KnownMachine>> change)
    {
        var roster = _tiles.Select(each => each.Machine).ToList();
        var changed = change(roster);
        for (var i = 0; i < roster.Count; i++)
        {
            if (changed[i] != roster[i])
            {
                _tiles[i].PlaceInRoom(changed[i].Room);
            }
        }
        var hidden = change(_hiddenMachines.ToList());
        _hiddenMachines.Clear();
        _hiddenMachines.AddRange(hidden);

        // A room chosen in "Telas" may now show more or fewer of them.
        _shownTiles.Refresh();
        UpdateEmptyHint();
        PublishRoster(); // the copies other parts keep, and the buttons
    }

    // "Renomear...": the problem with the name, or null once renamed in the
    // list of rooms and on its machines; chosen in "Telas", it stays chosen.
    private string? RenameRoom(string from, string to)
    {
        var rooms = EffectiveRooms();
        if (Rooms.RenameProblem(to, from, rooms) is { } problem)
        {
            return problem;
        }
        to = to.Trim();
        try
        {
            RoomsFile.Save(RoomsFile.DefaultPath, Rooms.RenamedIn(rooms, from, to));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"A sala não pôde ser renomeada: {ErrorText.Describe(ex)}";
        }
        // The chosen room is renamed before the grid refreshes, so the
        // refresh already uses the new name and the selection is kept.
        var renamedChosen = Rooms.SameRoom(_room, from);
        if (renamedChosen)
        {
            _room = Rooms.AfterRename(_room, from, to);
        }
        ChangeRooms(roster => Rooms.Renamed(roster, from, to));
        if (renamedChosen)
        {
            ShowChosenScreens();
        }
        SaveRoomsRoster($"A sala {from} agora se chama {to}.");
        return null;
    }

    // "Apagar": out of the list of rooms; its machines stay, without a room.
    // Chosen in "Telas", the grid goes back to Todos.
    private void DeleteRoom(string room)
    {
        try
        {
            RoomsFile.Save(RoomsFile.DefaultPath, Rooms.RemovedFrom(EffectiveRooms(), room));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"A sala {room} não pôde ser apagada: {ErrorText.Describe(ex)}");
            return;
        }
        // Chosen room deleted: back to Todos before the grid refreshes, so
        // the selection is not pruned by an empty grid in between.
        var deletedChosen = Rooms.SameRoom(_room, room);
        if (deletedChosen)
        {
            _room = Rooms.AfterDelete(_room, room);
            _devices = DeviceFilter.All;
        }
        ChangeRooms(roster => Rooms.Removed(roster, room));
        if (deletedChosen)
        {
            ShowChosenScreens();
        }
        SaveRoomsRoster($"A sala {room} foi apagada; as máquinas dela ficaram sem sala.");
    }

    private void SaveRoomsRoster(string done)
    {
        try
        {
            SaveRoster();
            StatusTextBlock.Text = done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"A sala mudou, mas a lista não pôde ser gravada em disco: {ErrorText.Describe(ex)}");
        }
    }
}
