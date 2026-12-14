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

    // The list of rooms is the file's plus any room a machine still names, so
    // a lost or unreadable salas.json doesn't drop rooms that have machines.
    [Fact]
    public void Effective_adds_rooms_named_by_machines_keeping_the_files_spelling_first()
    {
        var result = Rooms.Effective(["Lab 1", "Vazia"], [M("A", "LAB 1"), M("BB", "Lab 2"), M("CCC", null), M("DDDD", "lab 2")]);

        Assert.Equal(new[] { "Lab 1", "Vazia", "Lab 2" }, result);
    }

    [Fact]
    public void Effective_with_the_file_lost_still_has_the_machines_rooms() =>
        Assert.Equal(new[] { "Lab 2" }, Rooms.Effective([], [M("A", "Lab 2"), M("BB", " ")]));

    [Fact]
    public void Effective_drops_a_duplicate_in_the_file() =>
        Assert.Equal(new[] { "Lab 1" }, Rooms.Effective(["Lab 1", "lab 1 "], []));

    [Fact]
    public void Renaming_to_another_rooms_name_is_refused() =>
        Assert.Equal("Já existe uma sala com esse nome.", Rooms.RenameProblem("lab 2", from: "Lab 1", ["Lab 1", "Lab 2"]));

    [Fact]
    public void Renaming_a_room_only_in_case_is_allowed() =>
        Assert.Null(Rooms.RenameProblem("LAB 1", from: "Lab 1", ["Lab 1", "Lab 2"]));

    [Fact]
    public void Renaming_to_blank_or_too_long_is_refused()
    {
        Assert.Equal("Escreva o nome da sala.", Rooms.RenameProblem("  ", from: "Lab 1", ["Lab 1"]));
        Assert.Equal("O nome da sala pode ter até 40 letras.", Rooms.RenameProblem(new string('a', 41), from: "Lab 1", ["Lab 1"]));
    }

    [Fact]
    public void RenamedIn_changes_that_name_in_place_and_RemovedFrom_drops_it()
    {
        Assert.Equal(new[] { "Lab 1", "Sala Nova", "Lab 3" }, Rooms.RenamedIn(["Lab 1", "Lab 2", "Lab 3"], "lab 2", " Sala Nova "));
        Assert.Equal(new[] { "Lab 1", "Lab 3" }, Rooms.RemovedFrom(["Lab 1", "Lab 2", "Lab 3"], "LAB 2"));
    }

    [Fact]
    public void Renaming_the_current_room_keeps_it_current_under_the_new_name()
    {
        Assert.Equal("Sala Nova", Rooms.AfterRename(current: "Lab 1", from: "lab 1", to: " Sala Nova "));
        Assert.Equal("Lab 2", Rooms.AfterRename(current: "Lab 2", from: "Lab 1", to: "Sala Nova"));
        Assert.Null(Rooms.AfterRename(current: null, from: "Lab 1", to: "Sala Nova"));
    }

    [Fact]
    public void Deleting_the_current_room_goes_back_to_todos_and_its_machines_lose_the_room()
    {
        var roster = new[] { M("A", "Lab 1"), M("BB", "Lab 2") };

        Assert.Null(Rooms.AfterDelete(current: "LAB 1", room: "Lab 1"));
        Assert.Equal("Lab 2", Rooms.AfterDelete(current: "Lab 2", room: "Lab 1"));
        Assert.Equal(new string?[] { null, "Lab 2" }, Rooms.Removed(roster, "Lab 1").Select(m => m.Room));
    }

    [Fact]
    public void The_delete_question_says_the_machines_stay_without_a_room()
    {
        Assert.Equal("Apagar a sala Lab 1? As 3 máquinas dela ficam sem sala.", RoomsText.DeleteQuestion("Lab 1", 3));
        Assert.Equal("Apagar a sala Lab 1? A máquina dela fica sem sala.", RoomsText.DeleteQuestion("Lab 1", 1));
        Assert.Equal("Apagar a sala Lab 1? Ela não tem máquinas.", RoomsText.DeleteQuestion("Lab 1", 0));
    }
}
