using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Midview.Protocol;

namespace Midview.Master;

// The classroom console: one live thumbnail per machine in the teacher's
// classroom list; clicking one selects it, and "Ver a tela" or "Controlar"
// opens its screen. Testing and saving machines, one-off connections and
// site-blocking commands live in AddMachineWindow. Several machines can be
// selected (Ctrl/Shift+click, or a rectangle dragged over the grid's empty
// space), and a tile's menu then acts on all of them.
public partial class MainWindow : MidviewWindow
{
    private readonly X509Certificate2 _masterCertificate = MasterIdentity.LoadOrCreate(MasterIdentity.DefaultCertificatePath);
    private readonly ObservableCollection<MachineTile> _tiles = new();
    private readonly Dictionary<MachineTile, ThumbnailPoller> _pollers = new();

    // At most one conversation per machine: asking again brings the open
    // one to the front instead of popping a second window up on the student.
    private readonly Dictionary<string, ChatWindow> _chatWindows = new(StringComparer.OrdinalIgnoreCase);

    // The same for every other window: one per action and machines (OpenOnce).
    private readonly OpenOnce<Window> _openWindows = new();

    // The teacher's power timetable; the pollers read it on their own
    // threads to hand it to each machine's Agent.
    private PowerSchedule? _powerSchedule;
    private AppBlockPolicy? _appBlockPolicy;
    // The class's app block for phones (PhoneAppBlockFile), apart from the PCs' one.
    private PhoneAppPolicy? _phoneAppPolicy;

    // The grid's selection: a plain click picks one, Ctrl/Shift add more, and a
    // rectangle dragged over the grid's empty space picks every tile it
    // touches. "Ver a tela" and "Controlar" need exactly one; a tile's menu
    // acts on all of them (TargetsOf).
    private readonly GridSelection<MachineTile> _selection;

    // A press on the grid's empty space that may become a selection rectangle:
    // where it started (on GridSurface, so it scrolls with the tiles), whether
    // Ctrl was held (the rectangle then adds to the selection), and whether the
    // mouse has moved far enough yet to be a drag rather than a click.
    private Point? _bandStart;
    private bool _bandAdds;
    private bool _bandDragging;

    // The tile menu's items shown only with several machines selected, and
    // those for one machine only (MainWindow.xaml).
    private const string SeveralOnlyTag = "varias";
    private const string OneOnlyTag = "uma";
    // The menu's one item that locks or gives back the screen (OnMachineMenuOpening words it).
    private const string ScreenLockTag = "bloqueio";
    internal const string PhoneOnlyTag = "celular";

    // The machines whose screen is locked, each kept so by its own
    // connection; how each one last answered, for the status line.
    private readonly Dictionary<MachineTile, ScreenLockKeeper> _screenLocks = new();
    // Alongside each screen lock, hides "Switch user" on that machine while it
    // is locked (only where the machine's Agent thumbprint is known).
    private readonly Dictionary<MachineTile, SwitchUserBlockKeeper> _switchUserBlocks = new();
    private readonly Dictionary<MachineTile, (bool Locked, string Detail)> _screenLockStatus = new();

    // Machines locked at least once since the teacher locked them: one that
    // isn't locked anymore got out (signed out, restarted, switched user).
    private readonly HashSet<MachineTile> _wereLocked = new();

    // "Só online": the grid shows only the machines that answer (GridFilter).
    // _shownTiles is the grid's own list of _tiles (its default view),
    // filtered and kept up to date as machines answer or stop answering;
    // selecting only ever reaches the tiles it shows.
    private bool _onlineOnly;
    // With the room organized, "Só online" keeps each tile at its place
    // instead of closing them up (GridView.KeepPlacesOnline).
    private bool _keepPlacesOnline;
    // "Todos / Computadores / Celulares" (GridFilter), kept the same way.
    private DeviceFilter _devices;
    // The room chosen in "Telas" (Rooms), null with none: it forces _devices
    // to Todos and narrows the grid and the toolbar to its machines.
    private string? _room;
    private readonly ListCollectionView _shownTiles;

    public MainWindow()
    {
        InitializeComponent();
        // Wide enough for the toolbar on one row, but never past a smaller screen.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        MachinesItemsControl.ItemsSource = _tiles;
        _shownTiles = (ListCollectionView)CollectionViewSource.GetDefaultView(_tiles);
        _shownTiles.Filter = item => GridFilter.Shows((MachineTile)item, _onlineOnly, _devices, _room);
        // By name, whatever order the list has them in (TileOrder).
        _shownTiles.CustomSort = TileOrder.Instance;
        _shownTiles.IsLiveFiltering = true;
        _shownTiles.LiveFilteringProperties.Add(nameof(MachineTile.Presence));
        ((INotifyCollectionChanged)_shownTiles).CollectionChanged += OnShownTilesChanged;
        _selection = new GridSelection<MachineTile>(new ShownTiles(_shownTiles));
        _dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var roster = LoadRoster();
        var gridView = GridViewFile.Load(GridViewFile.DefaultPath)
            .InRoomsOf(Rooms.Effective(RoomsFile.Load(RoomsFile.DefaultPath), roster));
        LoadTileLayout(gridView);
        _onlineOnly = gridView.OnlineOnly;
        _keepPlacesOnline = gridView.KeepPlacesOnline;
        _downloadAlerts = gridView.Alerts;
        OnlineOnlyButton.IsChecked = _onlineOnly;
        _devices = gridView.Devices;
        _room = gridView.Room;
        ShowScreensBadge();
        _powerSchedule = LoadPowerSchedule();
        _appBlockPolicy = LoadAppBlockPolicy();
        _phoneAppPolicy = LoadPhoneAppBlockPolicy();
        _classSync = StartClassFolder();
        StartClassHome();

        foreach (var machine in roster)
        {
            if (machine.Hidden)
            {
                _hiddenMachines.Add(machine);
            }
            else
            {
                InsertTile(_tiles.Count, machine);
            }
        }
        ShowScreensBadge();
        // A machine hidden from the room: said at once, so it is not forgotten.
        if (_hiddenMachines.Count > 0 && string.IsNullOrEmpty(StatusTextBlock.Text))
        {
            StatusTextBlock.Text = SelectionStatus();
        }
        UpdateEmptyHint();
        ShowClassLesson();
        _tiles.CollectionChanged += (_, _) =>
        {
            _machinesWindow?.ShowPhoneUpdateCard();
            _machinesWindow?.ShowRoomDevices();
        };
    }

    // A click only selects the machine (the right button marks it while its
    // menu is open, OnMachineMenuOpening). Watching its screen
    // or controlling it -- which locks the student's keyboard and mouse -- is
    // chosen on purpose with the toolbar's buttons or the tile's menu.
    private void OnMachineClicked(object sender, RoutedEventArgs e) => SelectTileOf(sender);

    // Two clicks open the screen, as "Ver a tela" does. With Shift or Ctrl
    // they stay selection clicks. The selection goes back to what it was
    // before the first of them: the tile is not left selected, or the
    // toolbar's next press would reach only it.
    private void OnMachineDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers == ModifierKeys.None
            && ((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            if (_selectionBeforeClick is { } before && before.Tile == tile)
            {
                _selection.Restore(before.Saved);
                RefreshSelection();
            }
            _selectionBeforeClick = null;
            // The second release would select the tile again (SelectTileOf).
            _doubleClickedTile = tile;
            OpenScreen(tile, control: false);
        }
    }

    // The selection before the last plain click on a tile, for a double click
    // to put back.
    private (MachineTile Tile, GridSelection<MachineTile>.Saved Saved)? _selectionBeforeClick;

    // The tile just double-clicked, whose second release is no selection
    // click; let go at the next first press (OnTilePressed).
    private MachineTile? _doubleClickedTile;

    // The selection before a tile's menu opened: the menu marks its tile only
    // while it is open (OnMachineMenuClosed puts the selection back).
    private GridSelection<MachineTile>.Saved? _selectionBeforeMenu;

    private void SelectTileOf(object sender)
    {
        if (((FrameworkElement)sender).DataContext is not MachineTile tile)
        {
            return;
        }
        if (_doubleClickedTile == tile)
        {
            _doubleClickedTile = null;
            return;
        }
        _selectionBeforeClick = (tile, _selection.Save());
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            _selection.ShiftClick(tile);
        }
        else if (modifiers.HasFlag(ModifierKeys.Control))
        {
            _selection.CtrlClick(tile);
        }
        else
        {
            _selection.Click(tile);
        }
        RefreshSelection();
    }

    // Paints the tiles, enables the buttons that need one machine, and shows
    // what is selected -- after any change to _selection. sayIt false leaves
    // the status bar as it is (a tile's menu, marking its tile for a moment).
    private void RefreshSelection(bool sayIt = true)
    {
        var marked = new HashSet<MachineTile>(_selection.Selected);
        foreach (var tile in _tiles)
        {
            tile.IsSelected = marked.Contains(tile);
        }

        var selected = ToolbarSelection();
        var machines = selected.Select(tile => tile.Machine).ToList();
        ViewButton.IsEnabled = selected.Count == 1 && DeviceSupport.IsEnabled(machines, ToolbarAction.View);
        ControlButton.IsEnabled = selected.Count == 1 && DeviceSupport.IsEnabled(machines, ToolbarAction.Control);
        ControlButton.ToolTip = selected.Count == 1 && machines[0].IsPhone ? PhoneControl.ToolbarToolTip : PcControlToolTip;
        UpdateActionButtons();
        if (sayIt)
        {
            StatusTextBlock.Text = SelectionStatus();
        }
    }

    // With nothing selected, whom the toolbar reaches while "Telas" leaves
    // machines out ("Só nos celulares (3).").
    private string SelectionStatus()
    {
        var selected = ToolbarSelection();
        return selected.Count switch
        {
            0 => string.Join(" ", new[] { ReachNotice(), HiddenMachinesText.Reminder(_hiddenMachines.Count) }.OfType<string>()),
            1 => $"Selecionada: {selected[0].Name}",
            _ => $"Selecionadas: {selected.Count}",
        };
    }

    // The selection "Ver a tela" and "Controlar" go by (the other toolbar
    // buttons reach the whole room the "Telas" filter shows, whatever is
    // selected: DeviceSupport.ToolbarReach): while a tile's menu is open and marks
    // its tile, the one there was before (the menu's own actions go by
    // TargetsOf), so neither the toolbar's buttons nor what the status bar
    // says of its reach change with the menu.
    private IReadOnlyList<MachineTile> ToolbarSelection() =>
        _selectionBeforeMenu is { } before ? before.Items.Where(_tiles.Contains).ToList() : _selection.Selected;

    private string? ReachNotice() =>
        DeviceSupport.ReachNotice(_devices, ToolbarTiles(ToolbarAction.ScreenLock).Count, _tiles.Count, _room);

    // Greys the toolbar buttons that do not work on the machines they would
    // reach (ToolbarReach: every machine the "Telas" filter shows), and words the screen-lock button for them. A room, or a
    // filter, with no machines keeps them on, as they say so themselves when
    // clicked.
    private void UpdateActionButtons()
    {
        foreach (var button in ToolbarButtonsIn(ToolbarPanel))
        {
            if (DeviceActions.Of(button) is not { } action || action is ToolbarAction.View or ToolbarAction.Control)
            {
                continue;
            }
            var reach = ToolbarTiles(action);
            var machines = reach.Select(tile => tile.Machine).ToList();
            // One button for both: it also gives the locked screens back.
            button.IsEnabled = reach.Count == 0 || DeviceSupport.IsEnabled(machines, action)
                || (action == ToolbarAction.ScreenLock && reach.Any(_screenLocks.ContainsKey));
        }

        var (label, badge, toolTip) = ScreenLockText.ClassButton(
            ScreenLockReach.Releases(ToolbarTiles(ToolbarAction.ScreenLock), tile => tile.Machine, _screenLocks.ContainsKey));
        ScreenLockButton.Content = label;
        ScreenLockButton.Badge = badge;
        ScreenLockButton.ToolTip = toolTip;
    }

    private static IEnumerable<ToolbarButton> ToolbarButtonsIn(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is ToolbarButton button)
            {
                yield return button;
            }
            foreach (var inner in ToolbarButtonsIn(child))
            {
                yield return inner;
            }
        }
    }

    // A tile's menu: the items that do not work on any of the machines it
    // would act on are greyed.
    private void GreyUnsupportedItems(ItemCollection items, IReadOnlyList<MachineTile> targets)
    {
        var machines = targets.Select(target => target.Machine).ToList();
        foreach (var item in items.OfType<MenuItem>())
        {
            if (DeviceActions.Of(item) is { } action)
            {
                item.IsEnabled = DeviceSupport.IsEnabled(machines, action)
                    || (action == ToolbarAction.ScreenLock && targets.Any(_screenLocks.ContainsKey));
            }
        }
    }

    // A click on empty space or Esc. Nothing selected, nothing to change: the
    // status bar may still be saying how the last action went.
    private void ClearSelection()
    {
        if (_selection.Selected.Count == 0)
        {
            return;
        }
        _selection.Clear();
        RefreshSelection();
    }

    // Esc lets go of the selection, and of a rectangle being dragged.
    // Ctrl +, - and 0 resize the tiles.
    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && TileWidthForKey(e.Key) is { } width)
        {
            ResizeTiles(width);
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Escape)
        {
            return;
        }
        GridSurface.ReleaseMouseCapture();
        EndBand();
        // The tile last clicked keeps keyboard focus, and with it a focus
        // border: off it, so nothing on the grid looks selected after Esc.
        if (GridSurface.IsKeyboardFocusWithin)
        {
            MachinesScrollViewer.Focus();
        }
        ClearSelection();
        e.Handled = true;
    }

    private void OnOnlineOnlyClicked(object sender, RoutedEventArgs e) => ShowOnlineOnly(OnlineOnlyButton.IsChecked == true);

    // The button under "Nenhuma máquina online agora".
    private void OnShowAllMachinesClicked(object sender, RoutedEventArgs e)
    {
        ShowDevices(DeviceFilter.All);
        ShowOnlineOnly(false);
    }

    // Chosen in the "Telas" menu (MainWindow.Screens.cs); one of the three
    // is always on: choosing the one already on keeps it.
    // The toolbar then reaches what it shows (ToolbarReach); a screen locked
    // before stays locked, shown or not.
    private void ShowDevices(DeviceFilter devices)
    {
        _room = null;
        _devices = devices;
        ShowChosenScreens();
    }

    // A room chosen in "Telas" (or null, Todos): only its machines shown and
    // reached; a device kind doesn't combine with it.
    private void ShowRoom(string? room)
    {
        _room = room;
        _devices = DeviceFilter.All;
        ShowChosenScreens();
    }

    private void ShowChosenScreens()
    {
        ShowScreensBadge();
        _shownTiles.Refresh();
        UpdateEmptyHint();
        SaveGridView();
        UpdateActionButtons();
        if (_screenLocks.Count > 0)
        {
            ShowScreenLockStatus();
        }
        else
        {
            StatusTextBlock.Text = SelectionStatus();
        }
    }

    // The teacher turned "Só online" on or off: shown now, and the next time
    // Midview opens.
    private void ShowOnlineOnly(bool onlineOnly)
    {
        OnlineOnlyButton.IsChecked = onlineOnly;
        if (onlineOnly == _onlineOnly)
        {
            return;
        }
        _onlineOnly = onlineOnly;
        // The view's own Refresh: MachinesItemsControl.Items.Refresh() left
        // the hidden tiles in when tried.
        _shownTiles.Refresh();
        UpdateCompactRoom();
        UpdateEmptyHint();
        SaveGridView();
        if (_arranged)
        {
            StatusTextBlock.Text = onlineOnly ? OnlineRoomHint : string.Empty;
        }
    }

    // A tile the grid stopped showing ("Só online") leaves the selection, so
    // "Ver a tela", "Controlar" and a tile's menu never act on a hidden one.
    // Fewer or more shown, "Visualizar todos" fits them again.
    private void OnShownTilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _selection.Prune();
        if (!_selection.Selected.SequenceEqual(_tiles.Where(tile => tile.IsSelected)))
        {
            RefreshSelection();
        }
        FitSoon();
    }

    // The grid's filtered list, as GridSelection reads it: live, in grid order.
    private sealed class ShownTiles : IReadOnlyList<MachineTile>
    {
        private readonly ListCollectionView _view;

        public ShownTiles(ListCollectionView view) => _view = view;

        public int Count => _view.Count;

        public MachineTile this[int index] => (MachineTile)_view.GetItemAt(index);

        public IEnumerator<MachineTile> GetEnumerator() => _view.Cast<MachineTile>().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A press on the grid's empty space -- a tile, being a button, takes its
    // own presses, and the scroll bar is outside GridSurface. Moved far enough
    // it becomes a selection rectangle (UpdateBand); released before that it
    // is a click (OnGridSurfaceMouseUp).
    private void OnGridSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        _bandStart = e.GetPosition(GridSurface);
        _bandAdds = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        _bandDragging = false;
        _selection.BeginBand();
        // Off any tile clicked before, which would keep its focus border
        // even once the rectangle leaves it out.
        MachinesScrollViewer.Focus();
        GridSurface.CaptureMouse();
        e.Handled = true;
    }

    private void OnGridSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        if (_bandStart is { } start && GridSurface.IsMouseCaptured)
        {
            UpdateBand(start, e.GetPosition(GridSurface));
        }
    }

    // A plain click on empty space clears the selection. With Ctrl held it
    // leaves it, as a Ctrl-drag that touched no tile would.
    private void OnGridSurfaceMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_bandStart is null)
        {
            return;
        }
        var click = !_bandDragging;
        var adds = _bandAdds;
        GridSurface.ReleaseMouseCapture();
        EndBand();
        if (click && !adds)
        {
            ClearSelection();
        }
        e.Handled = true;
    }

    // Released, or taken away (another window came up): the rectangle goes,
    // and the selection stays as the rectangle last left it. LostMouseCapture
    // bubbles up from the tile buttons, which capture the mouse while pressed:
    // only the surface's own capture ending ends the rectangle.
    private void OnGridSurfaceLostCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, GridSurface))
        {
            EndBand();
            EndDrag();
        }
    }

    // The wheel can scroll the grid during a drag: the rectangle's far corner
    // stays under the mouse, over the tiles that moved there.
    private void OnMachinesScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_bandStart is { } start && GridSurface.IsMouseCaptured)
        {
            UpdateBand(start, Mouse.GetPosition(GridSurface));
        }
    }

    private void UpdateBand(Point start, Point current)
    {
        if (!_bandDragging)
        {
            if (!RubberBand.IsDrag(start, current))
            {
                return;
            }
            _bandDragging = true;
            SelectionBand.Visibility = Visibility.Visible;
        }

        var band = RubberBand.Between(start, current);
        Canvas.SetLeft(SelectionBand, band.X);
        Canvas.SetTop(SelectionBand, band.Y);
        SelectionBand.Width = band.Width;
        SelectionBand.Height = band.Height;

        // Only a change repaints and rewrites the status bar: the mouse moves
        // far more often than the rectangle reaches another tile.
        var before = _selection.Selected;
        _selection.Band(RubberBand.Touched(band, TileBounds()), _bandAdds);
        if (!before.SequenceEqual(_selection.Selected))
        {
            RefreshSelection();
        }
    }

    private void EndBand()
    {
        _bandStart = null;
        _bandDragging = false;
        SelectionBand.Visibility = Visibility.Collapsed;
    }

    // Each tile's card (the button, without its margin) on GridSurface, in
    // grid order, the same surface the rectangle is measured on.
    private IEnumerable<(MachineTile Item, Rect Bounds)> TileBounds()
    {
        foreach (var tile in _tiles)
        {
            if (MachinesItemsControl.ItemContainerGenerator.ContainerFromItem(tile) is DependencyObject container
                && VisualTreeHelper.GetChildrenCount(container) > 0
                && VisualTreeHelper.GetChild(container, 0) is FrameworkElement card
                && card.IsVisible)
            {
                yield return (tile, card.TransformToAncestor(GridSurface).TransformBounds(new Rect(card.RenderSize)));
            }
        }
    }

    // What a tile's menu acts on: every selected tile, in grid order, when
    // this one is part of a selection of several; otherwise just this one.
    private IReadOnlyList<MachineTile> TargetsOf(MachineTile tile) => _selection.TargetsOf(tile);

    private IReadOnlyList<KnownMachine> MachinesOf(MachineTile tile) =>
        TargetsOf(tile).Select(target => target.Machine).ToList();

    // From the right button or the menu key. A tile that is part of a
    // selection of several keeps it, for the menu to act on all of them;
    // otherwise the tile alone is marked while the menu is open, and the
    // selection there was comes back when it closes (OnMachineMenuClosed):
    // a right-click leaves no selection behind for the toolbar to act on.
    private void OnMachineMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (element.DataContext is not MachineTile tile || element.ContextMenu is not { } menu)
        {
            return;
        }
        _selectionBeforeMenu = _selection.Save();
        menu.Closed -= OnMachineMenuClosed;
        menu.Closed += OnMachineMenuClosed;
        _selection.RightClick(tile);
        RefreshSelection(sayIt: false);
        var targets = TargetsOf(tile);
        ShowMenuFor(menu, targets.Count);
        GreyUnsupportedItems(menu.Items, targets);
        ShowPhoneItems(menu, targets.Select(target => target.Machine).ToList());
        NameBlockProgramsItem(menu, targets.Select(target => target.Machine).ToList());
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.Uid == ConfigureDevicesUid))
        {
            var (kind, devices) = DevicesToConfigure(tile);
            item.Header = DeviceRoomText.MenuItem(kind, devices.Count);
        }
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, ScreenLockTag)))
        {
            item.Header = ScreenLockText.MachineMenuItem(targets.Any(_screenLocks.ContainsKey));
        }
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => DeviceActions.Of(item) == ToolbarAction.Control))
        {
            item.Header = PhoneControl.MenuItem(targets.Select(target => target.Machine).ToList());
        }
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.Uid == FindPhoneUid))
        {
            item.Header = FindPhonesMenuItem(targets.Select(target => target.Machine).ToList());
        }
        // Phones and tablets tell of no downloads (DownloadWatchKeeper.AppliesTo).
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.Uid == DownloadsUid))
        {
            item.Visibility = targets.All(target => target.Machine.IsPhone) ? Visibility.Collapsed : Visibility.Visible;
        }
        FillMoveToRoomItem(menu, tile);
    }

    // Whether the item's click comes before or after this, it acts on the
    // same machines (GridSelection.TargetsOf). The status bar keeps what the
    // item wrote.
    private void OnMachineMenuClosed(object sender, RoutedEventArgs e)
    {
        if (_selectionBeforeMenu is not { } before)
        {
            return;
        }
        _selectionBeforeMenu = null;
        _selection.Restore(before);
        RefreshSelection(sayIt: false);
    }

    // "Bloquear apps..." when the menu acts on phones alone (the phones'
    // window opens); "Bloquear programas..." otherwise. The same for "Abrir
    // programa", "Instalar programa..." and "Desinstalar programa..."
    // (PhoneProgramsText.MenuItem).
    internal static void NameBlockProgramsItem(ContextMenu menu, IReadOnlyList<KnownMachine> machines)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (DeviceActions.Of(item) == ToolbarAction.BlockPrograms)
            {
                item.Header = PhoneAppBlockText.BlockProgramsMenuItem(machines);
            }
            else if (DeviceActions.Of(item) is { } action && PhoneProgramsText.MenuItem(action, machines) is { } header)
            {
                item.Header = header;
            }
        }
    }

    // The items made for phones show only when a phone is among the machines
    // the menu acts on; a menu of PCs alone stays as it was.
    internal static void ShowPhoneItems(ContextMenu menu, IReadOnlyList<KnownMachine> machines)
    {
        var phones = machines.Any(machine => machine.IsPhone);
        foreach (var item in menu.Items.OfType<Control>().Where(item => Equals(item.Tag, PhoneOnlyTag)))
        {
            item.Visibility = phones ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // The phones among the machines ask their students again; the status bar says how each answered.
    private async void OnAskScreenAgainClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MachineTile tile)
        {
            return;
        }
        var targets = MachinesOf(tile);
        var phones = targets.Where(machine => machine.IsPhone).ToList();
        if (phones.Count == 0)
        {
            return;
        }

        StatusTextBlock.Text = "Pedindo de novo para ver a tela...";
        var lines = await Task.Run(() => phones.Select(phone =>
        {
            try
            {
                var (succeeded, detail) = ScreenConsentClient.Ask(phone, _masterCertificate);
                return ScreenConsentClient.Summary(phone.Name, succeeded, detail);
            }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException
                                           or System.Security.Authentication.AuthenticationException or TimeoutException)
            {
                return ScreenConsentClient.Summary(phone.Name, false, ErrorText.Describe(ex));
            }
        }).ToList());
        StatusTextBlock.Text = WithNotice(string.Join(" ", lines), DeviceSupport.PhoneOnlyLeftOutNotice(targets));
    }

    // With several machines the menu first says how many, and leaves out what
    // only makes sense for one (watching, controlling, chatting, uninstalling,
    // editing, removing); with one it is the menu it always was.
    private static void ShowMenuFor(ContextMenu menu, int machines)
    {
        var several = machines > 1;
        foreach (var item in menu.Items.OfType<Control>())
        {
            switch (item.Tag)
            {
                case SeveralOnlyTag:
                    item.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
                    if (item is MenuItem header)
                    {
                        header.Header = $"{machines} máquinas selecionadas";
                    }
                    break;
                case OneOnlyTag:
                    item.Visibility = several ? Visibility.Collapsed : Visibility.Visible;
                    break;
            }
        }
    }

    private void OnViewSelectedClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarSelection() is [var tile])
        {
            OpenScreen(tile, control: false);
        }
    }

    // The toolbar's "Controlar" for a PC (a phone's: PhoneControl.ToolbarToolTip).
    private const string PcControlToolTip = "Controla a máquina selecionada e trava o teclado e o mouse do aluno.";

    private void OnControlSelectedClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarSelection() is [var tile])
        {
            OpenScreen(tile, control: true);
        }
    }

    private void OnViewMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenScreen(tile, control: false);
        }
    }

    private void OnControlMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenScreen(tile, control: true);
        }
    }

    // One window per machine: asking again brings it back, and a click while
    // it is still connecting makes no second connection.
    private async void OpenScreen(MachineTile tile, bool control)
    {
        var machine = tile.Machine;
        IReadOnlyList<KnownMachine> onlyThis = new[] { machine };
        if (!SupportedTargets(ref onlyThis, control ? ToolbarAction.Control : ToolbarAction.View))
        {
            return;
        }
        var key = OpenOnce<Window>.Key("tela", new[] { machine.Name });
        if (_openWindows.TryGet(key, out var open))
        {
            BringBack(open);
            return;
        }
        if (!_openWindows.TryStartOpening(key))
        {
            return;
        }

        StatusTextBlock.Text = $"Conectando a {machine.Name}...";
        try
        {
            var (client, endpoint, helperProblem) = await Task.Run(() => ConnectForScreen(machine, control));

            StatusTextBlock.Text = string.Empty;
            ViewControlWindow? window = null;
            // "Controlar" pressed in a window that was only watching: it
            // reopens controlling, as the menu's "Controlar" does, so it goes
            // through the helper and reaches the UAC prompt.
            void ControlThroughHelper()
            {
                window?.Close();
                OpenScreen(tile, control: true);
            }
            window = new ViewControlWindow(
                client, machine.Name, control, endpoint, machine, _masterCertificate, helperProblem, ControlThroughHelper);
            _openWindows.Add(key, window);
            window.Closed += (_, _) => _openWindows.Remove(key, window);
            window.Show();
        }
        catch (Exception ex)
        {
            _openWindows.StopOpening(key);
            // An action's result, not a warning: it goes like any other (MainWindow.StatusBar.cs).
            StatusTextBlock.Text = $"Não foi possível conectar a {machine.Name}: {FailureText.Describe(ex)}";
        }
    }

    // How long the helper gets to answer before control falls back to the
    // Session: a machine with no helper (or one its firewall hides) must not
    // make the teacher wait.
    private static readonly TimeSpan HelperConnectTimeout = TimeSpan.FromSeconds(2);

    // Watching always uses the Session. Controlling tries the helper first,
    // which can follow the screen onto the UAC prompt, and on any failure --
    // refused, timed out, a handshake that doesn't trust it -- connects the
    // Session as it always has, so the helper never stands between the
    // teacher and a working connection. Runs off the window's thread.
    // HelperProblem: why the helper couldn't be reached, for the window to
    // say (HelperFallback); null when it was or wasn't tried.
    private (ConnectionClient Client, ControlEndpoint Endpoint, Exception? HelperProblem) ConnectForScreen(
        KnownMachine machine, bool control)
    {
        Exception? helperProblem = null;
        if (control && !machine.IsPhone && !string.IsNullOrEmpty(machine.AgentThumbprint))
        {
            try
            {
                var (_, helperPort, helperThumbprint) = ControlChoice.Choose(machine, helperReachable: true);
                var helper = ConnectionClient.Connect(
                    machine.HostAddress, helperPort, helperThumbprint, _masterCertificate, HelperConnectTimeout);
                return (helper, ControlEndpoint.Helper, null);
            }
            catch (Exception ex)
            {
                // Falls through to the Session.
                helperProblem = ex;
            }
        }

        var (endpoint, port, thumbprint) = ControlChoice.Choose(machine, helperReachable: false);
        var session = ConnectionClient.Connect(machine.HostAddress, port, thumbprint, _masterCertificate);
        return (session, endpoint, helperProblem);
    }

    // The window for this action and these machines: the one already open,
    // brought back, or a new one from create.
    private void ShowOnce(string action, IEnumerable<KnownMachine> targets, Func<Window> create)
    {
        ClearEarlierStatus(); // the window says how it goes (MainWindow.StatusBar.cs)
        var key = OpenOnce<Window>.Key(action, targets.Select(machine => machine.Name));
        if (_openWindows.TryGet(key, out var open))
        {
            BringBack(open);
            return;
        }

        var window = create();
        _openWindows.Add(key, window);
        window.Closed += (_, _) => _openWindows.Remove(key, window);
        OwnedWindow.ReturnToOwnerWhenClosed(window);
        window.Show();
    }

    // Targets are machines of the classroom list, each once, so as many of
    // them as tiles is all of them: the windows then say "turma toda"
    // (TargetsText) instead of naming them.
    // Phones don't count toward an action they don't support: they are not part of the class it reaches.
    private bool IsWholeClass(IReadOnlyList<KnownMachine> targets, ToolbarAction action) =>
        targets.Count == _tiles.Count(tile => DeviceSupport.Supports(tile.Machine.Kind, action));

    // Keeps only the machines that can do the action, saying in the status
    // bar how many were left out (DeviceSupport.LeftOutNotice). False when
    // none is left: nothing to act on.
    private bool SupportedTargets(ref IReadOnlyList<KnownMachine> targets, ToolbarAction action) =>
        SupportedTargets(ref targets, action, out _);

    // Also gives the notice, for an action that writes its own status after
    // this one: it adds the notice to its text, so it is not lost.
    private bool SupportedTargets(ref IReadOnlyList<KnownMachine> targets, ToolbarAction action, out string? notice)
    {
        notice = DeviceSupport.LeftOutNotice(targets, action);
        if (notice is not null)
        {
            ShowNotice(notice);
        }
        targets = targets.Where(machine => DeviceSupport.Supports(machine.Kind, action)).ToList();
        return targets.Count > 0;
    }

    private static string WithNotice(string text, string? notice) => notice is null ? text : $"{text} {notice}";

    private static string? Joined(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first} {second}";

    // How many phones the last lock left out, for every status line about it.
    private string? _screenLockLeftOut;

    private static void BringBack(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
    }

    // One button for both, for the machines it reaches (the selection, or
    // every one the "Telas" filter shows): it locks them, or gives them back
    // -- while any is locked with nothing selected, while every one is with
    // a selection (ScreenLockReach). The others keep what they have.
    private void OnScreenLockClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTileTargets(ToolbarAction.ScreenLock, "bloquear") is not { } reach)
        {
            return;
        }
        var (_, unlock) = ScreenLockReach.Plan(reach, tile => tile.Machine, _screenLocks.ContainsKey);
        if (unlock.Count > 0)
        {
            Unlock(unlock);
        }
        else
        {
            Lock(reach);
        }
    }

    private void Lock(IReadOnlyList<MachineTile> reach)
    {
        IReadOnlyList<KnownMachine> machines = reach.Select(tile => tile.Machine).ToList();
        if (!SupportedTargets(ref machines, ToolbarAction.ScreenLock, out var leftOut))
        {
            return;
        }
        _screenLockLeftOut = leftOut;
        var (toLock, _) = ScreenLockReach.Plan(reach, tile => tile.Machine, _screenLocks.ContainsKey);
        foreach (var tile in toLock)
        {
            LockScreen(tile);
        }
        ShowScreenLockStatus();
    }

    // Says how many stay locked: the machines out of the button's reach.
    private void Unlock(IReadOnlyList<MachineTile> tiles)
    {
        foreach (var tile in tiles)
        {
            UnlockScreen(tile);
        }
        StatusTextBlock.Text = WithNotice(
            _screenLocks.Count > 0 ? $"Telas desbloqueadas. Continuam bloqueadas: {_screenLocks.Count}." : "Telas desbloqueadas.",
            ReachNotice());
    }

    // One item for both, like the toolbar's button: while any of the machines
    // it acts on is locked it gives them back, otherwise it locks them.
    private void OnScreenLockMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MachineTile tile)
        {
            return;
        }
        var targets = TargetsOf(tile);
        if (targets.Any(_screenLocks.ContainsKey))
        {
            foreach (var target in targets)
            {
                UnlockScreen(target);
            }
            StatusTextBlock.Text = targets.Count == 1
                ? $"Tela de {tile.Name} desbloqueada."
                : $"Telas de {targets.Count} máquinas desbloqueadas.";
        }
        else
        {
            IReadOnlyList<KnownMachine> machines = targets.Select(target => target.Machine).ToList();
            if (!SupportedTargets(ref machines, ToolbarAction.ScreenLock, out var leftOut))
            {
                return;
            }
            _screenLockLeftOut = leftOut;
            foreach (var target in targets.Where(target => DeviceSupport.Supports(target.Machine.Kind, ToolbarAction.ScreenLock)))
            {
                LockScreen(target);
            }
            ShowScreenLockStatus();
        }
    }

    private void LockScreen(MachineTile tile)
    {
        if (_screenLocks.ContainsKey(tile))
        {
            return;
        }
        var keeper = new ScreenLockKeeper(tile.Machine, _masterCertificate);
        keeper.StatusChanged += (locked, detail) => Dispatcher.InvokeAsync(() =>
        {
            if (_screenLocks.TryGetValue(tile, out var current) && current == keeper)
            {
                var wasLocked = _wereLocked.Contains(tile);
                if (locked)
                {
                    _wereLocked.Add(tile);
                }
                _screenLockStatus[tile] = (locked, detail);
                var (text, alert) = ScreenLockText.Badge(locked, wasLocked, detail);
                tile.ShowScreenLock(text, alert);
                ShowScreenLockStatus();
            }
        });
        _screenLocks[tile] = keeper;
        tile.ShowScreenLock(ScreenLockText.Locking, alert: false);
        keeper.Start();

        // Also close the Ctrl+Alt+Del escapes while it's locked (switch user, the
        // Task Manager, sign out, lock, change password, power), so the student can't get past the lock. Only when
        // the Agent thumbprint is known (machines paired before it simply keep
        // the screen lock without this). Never for a phone: it has no such Agent.
        if (SwitchUserBlockKeeper.AppliesTo(tile.Machine) && tile.Machine.AgentThumbprint is { } agentThumbprint)
        {
            var block = new SwitchUserBlockKeeper(tile.Machine, agentThumbprint, _masterCertificate);
            _switchUserBlocks[tile] = block;
            block.Start();
        }
        UpdateActionButtons();
    }

    private void UnlockScreen(MachineTile tile)
    {
        if (_screenLocks.Remove(tile, out var keeper))
        {
            keeper.Dispose();
        }
        if (_switchUserBlocks.Remove(tile, out var block))
        {
            block.Dispose();
        }
        _screenLockStatus.Remove(tile);
        _wereLocked.Remove(tile);
        if (_screenLocks.Count == 0)
        {
            _screenLockLeftOut = null;
        }
        tile.ShowScreenLock(string.Empty, alert: false);
        UpdateActionButtons();
    }

    // "Telas bloqueadas: 12 de 14. Saíram do bloqueio: Aluno-03 (Sem
    // usuário logado). Não bloqueou: Aluno-07 (Offline)."
    private void ShowScreenLockStatus()
    {
        if (_screenLocks.Count == 0)
        {
            return;
        }
        var locked = _screenLockStatus.Values.Count(status => status.Locked);
        var notLocked = _screenLockStatus.Where(pair => !pair.Value.Locked).ToList();
        string Names(IEnumerable<KeyValuePair<MachineTile, (bool Locked, string Detail)>> machines) =>
            string.Join(", ", machines.Select(pair => $"{pair.Key.Name} ({pair.Value.Detail})"));
        var gotOut = notLocked.Where(pair => _wereLocked.Contains(pair.Key)).ToList();
        var failed = notLocked.Where(pair => !_wereLocked.Contains(pair.Key)).ToList();
        var waiting = _screenLocks.Count - _screenLockStatus.Count;
        StatusTextBlock.Text = WithNotice($"Telas bloqueadas: {locked} de {_screenLocks.Count}."
            + (waiting > 0 ? $" Aguardando {waiting}." : string.Empty)
            + (gotOut.Count > 0 ? $" Saíram do bloqueio: {Names(gotOut)}." : string.Empty)
            + (failed.Count > 0 ? $" Não bloqueou: {Names(failed)}." : string.Empty),
            Joined(_screenLockLeftOut, ReachNotice()));
    }

    private void OnMessageClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Message, "receber a mensagem") is { } targets)
        {
            OpenSendMessageWindow(targets);
        }
    }

    private void OnMessageMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenSendMessageWindow(MachinesOf(tile));
        }
    }

    private void OnFileClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.SendFile, "receber o arquivo") is { } targets)
        {
            OpenSendFileWindow(targets);
        }
    }

    private void OnFileMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenSendFileWindow(MachinesOf(tile));
        }
    }

    private void OpenSendFileWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.SendFile))
        {
            return;
        }
        ShowOnce("arquivo", targets, () => new SendFileWindow(targets, IsWholeClass(targets, ToolbarAction.SendFile), _masterCertificate) { Owner = this });
    }

    private void OnCollectClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.CollectFiles, "recolher arquivos") is { } targets)
        {
            OpenCollectFilesWindow(targets);
        }
    }

    private void OnCollectMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenCollectFilesWindow(MachinesOf(tile));
        }
    }

    private void OpenCollectFilesWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.CollectFiles))
        {
            return;
        }
        ShowOnce("recolher", targets, () => new CollectFilesWindow(targets, IsWholeClass(targets, ToolbarAction.CollectFiles), _masterCertificate) { Owner = this });
    }

    private void OnCloseAppsClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.CloseApps, "fechar programas") is { } targets)
        {
            OpenCloseAppsWindow(targets);
        }
    }

    private void OnCloseAppsMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenCloseAppsWindow(MachinesOf(tile));
        }
    }

    private void OpenCloseAppsWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.CloseApps))
        {
            return;
        }
        ShowOnce("fechar", targets, () => new CloseAppsWindow(targets, IsWholeClass(targets, ToolbarAction.CloseApps), _masterCertificate) { Owner = this });
    }

    private void OnBlockAppsClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.BlockPrograms, "bloquear programas") is { } targets)
        {
            OpenAppBlockWindow(targets);
        }
    }

    // The block is remembered and resent (onClassPolicyApplied) only for the
    // whole class, whether it came from the toolbar or from a tile's menu with
    // every machine selected: both are the same window (ShowOnce's key).
    // Phones alone get the phones' window; PCs and phones together get the
    // PCs' one, and the status bar says the phones were left out.
    private void OpenAppBlockWindow(IReadOnlyList<KnownMachine> targets)
    {
        var phones = targets.Where(machine => machine.IsPhone).ToList();
        if (phones.Count > 0 && phones.Count == targets.Count)
        {
            OpenPhoneAppBlockWindow(phones);
            return;
        }
        if (PhoneAppBlockText.LeftOutNotice(phones.Count) is { } notice)
        {
            ShowNotice(notice);
        }
        targets = targets.Where(machine => !machine.IsPhone).ToList();
        if (targets.Count == 0)
        {
            return;
        }
        var wholeClass = targets.Count == _tiles.Count(tile => !tile.Machine.IsPhone);
        ShowOnce("programas", targets, () => new AppBlockWindow(
            targets, wholeClass, _masterCertificate,
            wholeClass
                ? policy =>
                {
                    Volatile.Write(ref _appBlockPolicy, policy);
                    SaveAppBlockPolicy(policy);
                }
                : null)
        {
            Owner = this,
        });
    }

    // The machines a toolbar button acts on (DeviceSupport.ToolbarReach):
    // every machine the "Telas" filter shows, whatever is selected.
    private IReadOnlyList<MachineTile> ToolbarTiles(ToolbarAction action) =>
        DeviceSupport.ToolbarReach(action, _tiles, _devices, tile => tile.Machine, _room);

    private IReadOnlyList<KnownMachine> ToolbarReach(ToolbarAction action) =>
        ToolbarTiles(action).Select(tile => tile.Machine).ToList();

    // What a toolbar button acts on; null, said in the status bar, when the
    // room or the "Telas" filter has no machine for it. forWhat: what the
    // button does ("desligar").
    private IReadOnlyList<MachineTile>? ToolbarTileTargets(ToolbarAction action, string forWhat)
    {
        if (_tiles.Count == 0)
        {
            StatusTextBlock.Text = DeviceSupport.NoneReachedText(DeviceFilter.All, forWhat);
            return null;
        }
        var reach = ToolbarTiles(action);
        if (reach.Count == 0)
        {
            StatusTextBlock.Text = DeviceSupport.NoneReachedText(_devices, forWhat, _room);
            return null;
        }
        return reach;
    }

    private IReadOnlyList<KnownMachine>? ToolbarTargets(ToolbarAction action, string forWhat) =>
        ToolbarTileTargets(action, forWhat)?.Select(tile => tile.Machine).ToList();

    // Remembered and resent to phones that were off only when it is for every phone of the room.
    private void OpenPhoneAppBlockWindow(IReadOnlyList<KnownMachine> phones)
    {
        var allPhones = phones.Count == _tiles.Count(tile => tile.Machine.IsPhone);
        ShowOnce("apps-celular", phones, () => new PhoneAppBlockWindow(
            phones, allPhones, _masterCertificate, () => Volatile.Read(ref _phoneAppPolicy),
            allPhones
                ? policy =>
                {
                    Volatile.Write(ref _phoneAppPolicy, policy);
                    SavePhoneAppBlockPolicy(policy);
                }
                : null)
        {
            Owner = this,
        });
    }

    private void OnSiteBlockClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.BlockSites, "bloquear sites") is { } targets)
        {
            OpenSiteBlockWindow(targets);
        }
    }

    private void OnSiteBlockMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenSiteBlockWindow(MachinesOf(tile));
        }
    }

    private void OpenSiteBlockWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.BlockSites))
        {
            return;
        }
        ShowOnce("sites", targets, () => new SiteBlockWindow(targets, IsWholeClass(targets, ToolbarAction.BlockSites), _masterCertificate) { Owner = this });
    }

    private void OnLabConfigClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.LabConfig, "configurar") is { } targets)
        {
            OpenLabConfigWindow(targets);
        }
    }

    private void OnLabConfigMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenLabConfigWindow(MachinesOf(tile));
        }
    }

    private void OpenLabConfigWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.LabConfig))
        {
            return;
        }
        ShowOnce("painel", targets, () => new LabConfigWindow(targets, IsWholeClass(targets, ToolbarAction.LabConfig), _masterCertificate) { Owner = this });
    }

    private void OnInstallClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Install, "instalar o programa") is { } targets)
        {
            OpenInstallWindow(targets);
        }
    }

    private void OnInstallMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenInstallWindow(MachinesOf(tile));
        }
    }

    private void OpenInstallWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.Install))
        {
            return;
        }
        ShowOnce("instalar", targets, () => new InstallWindow(targets, IsWholeClass(targets, ToolbarAction.Install), _masterCertificate) { Owner = this });
    }

    // Phones have a list of their own (MainWindow.PhonePrograms.cs).
    private void OnUninstallClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Uninstall, "desinstalar programas") is not { } classTargets)
        {
            return;
        }
        if (!SupportedTargets(ref classTargets, ToolbarAction.Uninstall))
        {
            return;
        }
        OpenUninstallWindows(classTargets);
    }

    // A PC's list is read from it, and "turma toda" is every PC of the room;
    // a phone's window is for it alone.
    private void OnUninstallMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            IReadOnlyList<KnownMachine> onlyThis = new[] { tile.Machine };
            if (!SupportedTargets(ref onlyThis, ToolbarAction.Uninstall))
            {
                return;
            }
            if (tile.Machine.IsPhone)
            {
                OpenPhoneUninstallWindow(onlyThis);
                return;
            }
            var classTargets = _tiles.Select(t => t.Machine).Where(machine => !machine.IsPhone).ToList();
            ShowOnce("desinstalar", new[] { tile.Machine },
                () => new UninstallWindow(tile.Machine, classTargets, _masterCertificate) { Owner = this });
        }
    }

    private void OnBlockAppsMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenAppBlockWindow(MachinesOf(tile));
        }
    }

    private AppBlockPolicy? LoadAppBlockPolicy()
    {
        try
        {
            return AppBlockFile.Load(AppBlockFile.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"O bloqueio de programas não pôde ser lido: {ErrorText.Describe(ex)}");
            return null;
        }
    }

    private void SaveAppBlockPolicy(AppBlockPolicy policy)
    {
        try
        {
            AppBlockFile.Save(AppBlockFile.DefaultPath, policy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"O bloqueio foi enviado, mas não pôde ser guardado neste PC: {ErrorText.Describe(ex)}");
        }
    }

    private PhoneAppPolicy? LoadPhoneAppBlockPolicy()
    {
        try
        {
            return PhoneAppBlockFile.Load(PhoneAppBlockFile.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"O bloqueio de apps dos celulares não pôde ser lido: {ErrorText.Describe(ex)}");
            return null;
        }
    }

    private void SavePhoneAppBlockPolicy(PhoneAppPolicy policy)
    {
        try
        {
            PhoneAppBlockFile.Save(PhoneAppBlockFile.DefaultPath, policy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"O bloqueio foi enviado, mas não pôde ser guardado neste PC: {ErrorText.Describe(ex)}");
        }
    }

    private void OnPowerClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Power, "desligar") is { } targets)
        {
            OpenPowerWindow(targets);
        }
    }

    private void OnPowerMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenPowerWindow(MachinesOf(tile));
        }
    }

    private void OnRestartClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Power, "reiniciar") is { } targets)
        {
            OpenPowerWindow(targets, PowerAction.Restart);
        }
    }

    private void OnRestartMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenPowerWindow(MachinesOf(tile), PowerAction.Restart);
        }
    }

    // "Desligar" and "Reiniciar" each have their own, set to their action.
    private void OpenPowerWindow(IReadOnlyList<KnownMachine> targets, PowerAction action = PowerAction.Shutdown)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.Power))
        {
            return;
        }
        ShowOnce(action == PowerAction.Restart ? "reiniciar" : "desligar", targets,
            () => new PowerWindow(targets, IsWholeClass(targets, ToolbarAction.Power), _masterCertificate, action) { Owner = this });
    }

    // For the whole room, whichever machines are in it: the timetable is the
    // room's, and every PC's Agent is handed it again by its poller. Greyed
    // like any button while it reaches phones alone (Celulares); with a
    // selection or a filter leaving PCs out, it says it still goes to every PC.
    private void OnScheduleClicked(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<KnownMachine> everyone = _tiles.Select(tile => tile.Machine).ToList();
        if (everyone.Count > 0 && !SupportedTargets(ref everyone, ToolbarAction.Schedule))
        {
            return;
        }
        if (everyone.Count > 0 && DeviceSupport.Only(ToolbarReach(ToolbarAction.Schedule), ToolbarAction.Schedule).Count < everyone.Count)
        {
            ShowNotice(RoomsText.ScheduleForEveryone(roomChosen: _room is not null));
        }
        ShowOnce("agendar", Array.Empty<KnownMachine>(), () => new ScheduleWindow(
            () => _tiles.Select(tile => tile.Machine).Where(machine => DeviceSupport.Supports(machine.Kind, ToolbarAction.Schedule)).ToList(),
            Volatile.Read(ref _powerSchedule), _masterCertificate,
            schedule => Volatile.Write(ref _powerSchedule, schedule))
        {
            Owner = this,
        });
    }

    // One click, no window: turning machines on can't hurt (one already on
    // ignores the request), so it goes out at once.
    private void OnWakeClassClicked(object sender, RoutedEventArgs e)
    {
        if (ToolbarTargets(ToolbarAction.Wake, "ligar") is { } targets)
        {
            Wake(targets, ReachNotice());
        }
    }

    private void OnWakeMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            Wake(MachinesOf(tile));
        }
    }

    // Over the network (Wake-on-LAN), to every machine whose network card
    // the Master has learned (RememberMacAddress); the status bar says who.
    // reach: from the toolbar, whom it reached when not the whole room
    // ("Só nos computadores (8).").
    private async void Wake(IReadOnlyList<KnownMachine> machines, string? reach = null)
    {
        if (!SupportedTargets(ref machines, ToolbarAction.Wake, out var supportNotice))
        {
            return;
        }
        var leftOut = Joined(supportNotice, reach);
        var known = machines
            .Select(machine => (machine.Name, MacAddress: WakeOnLan.TryParseMacAddress(machine.MacAddress, out var mac) ? mac : null))
            .ToList();
        var toWake = known.Where(machine => machine.MacAddress is not null).ToList();
        var unknown = known.Where(machine => machine.MacAddress is null).Select(machine => machine.Name).ToList();

        StatusTextBlock.Text = WithNotice("Enviando o pedido para ligar...", leftOut);
        var (sent, lastError) = toWake.Count == 0
            ? (0, null)
            : await Task.Run(() => WakeOnLanSender.Send(
                toWake.Select(machine => machine.MacAddress!).ToList(),
                WakeOnLanSender.BroadcastTargets(WakeOnLanSender.SearchNetworks())));

        // Machines on another network: one of theirs that is on passes the
        // request on (WakeRelay), since these broadcasts stop at the router.
        IReadOnlyList<WakeRelay.Outcome> relayed = Array.Empty<WakeRelay.Outcome>();
        var plans = WakeRelay.PlanFor(
            OtherNetworksFile.LoadOrEmpty(),
            machines.Zip(known).Where(pair => pair.Second.MacAddress is not null)
                .Select(pair => (pair.First, pair.Second.MacAddress!)).ToList(),
            _tiles.Where(tile => tile.Presence == TilePresence.Online).Select(tile => tile.Machine).ToList());
        if (plans.Count > 0)
        {
            StatusTextBlock.Text = WithNotice("Pedindo a uma máquina da outra rede que ligue as de lá...", leftOut);
            var certificate = _masterCertificate;
            relayed = await WakeRelay.RunAsync(plans, (relay, payload) => CommandClient.SendCommandForResult(
                relay.HostAddress, ConnectionClient.AgentPort, relay.AgentThumbprint!, certificate,
                MessageType.RelayWake, payload));
        }
        StatusTextBlock.Text = WithNotice(
            WakeText.Summary(toWake.Select(machine => machine.Name).ToList(), unknown, sent > 0 || relayed.Any(outcome => outcome.Relay is not null), lastError)
            + WakeText.Relayed(relayed), leftOut);
    }

    // From a tile's poller, once per Master start. Only written to disk when
    // it's new or changed (a replaced network card).
    private void RememberMacAddress(MachineTile tile, string macAddress)
    {
        if (!_tiles.Contains(tile) || tile.Machine.MacAddress == macAddress)
        {
            return;
        }

        tile.RememberMacAddress(macAddress);
        PublishRoster();
        try
        {
            SaveRoster();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"A placa de rede de {tile.Name} não pôde ser gravada na lista da sala: {ErrorText.Describe(ex)}");
        }
    }

    private void OnChatClassClicked(object sender, RoutedEventArgs e)
    {
        // One class chat at a time, with the machines the button reaches now:
        // a second one would pop a second chat up on every student's screen.
        // Machines added meanwhile join when it's closed and opened again.
        if (ToolbarTargets(ToolbarAction.Chat, "conversar") is not { } targets)
        {
            return;
        }
        if (!SupportedTargets(ref targets, ToolbarAction.Chat))
        {
            return;
        }
        ShowOnce("bate-papo", Array.Empty<KnownMachine>(), () => new ClassChatWindow(targets, _masterCertificate) { Owner = this });
    }

    private void OnChatMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MachineTile tile)
        {
            return;
        }

        IReadOnlyList<KnownMachine> onlyThis = new[] { tile.Machine };
        if (!SupportedTargets(ref onlyThis, ToolbarAction.Chat))
        {
            return;
        }

        if (_chatWindows.TryGetValue(tile.Machine.Name, out var open))
        {
            open.Activate();
            return;
        }

        var chat = new ChatWindow(tile.Machine, _masterCertificate) { Owner = this };
        chat.Closed += (_, _) => _chatWindows.Remove(chat.Machine.Name);
        _chatWindows.Add(tile.Machine.Name, chat);
        OwnedWindow.ReturnToOwnerWhenClosed(chat);
        chat.Show();
    }

    private void OpenSendMessageWindow(IReadOnlyList<KnownMachine> targets)
    {
        if (!SupportedTargets(ref targets, ToolbarAction.Message))
        {
            return;
        }
        ShowOnce("mensagem", targets, () => new SendMessageWindow(targets, IsWholeClass(targets, ToolbarAction.Message), _masterCertificate) { Owner = this });
    }

    private void OnEditMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MachineTile tile)
        {
            OpenAddMachineWindow(tile.Machine);
        }
    }

    private void OpenAddMachineWindow(KnownMachine? existing) =>
        ShowOnce("avancado", existing is null ? Array.Empty<KnownMachine>() : new[] { existing },
            () => new AddMachineWindow(_masterCertificate, SaveMachine, existing) { Owner = this });

    private MachinesWindow? _machinesWindow;

    private void OnMachinesClicked(object sender, RoutedEventArgs e) => OpenMachinesWindow(search: false);

    // "Sobre": its "Atualizar professor" opens Máquinas da sala on Atualizações.
    private void OnAboutClicked(object sender, RoutedEventArgs e) =>
        ShowOnce("sobre", Array.Empty<KnownMachine>(), () => new AboutWindow(() =>
        {
            OpenMachinesWindow(search: false);
            _machinesWindow?.ShowPage(MachinesPage.Updates);
        }) { Owner = this });

    private void OnSearchNetworkClicked(object sender, RoutedEventArgs e) => OpenMachinesWindow(search: true);

    // One at a time: asking again brings it to the front.
    private async void OpenMachinesWindow(bool search)
    {
        ClearEarlierStatus();
        var window = _machinesWindow;
        if (window is null)
        {
            window = new MachinesWindow(
                _masterCertificate, () => _tiles.Select(tile => tile.Machine).ToList(), AddPairedMachine, RefreshAddressesAsync,
                () => OpenAddMachineWindow(existing: null), OpenGiveAccessWindow, OpenJoinClassWindow,
                kind => OpenPhoneUpdateWindow(RoomPhones(kind), kind), (kind, optimize) => OpenPreparePhonesWindow((kind, optimize)),
                new DeviceRoomCallbacks(
                    ActOnRoomDevices,
                    devices => _ringing.AllRinging(devices, DateTime.Now),
                    CanWipe),
                new MachinesWindow.RoomPlacesSetting(() => KeepPlacesOnline, keep => KeepPlacesOnline = keep),
                new MachinesWindow.DownloadAlertsSetting(() => DownloadAlerts, alerts => DownloadAlerts = alerts),
                new MachinesWindow.RoomsSetting(RoomsWithCounts, RenameRoom, DeleteRoom, MachinesInRoom)) { Owner = this };
            window.Closed += (_, _) => _machinesWindow = null;
            _machinesWindow = window;
            OwnedWindow.ReturnToOwnerWhenClosed(window);
            window.Show();
        }
        else
        {
            window.Activate();
        }

        if (search)
        {
            await window.SearchAsync();
        }
    }

    // "Dar acesso a um colega": one invite at a time, so asking again brings
    // the open one back.
    private void OpenGiveAccessWindow() =>
        ShowOnce("convite", Array.Empty<KnownMachine>(),
            () => new GiveAccessWindow(_masterCertificate, () => _tiles.Select(tile => tile.Machine).ToList()) { Owner = this });

    private void OpenJoinClassWindow() =>
        ShowOnce("entrar-na-sala", Array.Empty<KnownMachine>(),
            () => new JoinClassWindow(_masterCertificate, AddMachines) { Owner = this });

    private void OnJoinClassClicked(object sender, RoutedEventArgs e) => OpenJoinClassWindow();

    private void OnRemoveMachineClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MachineTile tile)
        {
            return;
        }

        // Gone already if a save from an AddMachineWindow replaced it.
        var index = _tiles.IndexOf(tile);
        if (index < 0)
        {
            return;
        }

        RemoveTileAt(index);
        UpdateEmptyHint();
        try
        {
            SaveRoster();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Removida da grade, mas a lista não pôde ser gravada em disco: {ErrorText.Describe(ex)}");
        }
    }

    // Called by AddMachineWindow. The same name means the same machine:
    // saving "Aluno-3" again replaces it (in place) instead of adding a
    // second tile. The grid is updated first; a failure to write the file
    // then propagates for AddMachineWindow to report.
    private void SaveMachine(KnownMachine? original, KnownMachine updated)
    {
        var position = _tiles.Count;
        for (var i = _tiles.Count - 1; i >= 0; i--)
        {
            var machine = _tiles[i].Machine;
            if (machine.IsSameEntryAs(original) || string.Equals(machine.Name, updated.Name, StringComparison.OrdinalIgnoreCase))
            {
                // The window doesn't show the network card; saving from it
                // must not forget the one learned.
                updated = updated.KeepingMacAddressOf(machine).KeepingKindOf(machine).KeepingRoomOf(machine);
                RemoveTileAt(i);
                position = i;
            }
        }

        // Renamed ("Editar a máquina"): its tile stays where the teacher put it.
        if (original is not null && !string.Equals(original.Name, updated.Name, StringComparison.Ordinal))
        {
            TileArrangement.Renamed(_cells, original.Name, updated.Name);
            SaveCells();
        }
        InsertTile(position, updated);
        UpdateEmptyHint();
        SaveRoster();
    }

    // Called by MachinesWindow when a pairing is confirmed (see Roster.Place).
    // The grid changes first; a failure to write the list then propagates
    // for MachinesWindow to report.
    private void AddPairedMachine(KnownMachine machine) => AddMachines(new[] { machine });

    // Also called by JoinClassWindow with a colleague's class: each machine
    // placed as a paired one (Roster.Place, in the colleague's order), then
    // the list saved once. A machine already in the list exactly as given
    // keeps its tile: replacing it would give a locked screen back.
    private void AddMachines(IReadOnlyList<KnownMachine> machines)
    {
        foreach (var machine in machines)
        {
            var roster = _tiles.Select(tile => tile.Machine).ToList();
            var placed = Roster.Place(roster, machine);
            if (!Roster.Changes(roster, placed))
            {
                continue;
            }

            if (placed.Replaces)
            {
                RemoveTileAt(placed.Index);
            }
            // A new machine joins the room chosen in "Telas"; one paired
            // again stays where it was (Roster.Place keeps its room).
            InsertTile(placed.Index, placed.Replaces ? placed.Machine : Rooms.ForNewMachine(placed.Machine, _room));
        }
        UpdateEmptyHint();
        SaveRoster();
    }

    // Never keeps Master from starting: at worst the grid starts empty and
    // the status bar says why.
    private List<KnownMachine> LoadRoster()
    {
        try
        {
            var machines = KnownMachinesFile.Load(KnownMachinesFile.DefaultPath, out var corruptCopyPath);
            if (corruptCopyPath is not null)
            {
                ShowWarning(
                    $"A lista da sala não pôde ser lida e foi guardada em {corruptCopyPath}; começando com a lista vazia.");
            }
            return machines;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"A lista da sala não pôde ser lida: {ErrorText.Describe(ex)}");
            return new List<KnownMachine>();
        }
    }

    private PowerSchedule? LoadPowerSchedule()
    {
        try
        {
            return PowerScheduleFile.Load(PowerScheduleFile.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"O agendamento de ligar e desligar não pôde ser lido: {ErrorText.Describe(ex)}");
            return null;
        }
    }

    // The tiles, then the machines hidden from the room (HiddenMachines); a
    // hidden one that came back as a tile since is dropped from them.
    private void SaveRoster()
    {
        var shown = _tiles.Select(tile => tile.Machine).ToList();
        var away = HiddenMachines.StillAway(_hiddenMachines, shown);
        _hiddenMachines.RemoveAll(machine => !away.Contains(machine));
        KnownMachinesFile.Save(KnownMachinesFile.DefaultPath, shown.Concat(away));
    }

    private void InsertTile(int index, KnownMachine machine)
    {
        var tile = new MachineTile(machine);
        // Where the teacher placed it in the room, if ever ("Organizar sala").
        if (_cells.TryGetValue(machine.Name, out var cell))
        {
            tile.Cell = cell;
        }
        // A machine "Só online" hides can still change what the grid says
        // when it shows none (still looking, or none online).
        tile.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MachineTile.Presence))
            {
                PublishPresence(tile);
                UpdateTitleChips();
                UpdateEmptyHint();
            }
        };
        _tiles.Insert(index, tile);
        PublishPresence(tile);
        PublishRoster();
        UpdateTitleChips();
        // A machine new to a room the teacher organized: the first free cell.
        if (_arranged && RowWidth() > 0)
        {
            PlaceTiles();
        }

        var poller = new ThumbnailPoller(
            machine, _masterCertificate,
            powerSchedule: () => Volatile.Read(ref _powerSchedule),
            appBlockPolicy: () => Volatile.Read(ref _appBlockPolicy),
            thumbnailSize: () => machine.IsPhone
                ? TileSize.PhoneRequest(Volatile.Read(ref _drawnTileWidth), Volatile.Read(ref _dpiScale))
                : TileSize.Request(Volatile.Read(ref _drawnTileWidth), Volatile.Read(ref _dpiScale)),
            classLesson: LessonForPollers, classHomeClaim: StragglerClaim, classLessonOver: EndOfLessonOver,
            classLessonHeldEnd: IsHeldEnd, phoneAppPolicy: () => Volatile.Read(ref _phoneAppPolicy));
        // Decoded on the poller's own thread (frozen, so the UI thread may
        // use it); only the swap onto the tile happens on the UI thread.
        poller.ThumbnailReceived += jpeg =>
        {
            var image = DecodeThumbnail(jpeg);
            Dispatcher.InvokeAsync(() =>
            {
                if (image is null)
                {
                    tile.ShowScreenUnavailable();
                }
                else
                {
                    tile.ShowThumbnail(image);
                }
            });
        };
        poller.Unreachable += reason => Dispatcher.InvokeAsync(() => tile.ShowStatus(reason));
        poller.MacAddressLearned += macAddress => Dispatcher.InvokeAsync(() => RememberMacAddress(tile, macAddress));
        poller.AppBlockObserved += status => Dispatcher.InvokeAsync(() =>
            tile.BlockBadge = AppBlockText.Badge(status, classBlockExpected: Volatile.Read(ref _appBlockPolicy) is { IsActive: true }));
        poller.PhoneAppBlockObserved += status => Dispatcher.InvokeAsync(() =>
            tile.BlockBadge = PhoneAppBlockText.Badge(status, classBlockExpected: Volatile.Read(ref _phoneAppPolicy) is { IsActive: true }));
        _pollers.Add(tile, poller);
        poller.Start();
        StartDownloadWatch(tile);
    }

    private void RemoveTileAt(int index)
    {
        var tile = _tiles[index];
        var wasSelected = tile.IsSelected;
        UnlockScreen(tile);
        _tiles.RemoveAt(index);
        PublishRoster();
        UpdateTitleChips();
        // Another entry for the same machine (a hand-edited list) keeps it known.
        if (_tiles.FirstOrDefault(other => string.Equals(
                other.Machine.SessionThumbprint, tile.Machine.SessionThumbprint, StringComparison.OrdinalIgnoreCase)) is { } same)
        {
            PublishPresence(same);
        }
        else
        {
            _online.TryRemove(tile.Machine.SessionThumbprint, out _);
        }
        // Out of the selection too; the buttons and status bar only change if
        // it was in it (a replaced or moved machine is a new tile).
        _selection.Prune();
        if (wasSelected)
        {
            RefreshSelection();
        }
        if (_pollers.Remove(tile, out var poller))
        {
            poller.Dispose();
        }
        StopDownloadWatch(tile);
    }

    // An empty thumbnail means the machine answered but couldn't capture
    // its screen right now (e.g. it's locked); a corrupt one is shown the
    // same way rather than failing the whole poll.
    private static BitmapImage? DecodeThumbnail(byte[] jpeg)
    {
        if (jpeg.Length == 0)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            using (var stream = new MemoryStream(jpeg))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // No machines at all, or "Só online" hiding every one of them: said in
    // the grid instead of leaving it blank.
    private void UpdateEmptyHint()
    {
        var offersPhones = GridFilter.OffersPhoneSetup(_tiles, _devices, PhoneProvisioning.WizardReady);
        EmptyRosterPanel.Visibility = _tiles.Count == 0 && !offersPhones ? Visibility.Visible : Visibility.Collapsed;
        var notice = GridFilter.EmptyNotice(_tiles, _onlineOnly, _devices, PhoneProvisioning.Setup, _room);
        NoneShownText.Text = notice ?? string.Empty;
        NoneShownPanel.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        PreparePhonesButton.Visibility = offersPhones ? Visibility.Visible : Visibility.Collapsed;
        // "Preparar celulares" on the empty Celulares, "Preparar tablets" on the empty Tablets.
        var kind = PreparedKind();
        PreparePhonesIcon.Text = DeviceSetupText.Icon(kind);
        PreparePhonesText.Text = "Preparar " + DeviceSetupText.Words(kind);
        NoneShownIcon.Text = offersPhones ? DeviceSetupText.Icon(kind) : "\uE7F8"; // a phone or a tablet, or a computer
    }

    private void OnWindowClosed(object sender, EventArgs e)
    {
        StopAddressSearch();

        // A size still settling is saved now.
        if (_saveTimer.IsEnabled)
        {
            SaveGridViewNow();
        }

        // Closing the teacher's program unlocks every screen it locked.
        foreach (var keeper in _screenLocks.Values)
        {
            keeper.Dispose();
        }
        _screenLocks.Clear();
        foreach (var block in _switchUserBlocks.Values)
        {
            block.Dispose();
        }
        _switchUserBlocks.Clear();

        foreach (var poller in _pollers.Values)
        {
            poller.Dispose();
        }
        _pollers.Clear();
        StopDownloadWatches();

        // The lesson goes on: the next Master to open carries on with it. The
        // host closes first, so no colleague's command reaches a sync stopping.
        _classRole.Dispose();
        _classSync.Dispose();
    }
}
