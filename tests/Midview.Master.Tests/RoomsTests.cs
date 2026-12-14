using Midview.Master;
using Xunit;

public class RoomsTests
{
    private static KnownMachine M(string name, string? room) =>
        new(name, "10.0.0." + name.Length, "S", "A", Room: room);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Problem_Blank_AsksForAName(string name) =>
        Assert.Equal("Escreva o nome da sala.", Rooms.Problem(name, []));

    [Fact]
    public void Problem_DuplicateInAnotherCase_IsRefused() =>
        Assert.Equal("Já existe uma sala com esse nome.", Rooms.Problem(" lab 2 ", ["Lab 2"]));

    [Fact]
    public void Problem_TooLong_IsRefused()
    {
        Assert.Equal("O nome da sala pode ter até 40 letras.", Rooms.Problem(new string('a', 41), []));
        Assert.Null(Rooms.Problem(new string('a', 40), []));
    }

    [Fact]
    public void Problem_AGoodName_IsNull() => Assert.Null(Rooms.Problem("Laboratório 2", ["Lab 1"]));

    [Fact]
    public void Renamed_MovesOnlyThatRoomsMachines()
    {
        var roster = new[] { M("A", "Lab 1"), M("BB", "Lab 2"), M("CCC", null) };

        var result = Rooms.Renamed(roster, "lab 1", "Sala Nova");

        Assert.Equal(new string?[] { "Sala Nova", "Lab 2", null }, result.Select(m => m.Room));
    }

    [Fact]
    public void Removed_SendsMachinesBackToNoRoom_AndKeepsOthers()
    {
        var roster = new[] { M("A", "Lab 1"), M("BB", "Lab 2"), M("CCC", null) };

        var result = Rooms.Removed(roster, "LAB 1");

        Assert.Equal(3, result.Count);
        Assert.Equal(new string?[] { null, "Lab 2", null }, result.Select(m => m.Room));
    }

    [Fact]
    public void CountIn_IsCaseInsensitive() =>
        Assert.Equal(2, Rooms.CountIn([M("A", "Lab 1"), M("BB", "lab 1"), M("CCC", "Lab 2")], "LAB 1"));

    [Fact]
    public void RoomsFile_RoundTrips_AndMissingOrGarbageIsEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"midview-rooms-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "salas.json");
        try
        {
            Assert.Empty(RoomsFile.Load(path));
            RoomsFile.Save(path, ["Lab 1", "Lab 2"]);
            Assert.Equal(new[] { "Lab 1", "Lab 2" }, RoomsFile.Load(path));
            File.WriteAllText(path, "{not json");
            Assert.Empty(RoomsFile.Load(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    // Agendar and Pasta da turma stay one for every room: with a room chosen
    // in "Telas", "da sala" would read as that room, so the notices say so.
    [Fact]
    public void Whole_class_notices_name_every_room_while_one_is_chosen()
    {
        Assert.Equal("O agendamento vale para todas as máquinas da sala.", RoomsText.ScheduleForEveryone(roomChosen: false));
        Assert.Equal("O agendamento vale para as máquinas de todas as salas.", RoomsText.ScheduleForEveryone(roomChosen: true));
        Assert.Equal("A pasta da turma vale para todos os computadores de todas as salas.",
            ClassFolderText.WholeRoom(phones: false, roomChosen: true));
        Assert.Equal("A pasta da turma vale para todos os computadores e celulares de todas as salas.",
            ClassFolderText.WholeRoom(phones: true, roomChosen: true));
        Assert.Equal("A pasta da turma vale para todos os computadores da sala.", ClassFolderText.WholeRoom(phones: false, roomChosen: false));
    }

    [Fact]
    public void The_todos_tool_tip_says_every_machine_once_rooms_exist()
    {
        Assert.Equal("Mostra computadores, celulares e tablets; os botões valem para a sala toda.", RoomsText.TodosToolTip(anyRoom: false));
        Assert.Equal("Mostra computadores, celulares e tablets; os botões valem para todas as máquinas.", RoomsText.TodosToolTip(anyRoom: true));
    }
}
