using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Learned;

/// <summary>
/// What the quest log of the difficulty played does not say: whether Akara's reset was used, in any difficulty, and whether the Cairn Stones
/// were opened. The first is read from what the game holds ready for the character's save (<see cref="GameReader.ReadSave"/>); what the bot
/// did itself since it started is known at once.
/// </summary>
/// <param name="reader">The game's memory.</param>
public sealed class QuestProgress(GameReader reader)
{
    private readonly Lock _gate = new();
    private readonly HashSet<(string Character, Difficulty Difficulty)> _respecs = [];
    private readonly HashSet<(string Character, Difficulty Difficulty)> _stones = [];

    /// <summary>True once <paramref name="character"/> used Akara's reset of <paramref name="difficulty"/>.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="difficulty">The difficulty, played now or not.</param>
    public bool RespecUsed(string character, Difficulty difficulty)
    {
        lock (_gate)
        {
            if (_respecs.Contains((character, difficulty)))
                return true;
        }

        return reader.ReadSaveOf(character)?.In(difficulty).Reset == StatReset.Used;
    }

    /// <summary><paramref name="character"/> asked for Akara's reset of <paramref name="difficulty"/>: not again.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="difficulty">The difficulty.</param>
    public void MarkRespecUsed(string character, Difficulty difficulty)
    {
        lock (_gate)
            _respecs.Add((character, difficulty));
    }

    /// <summary>True once <paramref name="character"/> opened the Cairn Stones on <paramref name="difficulty"/> while the bot ran.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="difficulty">The difficulty.</param>
    public bool CairnStonesOpened(string character, Difficulty difficulty)
    {
        lock (_gate)
            return _stones.Contains((character, difficulty));
    }

    /// <summary><paramref name="character"/> opened the Cairn Stones on <paramref name="difficulty"/>.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="difficulty">The difficulty.</param>
    public void MarkCairnStonesOpened(string character, Difficulty difficulty)
    {
        lock (_gate)
            _stones.Add((character, difficulty));
    }
}
