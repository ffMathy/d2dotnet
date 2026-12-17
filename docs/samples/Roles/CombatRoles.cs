using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class CombatRoles
{
    #region IBossFight
    // The fight only: she is in the boss's level already. False when the boss still stands.
    public static Task<bool> KillTheCountessAsync(IBossFight bosses, CancellationToken cancellationToken) =>
        bosses.FightAsync(m => m.IsEnemy && m.Type == MonsterType.SuperUnique, "the Countess", cancellationToken);
    #endregion

    #region IBossFightSteps
    // The Countess and her drop as one routine: the tactic's walks and rounds show under "fighting the Countess".
    public static Routine KillTheCountessThenLoot(IBossFight bosses, INearbyLoot loot, StrongBox<bool> killed) =>
        BossFights.Of(bosses, m => m.IsEnemy && m.Type == MonsterType.SuperUnique, "the Countess", killed)
            .Then(Routines.Do("picking up her runes", cancellationToken => loot.PickUpNearbyAsync(cancellationToken)));
    #endregion

    #region IMonsterFight
    public static Task FightForAMinuteAsync(IMonsterFight fight, Monster target, CancellationToken cancellationToken) =>
        fight.FightAsync(target.Id, seconds: 60, cancellationToken);
    #endregion

    #region IMonsterFightSteps
    // The same minute as a routine: "fighting the Flayer" with a mark a round, then the pick-up, both under one task.
    public static Routine FightThenLoot(IMonsterFight fight, INearbyLoot loot, Monster target) =>
        Routines.Under("the Flayer by the waypoint", Fights.With(fight, target.Id, seconds: 60)
            .Then(Routines.Do("picking up what it dropped", loot.PickUpNearbyAsync)));
    #endregion

    #region INearbyFight
    // What is within 25 subtiles, the elites only.
    public static Task ElitesAsync(INearbyFight fight, CancellationToken cancellationToken) =>
        fight.FightNearbyAsync(25, worth: m => m.IsElite, cancellationToken);
    #endregion

    #region IFightTacticSteps
    // A tactic of two steps: away from a monster that is too close, then a breath for her mana. Each step is a mark, so the
    // panel says what she does and the fight can be ended between the two.
    public sealed class StepBackThenBreathe(IMovement movement, IGameClock clock) : IFightTacticSteps
    {
        public int Order => 1700;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
            TacticTries.RunAsync(this, context, new RoutineRunner(), cancellationToken);

        public Routine Try(FightContext context, System.Runtime.CompilerServices.StrongBox<TacticResult> result) => cancellationToken => Steps(context, result, cancellationToken);

        private async IAsyncEnumerable<RoutineMark> Steps(FightContext context, System.Runtime.CompilerServices.StrongBox<TacticResult> result,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var (player, target) = (context.Player, context.Target);
            if (player.Position.DistanceTo(target.Position) > 5)
                yield break;
            yield return new RoutineMark($"stepping back from the {context.Session.Name}");
            var away = new Point(player.Position.X * 2 - target.Position.X, player.Position.Y * 2 - target.Position.Y);
            await movement.MoveToAsync(away, cancellationToken: cancellationToken);
            yield return new RoutineMark("a breath for her mana");
            await clock.DelayAsync(TimeSpan.FromMilliseconds(200), "breath", cancellationToken);
            result.Value = TacticResult.Handled;
        }
    }
    #endregion

    #region INearbyFightSteps
    // The same as a routine: each elite's fight a task of the tree, the whole ended between two of them when asked.
    public static Routine Elites(INearbyFight fight) => NearbyFights.Within(fight, 25, worth: m => m.IsElite);
    #endregion

    #region ICharacterProfileProvider
    public static string BuildOf(ICharacterProfileProvider profiles, IGameState state) => profiles.For(state.Player).Build;
    #endregion
}

#region IAttackStrategy
// Saves the Meteors: a Fire Bolt for what is nearly dead, the library's attack for the rest.
public sealed class FinishWithFireBolt(SkillTableAttack table, SkillMana mana, SkillCast casts) : IAttackStrategy
{
    public IReadOnlyList<SkillId> RequiredSkills => [.. table.RequiredSkills, SkillId.FireBolt];
    public SkillId? Selected => table.Selected;

    public SkillId? Choose(MainPlayer player, Monster? target = null) =>
        Finishes(player, target) ? SkillId.FireBolt : table.Choose(player, target);

    public Task AttackAsync(MainPlayer player, Monster target, CancellationToken cancellationToken = default) =>
        Finishes(player, target)
            ? casts.AtUnitAsync(player, target, SkillId.FireBolt, "a Fire Bolt to finish it", cancellationToken)
            : table.AttackAsync(player, target, cancellationToken);

    public bool StopsAtFirstHit(MainPlayer player) => table.StopsAtFirstHit(player);
    public StatId? ResistanceAgainst(MainPlayer player) => table.ResistanceAgainst(player);
    public bool CanHurt(MainPlayer player, Monster target) => table.CanHurt(player, target);
    public bool Melees(MainPlayer player, Monster target) => table.Melees(player, target);

    private bool Finishes(MainPlayer player, Monster? target) =>
        target is { LifePercent: < 10 } && !target.IsImmune(Element.Fire)
        && mana.CanCast(player, SkillId.FireBolt) && casts.CanSelect(player, SkillId.FireBolt);
}
#endregion

#region IPackOpener
// No opening on a pack: she lands, then fights.
public sealed class LandFirst : IPackOpener
{
    public Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public static void Register(IServiceCollection services) => services.AddSingleton<IPackOpener, LandFirst>();
}
#endregion

#region IAttackTactics
// Holds Meteor back at a single weak monster.
public sealed class NoMeteorForOne : IAttackTactics
{
    public bool Allows(SkillId skill, Monster? target) => skill != SkillId.Meteor || target is null or { IsElite: true };

    public Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.FromResult(false);
}
#endregion

#region IAttackPreference
// A Blizzard at every champion and unique, when it can be cast.
public sealed class BlizzardForTheElite : IAttackPreference
{
    public SkillId? Prefers(MainPlayer player, Monster target) => target.IsElite ? SkillId.Blizzard : null;
}
#endregion

#region IAttackByTarget
// A spell that falls from above on the elite, a bolt at the rest: only the bolt is stopped by who stands between.
public sealed class FromAboveOnTheElite : IAttackByTarget
{
    public bool StopsAtFirstHit(MainPlayer player, Monster target) => !target.IsElite;
}
#endregion

#region IBossTactic
// Andariel: antidotes drunk before the first cast would go here; then the plain fight.
public sealed class AndarielTactic(IMonsterFight fight, IGameState state) : IBossTactic
{
    public int Priority => 20;

    public bool CanUse(BossContext context) => context.Player.Area == AreaId.CatacombsLevel4;

    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        while (state.Monsters.FirstOrDefault(m => m.IsEnemy && context.IsBoss(m)) is { } boss)
            await fight.FightAsync(boss.Id, seconds: 60, cancellationToken);
        return true;
    }
}
#endregion

#region IBossTacticSteps
// Andariel's tactic as a routine: a mark a round, so the panel shows each and she may be broken off between them.
public sealed class AndarielSteps(IMonsterFight fight, IGameState state) : IBossTacticSteps
{
    public int Priority => 20;

    public bool CanUse(BossContext context) => context.Player.Area == AreaId.CatacombsLevel4;

    public Routine Fight(BossContext context, StrongBox<bool> killed) => cancellationToken => Rounds(context, killed, cancellationToken);

    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        var killed = new StrongBox<bool>();
        await new RoutineRunner().RunAsync(Fight(context, killed), cancellationToken: cancellationToken);
        return killed.Value;
    }

    private async IAsyncEnumerable<RoutineMark> Rounds(BossContext context, StrongBox<bool> killed,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (state.Monsters.FirstOrDefault(m => m.IsEnemy && context.IsBoss(m)) is { } boss)
        {
            await foreach (var mark in Fights.With(fight, boss.Id, seconds: 60)(cancellationToken).WithCancellation(cancellationToken))
                yield return mark;
        }

        killed.Value = true;
    }
}
#endregion

#region IBuffStrategy
// Buffs only before a boss.
public sealed class BossBuffsOnly(ProfileBuffs buffs) : IBuffStrategy
{
    public bool Wants(MainPlayer player) => false;

    public Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default) =>
        moment == BuffMoment.BeforeBoss ? buffs.KeepUpAsync(moment, cancellationToken) : Task.CompletedTask;
}
#endregion

#region IFightTactic
// Leaves a fight against an untouched pack when her life is low (one of the FightEngine's list).
public sealed class LeaveWhenWeak : IFightTactic
{
    public int Order => 50;

    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        new(context.Player.LifePercent < 30 && context.Target.LifePercent == 100
            ? TacticResult.End("too weak to begin this one")
            : TacticResult.Pass);
}
#endregion

#region IImmunityPolicy
// Immune monsters left to the mercenary, whatever the profile's fallback.
public sealed class LeaveThemToHim : IImmunityPolicy
{
    public ImmunityPlan Plan(FightContext context, Monster target) => ImmunityPlan.Mercenary;

    public static void Register(IServiceCollection services) => services.AddSingleton<IImmunityPolicy, LeaveThemToHim>();
}
#endregion

#region IPositioning
// Keeps at least 8 subtiles off, with a clear line.
public sealed class KeepOff : IPositioning
{
    public bool HasShot(MainPlayer player, Monster target, MapGrid grid) => Fits(player.Position, target, grid);

    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid) =>
        Fits(player.Position, target, grid) ? player.Position
        : grid.FindPathTo(player.Position, p => Fits(p, target, grid), maxLength: 30) is { Count: > 0 } way ? way[^1]
        : null;

    private static bool Fits(Point from, Monster target, MapGrid grid) =>
        from.DistanceTo(target.Position) is >= 8 and <= 20 && grid.IsLineClear(from, target.Position);
}
#endregion

#region ISummonStrategy
// Summons nothing (a Necromancer played by his bones alone).
public sealed class NoSummons : ISummonStrategy
{
    public bool Wants(MainPlayer player, BuffMoment moment) => false;
    public Task MaintainAsync(BuffMoment moment, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public bool IsOwn(Monster monster) => monster.IsPet;

    public static void Register(IServiceCollection services) => services.AddSingleton<ISummonStrategy, NoSummons>();
}
#endregion

#region ITargetSelector
// The nearest one first, summoners or not.
public sealed class NearestFirst : ITargetSelector
{
    public Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates) =>
        candidates.MinBy(m => m.Position.DistanceTo(player.Position));

    public static void Register(IServiceCollection services) => services.AddSingleton<ITargetSelector, NearestFirst>();
}
#endregion
