namespace D2Dotnet.Automation.Persistence;

/// <summary>Whose a stored value is: the file name of a <see cref="StoreKey"/> says it.</summary>
public enum StoreScope
{
    /// <summary>One for the whole bot (the offsets of a build, the learned click points).</summary>
    Process,

    /// <summary>One per difficulty, whatever the character (Akara's respec, used once per difficulty).</summary>
    Difficulty,

    /// <summary>One per character.</summary>
    Character,

    /// <summary>One per character and difficulty (the waypoints, the Cairn Stones).</summary>
    CharacterDifficulty,
}
