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

/// <summary>An <see cref="IMonsterFight"/> whose fight is a routine: a mark before each round (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IMonsterFight"/> shipped, so the routine is this interface's (the <see cref="FightEngine"/> is one). What
/// fights as part of something bigger nests it through <see cref="Fights.With"/>, so "fighting the Flayer" shows under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IMonsterFightSteps"/></example>
public interface IMonsterFightSteps : IMonsterFight
{
    /// <summary>The fight with <paramref name="id"/> as a routine, the task "fighting …" with a mark before each round.</summary>
    /// <param name="id">The monster.</param>
    /// <param name="seconds">The longest the fight lasts.</param>
    Routine Fight(UnitId id, int seconds = 12);
}

/// <summary>Fights as routines, of any <see cref="IMonsterFight"/>.</summary>
public static class Fights
{
    /// <summary>
    /// The fight of <paramref name="fight"/> with <paramref name="id"/> as a routine: its own when it is an
    /// <see cref="IMonsterFightSteps"/>, else one step that runs <see cref="IMonsterFight.FightAsync"/> to its end.
    /// </summary>
    /// <param name="fight">Who fights.</param>
    /// <param name="id">The monster.</param>
    /// <param name="seconds">The longest the fight lasts.</param>
    public static Routine With(IMonsterFight fight, UnitId id, int seconds = 12)
    {
        ArgumentNullException.ThrowIfNull(fight);
        return fight is IMonsterFightSteps steps
            ? steps.Fight(id, seconds)
            : Routines.Do("", cancellationToken => fight.FightAsync(id, seconds, cancellationToken));
    }
}
