using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

// Stage 69 (step 16) of docs/architecture.md: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>A new game started: from the game she is in, or from the character selection.</summary>
public interface INewGames
{
    /// <summary>Leaves the game and starts a new one, on <paramref name="difficulty"/> when given, else on the same.</summary>
    Task NewGameAsync(Difficulty? difficulty = null, CancellationToken cancellationToken = default);

    /// <summary>Leaves the game and starts a new one on <paramref name="difficulty"/>; false when none was.</summary>
    Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default);

    /// <summary>From the character selection, a game on <paramref name="difficulty"/> started; false when none was.</summary>
    Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default);
}
