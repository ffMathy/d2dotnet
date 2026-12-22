using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>A new game started: from the game the character is in, or from the character selection.</summary>
/// <remarks>
/// Default <see cref="GameSessionManager"/>, which runs the <see cref="IGameLifecycleHandler"/>s round each new
/// game. One of your own, registered before <c>AddD2Automation</c>, reaches what asks for the interface; the
/// services that use more of the class keep the library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="INewGames"/></example>
public interface INewGames
{
    /// <summary>Leaves the game and starts a new one, on <paramref name="difficulty"/> when given, else on the same.</summary>
    Task NewGameAsync(Difficulty? difficulty = null, CancellationToken cancellationToken = default);

    /// <summary>Leaves the game and starts a new one on <paramref name="difficulty"/>; false when none was.</summary>
    Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default);

    /// <summary>From the character selection, a game on <paramref name="difficulty"/> started; false when none was.</summary>
    Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default);
}
