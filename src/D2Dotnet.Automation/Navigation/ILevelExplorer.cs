using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of the architecture's migration: the LevelExplorer's explore, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The level the character is in explored room by room.</summary>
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
