using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

/// <summary>How far Baal's waves have come in this game, so that a trip to town in between is gone on from. Forgotten with the game.</summary>
public sealed class BaalWavesProgress
{
    /// <summary>When a wave was last seen to come out, or its leader alive (null: none in this game).</summary>
    public DateTimeOffset? BegunAt { get; internal set; }

    // The waves' leaders seen, and how many of them when the character last looked whether they are ready for the next (none yet: -1).
    internal HashSet<UnitId> Leaders { get; } = [];
    internal int ReadyAfter { get; set; } = -1;

    // How often a wave that none of their skills hurts was led out of the throne room.
    internal int LedAway { get; set; }

    /// <summary>A new game: the waves are to come again.</summary>
    public void ForgetGame()
    {
        BegunAt = null;
        Leaders.Clear();
        ReadyAfter = -1;
        LedAway = 0;
    }
}
