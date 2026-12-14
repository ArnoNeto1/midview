using System.Windows;

namespace Midview.Master;

// "Telas" > "+ Nova sala...": asks the new room's name. A name Rooms.Problem
// refuses is said under the field and the window stays open.
public partial class NewRoomWindow : MidviewWindow
{
    private readonly IReadOnlyList<string> _existing;

    public NewRoomWindow(IReadOnlyList<string> existing)
    {
        InitializeComponent();
        _existing = existing;
    }

    // Trimmed; set only when Criar closed the window.
    public string? RoomName { get; private set; }

    private void OnCreateClicked(object sender, RoutedEventArgs e)
    {
        if (Rooms.Problem(NameTextBox.Text, _existing) is { } problem)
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
