using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Several that shoot from afar with a clear line to them while their life goes: a few steps to a spot behind a wall that most
/// of their lines do not reach, and the fight from there, at those that come round it one by one. One alone that hits hard from afar is
/// hidden from as well, by a character whose traps fight on meanwhile.
/// </summary>
/// <remarks>
/// For every class: what a player does against a pack of archers or casters, "break their line of sight and let them come to
/// you round the corner" (the levelling guides' advice against Act 2's Burning Dead Archers and Act 3's Fetish shamans). Who
/// shoots is the game's: its missile or ranged attack in monstats (<see cref="MonsterStrength"/>). (On the way to Radament,
/// ten Burning Dead Archers took Sereth, an Amazon, from 100 % to 64 % in a second in the open of the Sewers; the character was driven
/// out four times in eight minutes, run3736-3737 22:09-22:16, 20 December 2026.)
/// </remarks>
public sealed class TakeCover : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>From how many shooters with a clear line to them the character takes cover.</summary>
    public const int Shooters = Combat.Shooters.Many;

    /// <summary>How far the character goes for cover: a few steps, in a straight walk.</summary>
    public const int Within = 10;

    /// <summary>How long the character holds the cover, waiting for them to come round, before the fight goes on as before.</summary>
    public static readonly TimeSpan Holds = TimeSpan.FromSeconds(5);

    // Their life fallen by this many points within Over, or below Low: the character is losing, and cover is worth the steps.
    internal const int Fallen = 15;

    // Fallen by this many within Over, two that shoot are as many as three, and as five for a corner farther off.
    // (Two or three of a unique Dark Archer's pack in line at a time, their curse on Osmund and each arrow a fifth of the life: five seconds stood in one spot of the tower, two steps
    // from a wall with the doorway beside it, 92 % to 56 % in a second, two rejuvenation potions, and dead; run4562 02:32:47-02:32:52, 31 December 2026.)
    private const int FallenHard = 30, FewWhenHurt = 2;
    private const int Low = 60;
    private static readonly TimeSpan Over = TimeSpan.FromSeconds(3);

    // Not again within Between, and no spot with an enemy nearer than Clear (a melee one would be on them at once).
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(6);
    private const int Clear = 4;

    // What the character waits for in cover between two looks: a few frames.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(200);

    private readonly MonsterQueries _monsters;
    private readonly Combat.Shooters _shooters;
    private readonly IMovement _movement;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;
    private Point _spot;
    private bool _healing, _fromOne, _beyond;
    private int _from = Shooters; // (how many in line with them the cover was taken from)
    private DateTime _until = DateTime.MinValue, _last = DateTime.MinValue;

    /// <summary>Takes cover through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about them.</param>
    /// <param name="strength">Which of them shoot (monstats).</param>
    /// <param name="data">The levels' monster levels.</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="movement">The few steps.</param>
    /// <param name="clock">The time between covers, and the waits in one.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public TakeCover(MonsterQueries monsters, MonsterStrength strength, GameDatabase data, IActMap acts, IMovement movement, IGameClock clock,
        IActivityReporter reporter, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(strength);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _shooters, _movement, _clock, _reporter) = (monsters, new Combat.Shooters(strength, data, acts), movement, clock, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Their life as the character has really lost it of late (null: only their life below 60 % says the character is losing).</summary>
    public VitalsHistory? Vitals { get; init; }

    /// <summary>The monsters given up on: none of them ends a wait in cover (null: none known).</summary>
    public TargetBlacklist? Blacklist { get; init; }

    /// <summary>Who is fought first: one it passes over for now ends no wait in cover (null: every one in sight does).</summary>
    public SummonersFirstSelector? Selector { get; init; }

    /// <summary>Whether the character's traps fight on their own, so no cast is missed by walking (none: no one's do).</summary>
    // (Kessra waited 2.2 s by five traps in the line of five Bone Mages, no wall near: 67 % to 38 % of their life, and out of the game;
    // run4102 16:56:40-16:56:44, 25 December 2026.)
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <summary>Their style: one who fights at arm's length stays with those that strike beside them (null: always behind the wall).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <summary>Whether the character can blink to a spot now, clear of fire: out of their lines where no wall is near enough on foot (null: on foot only).</summary>
    // (Ten Bone Archers in the open of the Jail in Hell, "No cover within 10": the mercenary dead in 3 s and the character from 74 % to 15 % in 1.5 s, and out
    // of the game; run4222 05:40:53-05:41:01, 27 December 2026.)
    public Func<MainPlayer, Point, bool>? Blinks { get; init; }

    /// <summary>The walk round a corner farther off, to where a straight one does not lead; ended after a time (null: no farther than a straight walk).</summary>
    // (Eight Dark Archers in the open of the tower, "No cover within 10" twice in 8 s, no Teleport, a Tornado's reach of 7: from 81 % to 47 % through two full
    // rejuvenations, and out of the game; run4319 06:32:28-06:32:46, 28 December 2026.)
    public Func<MapGrid, Point, CancellationToken, Task>? Walk { get; init; }

    // Round a corner farther off: from this many that see the character on, with life for the way, and this many steps at the most (some two seconds' run).
    private const int ManyMore = 5, LifeForTheWay = 45, Farther = 24;

    /// <summary>
    /// The way to the nearest spot within <see cref="Farther"/> steps that at most one of <paramref name="shooters"/> has a clear line to, and at most a third of those who see the
    /// character now, with no enemy of <paramref name="near"/> within 4 of it or within 3 of the way; null when there is none.
    /// </summary>
    internal static IReadOnlyList<Point>? RoundACorner(MapGrid grid, Point character, IReadOnlyCollection<Monster> shooters, IReadOnlyCollection<Monster> near)
    {
        var most = Math.Min(1, shooters.Count(m => grid.IsLineClear(m.Position, character)) / 3);
        bool Hidden(Point at) => near.All(m => m.Position.DistanceTo(at) >= Clear) && shooters.Where(m => grid.IsLineClear(m.Position, at)).Take(most + 1).Count() <= most;
        return grid.FindPathTo(character, Hidden, Farther) is { Count: > 1 } way && way.Count - 1 <= Farther
            // (One at arm's length already is no reason to stay: the way must not lead by another.)
            && way.Skip(2).All(at => near.All(m => m.Position.DistanceTo(at) >= Clear - 1 || m.Position.DistanceTo(character) < Clear)) ? way : null;
    }

    /// <summary>Whether <paramref name="player"/> stands in cover taken a moment ago, and held still.</summary>
    /// <param name="player">Them.</param>
    public bool IsIn(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _clock.Time.GetUtcNow().UtcDateTime < _until && player.Position.DistanceTo(_spot) <= 3;
    }

    /// <inheritdoc/>
    public int Order => 1060;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        if (player.Area.IsTown())
            return TacticResult.Pass;
        var now = _clock.Time.GetUtcNow().UtcDateTime;
        var grid = context.Grid;
        if (IsIn(player))
            return await InCoverAsync(context, grid, cancellationToken).ConfigureAwait(false);

        var trapsWork = TrapsWork?.Invoke(player, context.Target) == true;
        if (now - _last < Between && !trapsWork || player.LifePercent is not { } life || !Losing(now, life))
            return TacticResult.Pass;
        var shooters = Shooting(player).ToList();
        var seeing = shooters.Where(m => grid.IsLineClear(m.Position, player.Position)).ToList();
        // One alone whose blow is a hard one drives them behind a wall too, where the traps go on without them.
        // (Madawc's axes from 13 and 17 off: 195 and 305 of their 1,219 life in one throw each, Korlic down to 16 % under the traps, and out of the game; run4543
        // 20:54:05-20:54:08, 30 December 2026.)
        var hard = Lost(now, life) >= FallenHard;
        var many = hard ? FewWhenHurt : Shooters;
        var one = seeing.Count < many;
        // (Or where the character's own spells do not reach it: no cast is missed, and it comes round after them. A Burning Soul 29 off, two bolts of 18 % each in a second, the Groper
        // in reach shot at meanwhile, and out of the game; run4586 12:00:09-12:00:11, 31 December 2026.)
        bool Beyond(Monster m) => m.Position.DistanceTo(player.Position) > context.Reach;
        if (one && (now - _last < Between || !seeing.Exists(m => (trapsWork || Beyond(m)) && _monsters.ShootsHard(player, m))))
            return TacticResult.Pass;
        var near = _monsters.Enemies(player.Position, Within + Clear).ToList();
        if (Profiles?.For(player).Style.FightsFromAfar == false
            && ComeAlong(player.Position, [.. near.Where(m => !_monsters.IsImmune(player, m) && !_shooters.Shoots(m, player.Area))]))
            return TacticResult.Pass;
        // Two or more that strike beside the character and are as fast as they are come along behind any wall, and strike all the way there: no steps for it, only a hop.
        // (Three Infidels at 2 to 4, the character chilled, four seconds "walking to a corner to stand behind" from the archers, not a shot, 85 % to 34 % life, and out of the game; run4604
        // 17:03:50-17:03:54, 31 December 2026. In 160 runs all four such walks with one or two at arm's length ended in flight, of those with nobody there 10 of 59.)
        var along = ComeAlong(player.Position, [.. near.Where(m => !_shooters.Shoots(m, player.Area) && _monsters.IsAsFast(m, player))]);
        // One who has to come close to cast, with one in reach they can hurt: the way out of the line gives up that shot, and those near come along.
        // (Sixteen steps round a corner in 2.2 s from five of the High Council with one in a Tornado's reach, three seeing them again as they stood there;
        // run4357 15:53:00-15:53:02, 28 December 2026.)
        if (CastReach.FromCloseBy(context.Reach) && near.Any(m => m.Position.DistanceTo(player.Position) <= context.Reach && !_monsters.IsImmune(player, m)
                && grid.IsLineClear(player.Position, m.Position)))
            return TacticResult.Pass;
        if ((along ? null : Spot(grid, player.Position, shooters, near)) is not { } cover)
        {
            if (Blinks is { } blinks && Landing(grid, player.Position, shooters, _monsters.Enemies(player.Position, Hop + Off).ToList(), to => blinks(player, to)) is { } landing)
            {
                await Steps.MarkAsync($"a hop out of the line of {seeing.Count} shooting at them", cancellationToken).ConfigureAwait(false);
                if (await _movement.MoveAsync(new MoveRequest(landing.At) { CastTo = landing.At, Fleeing = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink)
                {
                    CombatLog.Line(_logger, $"Hopped out of the line of {seeing.Count} shooting at them ({life}% life), {player.Position.DistanceTo(landing.At):F1} off "
                        + $"to where {landing.Seen} of them see; staying there until healed, {Holds.TotalSeconds:F0} s at most.");
                    (_spot, _last) = (landing.At, now);
                    (_until, _healing, _fromOne, _from) = (_clock.Time.GetUtcNow().UtcDateTime + Holds, true, false, many);
                    return TacticResult.Handled;
                }
            }

            // (Not from one alone: Madawc throws as far, and three times ten steps back over the open took the character 31 off, the traps left behind and none laid where Korlic and
            // Talic came after them; Korlic at 85 % and out of the game after 10 s; run4547 21:57:19-21:57:26, 30 December 2026.)
            if (trapsWork && !one && Back(grid, player.Position, seeing, near) is { } back)
            {
                await Steps.MarkAsync($"back from {seeing.Count} shooting at them while the traps work", cancellationToken).ConfigureAwait(false);
                await _movement.MoveAsync(new MoveRequest(back) { Quick = true, Straight = true, OnFootFirst = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
                CombatLog.Line(_logger, $"Back from {seeing.Count} shooting at them while the traps work ({life}% life): to a spot {player.Position.DistanceTo(back):F1} off, "
                    + $"{seeing.Min(m => m.Position.DistanceTo(back)):F1} from the nearest.");
                return TacticResult.Handled;
            }

            if (!along && Walk is { } walk && seeing.Count >= (hard ? FewWhenHurt : ManyMore) && life >= LifeForTheWay && RoundACorner(grid, player.Position, shooters, near) is { } way)
            {
                await Steps.MarkAsync($"round a corner, out of the line of {seeing.Count} shooting at them", cancellationToken).ConfigureAwait(false);
                await walk(grid, way[^1], cancellationToken).ConfigureAwait(false);
                (_spot, _last, _healing, _fromOne, _from) = (way[^1], now, false, false, many);
                _until = _clock.Time.GetUtcNow().UtcDateTime + Holds;
                CombatLog.Line(_logger, $"Went round a corner from {seeing.Count} shooting at them ({life}% life), {way.Count - 1} steps in {(_clock.Time.GetUtcNow().UtcDateTime - now).TotalSeconds:F1} s; "
                    + $"holding it {Holds.TotalSeconds:F0} s.");
                return TacticResult.Handled;
            }

            _last = now;
            CombatLog.Line(_logger, along ? $"No steps to cover from the {seeing.Count} shooting at them ({life}% life): those that strike beside them would come along."
                : $"No cover within {Within} from the {seeing.Count} shooting at them ({life}% life).");
            return TacticResult.Pass;
        }

        (_spot, _until, _last, _healing, _fromOne, _from) = (cover.At, now + Holds, now, false, one, one ? Shooters : many);
        _beyond = one && !trapsWork;
        await Steps.MarkAsync($"behind a wall, out of the line of {seeing.Count} shooting at them", cancellationToken).ConfigureAwait(false);
        await _movement.MoveAsync(new MoveRequest(cover.At) { Quick = true, Straight = true, OnFootFirst = true, OnTheSpot = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        CombatLog.Line(_logger, $"Took cover: {seeing.Count} shooting at them ({life}% life), to a spot {player.Position.DistanceTo(cover.At):F1} off "
            + $"that {cover.Seen} of them see; holding it {Holds.TotalSeconds:F0} s.");
        _until = _clock.Time.GetUtcNow().UtcDateTime + Holds;
        return TacticResult.Handled;
    }

    /// <summary>
    /// Whether two or more of those that strike, at <paramref name="strikers"/>, are at arm's length or a step off: round the corner they are still
    /// there, and for one who fights at arm's length the steps are blows taken with none given back.
    /// </summary>
    // (Seven off to a wall, out of the line of five Bone Mages and Vipers' charges, with four Claw Vipers striking at 2 to 5: 78 % to 54 %, no hammer
    // thrown, and home by portal; run4143 04:02:40-42, 26 December 2026.)
    internal static bool ComeAlong(Point character, IReadOnlyCollection<Monster> strikers) =>
        strikers.Count(m => m.Position.DistanceTo(character) <= BesideThem) >= 2;

    private const int BesideThem = 5;

    // In cover: the target in their line is shot; another in their line and reach makes the fight its; else the character waits for one to
    // come round, out of the open (the next tactics would walk them back into their lines).
    private async ValueTask<TacticResult> InCoverAsync(FightContext context, MapGrid grid, CancellationToken cancellationToken)
    {
        var player = context.Player;
        // (Hopped out only to heal: they do not come after the character, who goes back to them once healed.)
        if (_healing && player.LifePercent >= Healed)
        {
            _until = DateTime.MinValue;
            return TacticResult.Pass;
        }

        if (grid.IsLineClear(player.Position, context.Target.Position) && player.Position.DistanceTo(context.Target.Position) <= context.Reach)
            return TacticResult.Pass;
        // (One close is the fight's own: a melee one round the corner is met by the tactics after this one.)
        if (_monsters.Enemies(player.Position, Clear).Any())
            return TacticResult.Pass;
        // (From one alone the character hides while the traps shoot: with those spent, or the one's line to them clear again, there is nothing to stay for.)
        if (_fromOne && (!_beyond && TrapsWork?.Invoke(player, context.Target) != true
                || Shooting(player).Any(m => grid.IsLineClear(m.Position, player.Position) && _monsters.ShootsHard(player, m))))
        {
            _until = DateTime.MinValue;
            return TacticResult.Pass;
        }

        // Seen again by as many as send them into cover: they came round, or the steps ended short of it. No cover any more, and no waiting under their shots.
        // (Five Horror Archers in the Palace Cellar of Hell, "round a corner" 3 steps off in 0.1 s and in the open all the same: 3 s stood there, 85 % to 45 % life, and out of
        // the game; run4331 09:44:26-09:44:30, 28 December 2026.)
        if (IsBroken(grid, player.Position, [.. Shooting(player)], _from))
        {
            _until = DateTime.MinValue;
            CombatLog.Line(_logger, $"No cover any more, {_from} or more that shoot see them again ({player.LifePercent}% life): fighting on.");
            return TacticResult.Pass;
        }

        // (Only one the fight would take: with three Dark Lords given up on in sight, the fourth, out of sight, was taken and left eight times in a second,
        // not a shot; run4282 23:03:25 and 23:03:41, 27 December 2026.)
        if (AnotherTarget.Instead(_monsters, Blacklist, player, context.Target, grid, context.Reach,
                AnotherTarget.RankOutOfReach(context.Session.KillFirst, player, Profiles, _movement, AnotherTarget.CrowdInReach(_monsters, player, context.Target, context.Reach)), Selector) is { } inSight)
        {
            context.Session.Another = inSight;
            return TacticResult.End("in cover: another is in sight");
        }

        await Steps.MarkAsync($"in cover, letting {context.Session.Said} come round", cancellationToken).ConfigureAwait(false);
        await _clock.DelayAsync(Look, "TakeCover.Wait", cancellationToken: cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }

    /// <summary>Whether so many of <paramref name="shooters"/> have a clear line to <paramref name="at"/> that it is no cover.</summary>
    internal static bool IsBroken(MapGrid grid, Point at, IReadOnlyCollection<Monster> shooters, int from = Shooters) =>
        shooters.Where(m => grid.IsLineClear(m.Position, at)).Take(from).Count() >= from;

    /// <summary>
    /// Where a hop takes <paramref name="player"/> out of the line of those that shoot at them; null when fewer than two do, or no landing is out of their sight.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="grid">The walls.</param>
    /// <param name="monsters">The enemies about them.</param>
    /// <param name="shoots">Which of them shoot.</param>
    /// <param name="blinks">Whether the hop reaches a spot, clear of fire.</param>
    public static Point? OutOfSight(MainPlayer player, MapGrid grid, MonsterQueries monsters, Func<Monster, bool> shoots, Func<Point, bool> blinks)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(shoots);
        ArgumentNullException.ThrowIfNull(blinks);
        var shooters = monsters.Enemies(player.Position, MonsterStrength.ShotReach).Where(shoots).ToList();
        return shooters.Count(m => grid.IsLineClear(m.Position, player.Position)) >= 2
            ? Landing(grid, player.Position, shooters, monsters.Enemies(player.Position, Hop + Off).ToList(), blinks)?.At : null;
    }

    private bool Losing(DateTime now, int life) =>
        life < Low || Lost(now, life) >= Fallen;

    private int Lost(DateTime now, int life) => (Vitals?.HighestWithin(now, Over, life) ?? life) - life;

    // How far off one that shoots is looked for: asked only while life goes, and a bolt flies farther than most shoot from (MonsterStrength.ShotReach). A Burning Soul's was seen in the
    // air 22 off, and the soul 29 off: run4586 12:00:09, 31 December 2026.
    private const int FarShots = 30;

    private IEnumerable<Monster> Shooting(MainPlayer player) =>
        _monsters.Enemies(player.Position, FarShots).Where(m => _shooters.Shoots(m, player.Area));

    // The spot within a straight walk of Within that is farthest from the nearest of those shooting, at least Gain farther than here: their
    // shots fly at where the character stood. None with an enemy within Clear.
    internal static Point? Back(MapGrid grid, Point character, IReadOnlyCollection<Monster> shooting, IReadOnlyCollection<Monster> near)
    {
        double Off(Point at) => shooting.Min(m => m.Position.DistanceTo(at));
        (Point At, double Off)? best = null;
        for (var dx = -Within; dx <= Within; dx++)
        {
            for (var dy = -Within; dy <= Within; dy++)
            {
                var at = new Point(character.X + dx, character.Y + dy);
                if (character.DistanceTo(at) > Within || !grid.IsWalkable(at) || Off(at) is var off && off <= (best?.Off ?? Off(character) + Gain)
                    || near.Any(m => m.Position.DistanceTo(at) < Clear) || !grid.IsWalkClear(character, at))
                    continue;
                best = (at, off);
            }
        }

        return best?.At;
    }

    private const int Gain = 3;

    // A hop's reach, how far from every enemy it lands at the least, and the life the character goes back to them with.
    private const int Hop = 24, Off = 9, Healed = 80;

    /// <summary>
    /// The landing within a hop that the fewest of <paramref name="shooters"/> reach (a clear line within their shots' reach), at most a third of those
    /// who see the character now and at most one, with no enemy of <paramref name="near"/> within 9; the farthest from them of two alike. Null when none.
    /// </summary>
    internal static (Point At, int Seen)? Landing(MapGrid grid, Point character, IReadOnlyCollection<Monster> shooters, IReadOnlyCollection<Monster> near, Func<Point, bool> blinks)
    {
        bool Sees(Monster m, Point at) => m.Position.DistanceTo(at) <= MonsterStrength.ShotReach && grid.IsLineClear(m.Position, at);
        var most = Math.Min(1, shooters.Count(m => Sees(m, character)) / 3);
        var landings = from x in Enumerable.Range(-Hop / 2, Hop + 1)
                       from y in Enumerable.Range(-Hop / 2, Hop + 1)
                       let at = new Point(character.X + 2 * x, character.Y + 2 * y)
                       where character.DistanceTo(at) is > Within / 2 and <= Hop && grid.IsWalkable(at)
                       let nearest = near.Count == 0 ? Hop : near.Min(m => m.Position.DistanceTo(at))
                       where nearest >= Off
                       let seen = shooters.Count(m => Sees(m, at))
                       where seen <= most
                       orderby seen, nearest descending
                       select (At: at, Seen: seen);
        return landings.Where(l => blinks(l.At)).Select(l => ((Point, int)?)l).FirstOrDefault();
    }

    /// <summary>
    /// The spot within <see cref="Within"/> that the fewest of <paramref name="shooters"/> have a clear line to, at most a third of
    /// those who see them now (and at most one), reached in a straight walk, with no enemy within 4; the nearer of two alike.
    /// Null when none.
    /// </summary>
    /// <param name="grid">The walls.</param>
    /// <param name="character">Where the character stands.</param>
    /// <param name="shooters">Those that shoot from afar.</param>
    /// <param name="near">Every enemy about.</param>
    public static (Point At, int Seen)? Spot(MapGrid grid, Point character, IReadOnlyCollection<Monster> shooters, IReadOnlyCollection<Monster> near)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(shooters);
        ArgumentNullException.ThrowIfNull(near);
        var seenNow = shooters.Count(m => grid.IsLineClear(m.Position, character));
        var most = Math.Min(1, seenNow / 3);
        (Point At, int Seen, double Score)? best = null;
        for (var dx = -Within; dx <= Within; dx++)
        {
            for (var dy = -Within; dy <= Within; dy++)
            {
                var at = new Point(character.X + dx, character.Y + dy);
                var off = character.DistanceTo(at);
                if (off < 2 || off > Within || !grid.IsWalkable(at) || near.Any(m => m.Position.DistanceTo(at) < Clear))
                    continue;
                var seen = shooters.Count(m => grid.IsLineClear(m.Position, at));
                if (seen > most || !grid.IsWalkClear(character, at))
                    continue;
                var score = seen + off / Within;
                if (best is null || score < best.Value.Score)
                    best = (at, seen, score);
            }
        }

        return best is { } found ? (found.At, found.Seen) : null;
    }
}
