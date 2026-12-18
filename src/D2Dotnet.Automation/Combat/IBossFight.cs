using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 (step 15) of the architecture's migration: the BossFighter's fight with a boss, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>A boss fought until dead.</summary>
/// <remarks>
/// Default <see cref="BossFighter"/>, which asks its <see cref="IBossTactic"/>s. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IBossFight"/></example>
public interface IBossFight
{
    /// <summary>The monster <paramref name="isBoss"/> picks fought until it is dead; false when it is still alive or never seen.</summary>
    Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default);
}
