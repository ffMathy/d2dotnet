using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A boss alone that little but a falling blast (a Meteor) hurts: a hop so far off that it needs about the blast's whole fall to run up, the blast cast
/// at once on where it will be, and the character stays until it has come down; then the same again. Nothing weaker is cast in between. While it fights another
/// (the mercenary), one after the other falls where it stands.
/// </summary>
// (Korlic, immune to cold, at 46 %: 37 hops, 23 Fire Balls of 30 points each and 6 Meteors of 300 in 66 s took 4 %, and the mana was gone. A Meteor falls for 2.4 s
// and most hops landed 17 off, which it runs in 1.1; five more led back to it, as it was "out of range"; run4267 17:39:35-17:40:42, 27 December 2026.)
public sealed class LureUnderTheBlast : IFightTactic
{
    // Another boss or monster so near takes its part in the fight: the other tactics are for that.
    private const int Alone = 30;

    // How much more the blast has to do each second than any other skill of theirs.
    private const double Outdoes = 2;

    // How near one runs up to strike.
    private const int ArmsLength = 3;

    // The farthest one hop goes.
    private const int Hop = 24;

    // How long the character stands beside the boss for a blast to land: healthy and steady, or not (a frame or two of a forecast's error).
    private static readonly TimeSpan StandsSteady = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StandsHurt = TimeSpan.FromSeconds(0.3);

    // The least a hop has to put between them, as a share of the way it runs while the blast falls.
    private static readonly IReadOnlyList<double> Shares = [1, 0.85, 0.7, 0.55];

    private readonly MonsterQueries _monsters;
    private readonly SkillOnTarget _damage;
    private readonly SkillCooldowns _casts;
    private readonly SkillMana _mana;
    private readonly CrowdBlast _blast;
    private readonly IMovement _movement;
    private readonly VitalsHistory _vitals;
    private readonly IGameClock _clock;
    private readonly StepScope _steps;

    /// <summary>Casts by <paramref name="blast"/> and hops by <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about, their pace and resistances.</param>
    /// <param name="damage">What each skill does to the boss.</param>
    /// <param name="casts">What falls where, and what the game would cast now.</param>
    /// <param name="mana">Whether the character has a blast's mana.</param>
    /// <param name="blast">The cast at a spot.</param>
    /// <param name="movement">The hop.</param>
    /// <param name="vitals">Their life of late.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="steps">The step on the panel.</param>
    public LureUnderTheBlast(MonsterQueries monsters, SkillOnTarget damage, SkillCooldowns casts, SkillMana mana, CrowdBlast blast, IMovement movement,
        VitalsHistory vitals, IGameClock clock, StepScope steps)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(casts);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(blast);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(vitals);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_monsters, _damage, _casts, _mana, _blast, _movement, _vitals, _clock, _steps) = (monsters, damage, casts, mana, blast, movement, vitals, clock, steps);
    }

    /// <summary>Where the game casts a blast at all (null: anywhere).</summary>
    public SpotLine? Line { get; init; }

    /// <summary>Where a hop lands (null: anywhere open).</summary>
    public TeleportPlanner? Hops { get; init; }

    /// <summary>Where the character has been: a landing back there before one on new ground (null: not known).</summary>
    public WalkedGround? Walked { get; init; }

    /// <summary>How each monster moves: one that stands and fights another gets the blast where it stands (null: every one is on its way to the character).</summary>
    // (Korlic 14 off on one spot for 43 s, striking the mercenary, and thirty Meteors on its way to the character, where it was not going; it was left at 17 %, some
    // twenty-four of them; run4274 19:57:01-19:57:45, 27 December 2026.)
    public MonsterMotionTracker? Motion { get; init; }

    // Where the character is and since when: a boss turns after them a moment after each hop, and stands until it does.
    private (Point At, DateTimeOffset Since) _here;
    private static readonly TimeSpan TurnsWithin = TimeSpan.FromSeconds(1);

    // Whether it fights another where it stands: hardly moved for half a second, though the character has been on their spot for longer, out of its reach.
    private bool StaysThere(FightContext context, Monster boss, SkillId skill, double pace)
    {
        var (at, now) = (context.Player.Position, _clock.Time.GetUtcNow());
        if (_here.At != at)
            _here = (at, now);
        var off = boss.Position.DistanceTo(at);
        return now - _here.Since >= TurnsWithin && off > 2 * ArmsLength && off <= context.Reach
            && Motion?.VelocityOf(boss) is { } speed && Math.Sqrt((speed.X * speed.X) + (speed.Y * speed.Y)) < pace / 4
            && Line?.Open(skill, at, boss.Position) != false;
    }

    /// <inheritdoc/>
    public int Order => 590;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, boss, session) = (context.Player, context.Target, context.Session);
        if (boss.Type is not (MonsterType.Unique or MonsterType.SuperUnique) || DefaultSurvivalPolicy.ActBosses.Contains(boss.Class)
            || BlastFor(player, boss) is not { } skill
            || !_movement.Can(MobilityKind.Blink, new MoveContext(player))
            || _monsters.Enemies(player.Position, Alone).Any(m => m.Id != boss.Id) || _monsters.Comes(boss, 1) is not (> 0 and var pace))
            return TacticResult.Pass;

        var fall = SkillCooldowns.FallOf(skill) + TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        var stays = StaysThere(context, boss, skill, pace);
        if (stays)
            pace = 0;
        var arrives = stays ? fall : TimeSpan.FromSeconds(Math.Max(0, boss.Position.DistanceTo(player.Position) - ArmsLength) / pace);
        var stands = Stands(player, boss);
        var ready = !_casts.Cooling(skill) && _mana.CanCast(player, skill, false);
        // One of theirs is about to come down on it: the character stays, and casts the next meanwhile.
        var awaited = _casts.Landing(fall).Any(b => b.In - arrives <= stands
            && BlastAboutToLand.OnItsWay(boss.Position, player.Position, pace * b.In.TotalSeconds).DistanceTo(b.At) <= SkillCooldowns.Blast);
        var at = BlastAboutToLand.OnItsWay(boss.Position, player.Position, pace * fall.TotalSeconds);
        if (ready && fall - arrives <= stands && at.DistanceTo(player.Position) <= context.Reach && Line?.Open(skill, player.Position, at) != false)
        {
            await _steps.MarkAsync($"a {skill} on {session.Said}'s way to the character", cancellationToken).ConfigureAwait(false);
            if (await _blast.CastAsync(player, skill, at, stays ? $"on {boss.Class}, {boss.Position.DistanceTo(player.Position):F0} off and busy with another"
                : $"on the way of {boss.Class}, {boss.Position.DistanceTo(player.Position):F0} off and beside them in {arrives.TotalSeconds:F1} s", cancellationToken).ConfigureAwait(false))
            {
                session.FirstCast ??= (_clock.Time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
                session.Attacks++;
                session.MovesWithoutAttack = 0;
                return TacticResult.Handled;
            }
        }

        // (One that stays where it is gets the next as soon as it can be cast: no hop, which would draw it off.)
        if (awaited || (stays && _mana.CanCast(player, skill, false)))
        {
            await _steps.MarkAsync($"staying until the {skill} comes down on {session.Said}", cancellationToken).ConfigureAwait(false);
            await _clock.DelayAsync(GameFrames.One, "LureUnderTheBlast", cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        // (Without the mana for a blast there is nothing to lure it under.)
        if (!_mana.CanCast(player, skill, false) || Landing(context, boss, pace * fall.TotalSeconds) is not { } to)
            return TacticResult.Pass;
        await _steps.MarkAsync($"far from {session.Said}, for a {skill} on its way", cancellationToken).ConfigureAwait(false);
        var moved = await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = false }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return moved == MobilityKind.Blink ? TacticResult.Handled : TacticResult.Pass;
    }

    // The falling blast that does far more to it than anything else of theirs, or none.
    private SkillId? BlastFor(MainPlayer player, Monster boss)
    {
        var worth = player.Skills.Where(s => s.Value.Learned > 0).Select(s => (Skill: s.Key, Each: _damage.PerSecond(player, s.Key, boss, [boss]))).ToList();
        var blasts = worth.Where(w => SkillCooldowns.FallOf(w.Skill) > TimeSpan.Zero && w.Each > 0).ToList();
        if (blasts.Count == 0)
            return null;
        var best = blasts.MaxBy(w => w.Each);
        return worth.All(w => SkillCooldowns.FallOf(w.Skill) > TimeSpan.Zero || w.Each * Outdoes <= best.Each) ? best.Skill : null;
    }

    private TimeSpan Stands(MainPlayer player, Monster boss) =>
        !boss.Mods.Contains((int)MonsterMod.ExtraStrong) && !player.States.Any(DefaultSurvivalPolicy.DangerousCurses.Contains)
        && NearlyDead.Steady(player, _vitals, _clock.Time.GetUtcNow().UtcDateTime) ? StandsSteady : StandsHurt;

    // As far from it as it runs while the blast falls, or as near to that as one hop goes; farther than now in any case.
    private Point? Landing(FightContext context, Monster boss, double runs)
    {
        var (player, grid) = (context.Player, context.Grid);
        var now = player.Position.DistanceTo(boss.Position);
        var here = Walked?.Since(player.Area, player.Position) ?? int.MaxValue;
        foreach (var share in Shares)
        {
            var off = runs * share;
            if (off <= now + ArmsLength)
                break;
            bool Fits(Point p) => p.DistanceTo(boss.Position) >= off && p.DistanceTo(player.Position) <= Hop && (Hops?.Reaches(player.Position, p) ?? true)
                && grid.IsLineClear(p, boss.Position, RangedPositioning.MissileHalfWidth);
            var way = (Walked is null ? null : grid.FindPathTo(player.Position, p => Fits(p) && Walked.Since(player.Area, p) <= here, maxLength: 40))
                ?? grid.FindPathTo(player.Position, Fits, maxLength: 40);
            if (way is { Count: > 1 })
                return way[^1];
        }

        return null;
    }
}
