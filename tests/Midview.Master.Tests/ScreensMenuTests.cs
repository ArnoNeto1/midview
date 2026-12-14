using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using Midview.Master;
using Xunit;

// "Telas" (group Configurar): which screens the grid shows, and nothing else
// (the phones' and tablets' actions are in "Configurar celular" and
// "Configurar tablet": DeviceRoomSectionTests).
public class ScreensMenuTests
{
    [Fact]
    public void In_a_room_with_phones_and_tablets_it_offers_only_the_four_filters()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.Phones, hasPhones: true, hasTablets: true, _ => { });

            Assert.Equal(new[] { "Todos", "Computadores", "Celulares", "Tablets", "-", "Escondidas (0)" }, Headers(menu));
            var items = menu.Items.OfType<MenuItem>().Take(4).ToList();
            Assert.Equal(new[] { false, false, true, false }, items.Select(item => item.IsChecked));
            Assert.All(items, item => Assert.True(item.IsEnabled));
            Assert.All(items, item => Assert.Equal(string.Empty, item.InputGestureText));
        });
    }

    [Fact]
    public void Choosing_a_filter_shows_it()
    {
        InSta(() =>
        {
            var shown = new List<DeviceFilter>();
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, shown.Add);
            var items = menu.Items.OfType<MenuItem>().ToList();

            Assert.True(items[0].IsChecked);
            items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            items[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(new[] { DeviceFilter.Computers, DeviceFilter.Phones, DeviceFilter.All, DeviceFilter.Tablets }, shown);
        });
    }

    // A room of PCs alone: "Celulares" and "Tablets" greyed (they would show nothing).
    [Fact]
    public void In_a_room_of_pcs_phones_and_tablets_are_greyed()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: false, hasTablets: false, _ => { });

            Assert.Equal(new[] { "Todos", "Computadores", "Celulares", "Tablets", "-", "Escondidas (0)" }, Headers(menu));
            var phones = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Celulares"));
            Assert.False(phones.IsEnabled);
            Assert.Equal("nenhum na sala", phones.InputGestureText);
            var tablets = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Tablets"));
            Assert.False(tablets.IsEnabled);
            Assert.Equal("nenhum na sala", tablets.InputGestureText);
        });
    }

    // Phones but no tablet: Celulares opens, Tablets is greyed; and the other way round.
    [Fact]
    public void Each_android_filter_follows_its_own_kind()
    {
        InSta(() =>
        {
            var phonesOnly = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: false, _ => { });
            Assert.True(Item(phonesOnly, "Celulares").IsEnabled);
            Assert.False(Item(phonesOnly, "Tablets").IsEnabled);
            Assert.Equal("Nenhum tablet nesta sala ainda.", Item(phonesOnly, "Tablets").ToolTip);

            var tabletsOnly = MainWindow.ScreensMenu(DeviceFilter.Tablets, hasPhones: false, hasTablets: true, _ => { });
            Assert.False(Item(tabletsOnly, "Celulares").IsEnabled);
            Assert.True(Item(tabletsOnly, "Tablets").IsEnabled);
            Assert.True(Item(tabletsOnly, "Tablets").IsChecked);
            Assert.Equal(6, tabletsOnly.Items.Count);
        });
    }

    [Theory]
    [InlineData(PhoneSetupOffer.Soon, "Nenhum tablet nesta sala ainda.")]
    [InlineData(PhoneSetupOffer.Cable, "Nenhum tablet nesta sala ainda. O tablet é preparado pelo cabo USB: veja como em \"Máquinas da sala\" > \"Configurar tablet\".")]
    [InlineData(PhoneSetupOffer.Wizard, "Nenhum tablet nesta sala ainda. Para colocar o primeiro, escolha \"Tablets\" e use \"Preparar tablets\".")]
    public void Greyed_tablets_hint_follows_the_phone_setup(PhoneSetupOffer setup, string toolTip)
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: false, _ => { }, setup);

            var tablets = Item(menu, "Tablets");
            Assert.Equal(toolTip, tablets.ToolTip);
            Assert.Equal(setup == PhoneSetupOffer.Wizard, tablets.IsEnabled);
        });
    }

    // A PC-only teacher while phones are "em breve": no pointer to a phone
    // preparation that doesn't exist yet; once the app is out, the cable
    // steps; with the assistant out, "Preparar celulares".
    [Theory]
    [InlineData(PhoneSetupOffer.Soon, "Nenhum celular nesta sala ainda.")]
    [InlineData(PhoneSetupOffer.Cable, "Nenhum celular nesta sala ainda. O celular é preparado pelo cabo USB: veja como em \"Máquinas da sala\" > \"Configurar celular\".")]
    [InlineData(PhoneSetupOffer.Wizard, "Nenhum celular nesta sala ainda. Para colocar o primeiro, escolha \"Celulares\" e use \"Preparar celulares\".")]
    public void Greyed_phones_hint_follows_the_phone_setup(PhoneSetupOffer setup, string toolTip)
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: false, hasTablets: false, _ => { }, setup);

            var phones = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Celulares"));
            Assert.Equal(toolTip, phones.ToolTip);
        });
    }

    // Without the assistant, Celulares stays greyed in a room with no phone;
    // with it, Celulares opens the empty grid with the big "Preparar celulares" button.
    [Theory]
    [InlineData(PhoneSetupOffer.Soon, false)]
    [InlineData(PhoneSetupOffer.Cable, false)]
    [InlineData(PhoneSetupOffer.Wizard, true)]
    public void With_no_phone_celulares_opens_only_with_the_assistant_out(PhoneSetupOffer setup, bool enabled)
    {
        InSta(() =>
        {
            var shown = new List<DeviceFilter>();
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: false, hasTablets: false, shown.Add, setup);

            var phones = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Celulares"));
            Assert.Equal(enabled, phones.IsEnabled);
            Assert.Equal("nenhum na sala", phones.InputGestureText);
        });
    }

    [Fact]
    public void Greyed_phones_hint_in_this_build_offers_the_assistant_only_when_it_is_out()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: false, hasTablets: false, _ => { }, PhoneProvisioning.Setup);

            var phones = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Celulares"));
            Assert.Equal(PhoneProvisioning.WizardReady, ((string)phones.ToolTip).Contains("Preparar celular"));
            Assert.Equal(PhoneProvisioning.WizardReady, phones.IsEnabled);
        });
    }

    [Theory]
    [InlineData(DeviceFilter.All, "Escolhe as telas que aparecem: todas, só os computadores, só os celulares ou só os tablets.")]
    [InlineData(DeviceFilter.Computers, "Mostrando só os computadores: os botões valem só para eles.")]
    [InlineData(DeviceFilter.Phones, "Mostrando só os celulares: os botões valem só para eles.")]
    [InlineData(DeviceFilter.Tablets, "Mostrando só os tablets: os botões valem só para eles.")]
    public void The_tool_tip_says_what_the_grid_shows(DeviceFilter shown, string start)
    {
        Assert.StartsWith(start, MainWindow.ScreensToolTip(shown));
        Assert.DoesNotContain("otimiza", MainWindow.ScreensToolTip(shown));
    }

    private static MenuItem Item(ContextMenu menu, string header) =>
        menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));

    private static IEnumerable<string> Headers(ContextMenu menu) =>
        menu.Items.Cast<object>().Select(item => item is MenuItem menuItem ? (string)menuItem.Header : "-").ToList();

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

    // "Esconder da sala" (a notebook a teacher took away): with none hidden,
    // "Escondidas (0)" is greyed and says how to hide one.
    [Fact]
    public void With_no_machine_hidden_escondidas_is_greyed_and_says_how()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { });

            var hidden = Item(menu, "Escondidas (0)");
            Assert.False(hidden.IsEnabled);
            Assert.Contains("Esconder da sala", (string)hidden.ToolTip);
        });
    }

    [Fact]
    public void Each_hidden_machine_can_be_shown_again_alone_or_all_together()
    {
        InSta(() =>
        {
            var note = new KnownMachine("NOTE-PROF", "10.0.0.9", "S9", "A9", Hidden: true);
            var other = new KnownMachine("Aluno-31", "10.0.0.31", "S31", "A31", Hidden: true);
            var shown = new List<IReadOnlyList<KnownMachine>>();
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                hidden: new[] { note, other }, showHidden: shown.Add);

            var hidden = Item(menu, "Escondidas (2)");
            Assert.True(hidden.IsEnabled);
            var items = hidden.Items.Cast<object>().Select(item => item is MenuItem menuItem ? (string)menuItem.Header : "-").ToList();
            Assert.Equal(new[] { "Mostrar Aluno-31", "Mostrar NOTE-PROF", "-", "Mostrar todas" }, items);

            hidden.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Mostrar NOTE-PROF"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            hidden.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Mostrar todas"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(new[] { note }, shown[0]);
            Assert.Equal(new[] { note, other }, shown[1]);
        });
    }

    [Fact]
    public void A_single_hidden_machine_has_no_mostrar_todas()
    {
        InSta(() =>
        {
            var note = new KnownMachine("NOTE-PROF", "10.0.0.9", "S9", "A9", Hidden: true);
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                hidden: new[] { note }, showHidden: _ => { });

            var hidden = Item(menu, "Escondidas (1)");
            Assert.Equal(new[] { "Mostrar NOTE-PROF" }, hidden.Items.OfType<MenuItem>().Select(item => (string)item.Header));
        });
    }

    // Rooms ("salas"): with none created the filters are as before, and
    // "+ Nova sala..." sits above "Escondidas" to create the first one.
    [Fact]
    public void With_no_room_the_filters_are_as_before()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                rooms: Array.Empty<(string, int)>(), currentRoom: null, showRoom: _ => { }, newRoom: () => { });

            Assert.Equal(new[] { "Todos", "Computadores", "Celulares", "Tablets", "-", "+ Nova sala...", "Escondidas (0)" }, Headers(menu));
            Assert.True(Item(menu, "Todos").IsChecked);
            Assert.Equal(RoomsText.TodosToolTip(anyRoom: false), Item(menu, "Todos").ToolTip);
        });
    }

    [Fact]
    public void The_rooms_come_after_todos_by_name_with_their_counts()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                rooms: new[] { ("Laboratório 2", 24), ("Laboratório 1", 31) }, currentRoom: null, showRoom: _ => { }, newRoom: () => { });

            Assert.Equal(new[]
            {
                "Todos", "Laboratório 1 (31)", "Laboratório 2 (24)", "-", "Computadores", "Celulares", "Tablets", "-",
                "+ Nova sala...", "Escondidas (0)",
            }, Headers(menu));
            Assert.True(Item(menu, "Todos").IsChecked);
            Assert.False(Item(menu, "Laboratório 1 (31)").IsChecked);
            Assert.True(Item(menu, "Laboratório 1 (31)").IsCheckable);
            Assert.Equal(RoomsText.TodosToolTip(anyRoom: true), Item(menu, "Todos").ToolTip);
        });
    }

    [Fact]
    public void The_current_room_is_checked_and_todos_is_not()
    {
        InSta(() =>
        {
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                rooms: new[] { ("Laboratório 1", 31), ("Laboratório 2", 24) }, currentRoom: "Laboratório 2",
                showRoom: _ => { }, newRoom: () => { });

            Assert.False(Item(menu, "Todos").IsChecked);
            Assert.False(Item(menu, "Laboratório 1 (31)").IsChecked);
            Assert.True(Item(menu, "Laboratório 2 (24)").IsChecked);
            Assert.False(Item(menu, "Computadores").IsChecked);
        });
    }

    [Fact]
    public void Choosing_a_room_shows_it_and_nova_sala_asks_for_one()
    {
        InSta(() =>
        {
            var shown = new List<string>();
            var asked = 0;
            var menu = MainWindow.ScreensMenu(DeviceFilter.All, hasPhones: true, hasTablets: true, _ => { },
                rooms: new[] { ("Laboratório 1", 31), ("Laboratório 2", 24) }, currentRoom: null,
                showRoom: shown.Add, newRoom: () => asked++);

            Item(menu, "Laboratório 2 (24)").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Item(menu, "Laboratório 1 (31)").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Item(menu, "+ Nova sala...").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(new[] { "Laboratório 2", "Laboratório 1" }, shown);
            Assert.Equal(1, asked);
        });
    }

    [Fact]
    public void The_tool_tip_names_the_chosen_room()
    {
        Assert.Equal("Mostrando só a sala Laboratório 1: os botões valem só para ela. Escolha aqui as telas que aparecem.",
            MainWindow.ScreensToolTip(DeviceFilter.All, "Laboratório 1"));
    }
}
