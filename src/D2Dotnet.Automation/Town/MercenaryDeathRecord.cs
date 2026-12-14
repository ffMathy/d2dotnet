using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// Whether the mercenary was dead when last seen to in town, per character and difficulty
/// (<c>mercenary-dead-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>): a bot started anew with him dead stood 5 s looking for
/// him before she went to have him brought back. A file that cannot be read or written costs that look, no more.
/// </summary>
/// <param name="folder">The folder of the file; null to remember nothing.</param>
public sealed class MercenaryDeathRecord(DataFolder? folder = null)
{
    /// <summary>Whether he was dead; null when it is not known.</summary>
    public bool? WasDead(string character, Difficulty difficulty)
    {
        try
        {
            return folder is not null && DataFolder.ReadAllLines(PathOf(folder, character, difficulty)) is [var line, ..] && bool.TryParse(line, out var dead) ? dead : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps whether he is dead.</summary>
    public void Keep(string character, Difficulty difficulty, bool dead)
    {
        try
        {
            if (folder is not null && WasDead(character, difficulty) != dead)
                DataFolder.WriteAllText(PathOf(folder, character, difficulty), dead.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string PathOf(DataFolder folder, string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("mercenary-dead", character, difficulty), ".txt");
}
