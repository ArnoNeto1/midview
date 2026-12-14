using System.Windows;

namespace Midview.Master;

// "Telas" > "+ Nova sala...": asks the new room's name. A name Rooms.Problem
// refuses is said under the field and the window stays open. Also
// "Renomear..." in Avançado > Salas, with the room's name to change.
public partial class NewRoomWindow : MidviewWindow
{
    // Why the name can't be used, or null (for a rename, once renamed).
    private readonly Func<string, string?> _problem;

    public NewRoomWindow(IReadOnlyList<string> existing)
    {
        InitializeComponent();
        _problem = name => Rooms.Problem(name, existing);
    }

    public NewRoomWindow(string room, Func<string, string?> rename)
    {
        InitializeComponent();
        _problem = rename;
        Title = "Renomear sala";
        RoomHeader.Heading = "Renomear sala";
        RoomHeader.Content = $"As máquinas da sala {room} continuam nela com o novo nome.";
        AcceptButton.Content = "Renomear";
        NameTextBox.Text = room;
        NameTextBox.SelectAll();
    }

    // Trimmed; set only when Criar closed the window.
    public string? RoomName { get; private set; }

    private void OnCreateClicked(object sender, RoutedEventArgs e)
    {
        if (_problem(NameTextBox.Text) is { } problem)
        {
            ErrorTextBlock.Text = problem;
            NameTextBox.Focus();
            NameTextBox.SelectAll();
            return;
        }
        RoomName = NameTextBox.Text.Trim();
        DialogResult = true;
    }
}
