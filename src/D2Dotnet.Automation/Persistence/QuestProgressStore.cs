namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// What the game's quest bits do not say and the bot must remember: that a character opened the Cairn Stones (per
/// difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal), and that Akara's
/// respec of a difficulty was used (one per difficulty, whatever the character, as before).
/// </summary>
/// <remarks>
/// Default <see cref="QuestProgressFileStore"/>, text files in the <see cref="DataFolder"/>. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IQuestProgressStore"/></example>
public interface IQuestProgressStore
{
    /// <summary>True once <paramref name="character"/> opened the Cairn Stones on <paramref name="difficulty"/>.</summary>
    bool CairnStonesOpened(string character, Difficulty difficulty);

    /// <summary>Marks the Cairn Stones opened, with the Search for Cain's quest state then (<paramref name="questState"/>).</summary>
    void MarkCairnStonesOpened(string character, Difficulty difficulty, string questState);

    /// <summary>True once Akara's respec of <paramref name="difficulty"/> was used.</summary>
    bool RespecUsed(Difficulty difficulty);

    /// <summary>Marks Akara's respec of <paramref name="difficulty"/> used, with <paramref name="note"/> (when, and whether it reset).</summary>
    void MarkRespecUsed(Difficulty difficulty, string note);
}

/// <summary>
/// <see cref="IQuestProgressStore"/> in the SampleBot's marker files: <c>cairn-stones-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>
/// (Quests' Cairn Stones) and <c>respec-used[-&lt;difficulty&gt;].txt</c> (RespecQuest). A marker is there or not;
/// its text is for a person.
/// </summary>
public sealed class QuestProgressFileStore(DataFolder folder) : IQuestProgressStore
{
    private string StonesFile(string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("cairn-stones", character, difficulty), ".txt");

    private string RespecFile(Difficulty difficulty) => folder.PathOf(StoreKey.ForDifficulty("respec-used", difficulty), ".txt");

    /// <inheritdoc/>
    public bool CairnStonesOpened(string character, Difficulty difficulty) => File.Exists(StonesFile(character, difficulty));

    /// <inheritdoc/>
    public void MarkCairnStonesOpened(string character, Difficulty difficulty, string questState) =>
        DataFolder.WriteAllText(StonesFile(character, difficulty), questState);

    /// <inheritdoc/>
    public bool RespecUsed(Difficulty difficulty) => File.Exists(RespecFile(difficulty));

    /// <inheritdoc/>
    public void MarkRespecUsed(Difficulty difficulty, string note) => DataFolder.WriteAllText(RespecFile(difficulty), note);
}
