using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Midview.Master;
using Xunit;

// Where a menu item's submenu opens, beside its item (SubmenuPlacement).
public class SubmenuPlacementTests
{
    private static readonly Size Item = new(220, 30);
    private static readonly Size Submenu = new(440, 160);

    // Where it fits, to the right, over the item's last pixels, as before.
    [Fact]
    public void FirstChoice_IsToTheRightOverlappingTheItem()
    {
        var first = SubmenuPlacement.Place(Submenu, Item, new Point(0, 0))[0];

        Assert.Equal(new Point(Item.Width - SubmenuPlacement.Overlap, SubmenuPlacement.Rise), first.Point);
        Assert.Equal(PopupPrimaryAxis.Horizontal, first.PrimaryAxis);
    }

    // Near the screen's right edge it opens to the left, over the item's first
    // pixels too: no gap for the mouse to cross. WPF's own flip kept the -3
    // offset and left a gap there, and the submenu closed on the way to it.
    [Fact]
    public void SecondChoice_IsToTheLeftOverlappingTheItem()
    {
        var second = SubmenuPlacement.Place(Submenu, Item, new Point(0, 0))[1];

        Assert.Equal(new Point(SubmenuPlacement.Overlap - Submenu.Width, SubmenuPlacement.Rise), second.Point);
        Assert.True(second.Point.X + Submenu.Width > 0);
        Assert.Equal(PopupPrimaryAxis.Horizontal, second.PrimaryAxis);
    }

    // The theme's menu items use it: their submenu popup is placed by it.
    [Fact]
    public void TheThemesMenuItemPlacesItsSubmenuThisWay()
    {
        InSta(() =>
        {
            // As App.xaml merges them: each finds the ones before it. A plain
            // Application, never Midview.Master.App (it would start the Master).
            var theme = (Application.Current ?? new Application()).Resources;
            foreach (var name in new[] { "Colors", "Controls", "Choices", "Surfaces" })
            {
                theme.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(
                    new Uri($"/Midview.Master;component/Themes/Painel.{name}.xaml", UriKind.Relative)));
            }
            var item = new MenuItem { Style = (Style)theme[typeof(MenuItem)] };
            item.ApplyTemplate();

            var popup = (Popup)item.Template.FindName("PART_Popup", item);
            Assert.Equal(PlacementMode.Custom, popup.Placement);
            Assert.Same(SubmenuPlacement.Callback, popup.CustomPopupPlacementCallback);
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
