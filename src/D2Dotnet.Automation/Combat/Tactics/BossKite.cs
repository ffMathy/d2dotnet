using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the boss's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its
// comments; the move is the IMovement's (stage 29).

/// <summary>A boss within 7, or one that comes that near within two of their casts: away from it before anything else, up to 40 times a fight.</summary>
public sealed class BossKite : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Moves away from a boss through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="movement">The move away: a teleport far off, else a walk.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    public BossKite(MonsterQueries monsters, IMovement movement, HeartbeatPlayer player, IActivityReporter reporter, ILogger? logger = null, TeleportPlanner? casts = null)
    {
        _casts = casts;
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _movement, _player, _reporter) = (monsters, movement, player, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    private readonly TeleportPlanner? _casts;

    /// <summary>
    /// How near a boss is moved away from: what it comes in two of their casts and the 7 it swings from; the 7 alone when that would leave no room to
    /// shoot from. A landing for a shot at it is chosen outside that (<see cref="RaiserReach"/>).
    /// </summary>
    /// <param name="comes">How far it comes in two casts.</param>
    /// <param name="reach">How far the character shoots.</param>
    /// <param name="held">Whether a companion holds it while the character's traps shoot at it: then as far off as they are laid from, not the 7.</param>
    // (Hephasto beside the Shadow Master for 28 s, five traps on it and the character 8 to 9 off all the while: the Shadow Master fell, Hephasto was at them within the second, 88 % to 29 %
    // of their life in one blow with 5 % of its own left; run4560 01:56:30-01:56:58, 31 December 2026.)
    internal static double FledWithin(double comes, int reach, bool held = false) =>
        NearestStand + comes is var r && r + KeepBeyond <= reach - 2 ? r : held ? Math.Max(NearestStand, reach - 2 - KeepBeyond) : NearestStand;

    // How far past that the character goes.
    private const int KeepBeyond = 3;

    // How near a boss may stand: the 7 of the first rule (Andariel), what a melee boss swings from and a little.
    private const int NearestStand = 7;

    /// <summary>Where the character has been, if noted: a landing back there before one on new ground.</summary>
    public WalkedGround? Walked { get; init; }

    /// <summary>True when the character has mana for one cast at most and a weapon that fights on without: no walk away for that one (null: never).</summary>
    // (At 5 mana of 53 Osmund left Blood Raven, 2 off and hurt by every swing of the wand, for a spot 16 away to throw one cast of Teeth
    // from, and then came back to swing; run3894 07:55:44, 07:56:10 and 07:56:22, 23 December 2026.)
    public Func<MainPlayer, bool>? Dry { get; init; }

    /// <summary>Whether a boss is fought from where the character stands (<see cref="Combat.NearlyDead"/>, <see cref="BlastAboutToLand"/>): not moved away from (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? NearlyDead { get; init; }

    /// <summary>Where their own town portal stands here (null: none known): on foot, a spot beside it goes before any other.</summary>
    // (Osmund stepped from Diablo to a spot 20 from their portal, and with 55 % left it was 1.7 s away: 39 % on the way, out of the game with
    // three seals open, run3924 15:09:13, 23 December 2026.)
    public Func<AreaId, Point?>? Portal { get; init; }

    /// <summary>Whether the character's traps fight a boss on their own (<see cref="TrapsAtWork"/>): a walk costs no cast then, so one slower than the character is kept off all fight long (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <summary>Which spots are still under the traps that shoot at a boss (<see cref="TrapsAtWork.Cover"/>): walked to before any other, as the boss comes along (null: not looked at).</summary>
    public Func<MainPlayer, Monster, Func<Point, bool>?>? UnderTraps { get; init; }

    /// <summary>Whether a shut door stands between two points: a boss behind one reaches nobody, and the door is opened first (null: never).</summary>
    public Func<Point, Point, bool>? ShutDoor { get; init; }

    /// <summary>How near a spot is beside the portal: a second's run.</summary>
    internal const int BesidePortal = 9;

    // The walks away a boss may come along on, no two casts thrown between, before the character stands and casts for the rest of the fight.
    private const int MostFollowed = 2;

    /// <inheritdoc/>
    public int Order => 600;

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var player = context.Player;
        var (id, name) = (session.Id, session.Name);
        // A boss within 7 (Andariel), or one that comes that near before the character is away: the cast the character is in and the teleport
        // after it, two casts (Hephasto in Hell: 86 % to 41 % of their life in 2 s beside the Hellforge; asked one cast ahead,
        // they walked from 17 to 3 while their teleport waited for their cast to end, run3513, 11:17:48). Away from it before
        // anything else (the rules below would stand and trade blows beside it), to a few steps past that reach with a clear
        // line back at it (at least 11), else anywhere that far; never further than the character shoots from. A boss that reaches
        // further than that in two casts is not run from early: the character could only flee it, never shoot (a fast Jungle Hunter
        // fled from at 20 every half second, run3511, 11:03), so it counts within 7 only, as before.
        var casts = 2 * player.CastingFrames / 25.0;
        var farthest = context.Reach - 2;
        // On foot, only from one the walk gains a cast on.
        var canHop = _movement.Can(MobilityKind.Blink, new MoveContext(player));
        bool Held(Monster b) => !canHop && TrapsWork?.Invoke(player, b) == true && _monsters.AllHeld([b], player.Position);
        double Reach(Monster b) => FledWithin(_monsters.Comes(b, casts), context.Reach, Held(b));
        double Keep(Monster b) => Math.Clamp(Reach(b) + KeepBeyond, 11, farthest);
        // (On foot a way the others stand in is none: five Tainted round Ysmira, their unique 5,8 off, and the walk to a spot
        // 20 from it took 2 s without a cast, 72 % to 40 % of their life, driven out; run3981 08:03:01, 24 December 2026.
        // The step back's roomiest spot, or the fight, comes after this rule.)
        IReadOnlyList<Point>? Open(IReadOnlyList<Point>? way, List<Monster> about) => way is not null && (canHop || OpenWay.Past(way, about)) ? way : null;
        bool WalksFree(Monster b) => !canHop && _monsters.IsSlower(b, player) && TrapsWork?.Invoke(player, b) == true;
        IReadOnlyList<Point>? Escape(List<Monster> all, List<Monster> bosses, Point? portal, Func<Point, bool>? under, Func<Point, bool> leadsOn)
        {
            var ground = context.Grid;
            IReadOnlyList<Point>? To(Func<Point, bool> fits, float longest) => Open(ground.FindPathTo(player.Position, p => fits(p) && leadsOn(p), maxLength: longest), all);
            bool Shot(Point p) => ClearOfAll(p, all, bosses, Keep) && ground.IsLineClear(p, bosses[0].Position, RangedPositioning.MissileHalfWidth);
            // (By the portal and under the traps before either alone: run4488 03:37:28, 30 December 2026.)
            return (under is null || portal is not { } door ? null : To(p => p.DistanceTo(door) <= BesidePortal && ClearOfAll(p, all, bosses, Keep) && under(p), 30))
                   ?? (under is null ? null : To(p => ClearOfAll(p, all, bosses, Keep) && under(p), 30))
                   ?? (portal is { } home ? To(p => p.DistanceTo(home) <= BesidePortal && Shot(p), 30) : null)
                   ?? To(Shot, 24)
                   ?? To(p => bosses.All(b => p.DistanceTo(b.Position) >= Keep(b)), 30);
        }

        // (Too short a reach to keep a boss 11 away and still hit it: nothing to kite to.)
        if (session.BossKites < 40 && farthest >= 11
            && _monsters.Enemies(player.Position, 30).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique
                && player.Position.DistanceTo(m.Position) <= Reach(m) && (canHop || WalksFree(m) || (session.BossWalksFollowed < MostFollowed && !_monsters.KeepsUp(m, player)))
                && ShutDoor?.Invoke(player.Position, m.Position) != true).ToList() is { Count: > 0 } bosses
            // (An act boss is kept off all the same: their blows kill.)
            && !(NearlyDead is { } nearly && bosses.All(b => nearly(player, b)))
            && (Dry?.Invoke(player) != true || bosses.Any(b => Survival.DefaultSurvivalPolicy.ActBosses.Contains(b.Class)))
            && _monsters.Enemies(player.Position, 30).ToList() is var all
            && context.Grid is var grid
            && (canHop ? null : Portal?.Invoke(player.Area)) is var portal
            && (canHop ? null : UnderTraps?.Invoke(player, bosses[0])) is var under
            // (On foot first where the ground leads on, away from them: see WayOn.)
            && ((canHop ? null : Escape(all, bosses, portal, under, WayOn.From(grid, all))) ?? Escape(all, bosses, portal, under, _ => true)) is { Count: > 1 } escape)
        {
            session.BossKites++;
            if (!canHop && !bosses.All(WalksFree))
            {
                if (session.AttacksAtBossWalk >= 0 && session.Attacks - session.AttacksAtBossWalk < 2)
                    session.BossWalksFollowed++;
                session.AttacksAtBossWalk = session.Attacks;
            }

            // With Teleport (Duriel outruns them, their aura slowing them): far off in one cast, 16 or more from the
            // boss with a clear line back at it, else where the walk would have gone.
            // Back where the character came from first, clear of the others too: what lies ahead is not seen yet. (2026-12-14, 09:06:39:
            // from the Chaos Sanctuary's entrance the character hopped 70 steps into it, away from its first unique.)
            bool Far(Point p) => bosses.All(b => p.DistanceTo(b.Position) >= Math.Clamp(Keep(b) + 5, Math.Min(16, context.Reach), context.Reach))
                && p.DistanceTo(player.Position) <= 24 && (_casts?.Reaches(player.Position, p) ?? true) && grid.IsLineClear(p, bosses[0].Position, RangedPositioning.MissileHalfWidth);
            var here = Walked?.Since(player.Area, player.Position) ?? int.MaxValue;
            // First where none of the bosses about, not the one beside them alone, is upon them before a cast and the next hop are over.
            // (Three Ancients in Hell, 15.6 a second: 16 off the one fled from and nobody asked how near the others were. Of 70 hops that landed 16 to 18 off, 13 % were
            // struck before the next and 0.39 had a cast; of 38 that landed 19 to 24 off, 8 % and 0.53; run4256-4264, 27 December 2026.)
            var unhurried = all.Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)
                .Select(m => (m.Position, Off: Math.Min(context.Reach, Math.Max(16, NearestStand + _monsters.Comes(m, casts))))).ToList();
            bool Clear(Point p) => Far(p) && unhurried.All(b => p.DistanceTo(b.Position) >= b.Off);
            IReadOnlyList<Point>? Landing(Func<Point, bool> fits) =>
                (Walked is null ? null : grid.FindPathTo(player.Position, p => fits(p) && all.All(m => p.DistanceTo(m.Position) >= 10) && Walked.Since(player.Area, p) <= here, maxLength: 40))
                ?? grid.FindPathTo(player.Position, fits, maxLength: 40);
            var far = (canHop ? Landing(Clear) : null) ?? Landing(Far);
            var to = far is { Count: > 1 } ? far[^1] : escape[^1];
            // (Stage 29 of the architecture's migration: IMovement.Move, a teleport to the far spot with the fight's mana too
            // (not quick), else a straight run to the near one; the walking line and step said before the walk.)
            void Said(bool teleported, Point spot) =>
                Log($"{bosses[0].Class} at {player.Position.DistanceTo(bosses[0].Position):0.#}: {(teleported ? "teleported" : "walking")} to {spot}, {spot.DistanceTo(bosses[0].Position):0.#} from it (mana {_player.Player().GetStat(StatId.Mana)}).");
            await Steps.MarkAsync($"away from the boss, fighting {session.Said}", cancellationToken).ConfigureAwait(false);
            var moved = await _movement.MoveAsync(new MoveRequest(escape[^1])
            {
                CastTo = to, Fleeing = true, Quick = false,
                Trying = m =>
                {
                    if (m.Kind == MobilityKind.Walk)
                        Said(teleported: false, escape[^1]);
                },
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (moved == MobilityKind.Blink)
                Said(teleported: true, to);

            return TacticResult.Handled;
        }

        StoodBeside(context, canHop);
        return TacticResult.Pass;
    }

    // Why no walk was made from a boss beside a trapper whose traps fight it, said once a stretch of attacks.
    // (Hephasto beside Kessra for 3 s, 45 % of their life gone, and no word why: run4100 16:10:19-16:10:23, 25 December 2026.)
    private void StoodBeside(FightContext context, bool canHop)
    {
        var (player, session) = (context.Player, context.Session);
        if (canHop || TrapsWork is null || session.StoodBesideAt >= 0 && session.Attacks - session.StoodBesideAt < 4
            || _monsters.Enemies(player.Position, NearestStand).FirstOrDefault(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique) is not { } boss)
            return;
        session.StoodBesideAt = session.Attacks;
        Log($"No walk from {boss.Class}, {player.Position.DistanceTo(boss.Position):0.#} away: slower than them {_monsters.IsSlower(boss, player)} (their speed {player.GetStat(StatId.VelocityPercent)} %, mode {player.Mode}, "
            + $"states [{string.Join(", ", player.States)}]; it comes {_monsters.Comes(boss, 1):0.#} a second), traps at work {TrapsWork(player, boss)}, walks {session.BossKites}, followed {session.BossWalksFollowed}, reach {context.Reach}, "
            + $"keeps up {_monsters.KeepsUp(boss, player)}, nearly dead {NearlyDead?.Invoke(player, boss) == true}, dry {Dry?.Invoke(player) == true}, others about {_monsters.Enemies(player.Position, 30).Count(m => m.Id != boss.Id)}.");
    }

    // Off each boss as far as it is to be kept, and six off the others.
    private static bool ClearOfAll(Point p, List<Monster> all, List<Monster> bosses, Func<Monster, double> keep) =>
        all.All(m => p.DistanceTo(m.Position) >= (bosses.FirstOrDefault(b => b.Id == m.Id) is { } b ? keep(b) : 6));
}
