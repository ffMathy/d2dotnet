using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

public class SavedCharactersTests
{
    [Fact]
    public void OnlyACharacterWithADotD2sIsOffline()
    {
        var folder = Directory.CreateTempSubdirectory("saves").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Testing.d2s"), "");
            File.WriteAllText(Path.Combine(folder, "McDruidFace166942431.keyo"), "");
            File.WriteAllText(Path.Combine(folder, "McDruidFace166942431.ctlo"), "");

            Assert.True(SavedCharacters.IsOffline("Testing", folder));
            Assert.False(SavedCharacters.IsOffline("McDruidFace", folder));
            Assert.False(SavedCharacters.IsOffline("", folder));
            Assert.False(SavedCharacters.IsOffline(null, folder));
            Assert.False(SavedCharacters.IsOffline(@"..\Testing", folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // (The byte at 37 is 0xFF in a save of version 105.)
    [Theory]
    [InlineData(105, 21, 4, Difficulty.Normal)]
    [InlineData(105, 21, 8, Difficulty.Nightmare)]
    [InlineData(105, 21, 12, Difficulty.Hell)]
    [InlineData(99, 37, 5, Difficulty.Nightmare)]
    [InlineData(96, 37, 10, Difficulty.Hell)]
    public void TheHighestDifficultyIsReadWhereTheVersionKeepsIt(int version, int offset, byte progression, Difficulty highest)
    {
        var folder = Directory.CreateTempSubdirectory("saves").FullName;
        try
        {
            var save = new byte[64];
            BitConverter.TryWriteBytes(save, 0xAA55AA55);
            BitConverter.TryWriteBytes(save.AsSpan(4), version);
            save.AsSpan(36).Fill((byte)(version >= 104 ? 0xFF : 0));
            save[offset] = progression;
            File.WriteAllBytes(Path.Combine(folder, "Testing.d2s"), save);

            Assert.Equal(highest, SavedCharacters.HighestDifficulty("Testing", folder));
            Assert.Equal(Difficulty.Normal, SavedCharacters.HighestDifficulty("Nobody", folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheLastPlayedIsTheOfflineSaveWrittenLast()
    {
        var folder = Directory.CreateTempSubdirectory("saves").FullName;
        try
        {
            Assert.Null(SavedCharacters.LastPlayed(folder));

            var old = Path.Combine(folder, "McBotFace.d2s");
            var recent = Path.Combine(folder, "Testing.d2s");
            var online = Path.Combine(folder, "McDruidFace166942431.keyo");
            File.WriteAllText(old, "");
            File.WriteAllText(recent, "");
            File.WriteAllText(online, "");
            File.SetLastWriteTimeUtc(old, new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(recent, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(online, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc));

            Assert.Equal("Testing", SavedCharacters.LastPlayed(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
