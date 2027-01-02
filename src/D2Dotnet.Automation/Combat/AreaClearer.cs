using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: the SampleBot's Bot.FightNearby (Bot.Fight.cs), moved verbatim with its comments.
// The choice of the next monster is the ITargetSelector's (SummonersFirstSelector, the same order), the reads the
// MonsterQueries', the monsters given up on the TargetBlacklist's; the fight of one monster was still the
// bot's (ILegacyCombat.Fight, stage 35's FightEngine), whose FightNearby forwarded here.
// Stage 62: FightNearbyAsync, each fight of one monster awaited, a token passed down.
// Stage 69 (step 9): the ILegacyCombat seam retired: their read is the HeartbeatPlayer's, the grid the IPlayerGrid's, the
// retreat flag the IWalkState's, the fight of one monster the IMonsterFight's (the FightEngine), the fight's range
// ThreatTracker.FightRange (Bot.FightRange, one constant); the same calls in the same order.

/// <summary>Clears the enemies near them: summoners first, then those in a clear line, then those the character can walk to.</summary>
public sealed class AreaClearer : INearbyFight
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly ITargetSelector _selector;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IWalkState _walk;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IActivityReporter _reporter;

    /// <summary>Clears by the fights sent on <paramref name="bus"/>, picking with <paramref name="selector"/>.</summary>
    /// <param name="monsters">The enemies near them and what they are.</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="selector">The next monster to fight.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="walk">Their travel and retreat flags, and the walk under way.</param>
    /// <param name="bus">The commands' bus: the fight of one monster (FightMonster).</param>
    /// <param name="reporter">The step on the panel.</param>
    public AreaClearer(MonsterQueries monsters, TargetBlacklist blacklist, ITargetSelector selector, HeartbeatPlayer player, IPlayerGrid grid,
        IWalkState walk, Wolverine.IMessageBus bus, IActivityReporter reporter)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _blacklist, _selector, _player, _grid, _walk, _bus, _reporter) = (monsters, blacklist, selector, player, grid, walk, bus, reporter);
    }

    /// <summary>
    /// What the monsters are to them and which the character came for (null: every monster near is fought, and a lightning-enchanted
    /// one is too much for them under a level).
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>How far the character casts with the skill the character would use (<see cref="CastReach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>Which of those that raise the others the character can shoot, from here or a hop away (null: not asked, each counts from as far as it is seen).</summary>
    public RaiserReach? Raisers { get; init; }

    /// <summary>When the fights are left unfinished, what goes first among the monsters too (null: never).</summary>
    // (What raises the others is fought whatever the way there makes it worth, and each such fight was left as it began, the mana back to
    // hop on: 18 fights of nothing in four bursts, half a second each, with a pack of Abyss Knights about; run3994 11:11:11-11:12:17, 24
    // December 2026.)
    public FightLeave? Leave { get; init; }

    /// <summary>How long the character has stood beside monsters with no harm done to any: then to town, and out of the game (null: not counted).</summary>
    public StandInVain? Vain { get; init; }

    /// <summary>The hunt for gold its fights are told to (null: none).</summary>
    public D2Dotnet.Automation.Survival.GoldHunt? Hunt { get; init; }

    /// <summary>Their mercenary's state, told when the character has to leave a monster none of their skills hurt while they are dead; null: not told.</summary>
    public D2Dotnet.Automation.Town.MercenaryState? Mercenary { get; init; }

    /// <summary>
    /// How the character gets clear of monsters none of their skills hurt when nothing else is left to fight (null: the character stays where the character is).
    /// </summary>
    // (Run2879, 08:58:14 to 08:58:32, the Throne of Destruction: Doom Knights immune to them stood on them, no fight was picked
    // with them, and the character stood among them 18 s with no input, 85% to 37% life, until the character left the game.)
    public D2Dotnet.Automation.Movement.IMovement? Movement { get; init; }

    /// <summary>The character's life as it was read of late (null: one given up on is never fought again for striking them).</summary>
    public D2Dotnet.Automation.Survival.VitalsHistory? Vitals { get; init; }

    // The nearest of those given up on that the character can hurt and has a line to, while they lose life.
    private Monster? StruckBy(MainPlayer player, D2Dotnet.Maps.MapGrid grid, IEnumerable<Monster> about) =>
        Vitals is not null && Clock is not null && IsStruck(player)
            ? about.Where(m => player.Position.DistanceTo(m.Position) <= RangedPositioning.CastRange && !_monsters.IsImmune(player, m) && grid.IsLineClear(player.Position, m.Position))
                .OrderBy(m => player.Position.DistanceTo(m.Position)).FirstOrDefault(m => _blacklist.TakeUpForStriking(m.Id))
            : null;

    // Whether the character has lost life of late that says so; true when that is not known.
    private bool IsStruck(MainPlayer player) =>
        Vitals is not { } vitals || Clock is not { } clock || player.LifePercent is not { } life
        || vitals.HighestWithin(clock.Time.GetUtcNow().UtcDateTime, StruckWithin, life) - life >= Struck;

    // The life, in percent, that is lost within a time to say that the character is being struck.
    private const int Struck = 8;
    private static readonly TimeSpan StruckWithin = TimeSpan.FromSeconds(4);

    /// <summary>The clock the character waits on while their mercenary kills what the character cannot hurt (null: the character does not wait for them).</summary>
    public IGameClock? Clock { get; init; }

    /// <summary>Whether a shut door stands between two spots: those behind it are not waited for, as the mercenary cannot get at them (null: no door is known).</summary>
    // (Eight seconds beside a slime door in the Maggot Lair, eleven Sand Warriors behind it at 100 % life, then opened and in among them all the same;
    // run4425 12:05:24-12:05:33, 29 December 2026.)
    public Func<Point, Point, bool>? ShutDoor { get; init; }

    /// <summary>The mercenary's place and the dead (null: only those near the character count as fought by the mercenary).</summary>
    public D2Dotnet.Memory.GameReader? Reader { get; init; }

    // So near the mercenary, one is at them; and so far off the character still stands by for it.
    private const int BesideMercenary = 10, StandsBy = 40;

    // Where the living mercenary stands; null: none, or not known.
    private Point? MercenaryAt => Reader?.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.LifePercent > 0)?.Position;

    /// <summary>The trap that blows up the dead among the monsters their attacks do not hurt (null: not laid).</summary>
    public DeathTraps? ByTheDead { get; init; }

    /// <summary>The spell that blows up a corpse among what nothing else of theirs hurts; null: not cast there.</summary>
    public CorpseExplosionFollowUp? Blasts { get; init; }

    /// <summary>The curse that makes the mercenary's blows and the blasts of the dead count for more on what is left to them; null: none is laid.</summary>
    public WeakenTheImmune? Curse { get; init; }

    private async Task<bool> BlowUpTheDeadAsync(MainPlayer player, CancellationToken cancellationToken) =>
        ByTheDead is { } dead && await dead.LayAsync(player, cancellationToken).ConfigureAwait(false)
        || Blasts is { } blasts && await blasts.BeforeAttackAsync(player, cancellationToken).ConfigureAwait(false);

    /// <summary>Holds the aura of the fight while the mercenary fights alone: it makes their blows count for more; null: none is held.</summary>
    // (Blessed Hammer's Concentration is for the whole party, and the one held as the wait began, that of the way or the one that takes the dead, stayed on through it.)
    public Func<CancellationToken, Task>? HoldAura { get; init; }

    // The one the mercenary strikes first.
    private IEnumerable<Monster> ByTheMercenary(List<Monster> left) => MercenaryAt is { } them ? left.OrderBy(m => m.Position.DistanceTo(them)) : left;

    // (Hell's Den of Evil, run2907 13:20-13:27: its fire immunes left alive at each pass, the level never cleared, the character went
    // back to Akara and in again eight times. Their mercenary kills them while the character stands clear; given up on when none of them
    // loses life for this long, or at all after the longest.)
    // (True when one the character can hurt came meanwhile: that is fought, not waited beside.)
    private const int RaiserBeside = 5;
    // So many steps nearer than as the wait began, one that was about has come to them; and so much of their life lost (percent) ends the wait.
    private const int ComeNearer = 5, WaitCosts = 15;
    // So many seconds ahead one that blows up is seen to: a shot at it and the hop away from it.
    private const double BlastAhead = 1.5;
    private static readonly TimeSpan MercenaryStalls = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MercenaryLongest = TimeSpan.FromSeconds(60);
    // More of them than this about, in a level only crossed for something in it, are not waited for: the character goes on. (Ysmira stood off from
    // three to ten Doom Knights a time for a minute in the Chaos Sanctuary's entrance, their mercenary killing none, the crowd grown to
    // 24, and died of it, run4026 21:21:20-21:22:18; of 19 such waits on 24 December 2026, the mercenary ended nine, eight of them for one.)
    internal const int MostForTheMercenary = 2;

    private async Task<bool> LeaveImmunesToOwnMercenary(int range, Func<Monster, bool>? worth, HashSet<UnitId> skipped, CancellationToken cancellationToken)
    {
        if (Clock is not { } clock || Mercenary is not { MercenaryDead: not true } || _player.Player().Area.IsTown())
            return false;
        // (Only those within reach as their own fights judge it (ThreatTracker.InReach): their mercenary keeps by them and goes no
        // further round a wall than the character would. Run2943 21:17:48-21:17:57, the Tower Cellar: the Countess, immune to both
        // their elements in Hell, 38 off but round a wall; 8 s of "keeping clear" while they never came near them.)
        List<Monster> Left()
        {
            var (me, grid) = (_player.Player(), _grid.GridHere());
            // (And those at the mercenary, however far the character has got clear: eleven Sand Warriors in the Maggot Lair fell out of reach with each step clear of them,
            // were taken for killed, and were walked into again, four times in 15 s, 86 % to 59 % of the character's life; run4425 12:07:55-12:08:09, 29 December 2026.)
            var mercenary = MercenaryAt;
            return _monsters.Enemies(me.Position, Math.Max(range + ImmuneClose, mercenary is null ? 0 : StandsBy))
            // (Not the trapped souls in the walls, which no mercenary hurts either: 8 s of waiting for three of them beside Izual,
            // run3870 19:37:50-19:37:58, 22 December 2026.)
            .Where(m => _monsters.IsImmune(me, m) && !MonsterQueries.InTheWall(m) && !_blacklist.GivenUp(m.Id) && worth?.Invoke(m) != false
                && (mercenary is { } them && m.Position.DistanceTo(them) <= BesideMercenary && grid.IsLineClear(them, m.Position) && ShutDoor?.Invoke(them, m.Position) != true
                    || m.Position.DistanceTo(me.Position) <= range + ImmuneClose
                        && ThreatTracker.InReach(grid, me.Position, m.Position, RangedPositioning.MissileHalfWidth) && ShutDoor?.Invoke(me.Position, m.Position) != true)).ToList();
        }

        var left = Left();
        if (left.Count == 0)
            return false;
        bool TooMany() => Engagement is { AtAnObject: true } || Engagement is { LevelCrossed: true } && left.Count > MostForTheMercenary;
        if (TooMany())
            return false;
        // (Those about already were not to be fought: the search before this found no fight among them.)
        List<Monster> Hurt(MainPlayer me)
        {
            var grid = _grid.GridHere();
            return _monsters.Enemies(me.Position, range).Where(m => !_monsters.IsImmune(me, m) && !skipped.Contains(m.Id) && !_blacklist.GivenUp(m.Id)
                && !_blacklist.Hopeless(me, m) && worth?.Invoke(m) != false && ThreatTracker.InReach(grid, me.Position, m.Position, RangedPositioning.MissileHalfWidth)).ToList();
        }

        // (By how far off each stood: one that has come nearer since is another matter, and one the character is struck beside too.)
        var atFirst = _player.Player();
        var about = Hurt(atFirst).ToDictionary(m => m.Id, m => atFirst.Position.DistanceTo(m.Position));
        var livesAtFirst = atFirst.LifePercent;
        var started = clock.Time.GetUtcNow();
        var progress = started;
        var life = left.ToDictionary(m => m.Id, m => m.LifePercent);
        var met = left.Select(m => m.Id).ToHashSet();
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Left {left.Count} monsters immune to their skills ({string.Join(", ", left.Select(m => m.Class).Distinct())}) to their mercenary.");
        while (left.Count > 0 && clock.Time.GetUtcNow() - progress < MercenaryStalls && clock.Time.GetUtcNow() - started < MercenaryLongest
               && Mercenary is { MercenaryDead: not true } && !TooMany())
        {
            // (A mark a round: the wait for them is ended between two looks, as any other step.)
            await Steps.MarkAsync("keeping clear while their mercenary kills the monsters their skills cannot hurt", cancellationToken).ConfigureAwait(false);
            // (One that blows up beside them too, though it was there before: the fight keeps out of its blast, this wait does not. A Soul Killer died 4 off in the
            // character's own Blizzard, 573 of 761 life; run4071 07:49:38, 25 December 2026.)
            // (And one that was behind a wall as the wait began and has walked up: five of Hell's High Council beside one immune to everything, 66 % to 28 % of the
            // character's life in 8 s without a cast; run4228 06:39:59-06:40:08, 27 December 2026.)
            var now = _player.Player();
            if (Hurt(now).FirstOrDefault(m => !about.TryGetValue(m.Id, out var off) || now.Position.DistanceTo(m.Position) <= off - ComeNearer
                    || OutOfThePack.BlowsUpOnCharacter(_monsters, m, m.Position.DistanceTo(now.Position), BlastAhead)) is { } came)
            {
                CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"{came.Class} came, which their skills hurt: fighting it; {left.Count} immune to them left to their mercenary meanwhile.");
                return true;
            }

            // (Nor stood out while it costs the character's life: what strikes them there is not the mercenary's to end.)
            if (livesAtFirst - _player.Player().LifePercent >= WaitCosts)
            {
                foreach (var one in left)
                    _blacklist.GiveUp(one.Id, MercenaryLongest);
                CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Standing by for their mercenary cost them life, {livesAtFirst}% to {_player.Player().LifePercent}%: {left.Count} immune to their skills left alone for now.");
                return Hurt(_player.Player()).Count > 0;
            }

            // The belt out of healing potions with more in the bag: filled now, for the mercenary to be given them. (12 s of standing by with four in the
            // bag and none in the belt, and the mercenary fell to two Doom Knights; run4040 23:34:27-23:34:39, 24 December 2026.)
            if (BeltDry?.Invoke() == true && clock.Time.GetUtcNow() - _refilled >= BeltRunsDry.Every && _monsters.Enemies(_player.Player().Position, RaiserBeside).Count() == 0)
            {
                _refilled = clock.Time.GetUtcNow();
                await _bus.InvokeAsync<int>(new Survival.RefillBelt { Most = 3 }, cancellationToken).ConfigureAwait(false);
            }

            if (HoldAura is { } hold)
                await hold(cancellationToken).ConfigureAwait(false);

            // (No progress by itself: cast anew every few seconds, it would keep the character by a mercenary who gets nowhere.)
            if (Curse is { } curse && await curse.CastAsync(_player.Player(), ByTheMercenary(left), cancellationToken).ConfigureAwait(false))
            {
                left = Left();
                continue;
            }

            if (await ShareTheirLifeAsync(left, cancellationToken).ConfigureAwait(false)
                || await BlowUpTheDeadAsync(_player.Player(), cancellationToken).ConfigureAwait(false))
            {
                // (Theirs is progress too: what is left of them is less for their mercenary.)
                progress = clock.Time.GetUtcNow();
                left = Left();
                life = left.ToDictionary(m => m.Id, m => m.LifePercent);
                continue;
            }

            // The one that raises or makes the others first, as in their own fights (KillFirstRank): their mercenary goes for what
            // is by them, so the character stands by it. (Hell's Den of Evil, run2911 13:41-13:43: fire-immune Fallen Shamans raised the
            // Fallen their mercenary had killed, the character kept clear of all alike, and the Den was never emptied.)
            // (Not one that only lays curses: a Hell Witch does, and the character stood 5 from one after another of them, their fire and stars at arm's length,
            // 98 life a second gone; run4071 08:05:14-08:06:14, 25 December 2026.)
            // (Nor one that heals with nobody left to heal: gone up to, and hopped off again, once a second for six seconds, the mercenary along each time, until Ismail Vilehand,
            // the last of the High Council, took 86 % to 31 % of the character's life at two steps; run4307 04:36:02-04:36:08, 28 December 2026.)
            var first = left.Where(m => _monsters.MakerRank(m) > 0 || _monsters.HealsOthers(m) && _monsters.Enemies(m.Position, range).Any(o => o.Id != m.Id))
                .OrderByDescending(_monsters.KillFirstRank).ThenBy(m => now.Position.DistanceTo(m.Position)).FirstOrDefault();
            if (first is { } raiser
                && Movement is { } movement && _player.Player().Position.DistanceTo(raiser.Position) > RaiserBeside
                && _grid.GridHere().NearestWalkable(raiser.Position, RaiserBeside) is { } by && _monsters.Crowding(by, raiser.Id).Count == 0)
            {
                await Steps.MarkAsync($"bringing their mercenary to the {raiser.Class}, which {(_monsters.MakerRank(raiser) > 0 ? "raises" : "heals")} the others and their skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await LeadAsync(movement, by, raiser.Position, cancellationToken).ConfigureAwait(false);
            }
            // The others: the character comes up to within the boss fight's band of the nearest (MercenaryBossFight.Far), out of its reach
            // (Close), as their mercenary follows them and fights what is by them, not what the character stands 20 off. (Runs 2941 to 2943:
            // of eight such waits, their mercenary got the immune one once; the other seven were 8 s of "keeping clear" with
            // them by their side, a Devilkin and the Countess 20 to 40 off.)
            // Never in among others (MonsterQueries.Crowding): there the character stands clear and lets them come to them.
            // (Nearer still while the mercenary is at none of them: three Scarabs 15 to 19 off in a lane of the Maggot Lair, within the band, and the mercenary stood by the
            // character for 8 s, none of them hurt; run4431 13:38:16-13:38:24, 29 December 2026. Nine of the 22 such waits that got none ended so.)
            else if (Movement is { } comeUp && _player.Player().Position is var at && left.MinBy(m => at.DistanceTo(m.Position))! is var nearest
                     && MercenaryAt is var them && (them is { } idle && !left.Any(m => m.Position.DistanceTo(idle) <= BesideMercenary)) is var stands
                     && at.DistanceTo(nearest.Position) > (stands ? MercenaryBossFight.Close + 2 : MercenaryBossFight.Far)
                     && _grid.GridHere().NearestWalkable(Toward(nearest.Position, at, stands ? MercenaryBossFight.Close + 1 : (MercenaryBossFight.Close + MercenaryBossFight.Far) / 2), RaiserBeside) is { } near
                     && _monsters.Crowding(near, nearest.Id).Count == 0)
            {
                await Steps.MarkAsync($"bringing their mercenary to the {nearest.Class}, which their skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await LeadAsync(comeUp, near, nearest.Position, cancellationToken).ConfigureAwait(false);
            }
            // (Beside the one the mercenary was brought to the character stays, while it does not cost them what ends the wait.)
            else if (first is null || _player.Player().Position.DistanceTo(first.Position) > RaiserBeside)
            {
                await GetClearOfImmunesAsync(_player.Player(), worth, cancellationToken).ConfigureAwait(false);
            }
            // (Kept: the pace at which their mercenary's progress is looked at; their blows show in no flag of theirs to wait on.)
            await clock.DelayAsync(TimeSpan.FromMilliseconds(150), "AreaClearer.Mercenary", cancellationToken).ConfigureAwait(false);
            left = Left();
            // (Of one that was there before: the sum of their life fell with each that only stepped out of reach, and the wait went on.)
            if (left.Any(m => life.TryGetValue(m.Id, out var before) && m.LifePercent < before) || left.Count == 0)
                progress = clock.Time.GetUtcNow();
            life = left.ToDictionary(m => m.Id, m => m.LifePercent);
            met.UnionWith(life.Keys);
        }

        var killed = Reader?.ReadCorpses().Count(c => met.Contains(c.Id));

        // Not got: given up on for a while, not waited for again at the next look. (run2941 18:55:58-18:56:31, the Tower
        // Cellar: one Devilkin immune to them by the next landing, their mercenary far behind; four waits of 8 s for it in a row,
        // each from "fighting them from here first".)
        foreach (var stalled in left)
            _blacklist.GiveUp(stalled.Id, MercenaryLongest);
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, left.Count == 0
            ? $"None of the {met.Count} monsters immune to their skills left{(killed is { } gone ? $", {gone} of them killed by their mercenary or the blasts of the dead" : "")}, after {(clock.Time.GetUtcNow() - started).TotalSeconds:0.0} s."
            : $"Their mercenary did not get them: {left.Count} immune to their skills left{(killed is { } some ? $" and {some} killed" : "")} after {(clock.Time.GetUtcNow() - started).TotalSeconds:0.0} s ({string.Join(", ", left.Select(m => $"{m.Class} {_player.Player().Position.DistanceTo(m.Position):0} from them, life {m.LifePercent}%"))}{(MercenaryAt is { } stood && left.Count > 0 ? $"; the mercenary {left.Min(m => m.Position.DistanceTo(stood)):0} from the nearest" : "")}).");
        return false;
    }

    /// <summary>The skill of theirs that takes a share of the life round them (Static Field), used on what else none of their skills hurts; null: not used so.</summary>
    public LifeShare? Share { get; init; }

    // What is immune to every attack of theirs, a skill that takes a share of life still takes down to the difficulty's floor: the character goes up to
    // the nearest that stands alone, and casts. (Radament's Lair: six Burning Dead mages, no resistance to lightning, left to the mercenary
    // for 60 s with the character's mana full, two of them alive after it; run4019 19:10:40-19:11:40, 24 December 2026.)
    private async Task<bool> ShareTheirLifeAsync(List<Monster> left, CancellationToken cancellationToken)
    {
        var player = _player.Player();
        if (Share is not { } share || player.LifePercent < HalfTheirLife)
            return false;
        foreach (var immune in left.OrderBy(m => player.Position.DistanceTo(m.Position)))
        {
            if (share.ReachFor(player, immune) is not { } reach || !MayShare(_monsters.Crowding(immune.Position, immune.Id), left))
                continue;
            if (player.Position.DistanceTo(immune.Position) <= reach)
                return await share.CastAsync(player, cancellationToken).ConfigureAwait(false);
            if (Movement is not { } movement || _grid.GridHere().NearestWalkable(Toward(immune.Position, player.Position, Math.Max(1, reach - 1)), 1) is not { } beside)
                continue;
            await Steps.MarkAsync($"up to the {immune.Class} their other skills cannot hurt", cancellationToken).ConfigureAwait(false);
            await movement.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(beside) { CastTo = beside, Quick = true }, cancellationToken).ConfigureAwait(false);
            return _player.Player() is var now && now.Position.DistanceTo(immune.Position) <= reach
                && await share.CastAsync(now, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// Whether the character goes up to one with these about it: with none, or with one other the mercenary is on as well, no unique or champion.
    /// </summary>
    // (Two Doom Knights side by side each kept the character from the other: not a cast in 12 s, and the mercenary fell to them, one at 13 % and one at
    // 78 % of its life; run4040 23:34:27-23:34:39, 24 December 2026.)
    internal static bool MayShare(IReadOnlyList<Monster> crowd, IReadOnlyList<Monster> left) =>
        crowd.Count == 0 || crowd.Count == 1 && crowd[0].Type == MonsterType.Normal && left.Any(m => m.Id == crowd[0].Id);

    /// <summary>Whether the belt holds no healing potion and the bag does (null: not asked, the belt is not filled while the mercenary fights alone).</summary>
    public Func<bool>? BeltDry { get; init; }

    private DateTimeOffset _refilled = DateTimeOffset.MinValue;

    // Under this share of their own life the character does not go up to one.
    private const int HalfTheirLife = 50;

    // So far short of the one the mercenary is led to the character looks round first: who stands by it is in sight from there, and a way out is still opened.
    private const int LookFirst = 12;

    // Up to the one the mercenary is to kill, in two goes where it is far.
    // (Straight up to a Horadrim Ancient 22 off at Baal's throne, two Hell Witches and two Burning Souls about it: no way out opened there, the Ancient 2 off, the character's own 28 behind,
    // and the game left 2 s later at 51 % life; run4701 18:02:21-18:02:23, 2 January 2027.)
    private async Task LeadAsync(D2Dotnet.Automation.Movement.IMovement movement, Point to, Point them, CancellationToken cancellationToken)
    {
        if (_player.Player().Position is var at && at.DistanceTo(them) > LookFirst + RaiserBeside && to.DistanceTo(them) < LookFirst && _grid.GridHere().NearestWalkable(Toward(them, at, LookFirst), RaiserBeside) is { } before)
            to = before;
        await movement.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(to) { CastTo = to, Quick = true }, cancellationToken).ConfigureAwait(false);
    }

    // The point <paramref name="off"/> from <paramref name="from"/> on the way to <paramref name="to"/>.
    private static Point Toward(Point from, Point to, int off)
    {
        var length = from.DistanceTo(to);
        return length <= off ? to : new Point(from.X + (int)Math.Round((to.X - from.X) * off / length), from.Y + (int)Math.Round((to.Y - from.Y) * off / length));
    }

    /// <summary>The way the character walks now (<see cref="Movement.WalkMobility.Route"/>): got clear of monsters farther along it where there is such a spot; null: any spot.</summary>
    public Func<IReadOnlyList<Point>>? Way { get; init; }

    // A way this short is as good as walked.
    private const int NoWayLeft = 10;

    // Whether a spot is nearer the end of the way walked than the character is; null with no way to go on.
    private Func<Point, bool>? Onward(MainPlayer player) =>
        _walk.Travelling && Way?.Invoke() is { Count: > 0 } way && way[^1] is var end && end.DistanceTo(player.Position) is > NoWayLeft and var left ? p => end.DistanceTo(p) < left : null;

    /// <summary>Where the line of getting clear goes.</summary>
    public Microsoft.Extensions.Logging.ILogger? Logger { get; init; }

    /// <summary>Whether those none of the character's skills hurt are led off here (<see cref="LeadOff"/>): their dead mercenary is not brought back for them, nor a living one waited for. Null: never.</summary>
    // (In the Chaos Sanctuary the seals are cleared by leading them off, and only a seal boss needs the mercenary: for each Doom Knight met without them they were called
    // for all the same, 11,000 to 18,000 gold and minutes of farming a time, dead again within a minute, six times in an hour; run4045-4049, 25 December 2026.)
    public Func<bool>? LedOffHere { get; init; }

    /// <summary>Why the character goes to town for their dead mercenary (<c>MercenaryService.BringBackAgainstImmunes</c>); null: never for this.</summary>
    public Func<string?>? BringBack { get; init; }

    // Had to get clear of them before, within this: they are in the way, not passed by.
    private static readonly TimeSpan InTheWay = TimeSpan.FromSeconds(30);
    private DateTimeOffset _gotClearAt = DateTimeOffset.MinValue;

    private bool InTheWayAgain()
    {
        if (Clock is not { } clock)
            return false;
        var now = clock.Time.GetUtcNow();
        var again = now - _gotClearAt <= InTheWay;
        _gotClearAt = now;
        return again;
    }

    // Close enough to hit them: a melee monster's reach and a step more (the pack's own measure).
    private const int ImmuneClose = OutOfThePack.Close;

    private async Task<bool> GetClearOfImmunesAsync(MainPlayer player, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        // (Only of those worth a stop: on the way somewhere with the mana to hop on, the next hop takes the character past them. Radament's
        // Lair, its Burning Dead mages immune to fire: a hop on, a hop back to get clear, and on again, until the mana was out and the
        // character stood among fourteen, driven out three times; run4015 18:36:30-18:36:59 and 18:38:53-18:39:12, 24 December 2026.)
        // (Nor of Act IV's trapped souls, which nothing hurts: clear of three of them twice in the Outer Steppes, and home for the mercenary, 37,800 gold, dead two minutes later;
        // run4585 11:28:01-11:30:20, 31 December 2026.)
        if (Movement is not { } movement || player.Area.IsTown()
            || _monsters.Enemies(player.Position, ImmuneClose).Count(m => !MonsterQueries.InTheWall(m) && _monsters.IsImmune(player, m) && worth?.Invoke(m) != false) is not (> 0 and var immunes))
            return false;
        var kinds = _monsters.Enemies(player.Position, ImmuneClose).Where(m => !MonsterQueries.InTheWall(m) && _monsters.IsImmune(player, m)).GroupBy(m => m.Class).Select(g => $"{g.Count()} {g.Key}").ToList();
        // (Nor of a few that take nothing off the character: past them and on. One swarm of Black Locusts followed Thornwyn through the Maggot Lair, seven times 20
        // steps back from it in 25 s at 100 % life, and the way on begun anew each time; run4328 08:43:10-08:43:35, 28 December 2026.)
        if (immunes < OutOfThePack.Pack && !IsStruck(player))
            return false;
        // (The dead among them blown up first, also with no mercenary to leave them to: a Death Sentry shoots on while the character gets clear.
        // A Sand Maggot Young lay among five Scarabs, and none was laid; run4423 11:52:42, 29 December 2026.)
        await BlowUpTheDeadAsync(player, cancellationToken).ConfigureAwait(false);
        // (Said only with such a one near: the panel said it over Fetishes a Fire Ball had just killed, each time a fight was over.)
        await Steps.MarkAsync("getting clear of monsters their skills cannot hurt", cancellationToken).ConfigureAwait(false);
        var near = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).ToList();
        var grid = _grid.GridHere();
        // (On foot, only a spot with a way to it that stays about as near: not one across a ravine.)
        var at = player.Position;
        const int hop = OutOfThePack.Reach;
        var walked = movement.Can(D2Dotnet.Automation.Movement.MobilityKind.Blink, new D2Dotnet.Automation.Movement.MoveContext(player)) ? null
            // (Nor behind them: 15 past seven Scarabs in a lane of the Maggot Lair, walked into them and stalled, 84 % to 57 % of the character's life in 3 s; run4428
            // 12:58:10-12:58:13, 29 December 2026.)
            : grid.ReachablePast(at, near.Select(m => m.Position), new Rect(at.X - hop, at.Y - hop, 2 * hop + 1, 2 * hop + 1));
        Func<Point, bool>? reached = walked is null ? null : walked.Contains;
        // (On along the way first: five times clear of thirty Sand Warriors across the Far Oasis, to and fro by the way in, 100 % to 59 % of the character's life in 25 s and
        // no nearer the Maggot Lair; run4427 12:38:36-12:38:54, 29 December 2026.)
        var on = Onward(player);
        var reach = Reach?.For(player) ?? RangedPositioning.CastRange;
        if (((on is null ? null : OutOfThePack.LandingAhead(grid, player, near, _monsters, p => on(p) && reached?.Invoke(p) != false, reach: reach))
             ?? OutOfThePack.LandingAhead(grid, player, near, _monsters, reached, reach: reach)
             ?? OutOfThePack.LandingAhead(grid, player, near, _monsters, reached, clear: ImmuneClose)) is not { } to)
            return false;
        await movement.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true }, cancellationToken).ConfigureAwait(false);
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Got clear of {near.Count} monsters, the near ones immune to their skills ({string.Join(", ", kinds)}; life {player.LifePercent}%): to {to}, {near.Min(e => e.Position.DistanceTo(to)):0} from the nearest.");
        return true;
    }


    // How many fights, with a hop between two, one that comes to blow up at them gets in one go.
    private const int MostBurstFights = 6;

    // The search for a fight over which its parts are logged: a diagnostic's threshold, not a timing of the game.
    private const long SlowSearch = 150;

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first (shamans, nests, Blood
    /// Raven: what makes more monsters), from a little further; then those a missile can reach in a straight line, then
    /// the others the player can walk to within twice the range.
    /// </summary>
    public async Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => FightNearbyCoreAsync(range, worth, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    // So near one left alone is told of, and how often at the most.
    private const int LeftBeside = 4;
    private static readonly TimeSpan LeftToldEvery = TimeSpan.FromSeconds(3);
    private DateTimeOffset _leftTold = DateTimeOffset.MinValue;

    // Why one that stands beside the character is not fought. (A Sand Warrior two off in a tunnel of the Maggot Lair, "cleared from here" 60 times in 95 s with not a cast at it, 100 %
    // to 38 % of the character's life; run4638 01:16:58-01:18:34, 2 January 2027.)
    private void TellWhyLeft(MainPlayer player, List<Monster> read, Func<Monster, string> why)
    {
        if (Clock is not { } clock || clock.Time.GetUtcNow() is var now && now - _leftTold < LeftToldEvery
            || read.Where(m => m.Position.DistanceTo(player.Position) <= LeftBeside).ToList() is not { Count: > 0 } beside)
            return;
        _leftTold = now;
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            $"Left alone beside them: {string.Join(", ", beside.Take(4).Select(m => $"{m.Class} {m.Id.Value} ({why(m)})"))}.");
    }

    private async Task FightNearbyCoreAsync(int range, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        using var fighting = Hunt?.Doing(D2Dotnet.Automation.Survival.HuntWork.Fighting);
        var skipped = new HashSet<UnitId>();
        var raisers = new Dictionary<UnitId, int>(); // the fights with each that raises the others
        var bursting = new Dictionary<UnitId, int>(); // and with each that is on the run to blow up at them
        // (After champions and chests alone, a fight nobody chose the monsters of is with those.)
        if (worth is null && Engagement is { Purpose: FieldPurpose.Prizes } prizes)
            worth = prizes.Choosing(_player.Player, ThreatTracker.FightRange, TimeProvider.System);
        // (Nor one that never leaves its spot, for a character who hops past it.)
        // (The character read once for each look, not for each monster: a reading runs a whole beat with its guards, 7 to 13 ms, 0.3 to 0.4 s of looking for a fight in a pack of 35;
        // run4245 10:44-10:52, 27 December 2026.)
        var asked = worth;
        MainPlayer? looking = null;
        worth = m => asked?.Invoke(m) != false && !_monsters.HoppedPast(looking ??= _player.Player(), m);
        while (true)
        {
            await Steps.MarkAsync("looking for a fight", cancellationToken).ConfigureAwait(false);
            if (Leave?.Now == true)
            {
                TellWhyLeft(_player.Player(), _monsters.Enemies(_player.Player().Position, LeftBeside).ToList(), _ => "fights are left for the way on");
                return;
            }

            // (No leaving on what a monster is foreseen to do: the user, 17 December 2026, "we should never chicken out just
            // based on predictions". A lightning-enchanted Night Lord 14 away, foreseen at 60% of their life, ended six tries at
            // the High Council. The character leaves on what is taken from them, by the survival watch.)
            // (Where the search's time goes, logged when over 150 ms: "looking for a fight" stood 400 to 800 ms in idles of
            // 1 to 3 s with no wait named, run3536.)
            var search = System.Diagnostics.Stopwatch.StartNew();
            var laps = new List<string>();
            void Lap(string part) => laps.Add($"{part} {search.ElapsedMilliseconds} ms");
            var player = looking = _player.Player();
            var grid = _grid.GridHere();
            Lap("the grid");
            // (One on the run to blow up at them is shot on its way, from as far as the character sees it.)
            var coming = _monsters.ComingToBurst(player.Position).Select(m => m.Id).ToHashSet();
            Lap("those coming to blow up");
            // (One that goes first, a summoner or one that curses them, from as far as SummonerPriority leaves a fight for it, whatever
            // the fight's range and whatever it is worth: else the fight was left for one the next pick could not see, again and
            // again, six Doom Knights in 2 s with not a shot, the Chaos Sanctuary, run3585 22:31:05-22:31:07.)
            var firstFrom = Math.Max(range, ThreatTracker.FightRange) + MonsterQueries.SummonerReach;
            // (From beyond the fight's range only one the character can shoot, as SummonerPriority has it: from here, or a hop away.)
            bool ShotAt(Monster m) => Raisers?.Reaches(player, m, grid) == true;
            bool GoesFirst(Monster m) => _monsters.KillFirstRank(m) > 0 && player.Position.DistanceTo(m.Position) is var off
                && (off <= range || off <= firstFrom && (Raisers is null || ShotAt(m)));
            var read = _monsters.Enemies(player.Position, Math.Max(firstFrom, coming.Count > 0 ? MonsterQueries.BurstComesFrom : 0)).ToList();
            Lap($"{read.Count} read");
            if (Vain is { } vain && Clock is { } timed && !player.Area.IsTown()
                && vain.Look(timed.Time.GetUtcNow(), player.Experience, read.Where(m => m.Position.DistanceTo(player.Position) <= StandInVain.Beside && !_monsters.IsImmune(player, m)).ToList()))
                throw new NeedTownException(vain.Why!) { ForOwnLife = true };
            var inRange = read.Where(m => !skipped.Contains(m.Id) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(player, m) && (player.Position.DistanceTo(m.Position) <= range || coming.Contains(m.Id)
                || GoesFirst(m))).ToList();
            Lap($"{inRange.Count} in range");
            var hurt = inRange.Where(m => !_monsters.IsImmune(player, m)).ToList();
            Lap($"{hurt.Count} the character can hurt");
            // (First of those worth fighting, that is: with none of them left there is nothing it raises that matters, and no fight to go on with. Passing
            // through the Maggot Lair, the landing long clear, the character hopped from one maggot to the next and to an egg 21 off for 84 s, until
            // the mana was gone; run4196 00:10:11-00:11:36, 27 December 2026.)
            var worthIt = hurt.Where(m => worth?.Invoke(m) != false).Select(m => m.Id).ToHashSet();
            var enemies = worthIt.Count == 0 ? [] : hurt.Where(m => worthIt.Contains(m.Id) || GoesFirst(m)).ToList();
            Lap($"{enemies.Count} worth it");
            var target = _selector.Next(player, grid, enemies);
            // (Behind walls and far round, or no way at all: left, and the next of the same look chosen. Each look begun again for the next one, eight to twelve of the
            // High Council turned down one after another took 1.7 and 1.9 s, no spell cast while they came; run4223 05:46:47-05:46:52, 27 December 2026.)
            while (target is { } far && !ThreatTracker.InReach(grid, player.Position, far.Position, RangedPositioning.MissileHalfWidth)
                   && !coming.Contains(far.Id) && !(_monsters.KillFirstRank(far) > 0 && ShotAt(far)))
            {
                skipped.Add(far.Id);
                enemies.RemoveAll(m => m.Id == far.Id);
                target = enemies.Any(m => worthIt.Contains(m.Id)) ? _selector.Next(player, grid, enemies) : null;
            }

            // (One given up on that strikes the character, and nobody else to fight: fought again, not stood beside. A Dark Lord, given up on for a minute, took the
            // character from 76 % to 47 % in 17 s, no cast at it, and drove them home; run4283 23:22:47-23:23:04, 27 December 2026.)
            if (target is null && StruckBy(player, grid, read.Where(m => !skipped.Contains(m.Id) && worth(m))) is { } striking)
            {
                CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
                    $"{striking.Class} {striking.Id.Value} was given up on, but takes life off the character and there is nobody else to fight: fought again.");
                target = striking;
            }

            Lap("the target chosen");
            if (search.ElapsedMilliseconds > SlowSearch)
                CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Slow: looking for a fight took {search.ElapsedMilliseconds} ms: {string.Join(", ", laps)} (from the start).");
            if (target is null)
            {
                TellWhyLeft(player, read, m => skipped.Contains(m.Id) ? "fought already, or out of reach" : _blacklist.GivenUp(m.Id) ? _blacklist.WhyGivenUp(m.Id)
                    : _blacklist.Hopeless(player, m) ? "its kind left alone here" : _monsters.IsImmune(player, m) ? "takes no harm" : asked?.Invoke(m) == false ? "not asked for"
                    : worth(m) ? "not chosen" : "hopped past");
                // Left alone, one none of their skills hurt, with nobody to kill it: their mercenary is needed back.
                var ledOff = LedOffHere?.Invoke() == true;
                if (!ledOff && Mercenary is { MercenaryDead: true, NeededAgainstImmunes: false } them
                    && _monsters.Enemies(player.Position, range).Any(m => !MonsterQueries.InTheWall(m) && _monsters.IsImmuneAnywhere(player, m) && worth?.Invoke(m) != false))
                    them.NeededAgainstImmunes = true;

                // One of them that raises the dead gets nothing to raise.
                if (Blasts is { } deny && await deny.DenyTheRaisersAsync(player, cancellationToken).ConfigureAwait(false))
                    continue;

                // And not stood among them: they hit them while nothing of theirs hurts them.
                // (In the way again and again, and their mercenary dead: to town for them. Witch Doctor Endugu's pack, fire enchanted,
                // stood at Khalim's Brain; Thornwyn, all of whose skills are fire, got clear of them 20 times in 70 s, was stuck
                // three times and left the game, run3863 18:25:06-18:26:15, 22 December 2026.)
                if (await GetClearOfImmunesAsync(player, worth, cancellationToken).ConfigureAwait(false) && !ledOff && InTheWayAgain()
                    && Mercenary is { MercenaryDead: true } fallen)
                {
                    fallen.HoldsTheWay = true;
                    if (BringBack?.Invoke() is { } why)
                        throw new NeedTownException($"{why}; none of their skills hurts what is in the way");
                }

                // And left to their mercenary to kill, not walked away from (a level to clear is never cleared so).
                // (Nor waited for where they are led off: 40 s for one Doom Knight, at 90 % at the end, run4049 01:45:52-01:46:32, 25 December 2026.)
                if (!ledOff && await LeaveImmunesToOwnMercenary(range, worth, skipped, cancellationToken).ConfigureAwait(false))
                    continue;
                return;
            }

            // (Its own task of the tree, "fighting the Flayer", a mark before each round.)
            using (Hunt?.Fight(target))
                await _bus.InvokeAsync(new Combat.FightMonster(target.Id, Seconds: _monsters.IsSummoner(target) || target.Type is not (MonsterType.Normal or MonsterType.Minion) ? 30 : 12), cancellationToken).ConfigureAwait(false);
            if (Hunt is { On: true } hunt && !_monsters.Enemies(_player.Player().Position, 80).Any(m => m.Id == target.Id))
                hunt.Killed(target);
            // One that raises the others stays the first to fight: a hop out of the pack ended their fight with an Unraveler,
            // it was not picked again, and every other fight was left for it at once, ten of them in a second. After three
            // it is let be for a while, by the fights with the others too.
            // (And every other a fight is left for, by the same rank as SummonerPriority: an Oblivion Knight hopped away from without a shot was
            // not picked again, five Venom Lords' fights were left for it in 0.6 s with nothing cast, and the way went on into the pack: 87 % to
            // 41 %, out of the game, the Chaos Sanctuary, run4034 22:44:29, 24 December 2026.)
            if (_monsters.KillFirstRank(target) > 0 && !_blacklist.GivenUp(target.Id))
            {
                raisers[target.Id] = raisers.GetValueOrDefault(target.Id) + 1;
                if (raisers[target.Id] < 3)
                    continue;
                _blacklist.GiveUp(target.Id, TimeSpan.FromSeconds(10));
            }

            // Hopped away from one that blows up, it still comes: shot at again from there, not left to arrive.
            if (coming.Contains(target.Id) && _monsters.ComingToBurst(_player.Player().Position).Any(m => m.Id == target.Id)
                && (bursting[target.Id] = bursting.GetValueOrDefault(target.Id) + 1) < MostBurstFights)
                continue;

            skipped.Add(target.Id); // one fight each per round: one that ended at once ("no way to it") is not picked again
        }
    }
}
