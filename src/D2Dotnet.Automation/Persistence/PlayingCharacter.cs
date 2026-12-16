using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// Who plays, and on which difficulty, for the stores kept per character: her name read from the game once (it does not change
/// while the bot runs), the difficulty from the map each time.
/// </summary>
/// <param name="reader">The game's memory.</param>
/// <param name="state">The reads of this moment, shared with the heartbeat: her name taken from the read already made.</param>
// (Read anew at each question it was her whole record from memory for every foe of every threat judged: 13 reads of her for one
// heartbeat, PlayerHeartbeatGoldenTests, 16 December 2026.)
public sealed class PlayingCharacter(GameReader reader, World.CachedGameState state)
{
    private string? _name;

    /// <summary>Her name and the difficulty played; null while no game runs.</summary>
    public (string Character, Difficulty Difficulty)? Now()
    {
        if (reader.ReadMapContext() is not { } map)
            return null;
        _name ??= state.PlayerOrNull is { Name.Length: > 0 } her ? her.Name : null;
        return _name is { } name ? (name, map.Difficulty) : null;
    }
}
