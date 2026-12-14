using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Midview.Master;
using Xunit;

// The "Salas" card in Máquinas da sala > Avançado (MachinesWindow.FillRoomRows).
public class RoomsCardTests
{
    [Fact]
    public void With_no_room_the_card_says_how_to_create_one()
    {
        InSta(() =>
        {
            var rows = new StackPanel();
            var none = new TextBlock();

            MachinesWindow.FillRoomRows(rows, none, [], _ => { }, _ => { });

            Assert.Empty(rows.Children);
            Assert.Equal(Visibility.Visible, none.Visibility);
            Assert.Equal("Nenhuma sala criada. Crie uma em Telas › + Nova sala.", none.Text);
        });
    }

    [Fact]
    public void One_row_per_room_by_name_with_rename_and_delete()
    {
        InSta(() =>
        {
            var rows = new StackPanel();
            var none = new TextBlock();
            var renamed = new List<string>();
            var deleted = new List<string>();

            MachinesWindow.FillRoomRows(rows, none, [("Lab 2", 0), ("Lab 1", 3)], renamed.Add, deleted.Add);

            Assert.Equal(Visibility.Collapsed, none.Visibility);
            Assert.Equal(2, rows.Children.Count);
            var first = (Panel)rows.Children[0];
            Assert.Equal("Lab 1 (3)", first.Children.OfType<TextBlock>().Single().Text);
            var buttons = first.Children.OfType<Panel>().Single().Children.OfType<Button>().ToList();
            Assert.Equal(new object[] { "Renomear...", "Apagar" }, buttons.Select(button => button.Content));

            buttons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            buttons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(["Lab 1"], renamed);
            Assert.Equal(["Lab 1"], deleted);
        });
    }

    private static void InSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); } catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
