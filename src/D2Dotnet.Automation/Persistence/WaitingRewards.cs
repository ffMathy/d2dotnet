using D2Dotnet.Game;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The quest rewards that wait in each difficulty, as last seen there: the game shows only those of the difficulty played. Kept
/// in <c>rewards-waiting-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, one quest on each line.
/// </summary>
/// <param name="folder">Where the files are.</param>
/// <param name="character">The name of the character who plays; null while it cannot be told.</param>
public sealed class WaitingRewards(DataFolder folder, Func<string?> character)
{
    /// <summary>The easiest difficulty below <paramref name="played"/> in which the reward of <paramref name="quest"/> waits; null for none.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="played">The difficulty played.</param>
    public Difficulty? Below(QuestId quest, Difficulty played)
    {
        if (played == Difficulty.Normal || character() is not { Length: > 0 } name)
            return null;
        foreach (var difficulty in Enum.GetValues<Difficulty>().Where(d => d < played).Order())
        {
            if (Read(folder, name, difficulty).Contains(quest))
                return difficulty;
        }

        return null;
    }

    /// <summary>Keeps what waits in <paramref name="difficulty"/> now.</summary>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="waiting">The quests whose rewards wait there.</param>
    public void Keep(Difficulty difficulty, IEnumerable<QuestId> waiting)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        if (character() is { Length: > 0 } name)
            Write(folder, name, difficulty, waiting);
    }

    internal static void Write(DataFolder folder, string character, Difficulty difficulty, IEnumerable<QuestId> waiting)
    {
        try
        {
            DataFolder.WriteAllLines(PathOf(folder, character, difficulty), waiting.Select(q => q.ToString()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Only a memory of the other difficulties.)
        }
    }

    internal static List<QuestId> Read(DataFolder folder, string character, Difficulty difficulty)
    {
        try
        {
            return DataFolder.ReadAllLines(PathOf(folder, character, difficulty)).Where(l => Enum.TryParse<QuestId>(l, out _)).Select(Enum.Parse<QuestId>).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string PathOf(DataFolder folder, string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("rewards-waiting", character, difficulty), ".txt");
}
