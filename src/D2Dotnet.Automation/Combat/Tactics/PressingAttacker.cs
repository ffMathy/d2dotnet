using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the first rule of what stage 35 left as the SampleBot's LegacyFightTail (Bot.Fight.cs),
// moved verbatim with its comments; the attack is the IAttackStrategy's (ICombat.Attack), the time the clock's.

/// <summary>Hit at arm's length by another while the target is further: the one beside them first.</summary>
public sealed class PressingAttacker : IFightTactic
{
    private readonly HammerPositioning _hammers;

    // So many on the hammers' way from here are worth more than a step for a shot at one.
    private const int PackOnTheWay = 2;

    // So many as near as the hammers' first turn goes: one of them on the way is enough, as every step among them costs life and no hammer flies.
    // (Seven of the High Council round them, three hammers' casts in 6.8 s between steps toward Toorc Icefist into their hydras, 400 life a second
    // lost, driven out with none dead; run4132 01:37:43-49, 26 December 2026.)
    private const int CrowdAbout = HammerPositioning.CrowdAbout, CrowdWithin = HammerPositioning.CrowdWithin;

    // A pack is met with hammers from as far off as it walks while two are thrown; and so many are thrown with none of it on their first turn
    // before a step is taken for one.
    // (Four Maulers walked up to and walked round for 3 s, each blow of theirs a stun, and not a hammer thrown: 92 % to 38 %; run4138 02:35:01-04,
    // 26 December 2026. A hammer flies on for 4.8 s, each turn wider than the last, missiles.txt, and the Maulers walk into it.)
    private const int PackComesFrom = 14, ThrowsAhead = 3;

    private readonly MonsterQueries _monsters;
    private readonly IAttackStrategy _attack;
    private readonly TimeProvider _time;

    /// <summary>Attacks the one pressing them with <paramref name="attack"/>.</summary>
    /// <param name="monsters">The enemies near them, and which are immune.</param>
    /// <param name="attack">The class's attack.</param>
    /// <param name="clock">The time of the first cast.</param>
    public PressingAttacker(MonsterQueries monsters, IAttackStrategy attack, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _attack, _time) = (monsters, attack, clock.Time);
        _hammers = new HammerPositioning { Within = monsters.HitWithin };
    }

    /// <summary>Their style: hammers that would pass by the one beside them are not cast from there, the fight turns to it (null: always cast).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <summary>
    /// Whether the character's traps fight a monster on their own (<see cref="TrapsAtWork"/>): with a target in reach they do, there is nothing to
    /// cast at the one beside them, and the step back from it is <see cref="Kite"/>'s (null: always cast).
    /// </summary>
    // (Kessra waited 12 s beside an Abyss Knight, five traps standing and full mana, 74 % to 40 % of their life; run4100 16:14:39-16:14:51,
    // 25 December 2026.)
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <summary>Whether the character's traps take life off a monster (<see cref="LayTraps.Hurts"/>): the fight turns to one they do nothing to for no trap's sake (null: they do).</summary>
    public Func<MainPlayer, Monster, bool>? TrapsHurt { get; init; }

    /// <summary>
    /// Whether all the character has for a monster comes too late for one at arm's length (it cools down, or falls seconds after the cast): the step
    /// back from it is <see cref="Kite"/>'s then (null: always cast).
    /// </summary>
    // (Ysmira stood four seconds beside a Flayer immune to cold, clicking on a Meteor that cooled down, fire on the ground under them: 75 % to 52 % of
    // their life and out of the Gidbinn's fight; run4210 02:59:12-16, 27 December 2026.)
    public Func<MainPlayer, Monster, bool>? ComesTooLate { get; init; }

    /// <summary>
    /// Whether a few steps first bring the hammers to clearly more of those about, or sooner (<see cref="MoveIntoReach.StepsForMore"/>): none is thrown from here then (null: thrown
    /// from wherever the character stands).
    /// </summary>
    public Func<FightContext, bool>? StepsFirst { get; init; }

    /// <summary>Where it is written why no hammer is thrown with a pack about, once a fight (null: nowhere).</summary>
    public ILogger? Logger { get; init; }

    /// <inheritdoc/>
    public int Order => 900;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        var hammers = Profiles?.For(player).Style.Kind == CombatKind.Stationary;
        // Those that blow up as they die, on the run here: hammers thrown from where the character stands until they come, not a step toward them
        // nor a wait, as a hammer flies on outward for seconds and each doll it kills on the way spares its blast.
        // (670 ms waiting for a Doll to come into range and 4.5 s of steps for a shot at another, not a hammer in the air: every one died at
        // 1 to 3 off, 180 life each, 82 % to 42 % and 74 % to 26 %; run4133 01:53:19-01:53:40, 26 December 2026.)
        if (hammers && _monsters.ComingToBurst(player.Position)
                .Where(m => !_monsters.IsImmune(player, m) && context.Grid.IsLineClear(player.Position, m.Position))
                .MinBy(m => m.Position.DistanceTo(player.Position)) is { } coming)
        {
            await AttackAsync(session, player, coming, cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        if (hammers && StepsFirst?.Invoke(context) == true)
            return TacticResult.Pass;

        // Hammers from here already come to several of a pack: thrown where the character stands, whoever the target is, before any step
        // toward it. (Ten Venom Lords of the Infector of Souls about them, 5.3 s of steps for a shot at one and not a hammer thrown, 40 % of
        // their life left: run3965 00:02:50-56, 24 December 2026.)
        if (hammers && !HammerPositioning.Passes(player.Position, monster.Position, context.Grid, _monsters.HitWithin(monster))
            && _monsters.Enemies(player.Position, CrowdWithin).Where(m => !_monsters.IsImmune(player, m) && !_monsters.IsEgg(m)).ToList() is { Count: >= PackOnTheWay } about
            && about.Where(m => HammerPositioning.Passes(player.Position, m.Position, context.Grid, _monsters.HitWithin(m))).OrderBy(m => m.Position.DistanceTo(player.Position)).ToList() is { Count: > 0 } pack
            && (pack.Count >= PackOnTheWay || about.Count >= CrowdAbout || StepsFirst is not null))
        {
            await AttackAsync(session, player, pack[0], cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        // A pack about them or walking up, none of it on the hammers' first turn from here: thrown all the same, as they fly on in wider turns
        // through those who come, where a step among them throws none.
        // (Who stands is met only by the wider turns, and those need room: some fifteen seconds of hammers at four Black Locusts that stood three to five off, in a chamber of the
        // Maggot Lair, and not one hit; run4638 01:20:05-01:20:36, 2 January 2027.)
        if (hammers && session.ThrownAhead < ThrowsAhead && !HammerPositioning.Passes(player.Position, monster.Position, context.Grid, _monsters.HitWithin(monster))
            && HammerPositioning.IsOpen(player.Position, context.Grid)
            && _monsters.Enemies(player.Position, PackComesFrom)
                .Where(m => (m.Mode is 2 or 15 || m.Position.DistanceTo(player.Position) <= CrowdWithin && HammerPositioning.IsOpen(player.Position, context.Grid, HammerPositioning.WiderTurns))
                    && !_monsters.IsImmune(player, m) && !_monsters.IsEgg(m) && context.Grid.IsLineClear(player.Position, m.Position))
                .OrderBy(m => m.Position.DistanceTo(player.Position)).ToList() is { Count: >= CrowdAbout } comers)
        {
            session.ThrownAhead++;
            await AttackAsync(session, player, comers[0], cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        // (One hammer in 5 s at nine round them beside a wall of the Countess's: run4630 23:01:36-23:01:41, 1 January 2027.)
        if (hammers && Logger is not null && !session.SaidNoHammer
            && _monsters.Enemies(player.Position, PackComesFrom).Where(m => !_monsters.IsImmune(player, m)).ToList() is { Count: >= CrowdAbout } unhurt)
        {
            session.SaidNoHammer = true;
            CombatLog.Line(Logger, $"No hammer at the {unhurt.Count} about from {player.Position.X},{player.Position.Y}: {(HammerPositioning.IsOpen(player.Position, context.Grid) ? "in the open" : "a wall beside them")}, "
                + $"{unhurt.Count(m => context.Grid.IsLineClear(player.Position, m.Position))} in sight, {unhurt.Count(m => HammerPositioning.Passes(player.Position, m.Position, context.Grid, _monsters.HitWithin(m)))} on the hammers' way, {unhurt.Count(m => m.Mode is 2 or 15)} walking, {session.ThrownAhead} thrown ahead.");
        }

        // Hit at arm's length by another (a pack pinning them in a doorway while the character moved for a shot at a shaman
        // behind it, their mana full and their life going): the one beside them first, before any walking for the target.
        if (player.Position.DistanceTo(monster.Position) > 3
            // (Of several the one hurt most, to have one less of them soonest: twelve casts in 12.1 s at whichever of seven of the High Council stood nearest
            // just then, and not one of them dead; run4358 16:10:39-16:10:51, 28 December 2026.)
            && _monsters.Enemies(player.Position, 3).Where(m => m.Id != monster.Id && !_monsters.IsImmune(player, m)
                // (Not one that blows up as it dies: its blast takes more than its blows; those still on their way are shot first.)
                && !_monsters.ExplodesOnDeath(m)).MinBy(m => m.LifePercent ?? 100) is { } pressing)
        {
            if (ComesTooLate?.Invoke(player, pressing) == true)
                return TacticResult.Pass;
            if (!hammers && AnotherTarget.FinishedFirst(player, monster, pressing, context.Grid, context.Reach))
                return TacticResult.Pass;
            if (player.Position.DistanceTo(monster.Position) <= context.Reach && TrapsWork?.Invoke(player, monster) == true)
                return TacticResult.Pass;

            // For a trapper the one beside them becomes the target, once each: the traps are laid by it, not only the weaker shots thrown at it.
            // (Nine seconds of Fire Blast at a Zealot at arm's length, 88 % to 95 % of its life as it healed, the target 19 off and not a trap laid; run4455 20:13:32-20:13:41,
            // 29 December 2026.)
            if (Profiles?.For(player).Style.Kind == CombatKind.Trapper && TrapsWork?.Invoke(player, pressing) == false
                && TrapsHurt?.Invoke(player, pressing) != false && session.HandedOverTo.Add(pressing.Id))
            {
                session.Another = pressing;
                return TacticResult.End("another in range");
            }

            // One the hammers pass by from here becomes the target, for the step onto their way (MoveIntoReach): cast where the character stood
            // for a Horadrim Ancient further off, 29 of them hit nothing in 30 s; run3960 22:55:13-22:55:43, 23 December 2026. One that cannot be
            // stepped round is attacked all the same, once, and then stepped round again. (Once in the whole fight, and the sword swung at a Devilkin beside
            // them for 5 s, 13 % to hit, not a hammer thrown: run4630 22:57:52-22:57:57, 1 January 2027.)
            if (hammers && !_hammers.HasShot(player, pressing, context.Grid)
                && session.HandedOverTo.Add(pressing.Id))
            {
                session.Another = pressing;
                return TacticResult.End("another in range");
            }

            await AttackAsync(session, player, pressing, cancellationToken).ConfigureAwait(false);
            if (hammers)
                session.HandedOverTo.Remove(pressing.Id);
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }

    private async Task AttackAsync(FightSession session, MainPlayer player, Monster at, CancellationToken cancellationToken)
    {
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        await _attack.AttackAsync(player, at, cancellationToken: cancellationToken).ConfigureAwait(false);
        session.Attacks++;
    }
}
