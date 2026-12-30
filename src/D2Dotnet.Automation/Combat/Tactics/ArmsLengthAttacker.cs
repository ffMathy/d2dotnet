using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the attack on one at arm's length, of what stage 35 left as the SampleBot's
// LegacyFightTail (Bot.Fight.cs), moved verbatim; the attack is the IAttackStrategy's, the time the clock's. Not one of
// the plan's named tactics: the old loop hit the one at arm's length there, after the step back (Kite: "step back out of
// reach first, then deal with it") and before the line, so it is one of the chain, in the same place.

/// <summary>A monster at arm's length (not the target), after no step back: it goes first.</summary>
public sealed class ArmsLengthAttacker : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly IAttackStrategy _attack;
    private readonly TimeProvider _time;

    /// <summary>Attacks the one at arm's length with <paramref name="attack"/>.</summary>
    /// <param name="monsters">The enemies at arm's length.</param>
    /// <param name="attack">The class's attack.</param>
    /// <param name="clock">The time of the first cast.</param>
    public ArmsLengthAttacker(MonsterQueries monsters, IAttackStrategy attack, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _attack, _time) = (monsters, attack, clock.Time);
    }

    /// <inheritdoc/>
    public int Order => 1350;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        // (Not one that none of their attacks hurts: a fire sorceress swung their staff at Nightmare's Doom Knights, 100 fire resistance.)
        // (Of several the one hurt most, as PressingAttacker has it, the target among them, and none that blows up as it dies: nine shots of twelve seconds at whichever of
        // four Soul Killers was read first, the target given up at 57 %, the next at 38 % and the next at 36 %; run4453 19:27:24-19:28:16, 29 December 2026.)
        if (_monsters.Enemies(player.Position, 3).Where(m => m.Id != monster.Id && !_monsters.IsImmune(player, m) && !_monsters.ExplodesOnDeath(m))
                .MinBy(m => m.LifePercent ?? 100) is { } close
            && !(player.Position.DistanceTo(monster.Position) <= 3 && !_monsters.IsImmune(player, monster) && (monster.LifePercent ?? 100) <= (close.LifePercent ?? 100))
            && !(!_monsters.IsImmune(player, monster) && AnotherTarget.FinishedFirst(player, monster, close, context.Grid, context.Reach)))
        {
            session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
            await _attack.AttackAsync(player, close, cancellationToken: cancellationToken).ConfigureAwait(false);
            session.Attacks++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
