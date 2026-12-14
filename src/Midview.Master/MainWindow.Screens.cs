using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Midview.Master;

// "Telas" (group Configurar): a menu with which screens the grid shows
// (DeviceFilter: Todos, Computadores, Celulares, Tablets). Celulares is
// greyed in a room with no phone, and Tablets in one with no tablet (unless
// the "Preparar celulares" assistant is out: its button, "Preparar
// celulares" or "Preparar tablets", is on the empty filter). What is done to
// the phones and tablets (optimize, PIN, Wi-Fi, wallpaper, ring, take the
// Midview off) is in "Máquinas da sala" > "Configurar celular" and
// "Configurar tablet" (DeviceRoomSection).
// While the grid leaves machines out, the button carries a filter badge so
// the teacher sees why, and the toolbar acts only on what it shows.
// Rooms ("salas", Rooms): with any created, each is a choice under Todos,
// with its number of machines; a room and a device kind don't combine.
public partial class MainWindow
{
    // Segoe Fluent Icons "Filter".
    internal const string FilterBadge = "";

    private void OnScreensClicked(object sender, RoutedEventArgs e)
    {
        var room = _tiles.Select(tile => tile.Machine).ToList();
        // Hidden machines are not tiles, so they stay out of each room's count.
        var rooms = RoomsFile.Load(RoomsFile.DefaultPath).Select(name => (name, Rooms.CountIn(room, name))).ToList();
        // "+ Nova sala...": the naming window comes with the rooms' own actions.
        var menu = ScreensMenu(
            _devices, DeviceSupport.HasAndroidOf(room, AndroidDeviceKind.Phone),
            DeviceSupport.HasAndroidOf(room, AndroidDeviceKind.Tablet), ShowDevices, PhoneProvisioning.Setup,
            _hiddenMachines.ToList(), ShowHiddenMachines, rooms, _room, ShowRoom, () => { });
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ShowScreensBadge()
    {
        ScreensButton.Badge = _devices == DeviceFilter.All && _room is null && _hiddenMachines.Count == 0 ? string.Empty : FilterBadge;
        ScreensButton.ToolTip = ScreensToolTip(_devices, _room)
            + (HiddenMachinesText.Reminder(_hiddenMachines.Count) is { } hidden ? " " + hidden : string.Empty);
    }

    internal static string ScreensToolTip(DeviceFilter shown, string? room = null) => room is not null
        ? $"Mostrando só a sala {room}: os botões valem só para ela. Escolha aqui as telas que aparecem."
        : shown switch
    {
        DeviceFilter.Computers => "Mostrando só os computadores: os botões valem só para eles. Escolha aqui as telas que aparecem.",
        DeviceFilter.Phones => "Mostrando só os celulares: os botões valem só para eles. Escolha aqui as telas que aparecem.",
        DeviceFilter.Tablets => "Mostrando só os tablets: os botões valem só para eles. Escolha aqui as telas que aparecem.",
        _ => "Escolhe as telas que aparecem: todas, só os computadores, só os celulares ou só os tablets.",
    };

    // Built at each click, so it follows the room as it is then. phoneSetup
    // decides what the greyed Celulares (Tablets) says about getting the
    // first phone (tablet). Last, "Escondidas (N)": the machines hidden from
    // the room ("Esconder da sala"), each one to show again (showHidden).
    // rooms: the rooms with their number of machines, each a choice under
    // Todos (showRoom), currentRoom checked; newRoom: "+ Nova sala...", above
    // "Escondidas" (left out when not given).
    internal static ContextMenu ScreensMenu(
        DeviceFilter shown, bool hasPhones, bool hasTablets, Action<DeviceFilter> show,
        PhoneSetupOffer phoneSetup = PhoneSetupOffer.Soon,
        IReadOnlyList<KnownMachine>? hidden = null, Action<IReadOnlyList<KnownMachine>>? showHidden = null,
        IReadOnlyList<(string Name, int Count)>? rooms = null, string? currentRoom = null,
        Action<string>? showRoom = null, Action? newRoom = null)
    {
        var menu = new ContextMenu();
        MenuItem Choice(string header, DeviceFilter devices, string toolTip)
        {
            var item = new MenuItem
            {
                Header = header, IsCheckable = true, IsChecked = currentRoom is null && shown == devices, ToolTip = toolTip,
            };
            item.Click += (_, _) => show(devices);
            menu.Items.Add(item);
            return item;
        }

        Choice("Todos", DeviceFilter.All, "Mostra computadores, celulares e tablets; os botões valem para a sala toda.");
        if (rooms is { Count: > 0 })
        {
            foreach (var (name, count) in rooms.OrderBy(room => room.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = new MenuItem
                {
                    Header = $"{name} ({count})", IsCheckable = true, IsChecked = Rooms.SameRoom(name, currentRoom),
                    ToolTip = "Mostra só as máquinas desta sala; os botões valem só para elas.",
                };
                item.Click += (_, _) => showRoom?.Invoke(name);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
        }
        Choice("Computadores", DeviceFilter.Computers, "Mostra só os computadores; os botões valem só para eles.");
        var phones = Choice("Celulares", DeviceFilter.Phones,
            "Mostra só os celulares; os botões valem só para eles, e os que ainda não funcionam em celular ficam cinza.");
        if (!hasPhones)
        {
            NoneInTheRoom(phones, AndroidDeviceKind.Phone);
        }
        var tablets = Choice("Tablets", DeviceFilter.Tablets,
            "Mostra só os tablets; os botões valem só para eles, e os que ainda não funcionam em tablet ficam cinza.");
        if (!hasTablets)
        {
            NoneInTheRoom(tablets, AndroidDeviceKind.Tablet);
        }
        menu.Items.Add(new Separator());
        if (newRoom is not null)
        {
            var add = new MenuItem { Header = "+ Nova sala...", ToolTip = "Cria uma sala para separar as máquinas de cada laboratório." };
            add.Click += (_, _) => newRoom();
            menu.Items.Add(add);
        }
        menu.Items.Add(HiddenItem(hidden ?? Array.Empty<KnownMachine>(), showHidden ?? (_ => { })));
        return menu;

        // With the "Preparar celulares" assistant out, the empty Celulares (or
        // Tablets) is where its big button is: it stays open to the teacher.
        void NoneInTheRoom(MenuItem item, AndroidDeviceKind kind)
        {
            item.IsEnabled = phoneSetup == PhoneSetupOffer.Wizard;
            item.InputGestureText = "nenhum na sala";
            item.ToolTip = PhoneProvisioning.NoDeviceYet(kind, phoneSetup);
            ToolTipService.SetShowOnDisabled(item, true);
        }
    }

    // "Escondidas (N)": greyed with none hidden (its tooltip says how to
    // hide one); else one "Mostrar <nome>" per machine, and "Mostrar todas".
    private static MenuItem HiddenItem(IReadOnlyList<KnownMachine> hidden, Action<IReadOnlyList<KnownMachine>> showHidden)
    {
        var item = new MenuItem { Header = HiddenMachinesText.MenuHeader(hidden.Count) };
        if (hidden.Count == 0)
        {
            item.IsEnabled = false;
            item.ToolTip = HiddenMachinesText.NoneToolTip;
            ToolTipService.SetShowOnDisabled(item, true);
            return item;
        }

        item.ToolTip = HiddenMachinesText.SomeToolTip;
        foreach (var machine in hidden.OrderBy(machine => machine.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var one = new MenuItem { Header = HiddenMachinesText.ShowHeader(machine.Name) };
            one.Click += (_, _) => showHidden(new[] { machine });
            item.Items.Add(one);
        }
        if (hidden.Count > 1)
        {
            item.Items.Add(new Separator());
            var all = new MenuItem { Header = HiddenMachinesText.ShowAllHeader };
            all.Click += (_, _) => showHidden(hidden);
            item.Items.Add(all);
        }
        return item;
    }
}
