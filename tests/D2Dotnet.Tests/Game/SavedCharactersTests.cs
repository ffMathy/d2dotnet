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
}
