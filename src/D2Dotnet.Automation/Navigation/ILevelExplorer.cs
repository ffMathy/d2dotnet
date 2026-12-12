namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of docs/architecture.md: the LevelExplorer's explore, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The level she is in explored room by room.</summary>
public interface ILevelExplorer
{
    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    Task ExploreAsync(Func<bool>? until = null, CancellationToken cancellationToken = default);
}
