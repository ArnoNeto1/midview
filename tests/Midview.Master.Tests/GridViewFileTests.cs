using Midview.Master;
using Xunit;

public class GridViewFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"midview-grid-{Guid.NewGuid():N}");

    private string GridViewPath => Path.Combine(_directory, "grid-view.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void NoFileYet_IsTheDefaultSize_WithEveryMachineShown() =>
        Assert.Equal(new GridView(TileSize.Default, OnlineOnly: false), GridViewFile.Load(GridViewPath));

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        GridViewFile.Save(GridViewPath, new GridView(384, OnlineOnly: true));

        Assert.Equal(new GridView(384, OnlineOnly: true), GridViewFile.Load(GridViewPath));
    }

    [Fact]
    public void AnUnreadableFile_IsTheDefault()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, "{ não é json");

        Assert.Equal(new GridView(TileSize.Default, OnlineOnly: false), GridViewFile.Load(GridViewPath));
    }

    [Theory]
    [InlineData(300, 300)] // any size in range, no steps
    [InlineData(5000, 960)]
    [InlineData(10, 120)]
    public void AWidthOutOfRange_IsBroughtIntoIt(int saved, int expected)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, $$"""{ "TileWidth": {{saved}} }""");

        Assert.Equal(expected, GridViewFile.Load(GridViewPath).TileWidth);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTheLayout()
    {
        var view = new GridView(300, OnlineOnly: false, FitAll: true, Arranged: true);
        GridViewFile.Save(GridViewPath, view);

        Assert.Equal(view, GridViewFile.Load(GridViewPath));
    }

    // "Com Só online, manter cada tela no lugar da sala" (Máquinas da sala → Avançado).
    [Fact]
    public void KeepingPlacesWithOnlineOnly_IsSaved_AndOffInAFileFromBefore()
    {
        var view = new GridView(300, OnlineOnly: true, Arranged: true, KeepPlacesOnline: true);
        GridViewFile.Save(GridViewPath, view);
        Assert.Equal(view, GridViewFile.Load(GridViewPath));

        File.WriteAllText(GridViewPath, """{"TileWidth":300,"OnlineOnly":true,"FitAll":true,"Arranged":true}""");
        Assert.False(GridViewFile.Load(GridViewPath).KeepPlacesOnline);
    }

    [Fact]
    public void DownloadAlerts_IsSaved_AndAllInAFileFromBefore()
    {
        var view = new GridView(300, OnlineOnly: false, Alerts: DownloadAlerts.ProgramsOnly);
        GridViewFile.Save(GridViewPath, view);
        Assert.Equal(DownloadAlerts.ProgramsOnly, GridViewFile.Load(GridViewPath).Alerts);

        File.WriteAllText(GridViewPath, """{"TileWidth":300,"OnlineOnly":true}""");
        Assert.Equal(DownloadAlerts.All, GridViewFile.Load(GridViewPath).Alerts);
    }

    // What 0.0.22 saved, before "Visualizar todos" stayed on and the room.
    [Fact]
    public void AFileWithOnlyTheSizeAndFilter_HasTheRestOff()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, """{"TileWidth":256,"OnlineOnly":true}""");

        Assert.Equal(new GridView(256, OnlineOnly: true, FitAll: false, Arranged: false),
            GridViewFile.Load(GridViewPath));
    }

    // What 0.0.19 saved, before the filter existed.
    [Fact]
    public void AFileWithOnlyTheSize_ShowsEveryMachine()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, """{"TileWidth":384}""");

        Assert.Equal(new GridView(384, OnlineOnly: false), GridViewFile.Load(GridViewPath));
    }

    [Fact]
    public void NoSize_ButTheFilter_IsTheDefaultSizeWithTheFilter()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, """{ "OnlineOnly": true }""");

        Assert.Equal(new GridView(TileSize.Default, OnlineOnly: true), GridViewFile.Load(GridViewPath));
    }

    [Fact]
    public void Old_grid_view_file_shows_all_devices()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, """{"TileWidth":300,"OnlineOnly":false,"FitAll":true,"Arranged":false}""");

        Assert.Equal(DeviceFilter.All, GridViewFile.Load(GridViewPath).Devices);
    }

    [Fact]
    public void The_device_filter_is_remembered()
    {
        GridViewFile.Save(GridViewPath, new GridView(300, OnlineOnly: false, Devices: DeviceFilter.Phones));

        Assert.Equal(DeviceFilter.Phones, GridViewFile.Load(GridViewPath).Devices);
    }

    // The room chosen in "Telas" is remembered; a file from before rooms has none.
    [Fact]
    public void The_chosen_room_is_remembered()
    {
        var view = new GridView(300, OnlineOnly: false, Room: "Laboratório 1");
        GridViewFile.Save(GridViewPath, view);

        Assert.Equal(view, GridViewFile.Load(GridViewPath));
    }

    [Fact]
    public void Old_grid_view_file_has_no_room()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(GridViewPath, """{"TileWidth":300,"OnlineOnly":false,"Devices":0,"KeepPlacesOnline":false,"Alerts":0}""");

        Assert.Null(GridViewFile.Load(GridViewPath).Room);
    }

    // A saved room deleted since (another run, or the file edited) opens on Todos;
    // one still there is kept with the name as the list of rooms writes it.
    [Theory]
    [InlineData("Laboratório 2", "Laboratório 2")]
    [InlineData("laboratório 2", "Laboratório 2")]
    [InlineData("Sala apagada", null)]
    [InlineData(null, null)]
    public void A_saved_room_is_kept_only_while_it_exists(string? saved, string? expected)
    {
        var view = new GridView(300, OnlineOnly: false, Room: saved).InRoomsOf(new[] { "Laboratório 1", "Laboratório 2" });

        Assert.Equal(expected, view.Room);
        Assert.Equal(DeviceFilter.All, view.Devices);
    }
}
