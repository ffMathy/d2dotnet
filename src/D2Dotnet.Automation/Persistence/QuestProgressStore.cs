namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// What the game's quest bits do not say and the bot must remember: that a character opened the Cairn Stones (per
/// difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal), and that Akara's
/// respec of a difficulty was used (per difficulty; a store that is also an <see cref="ICharacterRespecs"/> keeps it per
/// character too, and is asked that way).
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
/// Akara's respec kept per character: a capability of the registered <see cref="IQuestProgressStore"/>, asked of it when it has
/// it. (Kept per difficulty only, the respec a Sorceress had used in Nightmare put a new Warlock on the plan after it in
/// Normal: their skill points saved for Miasma Chains, which their level held at 12, three points unspent in Act 4, 19 December
/// 2026.)
/// </summary>
/// <remarks>Default: <see cref="QuestProgressFileStore"/>.</remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="ICharacterRespecs"/></example>
public interface ICharacterRespecs
{
    /// <summary>True once <paramref name="character"/> used Akara's respec of <paramref name="difficulty"/>.</summary>
    bool RespecUsed(string character, Difficulty difficulty);

    /// <summary>Marks <paramref name="character"/>'s respec of <paramref name="difficulty"/> used, with <paramref name="note"/>.</summary>
    void MarkRespecUsed(string character, Difficulty difficulty, string note);
}

/// <summary>
/// <see cref="IQuestProgressStore"/> in the SampleBot's marker files: <c>cairn-stones-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>
/// (Quests' Cairn Stones) and <c>respec-used-&lt;character&gt;[-&lt;difficulty&gt;].txt</c> (RespecQuest). A marker is there or not;
/// its text is for a person.
/// </summary>
public sealed class QuestProgressFileStore(DataFolder folder) : IQuestProgressStore, ICharacterRespecs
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

    private string RespecFile(string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("respec-used", character, difficulty), ".txt");

    /// <inheritdoc/>
    public bool RespecUsed(string character, Difficulty difficulty) => File.Exists(RespecFile(character, difficulty));

    /// <inheritdoc/>
    public void MarkRespecUsed(string character, Difficulty difficulty, string note) =>
        DataFolder.WriteAllText(RespecFile(character, difficulty), note);
}
