using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the step back, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the fire is the HazardService's, their flinches the FlinchWatch's
// (Bot.FlinchedLately), the move the IMovement's (stage 29), the town the act's (as the Traveler's Town reads it), the
// times the clock's. Stage 41: whether a hop away is cheap is the movement's Can(Blink), not Teleport's mana by name.

/// <summary>
/// A danger at arm's length (a boss, a champion, two or more, or one while their life is low), or a mana drainer close:
/// a step back to where none is near with a clear shot, a few times a fight.
/// </summary>
public sealed class Kite : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly HazardService _hazards;
    private readonly FlinchWatch _flinches;
    private readonly IMovement _movement;
    private readonly IActMap _acts;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>How far a hop reaches: a step back by one is looked for that far.</summary>
    public TeleportOptions Teleport { get; init; } = new();

    /// <summary>Whether a hop is dear for the character (<see cref="SkillMana.IsDearHop"/>): a short step back is run then. Null: never.</summary>
    // (Ysmira's 106 mana, a hop 24 of it and a Fire Ball 10: 33 steps back in seven minutes of the Chaos Sanctuary were hops, most of 5 to 7
    // steps, 0.35 s each where the run took 0.4; the mana of 80 Fire Balls, a quarter of all the character had, and three trips to town for
    // more; run3994 11:12:19-11:19, 24 December 2026.)
    public Func<MainPlayer, bool>? HopIsDear { get; init; }

    /// <summary>Where the character has been, if noted: a step back ends there before anywhere else.</summary>
    // (The ground beyond only looks empty: against the Infector of Souls the steps back went on from 7862 to 7738, into the half of the Chaos
    // Sanctuary not yet cleared, 7 monsters about them, then 23, then 32; out of the game at 41 %, the opened seals lost, run3999
    // 12:51:40-12:52:56, 24 December 2026.)
    public WalkedGround? Walked { get; init; }

    /// <summary>Where a cast of Teleport reaches in the window; null: anywhere within a hop.</summary>
    public TeleportPlanner? Casts { get; init; }

    /// <summary>What keeps the character at the landing until those running up are in a shot (null: the fight goes on at once).</summary>
    public LetRunnersCome? Runners { get; init; }

    /// <summary>What the character's life did lately: by it one who casts from close by stays beside the companion who holds the pack (null: steps back all the same).</summary>
    public Survival.VitalsHistory? Vitals { get; init; }

    // Ground the character came to no later than to where they stand: one step after another onto what the last had just reached led on.
    private Func<Point, bool>? BackAlong(MainPlayer player) =>
        Walked is { } walked && walked.Since(player.Area, player.Position) is { } here ? p => walked.Since(player.Area, p) is { } since && since <= here : null;

    /// <summary>The longest step back that is run while a hop is dear.</summary>
    public const int RunBack = OpenWay.RunLongest;

    // Whether this step back is run to spare the mana: short, past none of them, and their life not low.
    private bool RunsBack(MainPlayer player, IReadOnlyList<Point> away, IReadOnlyList<Monster> near) =>
        OpenWay.RunsInstead(HopIsDear?.Invoke(player) == true, player, away, near);

    /// <summary>Steps back through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near them, the mana drainers.</param>
    /// <param name="hazards">The fire on the ground (not stepped into).</param>
    /// <param name="flinches">Their flinches lately.</param>
    /// <param name="movement">The step back: a quick teleport for a longer way, else a straight run; and whether a blink can go.</param>
    /// <param name="acts">The act's generated map.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between steps back.</param>
    /// <param name="logger">The log lines.</param>
    public Kite(MonsterQueries monsters, HazardService hazards, FlinchWatch flinches, IMovement movement, IActMap acts,
        IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(flinches);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _hazards, _flinches, _movement, _acts, _reporter, _time) =
            (monsters, hazards, flinches, movement, acts, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// Whether the character's traps fight a monster on their own (<see cref="TrapsAtWork"/>): a step back costs no cast then, and those slower than
    /// the character are stepped back from all fight long (null: never).
    /// </summary>
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <summary>Which spots are still under the traps that shoot at a monster (<see cref="TrapsAtWork.Cover"/>): stepped back to before any other, as it comes along (null: not looked at).</summary>
    public Func<MainPlayer, Monster, Func<Point, bool>?>? UnderTraps { get; init; }

    /// <summary>Where their own town portal stands in a level (null: none): on foot, a step back that starts near it stays near it where it can.</summary>
    // (Six steps back from Hephasto, each away from it: from 4 off to 42 off it, two blows, and the game left with Hephasto at 48 % and the mercenary's price gone, where a way
    // home would have kept Hephasto hurt; run4488 03:36:59-03:37:28, 30 December 2026.)
    public Func<AreaId, Point?>? Portal { get; init; }

    /// <summary>Whether a monster is fought from where the character stands (<see cref="Combat.NearlyDead"/>, <see cref="BlastAboutToLand"/>): not stepped back from (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? NearlyDead { get; init; }

    /// <inheritdoc/>
    public int Order => 1300;

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private AreaId Town => _acts.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        var (id, name) = (session.Id, session.Name);
        // (The boss beside them alone, and their next casts kill it: cast.)
        if (NearlyDead?.Invoke(player, monster) == true && !_monsters.AtArmsLength(player.Position).Any(m => m.Id != monster.Id))
        {
            Stands(player, () => $"{monster.Class} {monster.Id.Value} dies of what is on its way");
            return TacticResult.Pass;
        }

        // A monster at arm's length hits every second while the target is cast at (and a bolt cast past it may hit
        // it instead): it goes first.
        // A monster at arm's length: step back out of reach first (a few times a fight), then deal with it.
        // A caster keeps monsters that drain mana away (closer than 8, not only at arm's length): their hits take
        // the mana the spells need.
        // A mana drainer (the willowisps: Act 4's Burning and Black Souls, whose lightning takes mana) within 12: kept
        // off at 14, up to 20 times a fight (at 8 and 11, eight times, they emptied their mana).
        // (Within 8, kept off at 12, up to 8 times a fight: at 12, 14 and 20 times the character stepped back more than the character cast.)
        var drainersClose = MonsterQueries.AttackUsesMana(player) ? _monsters.Enemies(player.Position, 8).Where(_monsters.DrainsMana).ToList() : [];
        var fire = _hazards.GroundFire();
        // A boss (unique, champion) at arm's length: stepped back from again and again (cast, step back, cast), as a
        // player fights a melee boss such as the Smith; the others only when they are a danger.
        // (A unique or super unique, Andariel among them, all fight long: up to 40 times.)
        // (By the strongest at arm's length, not only the target: Andariel beside them while the character casts at a shaman.)
        // (A boss reaches further and hits far harder: one within 7 counts as at arm's length.)
        // (On foot, not from one that outruns them: it is beside them again before the next cast, and strikes meanwhile. Duriel runs
        // 17 a second and chills them to half their pace: Thornwyn, a Druid, walked back 13 times, half of 32 s, took 20 blows all the
        // same and cast a third of the time; twice driven out, Duriel at 22 % the first time, run3861 17:37 and 17:41, 22 December
        // 2026. The guides: a small room, no room to kite, he closes in at once; gamepur.com, segmentnext.com.)
        var canHop = _movement.Can(MobilityKind.Blink, new MoveContext(player)) && player.Area != Town;
        // (Nor on foot with a skill that reaches less far than a boss is kept off: every step back has to be walked again before the next cast. A
        // Druid's Tornado, cast from 7: three steps back from Diablo of 8 to 13, and not one attack in 10 s, two rejuvenations drunk
        // meanwhile; standing by it afterwards, 3 % of its life a second; run4087 12:03:05-12:03:15, 25 December 2026.)
        // (Nor from any that is faster than the character is now, chilled or in a Holy Freeze: see MonsterQueries.CatchesSlowed.)
        bool Outruns(Monster m) => !canHop && ((m.Type is MonsterType.Unique or MonsterType.SuperUnique) && (context.Reach < BossKeep || _monsters.KeepsUp(m, player))
                                               || _monsters.CatchesSlowed(m, player));
        var bossNear = _monsters.Enemies(player.Position, 7).Where(m => (m.Type is MonsterType.Unique or MonsterType.SuperUnique) && !Outruns(m)).ToList();
        // (Each by its own reach: two Blood Lords 6 and 8 off, striking and so not running up, were no danger, and the character cast Static Field at them from 67 % life to their
        // death 3 s later; run4302 03:23:34-03:23:38, 28 December 2026.)
        var atArm = _monsters.AtArmsLength(player.Position).Where(m => !Outruns(m)).ToList();
        // On its way and at arm's length within two of their casts (what it runs in them, by its pace): as good as there. Four
        // Thrashers walked up from 13 off while the character stood and cast at one, and took them from 91% to 57% in a second once all
        // were beside them (Upper Kurast, 17 December 2026, 20:28:19); a step back while they come keeps them off.
        var cast = player.CastingFrames / 25.0;
        // (On foot, not for one that blows up as it dies and is faster than the character: the step gains nothing on it, and costs the shot that would have it
        // die farther off. Undead Soul Killers run 18 a second: two 11 and 15 off, half a second of walking, then the throw with them 4 off, 311 of
        // Sereth's 407 life; the same at each of five meetings, run4180 16:20:20-16:22:27, 26 December 2026.)
        bool BlowsUpFaster(Monster m) => !canHop && _monsters.ExplodesOnDeath(m) && _monsters.KeepsUp(m, player);
        var closing = _monsters.Enemies(player.Position, 30).Where(m => !Outruns(m) && !BlowsUpFaster(m) && RunsUp(_monsters, player, m)).ToList();
        var strongest = atArm.Concat(bossNear).Append(monster)
            .MaxBy(m => m.Type switch { MonsterType.Unique or MonsterType.SuperUnique => 2, MonsterType.Champion => 1, _ => 0 })!;
        // With Teleport and the mana for it, a hop away is cheap and the pack cannot follow at once (Act 4's Dark
        // Familiars and Urdars took them from 68% to 7% in two seconds while the character stood and cast).
        // (Stage 41: a blink of the movement's, not Teleport by name.)
        // (Walking, only from drainers the character outruns by a third: a walk back from one at nearly their pace gains it under a second
        // and costs them the throw. Sereth, a Javazon without Teleport, stepped back from Wraiths (7 a second to their run of 9)
        // seven times in 12 s without one attack, while Death Clans struck them, and was driven out of the Jail four times on
        // their way to Andariel, run3734 21:38:48-21:39:13, 20 December 2026.)
        // (Nor on foot with a skill that reaches less far than a drainer is kept off, as from a boss: Corpsefire's pack in Hell's Den of Evil burns mana, every step back took a
        // Druid whose Tornado is cast from 7 to 12 off, and it was walked up to again: 8 steps back and 21 walks up in one fight of 13.5 s, 8 casts, the mercenary dead twice;
        // run4312 05:17:52-05:20:29, 28 December 2026.)
        var drainerClose = drainersClose.Count > 0 && (canHop || context.Reach >= DrainersKeep && drainersClose.All(m => _monsters.Comes(m, 1) < OutrunPace && !_monsters.CatchesSlowed(m, player)));
        // A boss about (within 30): no monster is fought at arm's length. In the Chaos Sanctuary a Doom Knight beside
        // them at full life kept their flinching (one cast in 5.4 s) until Infector of Souls arrived and killed them.
        var bossAbout = _monsters.Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique);
        var kiteLimit = strongest.Type switch
        {
            MonsterType.Unique or MonsterType.SuperUnique => 40,
            _ when TrapsWork?.Invoke(player, monster) == true && atArm.All(m => _monsters.IsSlower(m, player)) => 40,
            MonsterType.Champion => 10,
            _ => canHop ? bossAbout ? 20 : 6 : 3,
        };
        // Only from a danger: a boss, a champion at arm's length, two or more at arm's length, or one while their life
        // is under 70%. One ordinary monster beside them at good health is killed where the character stands (the Meteor at their
        // feet, then the cast at it): stepping back from each, 11 off and by Teleport, the character spent fights moving.
        // (Nor waited for until it is beside them, one of a boss's own guard that strikes hard: one of Lord De Seis's Doom Knights ran up over a Meteor
        // and a Fire Ball, and its blows took 55 % of their life to 11 % in a second; run4048 01:10:06-01:10:08, 25 December 2026.)
        // (And with one of them at arm's length no spell is begun and no walk goes on, the last step back however lately: a Zealot 2 off and one of the High Council's 6 off
        // while Static Field was cast, 86 % to 41 % in 2 s; run4223 05:46:55, 27 December 2026.)
        var hard = canHop && atArm.Any(m => m.Type == MonsterType.Minion && _monsters.StrikesHard(player, m));
        // (Nor a unique itself: Maffer Dragonhand, extra fast, some 18 a second, was counted from 7 off only, and crossed that and more over one Meteor: two blows
        // under its curse, 94 % to 44 %, and the game was left; run4240 09:27:52-09:27:53, 27 December 2026.)
        // (And from one such guard alone the hop's own landing is looked for, not only a spot a walk leads to: a Doom Knight of Lord De Seis's ran up on their platform,
        // no spot to walk to was clear, and the character stood and cast, 100 % to 22 % in 2 s, with a landing clear of them all 23 steps off across the lava;
        // run4246 11:04:30-32, 27 December 2026.)
        var hardGuard = hard || canHop && closing.Any(m => m.Type == MonsterType.Minion && _monsters.StrikesHard(player, m));
        // (Nor on foot from those a companion holds most of, by one who casts from close by and is well: see Approach.FightsBeside.)
        var stays = !canHop && Approach.FightsBeside(player, context.Reach, atArm.Concat(bossNear).Concat(closing).DistinctBy(m => m.Id).ToList(), _monsters, Vitals, Now());
        // (Nor on foot from a few with a skill that does not reach from where the step ends, by one who is well: the way is walked again before the next cast, and no life is
        // saved by it. Of 2,449 looks in 40 runs of a Druid whose Tornado is cast from 7, life went by as much a second after a step back as standing: -1.6 to -1.2 % from
        // 80 % up, 0.4 to 0.1 % from 60; below 60 the character left the game after 16 % of those stood through, and after none of those stepped back from. Seven seconds
        // without a cast at four Thrashers, two steps back in them, and the game left: run4351 13:55:20-13:55:34, 28 December 2026.)
        var few = atArm.Concat(closing).DistinctBy(m => m.Id).ToList();
        stays = stays || !canHop && context.Reach < WalkersKeep && player.LifePercent >= WellAbove && few.Count < AFew && !few.Any(_monsters.ExplodesOnDeath);
        var danger = !stays && (hardGuard || canHop && closing.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique) || bossNear.Count > 0 || atArm.Any(m => m.Type == MonsterType.Champion) || atArm.Count + closing.Count >= 2
                     || (atArm.Count == 1 && (player.LifePercent < 70 || bossAbout || player.LifePercent < 90 && _flinches.FlinchedLately(player))));
        // (A unique that strikes hard, there before a hop begun now would be over: no short walk from it, no cast first, and no step that got them nowhere ends the hops. Hephasto
        // the Armorer ran up, the step back was a walk of 4, the next was given up for it, and one blow took 870 of 986; run4242 10:07:26-10:07:28, 27 December 2026.)
        var hardUnique = canHop && _monsters.HardUniqueWithin(player, 2 * cast);
        // Rested once the character has cast since the last step back: a step, a cast, a step (as a player kites). The time is only the cap,
        // for when no cast gets off. (A fixed 1.5 s between them let two Doom Knights walk up to them again, cursed four times,
        // 95 % to 44 %, the Chaos Sanctuary, run3586 22:34:38-22:34:41.)
        var rested = hard || canHop && _monsters.HardUniqueWithin(player, cast) || bossNear.Count > 0 || session.Attacks > session.AttacksAtKite
                     || Now() - session.LastKite >= TimeSpan.FromSeconds(bossAbout ? 0.75 : 1.5);
        // A step back that got them nowhere (hemmed in, a narrow corridor): no more of them this fight, the character fights.
        // (Less than half of what it was to be, 3 at most: held to 3 whatever its length, a step of 1 to 3 always failed, 260 of 415 such
        // verdicts in the logs, and Ysmira stood among four Ghouls from 100 % to 44 % after one of 3 done in full, run3981 08:09:17,
        // 24 December 2026.)
        // (Not among so many that nothing of the character's thins out, with a hop at hand: a walk of 4 steps that got them nowhere among Lord De Seis's Doom Knights
        // ended the hops as well, and the character stood there from 49 % to 5 %; run4055 03:04:07, 25 December 2026. How many there are is kiteLimit's to say.)
        if (hardUnique || canHop && _monsters.Enemies(player.Position, OutOfThePack.Close).Count(m => _monsters.IsImmune(player, m)) >= OutOfThePack.PackByBoss)
            session.KiteFrom = null;
        if (session.KiteFrom is { } kitedFrom && session.Kites < kiteLimit && kitedFrom.DistanceTo(player.Position) < Math.Min(3, session.KiteLength / 2) && danger)
        {
            Log($"The last step back from {name} got them nowhere: fighting from here instead.");
            session.Kites = kiteLimit;
            session.KiteFrom = null;
        }

        if ((session.Kites < kiteLimit && danger && rested || session.DrainerKites < 8 && drainerClose)
            // (As far as the step can reach and a monster's keep beyond: with a hop's 40 the character landed among Doom Knights 34 steps off
            // that a look within 30 of them had not seen, 100 % to 57 % a second later, the Chaos Sanctuary, run3588 22:46:42.)
            && _monsters.Enemies(player.Position, (canHop ? (int)Teleport.Reach : 20) + FarthestKeep).ToList() is var near
            && context.Grid is var grid
            && (canHop ? null : UnderTraps?.Invoke(player, monster)) is var under
            && (canHop ? null : ByPortal(player)) is var byPortal
            // (With a shot at the target from there first; else, from a danger, a spot clear of them all the same: the Bone Mage
            // the character cast at stood behind a unique Dark One's pack, no spot within a hop had a line to it, and the character stood and cast for
            // 4 s while the pack struck them, 97 % to 42 %, Hell's Jail, run3586 22:35:37-22:35:41.)
            && ((HopClear(context, player, near, atArm.Concat(bossNear).Concat(closing).Select(m => m.Id).Distinct().Count(), hardUnique || hardGuard, canHop, danger, fire) is { } landing ? new List<Point> { player.Position, landing } : (IReadOnlyList<Point>?)null)
                // (On foot first where the ground leads on, away from them: see WayOn.)
                ?? (canHop ? null : Back(near, under, byPortal, WayOn.From(grid, near))) ?? Back(near, under, byPortal, null)
                ?? NoWayBack(atArm.Concat(bossNear).Concat(closing).ToList(), player)) is { } away)
        {
            if (drainerClose)
                session.DrainerKites++;
            else
                session.Kites++;
            session.LastKite = Now();
            session.AttacksAtKite = session.Attacks;
            session.KiteFrom = drainerClose ? null : player.Position;
            session.KiteLength = away[^1].DistanceTo(player.Position);
            // (A landing of a hop: the way there is the hop, and it is not walked.)
            var hopOnly = away.Count == 2 && session.KiteLength > 4;
            await Steps.MarkAsync($"stepping back from {session.Said}", cancellationToken).ConfigureAwait(false);
            // Teleport, one cast, for anything more than 4 steps off (a walk back waits until the character is there: too
            // slow); it lands where the cursor points, within its reach.
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            // (Stage 29 of the architecture's migration: IMovement.Move, a quick teleport (not fleeing) 16 steps on for a way
            // longer than 4 steps, else a straight run to its end; canHop is the teleport's own CanUse there.)
            // (With a hop, straight to the spot clear of them: it is within one hop's reach, see Away.)
            var hopped = await _movement.MoveAsync(new MoveRequest(away[^1])
                { CastTo = canHop ? away[^1] : away[Math.Min(away.Count - 1, 16)], Cast = hopOnly || away.Count - 1 > 4 && !RunsBack(player, away, near), Only = hopOnly ? MobilityKind.Blink : null, Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
            Log($"Stepped back from {(drainerClose ? "a mana drainer" : string.Join(", ", atArm.Concat(bossNear).Concat(closing).Select(m => m.Class).Distinct()) + (closing.Count > 0 ? $" ({closing.Count} running up)" : ""))} (life {player.LifePercent}%, stamina {player.GetStat(StatId.Stamina) ?? 0}/{player.GetStat(StatId.MaxStamina) ?? 0}): {(hopOnly ? (int)session.KiteLength : away.Count - 1)} steps, {(hopped ? "teleported" : "walked")} to {away[^1]}, {near.Min(m => m.Position.DistanceTo(away[^1])):F0} from the nearest, in {stepWatch.ElapsedMilliseconds} ms, {(drainerClose ? session.DrainerKites : session.Kites)} this fight.");
            if (hopped)
                Runners?.SteppedBack(player, away[^1], closing, context.Reach);
            return TacticResult.Handled;
        }

        // Where a step back ends, by what matters most: by their portal and under their traps, the way the character came, with a shot at the target, anywhere clear of them.
        IReadOnlyList<Point>? Back(IReadOnlyList<Monster> about, Func<Point, bool>? under, Func<Point, bool>? byPortal, Func<Point, bool>? leadsOn)
        {
            var (ground, boss) = (context.Grid, bossNear.Count > 0);
            IReadOnlyList<Point>? To(double seconds, bool shot, Func<Point, bool>? known = null) => Away(ground, player, monster, about, fire, boss, seconds, canHop, shot, context.Reach,
                known is null ? leadsOn : leadsOn is null ? known : p => known(p) && leadsOn(p));
            return (byPortal is not null ? To(cast, under is null, p => byPortal(p) && under?.Invoke(p) != false) : null)
                   ?? (under is not null ? To(cast, false, under) : null)
                   ?? (byPortal is not null ? To(cast, false, byPortal) : null)
                   ?? (BackAlong(player) is { } back ? To(cast, true, back) : null)
                   ?? To(cast, true) ?? To(0, true)
                   ?? (danger ? To(cast, false) ?? To(0, false) : null)
                   ?? (danger && !canHop ? Roomiest(ground, player, about, fire, boss, leadsOn) : null);
        }

        Stands(player, () => !danger ? $"no danger ({atArm.Count} at arm's length, {closing.Count} running up)"
            : session.Kites >= kiteLimit ? $"{session.Kites} steps back made this fight already"
            : !rested ? "no attack made since the last step back"
            : "no spot to step back to");
        return TacticResult.Pass;
    }

    // The spots by their own portal, for one who stands within a run of it; null: none near.
    private Func<Point, bool>? ByPortal(MainPlayer player) => Portal?.Invoke(player.Area) is { } home && player.Position.DistanceTo(home) <= ARunOff
        ? p => p.DistanceTo(home) <= NearPortal : null;

    // From so far off their portal is a way out for one on foot, and so near it a step back stays: a step's length and a little.
    private const int ARunOff = 25;
    internal const int NearPortal = 15;

    // Why the character stands with one that strikes hard close by: told once a second. (Two Blood Lords 6 and 8 off, a Blizzard cast at one of them 3 off, and no step back in 3 s: 692 of
    // 1,036 life gone in the last of them, and nothing in the log to say why; run4302 03:23:34-03:23:38, 28 December 2026.)
    private void Stands(MainPlayer player, Func<string> why)
    {
        if (player.LifePercent >= 90 || Now() - _toldWhy < TimeSpan.FromSeconds(1))
            return;
        var close = _monsters.Enemies(player.Position, 8).Where(m => _monsters.StrikesHard(player, m)).ToList();
        if (close.Count == 0)
            return;
        _toldWhy = Now();
        Log($"Not stepped back at {player.LifePercent}% life from {string.Join(", ", close.Select(m => $"{m.Class} {m.Position.DistanceTo(player.Position):0} off (mode {m.Mode})"))}: {why()}.");
    }

    private DateTime _toldWhy;

    /// <summary>Whether <paramref name="monster"/> is on its way and at arm's length within two of the character's casts: as good as there, though farther off now.</summary>
    internal static bool RunsUp(MonsterQueries monsters, MainPlayer player, Monster monster) =>
        monster.Position.DistanceTo(player.Position) is var off && monsters.StrikesFrom(monster) is var from && off > from && MonsterQueries.OnTheMove(monster)
        && off - monsters.Comes(monster, 2 * player.CastingFrames / 25.0) <= from;

    // With a hop, from two or more: the landing every hop out has (OutOfThePack.LandingAhead), the farthest from them all that a shot still
    // reaches from, with a clear shot at the target first. The nearest spot 8 clear, a walker's, costs the same cast and has them beside the
    // character again by the next. (Among the Venom Lords by the Chaos Sanctuary's first seal: stepped back 23 to 8 from one, a Meteor cast,
    // ten of them round the character, the next hop broken off by their blows, 86 % to 37 % in 2 s; run4032 22:29:29-31, 24 December 2026.)
    // (While a hop is dear, only from a pack: from fewer a short step back is run.)
    private Point? HopClear(FightContext context, MainPlayer player, IReadOnlyList<Monster> near, int from, bool strikesHard, bool canHop, bool danger, IReadOnlyList<Point> fire)
    {
        Func<Point, int?>? known = Walked is { } walked ? p => walked.Since(player.Area, p) : null;
        bool Lands(Point p) => Casts?.Reaches(player.Position, p) != false && fire.All(f => p.DistanceTo(f) >= 5);
        // (Out of a throng, from whomever, to where few of it are, not to where the target can be shot from: that is in the middle of it. Seven steps back of a hop from the
        // doorway of Baal's throne room to the throne itself, 22 of them about, one of them killed; run4292 01:21:51-01:22:04, 28 December 2026.)
        if (canHop && OutOfThePack.Throng(near.Select(m => m.Position), player.Position) >= OutOfThePack.Many
            && OutOfThePack.LandingAhead(context.Grid, player, near, _monsters, Lands, known) is { } outOfIt)
            return outOfIt;
        if (!canHop || !danger || !strikesHard && from < (HopIsDear?.Invoke(player) == true ? OutOfThePack.Pack : 2))
            return null;
        return OutOfThePack.LandingAhead(context.Grid, player, near, _monsters,
                   p => Lands(p) && context.Grid.IsLineClear(p, context.Target.Position, RangedPositioning.MissileHalfWidth), known, reach: context.Reach)
               ?? OutOfThePack.LandingAhead(context.Grid, player, near, _monsters, Lands, known, reach: context.Reach)
               // (None that clear: still the farthest from them all there is, not the first spot a walker's keep off on the way. Ysmira at 53 % among some 40 at the
               // Hellforge was put down 35 steps on beside three Grotesques, and was dead within the second; run4242 10:02:24, 27 December 2026.)
               ?? OutOfThePack.LandingAhead(context.Grid, player, near, _monsters, Lands, known, WalkersKeep, context.Reach);
    }

    // From this much life (percent) one whose skill reaches less far than a step back goes stands and casts, among fewer than so many.
    private const int WellAbove = 60, AFew = 8;

    // How far a step back ends from an ordinary monster, at the least.
    private const int WalkersKeep = 8;

    // The farthest a monster is kept from where a step back ends, before what it runs meanwhile (a mana drainer's 12, with room
    // for that run).
    private const int FarthestKeep = 20;

    // How far off a mana drainer a step back ends.
    private const int DrainersKeep = 12;

    // How far off a boss a step back ends.
    private const int BossKeep = 11;

    // The pace (subtiles a second) a drainer must be under for a walk back to keep it off: two thirds of their run (charstats.txt's
    // RunVelocity 9, every class).
    private const double OutrunPace = 6;

    // No spot to step back to: said in the log, once in two seconds at most (the step back is asked at every tick).
    private IReadOnlyList<Point>? NoWayBack(IReadOnlyList<Monster> from, MainPlayer player)
    {
        if (Now() - _noWayBackSaid >= TimeSpan.FromSeconds(2))
        {
            _noWayBackSaid = Now();
            Log($"No step back from {(from.Count > 0 ? string.Join(", ", from.Select(m => m.Class).Distinct()) : "them")} (life {player.LifePercent}%): no spot clear of them within reach.");
        }

        return null;
    }

    private DateTime _noWayBackSaid;

    // No spot clear of them all within a walk: the spot within it farthest from the nearest of them, when it is
    // clearly farther than where the character stands, and the way there passes none of them. (Sereth, a Javazon on foot, on the
    // Chaos Sanctuary's first seal against the Infector of Souls's nine Venom Lords: "no spot clear of them within reach",
    // so no step at all, and the character stood among them, 82% to 38% in 2 s, dead; their steps before had led into the platform's
    // corner by the lava, run3759 02:25:21-02:25:32. A player on foot backs off into the open, not nowhere.)
    private IReadOnlyList<Point>? Roomiest(MapGrid grid, MainPlayer player, IReadOnlyList<Monster> near, IReadOnlyList<Point> fire, bool boss, Func<Point, bool>? leadsOn)
    {
        if (near.Count == 0)
            return null;
        var reach = boss ? 20 : 14;
        var me = player.Position;
        double Room(Point p) => near.Min(m => p.DistanceTo(m.Position));
        var now = Room(me);
        var best = grid.ReachableFrom(me, new Rect(me.X - reach, me.Y - reach, 2 * reach + 1, 2 * reach + 1))
            .Where(p => p.DistanceTo(me) <= reach && !HazardService.InFire(p, fire))
            .Select(p => (At: p, Room: Room(p)))
            .Where(c => c.Room >= now + MoreRoom && leadsOn?.Invoke(c.At) != false)
            .OrderByDescending(c => c.Room).ThenBy(c => c.At.DistanceTo(me))
            .Take(8);
        foreach (var (at, _) in best)
        {
            if (ShortWalk.To(grid, me, at, reach) is { } way
                && OpenWay.Past(way, near))
                return way;
        }

        return null;
    }

    // How much farther from the nearest monster a walk back must end than where the character stands, to be worth its time.
    private const double MoreRoom = 4;

    // Where a step back ends: a clear shot at the target, out of fire, and off every monster near by its keep (12 from a mana
    // drainer unless on foot with a skill that reaches less far, 11 from a boss, else 8), plus what one on its way runs in `seconds` (their next cast: clear of them as it goes,
    // not only of where they stood). Null when there is no such place within reach.
    // With a hop, the spot is looked for as far as one hop reaches: within the walker's 14 steps four Doom Knights running up
    // left only a spot 2 steps off, walked to, "got them nowhere", and the character fought hemmed in from 100 % to 41 % in 2 s (the Chaos
    // Sanctuary, run3584 22:14:31-22:14:33).
    private IReadOnlyList<Point>? Away(MapGrid grid, MainPlayer player, Monster target, IReadOnlyList<Monster> near, IReadOnlyList<Point> fire, bool boss, double seconds, bool hop, bool shot,
        int reach, Func<Point, bool>? known = null)
    {
        var keep = near.Select(m => (m.Position, Keep: (_monsters.DrainsMana(m) && MonsterQueries.AttackUsesMana(player) && (hop || reach >= DrainersKeep) ? DrainersKeep : m.Type is MonsterType.Unique or MonsterType.SuperUnique ? BossKeep : WalkersKeep)
            + (seconds > 0 && MonsterQueries.OnTheMove(m) ? _monsters.Comes(m, seconds) : 0))).ToList();
        return grid.FindPathTo(player.Position, p => keep.All(m => p.DistanceTo(m.Position) >= m.Keep)
            && (!shot || grid.IsLineClear(p, target.Position, RangedPositioning.MissileHalfWidth)) && !HazardService.InFire(p, fire)
            && known?.Invoke(p) != false, maxLength: hop ? (int)Teleport.Reach : boss ? 20 : 14) is { Count: > 1 } away
            // (On foot past none of them: see OpenWay.)
            && (hop || OpenWay.Past(away, near)) ? away : null;
    }
}
