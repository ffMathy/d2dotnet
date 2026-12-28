using System.Buffers.Binary;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Tests.Memory;

/// <summary>The character's save as the game holds it ready in its memory, laid out here by hand (no save of the game's own).</summary>
public sealed class SaveTests
{
    private const int Quests = 413, QuestsLength = 96, Waypoints = 701 + 8, WaypointsLength = 24;

    [Fact]
    public void Quests_waypoints_and_the_reset_are_told_for_each_difficulty()
    {
        var bytes = Save("Ayla");
        // Radament's reward waits in Nightmare (the quest words begin with the act's own), the Den's reset is used in Normal and offered in Nightmare.
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Quests + 41 * 2), 0x8001);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Quests + QuestsLength + 41 * 2), 0x8002);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Quests + QuestsLength + 9 * 2), (ushort)QuestStatus.RewardPending);
        // The town's waypoint in Normal, the Stony Field's (the third) beside it in Nightmare.
        bytes[Waypoints + 2] = 0b001;
        bytes[Waypoints + WaypointsLength + 2] = 0b101;

        var save = Reader().ParseSave(bytes)!;

        Assert.Equal("Ayla", save.Name);
        Assert.Null(save.Mercenary);
        Assert.Equal([StatReset.Used, StatReset.Offered, StatReset.None], save.Progress.Select(p => p.Reset));
        Assert.Equal([AreaId.RogueEncampment], save.In(Difficulty.Normal).Waypoints);
        Assert.Equal([AreaId.RogueEncampment, AreaId.StonyField], save.In(Difficulty.Nightmare).Waypoints);
        Assert.Empty(save.In(Difficulty.Hell).Waypoints);
        Assert.Equal(QuestId.Act2RadamentsLair, Assert.Single(save.In(Difficulty.Nightmare).Quests, q => q.Value != QuestStatus.None).Key);
        Assert.DoesNotContain(save.In(Difficulty.Normal).Quests, q => q.Value != QuestStatus.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mercenary_is_told_alive_or_dead(bool dead)
    {
        var bytes = Save("Ayla");
        bytes[161] = (byte)(dead ? 1 : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(163), 0x1234_5678);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(169), 11);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(171), 47_495_656);
        Assert.Equal(new SavedMercenary(11, 47_495_656, dead), Reader().ParseSave(bytes)!.Mercenary);
    }

    [Fact]
    public void Bytes_that_are_no_save_say_nothing()
    {
        var reader = Reader();
        Assert.Null(reader.ParseSave(new byte[GameReader.SaveRead]));
        Assert.Null(reader.ParseSave(Save("Ayla").AsSpan(0, GameReader.SaveRead - 1)));
        Assert.Null(reader.ParseSave(Save("")));
        // Laid out in another way: the quests are not where they should be.
        var moved = Save("Ayla");
        moved[403] = 0;
        Assert.Null(reader.ParseSave(moved));
    }

    [Fact]
    public void Another_character_s_save_is_not_taken_for_who_plays()
    {
        var reader = new GameReader(new GameProcess(new FakeProcessMemory(1, 1)), new GameDatabase(new MemoryFiles()), default(GameOffsets)) { Source = new Kept(Reader().ParseSave(Save("Ayla"))!) };
        Assert.Equal("Ayla", reader.ReadSaveOf("Ayla")!.Name);
        Assert.Null(reader.ReadSaveOf("Bram"));
        Assert.Null(reader.ReadSaveOf(null));
    }

    private static byte[] Save(string name)
    {
        var bytes = new byte[GameReader.SaveRead];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0xAA55AA55);
        System.Text.Encoding.UTF8.GetBytes(name, bytes.AsSpan(299));
        "Woo!"u8.CopyTo(bytes.AsSpan(403));
        "WS"u8.CopyTo(bytes.AsSpan(701));
        return bytes;
    }

    // (Three levels of levels.txt, with the waypoints they have.)
    private static GameReader Reader() => new(new GameProcess(new FakeProcessMemory(1, 1)), new GameDatabase(new MemoryFiles().Add("data/global/excel/levels.txt",
        "Id\tLevelName\tWaypoint\n1\tTown\t0\n2\tMoor\t255\n4\tField\t2\n")), default(GameOffsets));

    private sealed class Kept(CharacterSave save) : IGameReadSource
    {
        public T Read<T>(string read) => (T)(object)save;
    }
}
