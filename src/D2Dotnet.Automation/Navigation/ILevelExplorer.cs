using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of the architecture's migration: the LevelExplorer's explore, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The level she is in explored room by room.</summary>
/// <remarks>
/// Default <see cref="LevelExplorer"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ILevelExplorer"/></example>
public interface ILevelExplorer
{
    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    Task ExploreAsync(Func<bool>? until = null, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="ILevelExplorer"/> whose exploring is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="ILevelExplorer"/> shipped, so the routine is this interface's (the <see cref="LevelExplorer"/> is one). A
/// quest nests it through <see cref="Explorations.Of"/>, so "exploring" and each room show under the quest's step.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ILevelExplorerSteps"/></example>
public interface ILevelExplorerSteps : ILevelExplorer
{
    /// <summary><see cref="ILevelExplorer.ExploreAsync"/> as a routine.</summary>
    /// <param name="until">Ends the exploring once it holds.</param>
    Routine Explore(Func<bool>? until = null);
}

/// <summary>Explorations as routines, of any <see cref="ILevelExplorer"/>.</summary>
public static class Explorations
{
    /// <summary>The level explored: <paramref name="explorer"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="explorer">Who explores.</param>
    /// <param name="until">Ends the exploring once it holds.</param>
    public static Routine Of(ILevelExplorer explorer, Func<bool>? until = null)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        return explorer is ILevelExplorerSteps steps
            ? steps.Explore(until)
            : Routines.Do("exploring the level", cancellationToken => explorer.ExploreAsync(until, cancellationToken));
    }
}
