using System.Windows;
using System.Windows.Controls;

namespace Midview.Master;

// "Salas" in Avançado: the rooms chosen in "Telas" (Rooms), each with its
// number of machines, to rename or delete. The classroom grid owns them
// (MainWindow.RenameRoom/DeleteRoom); without the setting (null) the card
// isn't shown.
public partial class MachinesWindow
{
    // Rename returns why the name can't be used, or null once renamed.
    public sealed record RoomsSetting(
        Func<IReadOnlyList<(string Name, int Count)>> List, Func<string, string, string?> Rename, Action<string> Delete,
        Func<string, int> CountAll);

    private RoomsSetting? _rooms;

    private void ShowRoomsCard(RoomsSetting? rooms)
    {
        _rooms = rooms;
        RoomsCard.Visibility = rooms is null ? Visibility.Collapsed : Visibility.Visible;
        ShowRooms();
        // A room may be created in "Telas" while this window is open.
        Activated += (_, _) => ShowRooms();
    }

    private void ShowRooms()
    {
        if (_rooms is { } rooms)
        {
            FillRoomRows(RoomRowsPanel, NoRoomsTextBlock, rooms.List(), RenameRoom, DeleteRoom);
        }
    }

    // One row per room, by name as in "Telas": "{Name} ({Count})" with
    // "Renomear..." and "Apagar"; with none, the line on how to create one.
    internal static void FillRoomRows(
        Panel rows, TextBlock none, IReadOnlyList<(string Name, int Count)> rooms,
        Action<string> rename, Action<string> delete)
    {
        rows.Children.Clear();
        none.Text = RoomsText.NoRooms;
        none.Visibility = rooms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (name, count) in rooms.OrderBy(room => room.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = $"{name} ({count})", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetColumn(buttons, 1);
            buttons.Children.Add(RowButton("Renomear...", () => rename(name)));
            var remove = RowButton("Apagar", () => delete(name));
            remove.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(remove);
            row.Children.Add(buttons);
            rows.Children.Add(row);
        }

        static Button RowButton(string text, Action click)
        {
            var button = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
            button.Click += (_, _) => click();
            return button;
        }
    }

    private void RenameRoom(string room)
    {
        if (_rooms is not { } rooms)
        {
            return;
        }
        var window = new NewRoomWindow(room, to => rooms.Rename(room, to)) { Owner = this };
        if (window.ShowDialog() == true)
        {
            ShowRooms();
        }
    }

    // "Apagar" or "Cancelar"; cancelling is the default. The machines stay,
    // without a room.
    private void DeleteRoom(string room)
    {
        if (_rooms is not { } rooms)
        {
            return;
        }
        // Hidden machines count too: deleting also clears their room.
        var count = rooms.CountAll(room);
        if (!QuestionWindow.Ask(this, new QuestionContent(
                "Apagar a sala", MidviewMessage.IconFor(MessageBoxImage.Warning), "Apagar a sala", "Apagar", "Cancelar",
                Body: RoomsText.DeleteQuestion(room, count), NoIsDefault: true, Buttons: QuestionButtons.YesFirstDanger)))
        {
            return;
        }
        rooms.Delete(room);
        ShowRooms();
    }
}
