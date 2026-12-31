using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// For one who blows up the dead, with none about to blow up: a monster the next shot kills, with others within a blast of it, is shot before the fire is stepped out of, a wall or a golem is cast,
/// or a step back is taken. <see cref="CorpsesFirst"/> has its blast then.
/// </summary>
// (An Infidel at 16 % life at arm's length for four seconds, one Bone Spear from dead, among ten more: armour, a ring of bones, the golem, armour and another ring cast instead, not one blast, 58 % life
// to 21 %, and out of the game; run4604 17:07:33-17:07:38, 31 December 2026. In 110 runs the 25 fights left with nobody killed had 2.4 rings cast in ten seconds, those won 0.7.)
public sealed class FirstCorpse : IFightTactic
{
    // Below this much life the character first gets out of what burns (CorpsesFirst).
    private const int Low = 40;

    // So many such shots in one fight at the most: one that lives through them is out of their reach for a reason not seen here.
    private const int Shots = 4;

    private readonly CorpseExplosionFollowUp _spell;
    private readonly IAttackStrategy _attack;
    private readonly Func<MainPlayer, Monster, bool> _kills;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;

    /// <summary>Shoots through <paramref name="attack"/>.</summary>
    /// <param name="spell">Whether the character blows up the dead, and what a blast takes.</param>
    /// <param name="attack">Their attack.</param>
    /// <param name="kills">Whether the next shot kills a monster that none on its way does already.</param>
    /// <param name="clock">The time of the first cast.</param>
    /// <param name="steps">The step told.</param>
    public FirstCorpse(CorpseExplosionFollowUp spell, IAttackStrategy attack, Func<MainPlayer, Monster, bool> kills, IGameClock clock, StepScope steps)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(kills);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_spell, _attack, _kills, _time, _steps) = (spell, attack, kills, clock.Time, steps);
    }

    /// <inheritdoc/>
    // (Right after the blast itself, 160: with a corpse to blow up there is no need of another.)
    public int Order => 165;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, session) = (context.Player, context.Session);
        if (player.LifePercent < Low || session.ShotsForACorpse >= Shots
            || _spell.NextCorpse(player, m => m.Position.DistanceTo(player.Position) <= context.Reach && context.Grid.IsLineClear(player.Position, m.Position) && _kills(player, m)) is not { } next)
            return TacticResult.Pass;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        await _steps.MarkAsync($"finishing off the {next.Class}, for its corpse to blow up", cancellationToken).ConfigureAwait(false);
        await _attack.AttackAsync(player, next, cancellationToken: cancellationToken).ConfigureAwait(false);
        session.ShotsForACorpse++;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }
}
