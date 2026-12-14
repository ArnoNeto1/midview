using System.Windows.Media;
using System.Windows.Media.Imaging;
using Midview.Master;
using Midview.Protocol;
using Xunit;

public class GridFilterTests
{
    private static MachineTile Tile(TilePresence presence, string? room = null)
    {
        var tile = new MachineTile(new KnownMachine("LAB", "192.0.2.1", "ANY", null, Room: room));
        if (presence == TilePresence.Online)
        {
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            image.Freeze();
            tile.ShowThumbnail(image);
        }
        else if (presence == TilePresence.Offline)
        {
            tile.ShowStatus("Offline");
        }
        return tile;
    }

    [Theory]
    [InlineData(TilePresence.Connecting)]
    [InlineData(TilePresence.Online)]
    [InlineData(TilePresence.Offline)]
    public void WithoutTheFilter_EveryMachineShows(TilePresence presence)
    {
        Assert.True(GridFilter.Shows(Tile(presence), onlineOnly: false));
    }

    [Theory]
    [InlineData(TilePresence.Connecting, false)] // not known yet: shows up once it answers
    [InlineData(TilePresence.Online, true)]
    [InlineData(TilePresence.Offline, false)]
    public void OnlineOnly_ShowsTheMachinesThatAnswered(TilePresence presence, bool shown)
    {
        Assert.Equal(shown, GridFilter.Shows(Tile(presence), onlineOnly: true));
    }

    [Fact]
    public void NothingHidden_NeedsNoNotice()
    {
        Assert.Null(GridFilter.EmptyNotice(new[] { Tile(TilePresence.Offline) }, onlineOnly: false));
        Assert.Null(GridFilter.EmptyNotice(new[] { Tile(TilePresence.Offline), Tile(TilePresence.Online) }, onlineOnly: true));
    }

    // The classroom's own hint ("Nenhuma máquina na sala ainda") covers that.
    [Fact]
    public void NoMachinesAtAll_NeedsNoNotice() =>
        Assert.Null(GridFilter.EmptyNotice(Array.Empty<MachineTile>(), onlineOnly: true));

    [Fact]
    public void AllHidden_WhileSomeAreStillConnecting_SaysItIsLooking()
    {
        var notice = GridFilter.EmptyNotice(new[] { Tile(TilePresence.Offline), Tile(TilePresence.Connecting) }, onlineOnly: true);

        Assert.Equal("Procurando as máquinas ligadas...", notice);
    }

    [Fact]
    public void AllHidden_AndNoneOnline_SaysSo()
    {
        var notice = GridFilter.EmptyNotice(new[] { Tile(TilePresence.Offline), Tile(TilePresence.Offline) }, onlineOnly: true);

        Assert.Equal("Nenhuma máquina online agora: todas estão desligadas ou sem resposta.", notice);
    }

    private static MachineTile PhoneTile(string name = "Cel 01") =>
        new(new KnownMachine(name, "192.0.2.9", "ANY", null, Kind: DeviceKind.Android));

    private static MachineTile TabletTile(string name = "Tablet 01") => PhoneTile(name);

    // Celulares shows the phones alone, Tablets the tablets alone ("Tablet 07").
    [Fact]
    public void Phones_and_tablets_filters_show_their_own_kind()
    {
        Assert.True(GridFilter.Shows(PhoneTile(), onlineOnly: false, DeviceFilter.Phones));
        Assert.False(GridFilter.Shows(TabletTile(), onlineOnly: false, DeviceFilter.Phones));
        Assert.True(GridFilter.Shows(TabletTile(), onlineOnly: false, DeviceFilter.Tablets));
        Assert.False(GridFilter.Shows(PhoneTile(), onlineOnly: false, DeviceFilter.Tablets));
        Assert.False(GridFilter.Shows(Tile(TilePresence.Online), onlineOnly: false, DeviceFilter.Tablets));
        Assert.False(GridFilter.Shows(TabletTile(), onlineOnly: false, DeviceFilter.Computers));
    }

    // With the assistant out, the empty Tablets offers "Preparar tablets",
    // even when the room has phones (they are not tablets).
    [Fact]
    public void Offers_tablet_setup_on_an_empty_tablets_filter()
    {
        Assert.True(GridFilter.OffersPhoneSetup(Array.Empty<MachineTile>(), DeviceFilter.Tablets, phonesReady: true));
        Assert.True(GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online), PhoneTile() }, DeviceFilter.Tablets, phonesReady: true));
        Assert.False(GridFilter.OffersPhoneSetup(new[] { TabletTile() }, DeviceFilter.Tablets, phonesReady: true));
        Assert.False(GridFilter.OffersPhoneSetup(new[] { PhoneTile() }, DeviceFilter.Tablets, phonesReady: false));
        Assert.Equal("Nenhum tablet nesta sala ainda.",
                     GridFilter.EmptyNotice(new[] { PhoneTile() }, onlineOnly: false, DeviceFilter.Tablets, PhoneSetupOffer.Wizard));
    }

    // A room of tablets alone still offers "Preparar celulares" on the empty Celulares.
    [Fact]
    public void Offers_phone_setup_with_only_tablets_in_the_class() =>
        Assert.True(GridFilter.OffersPhoneSetup(new[] { TabletTile() }, DeviceFilter.Phones, phonesReady: true));

    [Theory]
    [InlineData(PhoneSetupOffer.Soon, "Nenhum tablet nesta sala ainda.")]
    [InlineData(PhoneSetupOffer.Cable, "Nenhum tablet nesta sala ainda. O tablet é preparado pelo cabo USB: veja como em \"Máquinas da sala\" > \"Configurar tablet\".")]
    public void Empty_notice_when_filter_leaves_no_tablets(PhoneSetupOffer setup, string notice) =>
        Assert.Equal(notice, GridFilter.EmptyNotice(new[] { Tile(TilePresence.Online), PhoneTile() }, onlineOnly: false, DeviceFilter.Tablets, setup));

    [Fact]
    public void Phones_filter_hides_computers()
    {
        Assert.False(GridFilter.Shows(Tile(TilePresence.Online), onlineOnly: false, DeviceFilter.Phones));
        Assert.True(GridFilter.Shows(PhoneTile(), onlineOnly: false, DeviceFilter.Phones));
    }

    [Fact]
    public void Computers_filter_hides_phones()
    {
        Assert.True(GridFilter.Shows(Tile(TilePresence.Online), onlineOnly: false, DeviceFilter.Computers));
        Assert.False(GridFilter.Shows(PhoneTile(), onlineOnly: false, DeviceFilter.Computers));
    }

    [Fact]
    public void All_filter_shows_both()
    {
        Assert.True(GridFilter.Shows(Tile(TilePresence.Online), onlineOnly: false, DeviceFilter.All));
        Assert.True(GridFilter.Shows(PhoneTile(), onlineOnly: false, DeviceFilter.All));
    }

    [Fact]
    public void Device_filter_and_online_only_both_apply() =>
        Assert.False(GridFilter.Shows(PhoneTile(), onlineOnly: true, DeviceFilter.Phones)); // a phone not heard from yet is still connecting

    // The app published, the assistant not out yet: the README's cable steps.
    [Fact]
    public void Empty_notice_when_filter_leaves_no_phones_points_to_the_cable_once_the_phone_app_is_out()
    {
        var onlyComputers = new[] { Tile(TilePresence.Online) };
        Assert.Equal("Nenhum celular nesta sala ainda. O celular é preparado pelo cabo USB: veja como em \"Máquinas da sala\" > \"Configurar celular\".",
                     GridFilter.EmptyNotice(onlyComputers, onlineOnly: false, DeviceFilter.Phones, PhoneSetupOffer.Cable));
    }

    // The big "Preparar celulares" button beside it says the rest.
    [Fact]
    public void Empty_notice_for_phones_with_the_assistant_out_leaves_the_rest_to_its_button()
    {
        var onlyComputers = new[] { Tile(TilePresence.Online) };
        Assert.Equal("Nenhum celular nesta sala ainda.",
                     GridFilter.EmptyNotice(onlyComputers, onlineOnly: false, DeviceFilter.Phones, PhoneSetupOffer.Wizard));
    }

    [Fact]
    public void Empty_notice_for_phones_shows_even_with_no_machines_at_all_with_the_assistant_out()
    {
        Assert.Equal("Nenhum celular nesta sala ainda.",
                     GridFilter.EmptyNotice(Array.Empty<MachineTile>(), onlineOnly: false, DeviceFilter.Phones, PhoneSetupOffer.Wizard));
    }

    [Fact]
    public void Offers_phone_setup_with_no_machines_or_only_computers()
    {
        Assert.True(GridFilter.OffersPhoneSetup(Array.Empty<MachineTile>(), DeviceFilter.Phones, phonesReady: true));
        Assert.True(GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online), Tile(TilePresence.Offline) }, DeviceFilter.Phones, phonesReady: true));
    }

    [Fact]
    public void Does_not_offer_phone_setup_while_the_phone_app_is_not_ready() =>
        Assert.False(GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online) }, DeviceFilter.Phones, phonesReady: false));

    [Fact]
    public void Does_not_offer_phone_setup_with_a_phone_in_the_class()
    {
        Assert.False(GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online), PhoneTile() }, DeviceFilter.Phones, phonesReady: true));
        Assert.False(GridFilter.OffersPhoneSetup(new[] { PhoneTile() }, DeviceFilter.Phones, phonesReady: true));
    }

    [Theory]
    [InlineData(DeviceFilter.All)]
    [InlineData(DeviceFilter.Computers)]
    public void Offers_phone_setup_only_in_the_phones_filter(DeviceFilter devices) =>
        Assert.False(GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online) }, devices, phonesReady: true));

    [Fact]
    public void Empty_notice_for_phones_hides_the_prepare_hint_while_the_phone_app_is_not_ready()
    {
        var onlyComputers = new[] { Tile(TilePresence.Online) };
        Assert.Equal("Nenhum celular nesta sala ainda.",
                     GridFilter.EmptyNotice(onlyComputers, onlineOnly: false, DeviceFilter.Phones, PhoneSetupOffer.Soon));
        Assert.Equal("Nenhum celular nesta sala ainda.",
                     GridFilter.EmptyNotice(onlyComputers, onlineOnly: false, DeviceFilter.Phones));
    }

    // What this build says: "Preparar celular" only with the assistant out.
    [Fact]
    public void Empty_notice_for_phones_in_this_build_offers_the_assistant_only_when_it_is_out()
    {
        var notice = GridFilter.EmptyNotice(new[] { Tile(TilePresence.Online) }, onlineOnly: false, DeviceFilter.Phones, PhoneProvisioning.Setup);
        if (!PhoneProvisioning.WizardReady)
        {
            Assert.DoesNotContain("Preparar celular", notice);
        }
        Assert.Equal(PhoneProvisioning.WizardReady,
            GridFilter.OffersPhoneSetup(new[] { Tile(TilePresence.Online) }, DeviceFilter.Phones, PhoneProvisioning.Setup == PhoneSetupOffer.Wizard));
    }

    // Only the assistant brings the big button: not the cable steps by hand.
    [Theory]
    [InlineData(PhoneSetupOffer.Soon)]
    [InlineData(PhoneSetupOffer.Cable)]
    public void Empty_notice_for_phones_without_the_assistant_keeps_the_classroom_hint_with_no_machines(PhoneSetupOffer setup) =>
        Assert.Null(GridFilter.EmptyNotice(Array.Empty<MachineTile>(), onlineOnly: false, DeviceFilter.Phones, setup));

    [Fact]
    public void Empty_notice_when_filter_leaves_no_computers()
    {
        Assert.Equal("Nenhum computador nesta sala: só há celulares.",
                     GridFilter.EmptyNotice(new[] { PhoneTile() }, onlineOnly: false, DeviceFilter.Computers));
        Assert.Equal("Nenhum computador nesta sala: só há tablets.",
                     GridFilter.EmptyNotice(new[] { TabletTile() }, onlineOnly: false, DeviceFilter.Computers));
        Assert.Equal("Nenhum computador nesta sala: só há celulares e tablets.",
                     GridFilter.EmptyNotice(new[] { PhoneTile(), TabletTile() }, onlineOnly: false, DeviceFilter.Computers));
    }

    [Fact]
    public void No_notice_when_the_device_filter_shows_something() =>
        Assert.Null(GridFilter.EmptyNotice(new[] { Tile(TilePresence.Online), PhoneTile() }, onlineOnly: false, DeviceFilter.Phones));

    private static MachineTile RoomTile(TilePresence presence, string? room) => Tile(presence, room);

    [Fact]
    public void ARoomWithNoMachine_SaysHowToMoveSomeIn()
    {
        var tiles = new[] { RoomTile(TilePresence.Online, "Lab 1"), RoomTile(TilePresence.Online, null) };

        var notice = GridFilter.EmptyNotice(tiles, onlineOnly: false, room: "Lab 2");

        Assert.Equal(
            "Nenhuma máquina na sala Lab 2. Em \"Todos\", clique com o botão direito numa máquina e escolha \"Mover para a sala\".",
            notice);
    }

    [Fact]
    public void ARoomWithMachines_NeedsNoNotice()
    {
        var tiles = new[] { RoomTile(TilePresence.Online, "Lab 1"), RoomTile(TilePresence.Online, null) };

        Assert.Null(GridFilter.EmptyNotice(tiles, onlineOnly: false, room: " lab 1 "));
        Assert.Null(GridFilter.EmptyNotice(tiles, onlineOnly: true, room: "Lab 1"));
    }

    [Fact]
    public void ARoomWhoseMachinesAreAllOff_WithOnlyOnline_SaysSo()
    {
        var tiles = new[] { RoomTile(TilePresence.Offline, "Lab 1"), RoomTile(TilePresence.Online, null) };

        var notice = GridFilter.EmptyNotice(tiles, onlineOnly: true, room: "Lab 1");

        Assert.Equal("Nenhuma máquina online agora: todas estão desligadas ou sem resposta.", notice);
    }

    [Fact]
    public void WithARoom_OnlyItsMachinesShow()
    {
        Assert.True(GridFilter.Shows(RoomTile(TilePresence.Online, "Lab 1"), onlineOnly: false, room: "lab 1"));
        Assert.False(GridFilter.Shows(RoomTile(TilePresence.Online, "Lab 2"), onlineOnly: false, room: "Lab 1"));
        Assert.False(GridFilter.Shows(RoomTile(TilePresence.Online, null), onlineOnly: false, room: "Lab 1"));
        Assert.False(GridFilter.Shows(RoomTile(TilePresence.Offline, "Lab 1"), onlineOnly: true, room: "Lab 1"));
    }

    // The caller hands over the machines the grid has (hidden ones are not tiles): they never count.
    [Fact]
    public void AHiddenMachine_IsNotCountedInTheRoom()
    {
        var shown = new[] { new KnownMachine("A", "192.0.2.1", "ANY", null, Room: "Lab 1") };

        Assert.Equal(1, Rooms.CountIn(shown, "Lab 1"));
    }
}
