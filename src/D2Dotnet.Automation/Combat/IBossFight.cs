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

/// <summary>An <see cref="IBossFight"/> whose fight is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IBossFight"/> shipped, so the routine is this interface's (the <see cref="BossFighter"/> is one). What fights a
/// boss as part of something larger (a quest, a boss run) nests it through <see cref="BossFights.Of"/>, so the tactic's
/// walks and rounds show under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IBossFightSteps"/></example>
public interface IBossFightSteps : IBossFight
{
    /// <summary><see cref="IBossFight.FightAsync"/> as a routine: whether he died put in <paramref name="killed"/>.</summary>
    /// <param name="isBoss">Which monster is the boss.</param>
    /// <param name="name">His name, as a player says it.</param>
    /// <param name="killed">Set true once he is dead.</param>
    Routine Fight(Func<Monster, bool> isBoss, string name, StrongBox<bool> killed);
}

/// <summary>Boss fights as routines, of any <see cref="IBossFight"/>.</summary>
public static class BossFights
{
    /// <summary>The fight with the boss: <paramref name="fight"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="fight">Who fights.</param>
    /// <param name="isBoss">Which monster is the boss.</param>
    /// <param name="name">His name, as a player says it.</param>
    /// <param name="killed">Set true once he is dead.</param>
    public static Routine Of(IBossFight fight, Func<Monster, bool> isBoss, string name, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(killed);
        return fight is IBossFightSteps steps
            ? steps.Fight(isBoss, name, killed)
            : Routines.Do($"fighting {name}", async cancellationToken => killed.Value = await fight.FightAsync(isBoss, name, cancellationToken).ConfigureAwait(false));
    }
}

/// <summary>An <see cref="IBossTactic"/> whose fight is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IBossTactic"/> shipped, so the routine is this interface's (the acts' encounters are). The
/// <see cref="BossFighter"/> nests it through <see cref="BossTactics.Fight"/>: the way to the boss, the waits and the
/// rounds show on the panel under the boss's fight.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IBossTacticSteps"/></example>
public interface IBossTacticSteps : IBossTactic
{
    /// <summary><see cref="IBossTactic.FightAsync"/> as a routine: whether he died put in <paramref name="killed"/>.</summary>
    /// <param name="context">The boss and her.</param>
    /// <param name="killed">Set true once he is dead.</param>
    Routine Fight(BossContext context, StrongBox<bool> killed);
}

/// <summary>Boss tactics as routines, of any <see cref="IBossTactic"/>.</summary>
public static class BossTactics
{
    /// <summary>The tactic's fight: its routine, or one step that awaits its task.</summary>
    /// <param name="tactic">The tactic.</param>
    /// <param name="context">The boss and her.</param>
    /// <param name="killed">Set true once he is dead.</param>
    public static Routine Fight(IBossTactic tactic, BossContext context, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(tactic);
        ArgumentNullException.ThrowIfNull(killed);
        return tactic is IBossTacticSteps steps
            ? steps.Fight(context, killed)
            : Routines.Do("", async cancellationToken => killed.Value = await tactic.FightAsync(context, cancellationToken).ConfigureAwait(false));
    }
}
