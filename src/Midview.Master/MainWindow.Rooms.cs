using System.IO;
using System.Windows;
using System.Windows.Controls;
using Midview.Protocol;

namespace Midview.Master;

// Rooms ("salas", Rooms): "Telas" > "+ Nova sala..." names one, the tile
// menu's "Mover para a sala" puts machines in it (or back to "Sem sala"),
// and a machine paired while a room is chosen joins it (AddMachines).
public partial class MainWindow
{
    internal const string MoveToRoomUid = "mover-sala";

    // "+ Nova sala...": saved in the list of rooms, then chosen in "Telas".
    private void NewRoom()
    {
        var existing = RoomsFile.Load(RoomsFile.DefaultPath);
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
        FillMoveToRoom(item, RoomsFile.Load(RoomsFile.DefaultPath), MachinesOf(tile), room => MoveToRoom(tile, room));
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
        var roster = _tiles.Select(each => each.Machine).ToList();
        var moved = Rooms.MovedTo(roster, names, room);
        for (var i = 0; i < roster.Count; i++)
        {
            if (moved[i] != roster[i])
            {
                _tiles[i].PlaceInRoom(moved[i].Room);
            }
        }

        // A room chosen in "Telas" may now show more or fewer of them.
        _shownTiles.Refresh();
        UpdateEmptyHint();
        PublishRoster(); // the copies other parts keep, and the buttons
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
}
