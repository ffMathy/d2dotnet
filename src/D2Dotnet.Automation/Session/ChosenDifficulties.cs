using System.Collections.Concurrent;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

/// <summary>
/// The difficulty each character plays: the one last chosen with them while the bot runs, else the highest open to them, as the game wrote it
/// in their save.
/// </summary>
/// <param name="characters">The folder of the saved characters (<see cref="SavedCharacters.Folder"/> when null).</param>
public sealed class ChosenDifficulties(string? characters = null)
{
    private readonly ConcurrentDictionary<string, Difficulty> _chosen = new(StringComparer.Ordinal);
    private Difficulty _last = Difficulty.Normal;

    /// <summary>The difficulty <paramref name="character"/> plays.</summary>
    /// <param name="character">Their name; null while it cannot be told: the difficulty chosen last, with anyone.</param>
    public Difficulty Of(string? character) =>
        character is not { Length: > 0 } ? _last
            : _chosen.TryGetValue(character, out var chosen) ? chosen
            : SavedCharacters.HighestDifficulty(character, characters ?? SavedCharacters.Folder);

    /// <summary><paramref name="difficulty"/> was chosen with <paramref name="character"/>.</summary>
    /// <param name="character">Their name (null while it cannot be told).</param>
    /// <param name="difficulty">The difficulty.</param>
    public void Chose(string? character, Difficulty difficulty)
    {
        _last = difficulty;
        if (character is { Length: > 0 })
            _chosen[character] = difficulty;
    }
}
