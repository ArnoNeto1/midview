using System.IO;
using System.Text.Json;

namespace Midview.Master;

// How the teacher last left the classroom grid, so it opens the same way
// next time: the size of its tiles (TileSize), whether it shows only the
// machines that are online (GridFilter), whether "Visualizar todos" keeps
// every machine in view, and whether the tiles are placed like the room
// (TileArrangement), and which kind of device it shows (DeviceFilter).
// KeepPlacesOnline: with the room organized, "Só online" leaves each tile at
// its place, the machines switched off leaving their places empty, instead
// of closing the tiles up (TileArrangement.ClosesUp; Máquinas da sala →
// Avançado). Alerts: which downloads of the students the teacher is told of.
// Room: the room chosen in "Telas" (null: none, the grid shows Devices).
public sealed record GridView(int TileWidth, bool OnlineOnly, bool FitAll = false, bool Arranged = false,
    DeviceFilter Devices = DeviceFilter.All, bool KeepPlacesOnline = false,
    DownloadAlerts Alerts = DownloadAlerts.All, string? Room = null)
{
    // The saved room only while it is still in the list of rooms (written as
    // the list writes it): one deleted since opens on Todos.
    public GridView InRoomsOf(IReadOnlyList<string> rooms) =>
        Room is null ? this
        : rooms.FirstOrDefault(name => Rooms.SameRoom(name, Room)) is { } known ? this with { Room = known, Devices = DeviceFilter.All }
        : this with { Room = null, Devices = DeviceFilter.All };
}

// "Avisar de downloads": which downloads raise the notice and the badge. The
// list always shows everything (DownloadText.Alerts).
public enum DownloadAlerts { All, ProgramsOnly, Off }

public static class GridViewFile
{
    public static string DefaultPath => Path.Combine(MasterData.Folder, "grid-view.json");

    // Missing or unreadable is the default: nothing in it is worth keeping
    // aside, unlike the classroom list. A file from before the filter has
    // only the size; one from before the rest, only the size and the filter.
    public static GridView Load(string path)
    {
        try
        {
            var view = JsonSerializer.Deserialize<GridView>(File.ReadAllText(path));
            if (view is not null)
            {
                return view with { TileWidth = view.TileWidth > 0 ? TileSize.Clamp(view.TileWidth) : TileSize.Default };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new GridView(TileSize.Default, OnlineOnly: false);
    }

    public static void Save(string path, GridView view)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(view));
        File.Move(tempPath, path, overwrite: true);
    }
}
