namespace D2Dotnet.Game;

/// <summary>
/// What the game holds ready to write into a character's save file, as <see cref="Memory.GameReader.ReadSave"/> reads it: their quests and
/// waypoints in every difficulty, not only the one played, whether Akara's reset is left, and their mercenary, a dead one too.
/// </summary>
/// <remarks>
/// It is as old as the last save: the game renews it in town (at the stash, a trade, a journey), when the character leaves, and every few
/// minutes otherwise. What changes in the difficulty played is read sooner by <see cref="Memory.GameReader.ReadQuests"/>.
/// </remarks>
/// <param name="Name">Whose it is.</param>
/// <param name="Progress">Their quests and waypoints, one for each difficulty, the easiest first.</param>
/// <param name="Mercenary">Their mercenary, alive or dead; null for one who has none.</param>
public sealed record CharacterSave(string Name, IReadOnlyList<SavedProgress> Progress, SavedMercenary? Mercenary)
{
    /// <summary>Their quests and waypoints in <paramref name="difficulty"/>.</summary>
    /// <param name="difficulty">The difficulty, played now or not.</param>
    public SavedProgress In(Difficulty difficulty) => Progress[(int)difficulty];
}

/// <summary>How far a character is in one difficulty.</summary>
/// <param name="Quests">Every quest's status.</param>
/// <param name="Waypoints">The levels whose waypoint is theirs, the towns' among them.</param>
/// <param name="Reset">Akara's reset of their skills and stats.</param>
public sealed record SavedProgress(IReadOnlyDictionary<QuestId, QuestStatus> Quests, IReadOnlyList<AreaId> Waypoints, StatReset Reset);

/// <summary>Akara's reset of the skill and stat points, one in each difficulty for the Den of Evil.</summary>
public enum StatReset
{
    /// <summary>Not earned yet.</summary>
    None,

    /// <summary>Theirs to take.</summary>
    Offered,

    /// <summary>Taken.</summary>
    Used,
}

/// <summary>A character's mercenary as the game saves them. What they are is <see cref="Data.Hirelings.Of"/>'s.</summary>
/// <param name="Type">What they were hired as: the <c>Id</c> of the game's <c>hireling.txt</c>.</param>
/// <param name="Experience">Their experience.</param>
/// <param name="IsDead">True for one who waits to be brought back.</param>
public sealed record SavedMercenary(int Type, uint Experience, bool IsDead);
