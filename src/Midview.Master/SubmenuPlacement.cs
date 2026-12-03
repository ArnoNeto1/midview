using System.Windows;
using System.Windows.Controls.Primitives;

namespace Midview.Master;

// Where a menu item's submenu opens (the MenuItem template in
// Themes\Painel.Surfaces.xaml): to the right of its item, over the item's
// last pixels, or, where the screen has no room on the right, to the left
// over its first pixels. Either way the submenu touches its item, so the
// mouse goes straight from one to the other. With Placement="Right" and a
// -3 offset, a submenu WPF flipped to the left still moved 3 px left: a gap
// over the parent menu's edge, and a submenu that closed as the mouse
// crossed it (a tile's menu near the right of the grid, "Abrir site").
public static class SubmenuPlacement
{
    // How far the submenu reaches over its item.
    public const double Overlap = 3;

    // Up a little, so its first item lines up with the one that opened it.
    public const double Rise = -6;

    public static readonly CustomPopupPlacementCallback Callback = Place;

    public static CustomPopupPlacement[] Place(Size popupSize, Size targetSize, Point offset) =>
    [
        new(new Point(targetSize.Width - Overlap, Rise), PopupPrimaryAxis.Horizontal),
        new(new Point(Overlap - popupSize.Width, Rise), PopupPrimaryAxis.Horizontal),
    ];
}
