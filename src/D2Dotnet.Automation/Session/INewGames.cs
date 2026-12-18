using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>A new game started: from the game she is in, or from the character selection.</summary>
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

/// <summary>An <see cref="INewGames"/> whose new game is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="INewGames"/> shipped, so the routine is this interface's (the <see cref="GameSessionManager"/> is one). What
/// starts a new game as part of something larger (the recovery after a death) nests it through <see cref="NewGames.Of"/>,
/// so "a new game" and its phases show under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="INewGamesSteps"/></example>
public interface INewGamesSteps : INewGames
{
    /// <summary><see cref="INewGames.NewGameAsync"/> as a routine.</summary>
    /// <param name="difficulty">The difficulty; null: that of the game left.</param>
    Routine NewGame(Difficulty? difficulty = null);
}

/// <summary>New games as routines, of any <see cref="INewGames"/>.</summary>
public static class NewGames
{
    /// <summary>A new game: <paramref name="games"/>' routine, or one step that awaits its task.</summary>
    /// <param name="games">Who starts it.</param>
    /// <param name="difficulty">The difficulty; null: that of the game left.</param>
    public static Routine Of(INewGames games, Difficulty? difficulty = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        return games is INewGamesSteps steps
            ? steps.NewGame(difficulty)
            : Routines.Do("a new game", cancellationToken => games.NewGameAsync(difficulty, cancellationToken));
    }
}
