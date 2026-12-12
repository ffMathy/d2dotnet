using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 (step 15) of docs/architecture.md: the BossFighter's fight with a boss, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>A boss fought until dead.</summary>
public interface IBossFight
{
    /// <summary>The monster <paramref name="isBoss"/> picks fought until it is dead; false when it is still alive or never seen.</summary>
    Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default);
}
