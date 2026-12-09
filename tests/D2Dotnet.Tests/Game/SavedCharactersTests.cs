using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

public class SavedCharactersTests
{
    [Fact]
    public void OnlyACharacterWithADotD2sIsOffline()
    {
        var folder = Directory.CreateTempSubdirectory("saves").FullName;
        var before = SavedCharacters.Folder;
        try
        {
            SavedCharacters.Folder = folder;
            File.WriteAllText(Path.Combine(folder, "Testing.d2s"), "");
            File.WriteAllText(Path.Combine(folder, "McDruidFace166942431.keyo"), "");
            File.WriteAllText(Path.Combine(folder, "McDruidFace166942431.ctlo"), "");

            Assert.True(SavedCharacters.IsOffline("Testing"));
            Assert.False(SavedCharacters.IsOffline("McDruidFace"));
            Assert.False(SavedCharacters.IsOffline(""));
            Assert.False(SavedCharacters.IsOffline(null));
            Assert.False(SavedCharacters.IsOffline(@"..\Testing"));
        }
        finally
        {
            SavedCharacters.Folder = before;
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheLastPlayedIsTheOfflineSaveWrittenLast()
    {
        var folder = Directory.CreateTempSubdirectory("saves").FullName;
        var before = SavedCharacters.Folder;
        try
        {
            SavedCharacters.Folder = folder;
            Assert.Null(SavedCharacters.LastPlayed());

            var old = Path.Combine(folder, "McBotFace.d2s");
            var recent = Path.Combine(folder, "Testing.d2s");
            var online = Path.Combine(folder, "McDruidFace166942431.keyo");
            File.WriteAllText(old, "");
            File.WriteAllText(recent, "");
            File.WriteAllText(online, "");
            File.SetLastWriteTimeUtc(old, new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(recent, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(online, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc));

            Assert.Equal("Testing", SavedCharacters.LastPlayed());
        }
        finally
        {
            SavedCharacters.Folder = before;
            Directory.Delete(folder, recursive: true);
        }
    }
}
