using Midview.Master;
using Xunit;

public class RoomMoveTests
{
    private static KnownMachine M(string name, string? room, string host = "") =>
        new(name, host == "" ? "10.0.0." + name.Length : host, "S" + name, "A" + name, Room: room);

    [Fact]
    public void MovedTo_MovesOnlyTheNamedMachines_AndLeavesTheRest()
    {
        var roster = new[] { M("A", null), M("BB", "Lab 2"), M("CCC", "Lab 1") };

        var result = Rooms.MovedTo(roster, ["a", "BB"], "Lab 1");

        Assert.Equal(new string?[] { "Lab 1", "Lab 1", "Lab 1" }, result.Select(m => m.Room));
        Assert.Same(roster[2], result[2]);
        Assert.Equal(roster.Select(m => m.Name), result.Select(m => m.Name));
    }

    [Fact]
    public void MovedTo_Null_SendsThemBackToNoRoom()
    {
        var roster = new[] { M("A", "Lab 1"), M("BB", "Lab 1") };

        var result = Rooms.MovedTo(roster, ["BB"], null);

        Assert.Equal(new string?[] { "Lab 1", null }, result.Select(m => m.Room));
    }

    [Fact]
    public void ForNewMachine_JoinsTheChosenRoom_OnlyWhenItHasNone()
    {
        Assert.Equal("Lab 1", Rooms.ForNewMachine(M("A", null), "Lab 1").Room);
        Assert.Equal("Lab 2", Rooms.ForNewMachine(M("A", "Lab 2"), "Lab 1").Room);
        Assert.Null(Rooms.ForNewMachine(M("A", null), null).Room);
    }

    [Fact]
    public void PairedAgain_AMovedMachine_KeepsItsRoom()
    {
        var roster = Rooms.MovedTo(new[] { M("Aluno-1", null, "10.0.0.5"), M("Aluno-2", null, "10.0.0.6") }, ["Aluno-2"], "Lab 1");
        var paired = new KnownMachine("Aluno-2", "10.0.0.6", "S-new", "AAluno-2");

        var placed = Roster.Place(roster, paired);

        Assert.True(placed.Replaces);
        Assert.Equal("Lab 1", placed.Machine.Room);
        Assert.Equal("S-new", placed.Machine.SessionThumbprint);
    }

    [Fact]
    public void Moved_SaysWhereTheyWent()
    {
        Assert.Equal("Aluno-3 foi para a sala Lab 1.", RoomsText.Moved(["Aluno-3"], "Lab 1"));
        Assert.Equal("Aluno-3 ficou sem sala.", RoomsText.Moved(["Aluno-3"], null));
        Assert.Equal("2 máquinas foram para a sala Lab 1.", RoomsText.Moved(["A", "B"], "Lab 1"));
        Assert.Equal("2 máquinas ficaram sem sala.", RoomsText.Moved(["A", "B"], null));
    }
}
