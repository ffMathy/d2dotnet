using D2Dotnet;
using D2Dotnet.Automation.Persistence;

/// <summary>
/// The stores of what the bot learns (D2Dotnet.Automation.Persistence), over <see cref="BotFiles.Folder"/>: each reads
/// and writes the file the bot kept before stage 13 of docs/architecture.md, at the same path and in the same format.
/// One instance each for the process; the composition root (stage 14) registers them as singletons instead.
/// </summary>
internal static class BotStores
{
    // (Folder first: static members start in the order they are written, and every store takes it.)

    /// <summary>The bot's folder.</summary>
    public static DataFolder Folder { get; } = new(BotFiles.Folder);

    /// <summary>The waypoints each character was seen to have, per difficulty (Bot.Waypoints).</summary>
    public static IWaypointStore Waypoints { get; } = new WaypointFileStore(Folder);

    /// <summary>
    /// The click points of each kind of unit (ClickTargets) and the Trade heights of each NPC's menu (Shop), with
    /// Akara's measured 166 before any is learned (Cancel or Akara below 130, Talk at 142 to 154).
    /// </summary>
    public static ILearnedClickStore Clicks { get; } =
        new LearnedClickFileStore(Folder, new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 });

    /// <summary>The socket counts read off items, by fingerprint (Runewords).</summary>
    public static ISocketCountStore Sockets { get; } = new SocketCountFileStore(Folder);

    /// <summary>The corpse to pick up and the gear she wore (CorpseRecovery).</summary>
    public static ICorpseStore Corpse { get; } = new CorpseFileStore(Folder);

    /// <summary>The difficulty last chosen at the character selection (GameEntry).</summary>
    public static IChosenDifficultyStore ChosenDifficulty { get; } = new ChosenDifficultyFileStore(Folder);

    /// <summary>The interface's calibration per window size (GameUi).</summary>
    public static IUiCalibrationStore UiCalibration { get; } = new UiCalibrationFileStore(Folder);

    /// <summary>The Cairn Stones opened and Akara's respec used (the quests).</summary>
    public static IQuestProgressStore QuestProgress { get; } = new QuestProgressFileStore(Folder);

    /// <summary>The areas too hard to level in, with her level then (QuestRunner).</summary>
    public static IAreaDifficultyStore TooHardToLevel { get; } = new AreaDifficultyFileStore(Folder);

    /// <summary>The offsets of each game build (was OffsetCache).</summary>
    public static D2Dotnet.Memory.IGameOffsetsStore Offsets { get; } = new GameOffsetsFileStore(Folder);
}
