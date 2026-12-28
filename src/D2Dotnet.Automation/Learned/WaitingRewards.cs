using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Learned;

/// <summary>
/// The quest rewards that wait for the character in each difficulty, the ones they do not play too: read from what the game holds ready for
/// their save (<see cref="GameReader.ReadSave"/>).
/// </summary>
/// <param name="reader">The game's memory.</param>
public sealed class WaitingRewards(GameReader reader)
{
    // Taken, or found gone, since the save was written.
    private readonly HashSet<(string Character, Difficulty Difficulty, QuestId Quest)> _gone = [];
    private readonly Lock _gate = new();

    /// <summary>The easiest difficulty below <paramref name="played"/> in which the reward of <paramref name="quest"/> waits; null for none.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="played">The difficulty played.</param>
    public Difficulty? Below(QuestId quest, Difficulty played)
    {
        if (played == Difficulty.Normal || Save() is not { } save)
            return null;
        foreach (var difficulty in Enum.GetValues<Difficulty>().Where(d => d < played).Order())
        {
            if (Waits(save, difficulty, quest))
                return difficulty;
        }

        return null;
    }

    /// <summary>The quests whose reward waits in <paramref name="difficulty"/>, in quest order.</summary>
    /// <param name="difficulty">The difficulty.</param>
    public IReadOnlyList<QuestId> In(Difficulty difficulty) =>
        Save() is { } save ? [.. TownNpcs.RewardGivers.Keys.Where(q => Waits(save, difficulty, q))] : [];

    private CharacterSave? Save() => reader.ReadSaveOf(reader.ReadMainPlayer()?.Name);

    /// <summary>The reward of <paramref name="quest"/> waits in <paramref name="difficulty"/> no more, whatever the save still says.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="difficulty">The difficulty.</param>
    // (The quest log said so a moment after the anvil yet, and the character went to Normal for sockets already in a Kite Shield: 23 s for nothing;
    // run4147 05:17:10 and run4148 05:33:12, 26 December 2026.)
    public void Gone(QuestId quest, Difficulty difficulty)
    {
        lock (_gate)
            _gone.Add((reader.ReadMainPlayer()?.Name ?? "", difficulty, quest));
    }

    private bool Waits(CharacterSave save, Difficulty difficulty, QuestId quest)
    {
        lock (_gate)
        {
            if (_gone.Contains((save.Name, difficulty, quest)))
                return false;
        }

        return (save.In(difficulty).Quests.GetValueOrDefault(quest) & QuestStatus.RewardPending) != 0;
    }
}
