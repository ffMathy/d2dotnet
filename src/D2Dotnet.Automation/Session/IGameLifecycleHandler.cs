using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

// Stage 26 of the architecture's migration: what the six direct exits did around a new game, each on its own (the corpse picked
// up before leaving and after entering, the skill keys bound again), is now a handler the one new-game path runs.

/// <summary>How the character came into the game a handler is told about.</summary>
public enum GameEntryKind
{
    /// <summary>Out of a game and into a new one (<see cref="GameSessionManager.NewGameAsync"/>).</summary>
    NewGame,

    /// <summary>Into a game from the character selection, no game left first (after the end cinematic).</summary>
    FromCharacterSelection,
}

/// <summary>A game left or entered: how, and on which difficulty.</summary>
/// <param name="Kind">How the character came (or is about to come) into the game.</param>
/// <param name="Difficulty">The difficulty played on.</param>
public sealed record GameLifecycleContext(GameEntryKind Kind, Difficulty Difficulty);

/// <summary>
/// Something done around a new game (.claude/rules/roles-and-registration.md): before leaving the old one and after entering the
/// new one, by <see cref="Order"/> (lower first). A <see cref="GameSessionManager.NewGameAsync"/> runs
/// <see cref="BeforeLeavingAsync"/> and <see cref="AfterEnteringAsync"/>; a start from the character selection only
/// <see cref="AfterEnteringAsync"/>.
/// </summary>
/// <remarks>
/// The defaults open the new game's scope, forget what held for the old game only (their portal, the mercenary's and
/// the runewords' notes), bind the skills to keys and pick up their corpse. They are registered as an
/// <c>IReadOnlyList&lt;IGameLifecycleHandler&gt;</c>: a list of your own, registered before <c>AddD2Automation</c>,
/// takes their place whole.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IGameLifecycleHandler"/></example>
public interface IGameLifecycleHandler
{
    /// <summary>When this handler runs among the others (lower first).</summary>
    int Order { get; }

    /// <summary>Before Save and Exit, still in the old game.</summary>
    /// <remarks>(Stage 63: asynchronous, awaited by the new-game path in the handlers' order.)</remarks>
    ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default);

    /// <summary>In the new game, loaded.</summary>
    /// <remarks>(Stage 63: asynchronous, awaited by the new-game path in the handlers' order.)</remarks>
    ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default);
}
