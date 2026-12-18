using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 of the architecture's migration (step 9): the ILegacyCombat seam's FightAsync, which the SampleBot's Bot forwarded to
// the FightEngine. The clear of an area (AreaClearer) and the boss fight (BossFighter) ask it through this role, which
// the FightEngine implements, so their tests fake the fight of one monster (noting it, or the monster gone) rather than
// run the engine and its tactics.

/// <summary>The fight of one monster.</summary>
/// <remarks>
/// Default <see cref="FightEngine"/>, whose loop asks its <see cref="IFightTactic"/>s and the
/// <see cref="IAttackStrategy"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer takes
/// it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IMonsterFight"/></example>
public interface IMonsterFight
{
    /// <summary>Attacks one monster until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    /// <param name="id">The monster.</param>
    /// <param name="seconds">How long at most.</param>
    /// <param name="cancellationToken">Stops the fight between its ticks.</param>
    Task FightAsync(UnitId id, int seconds, CancellationToken cancellationToken = default);
}
