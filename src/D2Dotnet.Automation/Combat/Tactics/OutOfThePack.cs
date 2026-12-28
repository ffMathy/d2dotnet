using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Data;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Three or more within 8 of them with a boss about, or four with their life going (not those that shoot from afar): a hop right out of them, the
/// farthest landing from them all, and the fight over, so that the next target is the first that comes after them.
/// </summary>
// (Izual's twelve guards in the Plains of Despair, 01:22:24 to 01:23:01 on 2026-12-14: sixteen off Izual at each hop and
// among their guards every time, their casts aimed past them at them: out at 29%, their mercenary dead, a potion a second. And at
// 01:35:43 the hop came with twelve on them already: their blows broke off two casts of it, dead from 69% in 3 s. So the hop
// goes while they are still on their way. But not at every turn: hopping at three within 12, the shooting Burning Souls
// among them, the character fired one shot in 12 s.)
// (One that blows up as it dies is out of a pack of its own: in the Durance of Hate four undead Stygian Dolls died beside them
// and took 58% of their life within a second, 2026-12-14, 10:30:03. The character shoots them from where the character lands.)
public sealed class OutOfThePack : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>How near the enemies count, and how many are a pack the character gets out of: their life going, no boss about.</summary>
    public const int Close = 8, Pack = 4;

    /// <summary>How many with a boss about (within 30).</summary>
    public const int PackByBoss = 3;

    // Between two hops: time for a few shots at what comes after them; with their life below Hurt, less.
    // From one that blows up as it dies at once again: whoever kills it beside them, the character is hit. (Durance of Hate, 14 December
    // 2026: the next two dolls came a second after a hop from others: 97% to 39% at 17:09:48, 81% to 10% at 17:10:48.)
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2.5), BetweenHurt = TimeSpan.FromSeconds(1), BetweenBlasts = TimeSpan.FromMilliseconds(300);
    private const int Hurt = 60;

    /// <summary>How far the character hops at most, and how far from every enemy the landing is at least.</summary>
    public const int Reach = 24, Clear = 13;

    private const int MostHops = 25;

    // Clear of a deadly crowd at least, when no landing is Clear: out of a melee monster's reach and a step more.
    internal const int DeadlyClear = 6;

    // One that blows up is shot while it is still far enough off, by when the shot lands, for the blast to miss them: a
    // running one closes what it runs in ShotTakes (the cast, 250 ms, and the flight). (Read
    // every 20 ms, Durance of Hate 1, 14 December 2026, 18:36:40: two dolls 8.6 and 9.9 off as the fight began, 5 and 6.4 as
    // the character clicked the Fire Ball, 2.2 and 5 as it hit: 791 life to 421.)
    private const double ShotTakes = 0.35;

    // From one still running up, the landing leaves time for the next shot: never a hop after a hop and no shot between.
    private const int ClearOfARunner = 19;

    private bool BlowsUpOnCharacter(Monster monster, double off) => BlowsUpOnCharacter(_monsters, monster, off, ShotTakes);

    /// <summary>
    /// True for one that blows up as it dies, <paramref name="off"/> away, whose blast can reach them within
    /// <paramref name="seconds"/>: what it runs in them counted.
    /// </summary>
    internal static bool BlowsUpOnCharacter(MonsterQueries monsters, Monster monster, double off, double seconds) => monsters.ExplodesOnDeath(monster)
        && off <= MonsterStrength.BlastReach + 1 + (MonsterQueries.OnTheMove(monster) ? monsters.Comes(monster, seconds) : 0);

    // Clear of one that blows up with a shot's time to spare; else out of its blast; else at least farther from it than here.
    // (With nothing 19 clear the character stood and shot: a doll 6.7 off, dead at 2.8 from them. Durance of Hate 1, 2026-12-14, 19:20:41.)
    private Point? ClearOfBlasts(MapGrid grid, Point at, IReadOnlyList<Point> enemies, Func<Point, bool>? reached, Func<Point, int?>? known, bool beside) =>
        (beside ? null : Landing(grid, at, enemies, reached, known, ClearOfARunner))
        ?? Landing(grid, at, enemies, reached, known)
        ?? Landing(grid, at, enemies, reached, null, Math.Max((int)MonsterStrength.BlastReach + 1, (int)Math.Ceiling(enemies.Min(e => e.DistanceTo(at))) + Farther));

    private const int Farther = 4;

    // The will-o'-wisps: their lightning reaches them wherever the character hops to.
    private static bool IsWisp(MonsterId kind) => kind.ToString().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')
        is "Gloam" or "SwampGhost" or "BurningSoul" or "BlackSoul";

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TeleportPlanner? _casts;
    private readonly WalkedGround? _walked;
    private DateTime _last = DateTime.MinValue;

    /// <summary>Hops out through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="movement">The hop (no walk: they are faster).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between two hops.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    /// <param name="walked">Where the character has been, if noted: a landing there before any other.</param>
    public OutOfThePack(MonsterQueries monsters, IMovement movement, IActivityReporter reporter, IGameClock clock, ILogger? logger = null, TeleportPlanner? casts = null,
        WalkedGround? walked = null)
    {
        (_casts, _walked) = (casts, walked);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _movement, _reporter, _time) = (monsters, movement, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// What the crowd round them takes a second, from the game's tables (null: only the counts above decide). A crowd that takes
    /// half of the life the character has in the time a hop out takes is left at once, their life full or not, before it is at work.
    /// </summary>
    // (The Chaos Sanctuary, run2739 06:37:38: 18 within 1 to 5, the pack's forecast 1080 a second against their 814 life, a
    // rejuvenation drunk at 57% and dead within the second. Every class: the forecast is theirs, their defence, block and resistances.)
    public IThreatAssessment? Threats { get; init; }

    /// <summary>How long a hop out of a crowd is taken to keep them under its blows: the cast, the break-offs, the landing.</summary>
    public static readonly TimeSpan HopOutTakes = TimeSpan.FromSeconds(1);

    private bool Deadly(MainPlayer player, IReadOnlyCollection<Monster> close) =>
        Threats is { } threats && close.Count > 0
        && threats.Assess(player, player.Position, close, ThreatStay.Fighting).LifePerSecond * HopOutTakes.TotalSeconds >= (player.GetStat(StatId.Life) ?? 0) / 2.0;

    /// <summary>What their potions give them a second (null: not counted, and a crowd is never left for outpacing them).</summary>
    public Func<MainPlayer, double>? Healing { get; init; }

    /// <summary>
    /// A crowd whose blows, less what their potions give back, would take all the life the character has within this long is left: before
    /// the survival rule has to take them out of the game.
    /// </summary>
    // (Runs 2777 to 2782, the Chaos Sanctuary: 20 game leaves at 30-50 % among Oblivion Knights and Doom Knights, cursed, 120 to
    // 230 a second lost against 23 to 40 healed: some 3 s of life left each time, and the character stood on among them. The guides:
    // keep away from the packs and fight them from range, Maxroll's "Meteor Sorceress", "Try not to be too close to your enemies".)
    public static readonly TimeSpan OutpacedWithin = TimeSpan.FromSeconds(5);

    /// <summary>True when what a crowd is forecast to take a second, less their potions' healing, empties their life within <see cref="OutpacedWithin"/>.</summary>
    internal static bool Outpaced(double lifePerSecond, double healing, int life) =>
        lifePerSecond - healing is var net && net > 0 && life / net < OutpacedWithin.TotalSeconds;

    /// <summary>
    /// The life the potions the character drinks at once give back (their belt's rejuvenation potions), counted with the life the character has when
    /// a crowd is weighed against their potions (null: none counted).
    /// </summary>
    // (The Ruined Temple, 17 December 2026, 15:41: five hops in 12 s at full life, "their potions outpaced" by a Super Healing
    // Potion's 31 a second, while the rejuvenation potions the character drank took them from 61% to 100% at once; each hop ended the fight,
    // and 30 monsters met, none killed, in six tries.)
    public Func<MainPlayer, double>? Reserve { get; init; }

    private bool Outpaced(MainPlayer player, IReadOnlyCollection<Monster> close) =>
        Threats is { } threats && Healing is { } healing && close.Count > 0
        && Outpaced(threats.Assess(player, player.Position, close, ThreatStay.Fighting).LifePerSecond, healing(player),
            (int)((player.GetStat(StatId.Life) ?? 0) + (Reserve?.Invoke(player) ?? 0)))
        && Losing(player);

    /// <summary>Their life as the character has really lost it of late (null: the forecast alone decides).</summary>
    public VitalsHistory? Vitals { get; init; }

    /// <summary>Told as the character has landed clear of them all, so that the watch on their life forgets what struck them there; null: not told.</summary>
    public Action? LandedClear { get; init; }

    // And what the character has really lost says so too: the life fallen from its highest of the last seconds, at that pace, gone within
    // twice OutpacedWithin. (The Chaos Sanctuary's door, run3594 23:45:39-23:46:18: ten hops in 40 s, "their potions outpaced",
    // at 74 to 86 % life all along; each ended a fight with a Pit Lord half dead, and none was killed.)
    private bool Losing(MainPlayer player)
    {
        if (Vitals is not { } vitals || player.LifePercent is not { } life)
            return true;
        var now = _time.GetUtcNow().UtcDateTime;
        var fallen = vitals.HighestWithin(now, LostOver, life) - life;
        return fallen > 0 && life / (fallen / LostOver.TotalSeconds) < 2 * OutpacedWithin.TotalSeconds;
    }

    private static readonly TimeSpan LostOver = TimeSpan.FromSeconds(3);

    /// <inheritdoc/>
    public int Order => 550;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var now = _time.GetUtcNow().UtcDateTime;
        if (context.Session.PackHops >= MostHops || _monsters.Enemies(player.Position, Close).Where(m => !IsWisp(m.Class)).ToList() is var close && close.Count is var pack
            && close.Any(_monsters.ExplodesOnDeath) is var beside
            && (beside || _monsters.Enemies(player.Position, Reach).Any(m => BlowsUpOnCharacter(m, m.Position.DistanceTo(player.Position)))) is var blast
            && Deadly(player, close) is var deadly && Outpaced(player, close) is var outpaced && !blast && !deadly && !outpaced && pack < PackByBoss
            || now - _last < (blast || deadly ? BetweenBlasts : player.LifePercent < Hurt ? BetweenHurt : Between))
            return TacticResult.Pass;
        var near = _monsters.Enemies(player.Position, 45).ToList();
        // (Every monster near any landing the character could hop to, not only those near them: a pack out of the way, just beyond, is not
        // to be drawn in by landing beside it. The user, 17 December 2026: fleeing, the character should not attract even more monsters
        // from the areas round.)
        var round = _monsters.Enemies(player.Position, Reach + 45).ToList();
        var boss = near.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique && m.Position.DistanceTo(player.Position) <= 30);
        // (So many that none of their attacks hurts: they are never thinned out, so out at once, their life full or not. Nightmare's
        // Doom Knights at the Chaos Sanctuary's door, 2026-12-14: 100% life to 59% within 3 s beside them.)
        var unhurt = close.Count(m => _monsters.IsImmune(player, m)) >= PackByBoss;
        if (!boss && !blast && !unhurt && !deadly && !outpaced && (player.LifePercent >= 70 || pack < Pack) || player.Area.IsTown() || !_movement.Can(MobilityKind.Blink, new MoveContext(player))
            || Where() is not { } to)
            return TacticResult.Pass;
        Point? Where()
        {
            var enemies = round.Select(m => m.Position).ToList();
            Func<Point, bool>? reached = _casts is null ? null : p => _casts.Reaches(player.Position, p);
            Func<Point, int?>? known = _walked is null ? null : p => _walked.Since(player.Area, p);
            // (A deadly crowd with no landing 13 clear of all: the clearest there is, on the side they are not on, rather than none.
            // In the replay of run2739 06:37:38 none was 13 clear, and the character stayed among them.)
            return blast ? ClearOfBlasts(context.Grid, player.Position, enemies, reached, known, beside)
                : LandingAhead(context.Grid, player, round, _monsters, reached, known, reach: context.Reach)
                  // (Nor, already hurt, among those none of the character's skills thins out: seven Doom Knights about Lord De Seis, no landing 13 clear of all, and the
                  // character stood casting, 49 % to 5 % within two seconds; run4055 03:04:07-03:04:09, 25 December 2026.)
                  ?? (deadly || outpaced || (unhurt && player.LifePercent < 70) ? LandingAhead(context.Grid, player, round, _monsters, reached, null, DeadlyClear, RangedPositioning.CastRange) : null);
        }

        _last = now;
        context.Session.PackHops++;
        await Steps.MarkAsync($"hopping {(blast ? "clear of one that blows up as it dies" : outpaced ? $"out of {pack} monsters that hurt their faster than their potions heal" : $"out of {pack} monsters round them")}", cancellationToken).ConfigureAwait(false);
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return TacticResult.Pass;
        if (near.Min(m => m.Position.DistanceTo(to)) >= Clear)
            LandedClear?.Invoke();
        CombatLog.Line(_logger, $"Hopped out of the pack round them (life {player.LifePercent}%, {near.Count} about{(outpaced ? ", their potions outpaced" : "")}): to {to}, {near.Min(m => m.Position.DistanceTo(to)):0} from the nearest{(_walked is null ? "" : _walked.Knows(player.Area, to) ? ", the way the character came" : ", new ground")}.");
        return TacticResult.End("out of the pack");
    }

    /// <summary>
    /// The landing for a hop away from <paramref name="enemies"/>, the one choice of every hop out: of every walkable subtile
    /// within a hop of <paramref name="at"/> (all of them searched, not a coarse sample), the farthest from the nearest of them
    /// from which their attack still reaches that nearest one (<paramref name="reach"/>), else the farthest of all; one in sight
    /// of the nearest before one that is not; and among those nearly as far (<see cref="NearlyAsFar"/>), one on ground the character
    /// has been over, what the character came to first before the rest (the ground ahead only looks empty, and what the character was driven onto a
    /// moment ago is no way back). Null when none is <paramref name="clear"/> from them all.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="enemies">Where they stand.</param>
    /// <param name="reached">Whether a cast reaches a landing (any, when null).</param>
    /// <param name="known">How early the character came there first, lower the earlier; null: never (not asked, when null).</param>
    /// <param name="clear">How far from them all it is at the least.</param>
    /// <param name="reach">How far their attack reaches: a landing from which the nearest is within it goes first (null: any).</param>
    // (The user, 15 December 2026: "When the character teleports away from monsters, the character doesn't go very far away from them ... the best
    // teleport spot that is furthest away from any enemy, yet close enough to be in range of the enemies." Every other subtile
    // was looked at, and any landing the character had walked over won over a farther one: hops of 13 to 15 off the pack.)
    // (A teleport crosses walls, so the search is of every walkable subtile in its reach, not a flood of the ground joined to theirs.)
    public static Point? Landing(MapGrid grid, Point at, IReadOnlyList<Point> enemies, Func<Point, bool>? reached = null, Func<Point, int?>? known = null, int clear = Clear,
        int? reach = null) => Landing(grid, at, enemies, null, reached, known, clear, reach);

    /// <summary>
    /// <see cref="Landing(MapGrid, Point, IReadOnlyList{Point}, Func{Point, bool}?, Func{Point, int?}?, int, int?)"/> clear of
    /// where each of <paramref name="enemies"/> will be once the character has landed and cast once (<see cref="MonsterQueries.Comes"/>
    /// over <see cref="HopOutTakes"/> and their cast); when none is, the landing by where they stand, as before.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="player">Them, as just read.</param>
    /// <param name="enemies">The monsters to keep clear of.</param>
    /// <param name="monsters">How fast each runs.</param>
    /// <param name="reached">Whether a cast reaches a landing (any, when null).</param>
    /// <param name="known">How early the character came there first, lower the earlier; null: never (not asked, when null).</param>
    /// <param name="clear">How far from them all it is at the least.</param>
    /// <param name="reach">How far their attack reaches: a landing from which the nearest is within it goes first (null: any).</param>
    // (Every hop out, the same: an Urdar champion 15 off the landing was 2 from them a second later, 89% to 49% and out of the
    // Chaos Sanctuary, run3592 23:22:49.)
    public static Point? LandingAhead(MapGrid grid, MainPlayer player, IReadOnlyList<Monster> enemies, MonsterQueries monsters, Func<Point, bool>? reached = null,
        Func<Point, int?>? known = null, int clear = Clear, int? reach = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(monsters);
        var at = enemies.Select(m => m.Position).ToList();
        var takes = HopOutTakes.TotalSeconds + player.CastingFrames / 25.0;
        IReadOnlyList<double> closes = [.. enemies.Select(m => monsters.Comes(m, takes))];
        // (Away from those that heal the others first, where there is such a landing: what comes after the character is killed out of their sight.)
        List<Point> healers = [.. enemies.Where(monsters.LeftBehind).Select(m => m.Position)];
        Func<Point, bool>? apart = healers.Count == 0 ? null : p => healers.All(h => h.DistanceTo(p) >= HealersLeft) && reached?.Invoke(p) != false;
        return (apart is null ? null : Landing(grid, player.Position, at, closes, apart, known, clear, reach))
            ?? Landing(grid, player.Position, at, closes, reached, known, clear, reach)
            ?? (apart is null ? null : Landing(grid, player.Position, at, apart, known, clear, reach))
            ?? Landing(grid, player.Position, at, reached, known, clear, reach);
    }

    // The same, clear of where each will be: closes, how far each of the enemies (by index) comes before the character has landed and cast
    // once (null: none).
    private static Point? Landing(MapGrid grid, Point at, IReadOnlyList<Point> enemies, IReadOnlyList<double>? closes, Func<Point, bool>? reached,
        Func<Point, int?>? known, int clear = Clear, int? reach = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(enemies);
        if (enemies.Count == 0)
            return null;
        // (Clear of where each will be once the character has landed and cast, not of where it stands: an Urdar champion 15 off the landing
        // was 2 from them a second later, 89% to 49% and out of the Chaos Sanctuary, run3592 23:22:49.)
        double Off(Point p) => Enumerable.Range(0, enemies.Count).Min(i => enemies[i].DistanceTo(p) - (closes is null || i >= closes.Count ? 0 : closes[i]));
        var steps = Enumerable.Range(-Reach, 2 * Reach + 1);
        var landings = steps.SelectMany(x => steps.Select(y => new Point(at.X + x, at.Y + y)))
            .Where(p => p.DistanceTo(at) is >= 10 and <= Reach && grid.IsWalkable(p) && (reached?.Invoke(p) ?? true))
            .Select(p => (At: p, Off: Off(p)))
            .Where(l => l.Off >= clear).ToList();
        // (Never onto dear ground when there is other: fire, a hydra, a trap (the grid's costs). Travincal, 17 December 2026: hop
        // after hop out of the Zealots landed in one of the Council's hydras, and the step out of it took them among others.)
        if (grid.Costs is { } costs && landings.Where(l => costs[l.At] <= 0).ToList() is { Count: > 0 } dry)
            landings = dry;
        // (Out of a throng, to where few of it are: 13 clear of the nearest and in reach of it, landing after landing lay in the middle of Baal's throne room, 25 hops in 20 s
        // among 35 monsters and all their mana, an attack to every third, and the empty corridor behind them; run4290 01:07:55-01:08:17, 28 December 2026.)
        // (Their reach is not asked for then: what is in reach of a throng is in the throng's.)
        var here = Throng(enemies, at);
        if (here >= Many && landings.Count > 0)
        {
            var thinned = landings.Select(l => (Landing: l, About: Throng(enemies, l.At))).ToList();
            var few = Math.Max(thinned.Min(l => l.About), here / 3);
            landings = [.. thinned.Where(l => l.About <= few).Select(l => l.Landing)];
        }

        if (here < Many && reach is { } within && landings.Where(l => l.Off <= within).ToList() is { Count: > 0 } inReach)
        {
            // (And of those in reach, the ones with the fewest of them about: back from two Blood Lords running up, the hop went past the Hell Witches behind them, 17 from the
            // nearest and in the sight of four, 84 % to 15 % in 3 s; run4292 01:20:46-01:20:49, 28 December 2026.)
            var counted = inReach.Select(l => (Landing: l, About: Throng(enemies, l.At))).ToList();
            var fewest = counted.Min(l => l.About) + 1;
            landings = [.. counted.Where(l => l.About <= fewest).Select(l => l.Landing)];
        }

        landings = [.. landings.OrderByDescending(l => l.Off)];
        if (landings.Count == 0)
            return null;
        var far = landings.Where(l => l.Off >= landings[0].Off * NearlyAsFar).ToList();
        if (known is not null && far.Select(l => (Landing: l, Since: known(l.At))).Where(l => l.Since is not null).OrderBy(l => l.Since).ThenByDescending(l => l.Landing.Off).Select(l => l.Landing).ToList() is { Count: > 0 } back)
            far = back;
        bool Sees(Point p) => grid.IsLineClear(p, enemies.MinBy(e => e.DistanceTo(p)));
        // (One with a way on before a corner: hopped into the corner of the platform by Lord De Seis's seal, 17 from the nearest, walls on two sides, the next hop
        // had to go back past the Doom Knights, 79 % to dead in 2 s; run4051 02:10:58-02:11:01, and again 02:13:43, 25 December 2026.)
        bool WayOn(Point p) => HasWayOn(grid, p, enemies);
        Point? Best(IEnumerable<(Point At, double Off)> of)
        {
            var on = of.Where(l => WayOn(l.At)).Take(40).ToList();
            return on.Count == 0 ? null : on.Where(l => Sees(l.At)).Select(l => (Point?)l.At).FirstOrDefault() ?? on[0].At;
        }

        return Best(far) ?? Best(landings.Where(l => l.Off >= landings[0].Off * FarEnough).OrderByDescending(l => known?.Invoke(l.At) is not null).ThenByDescending(l => l.Off))
            ?? far.Take(40).Where(l => Sees(l.At)).Select(l => (Point?)l.At).FirstOrDefault() ?? far[0].At;
    }

    /// <summary>From so many within <see cref="ThrongWithin"/> on, those about are a throng: no place to hop to, and one to be out of altogether.</summary>
    internal const int Many = 8;

    // About as far as they shoot and run in a cast or two.
    private const int ThrongWithin = 22;

    /// <summary>How many of <paramref name="enemies"/> are near enough to <paramref name="at"/> to be at the character within a cast or two.</summary>
    internal static int Throng(IEnumerable<Point> enemies, Point at) => enemies.Count(e => e.DistanceTo(at) <= ThrongWithin);

    // How far from each that heals the others a landing is looked for first: three seconds of a Zakarum priest's run and more, and beyond their Blizzard's sight of the character.
    private const int HealersLeft = 32;

    // Of the farthest landing's distance, how far one with a way on may lie and still go before a corner.
    private const double FarEnough = 0.5;

    // How far the hop on from a landing is looked for, and in how many directions.
    private const int On = 18, Directions = 16;

    /// <summary>Whether a hop on from <paramref name="at"/> gets no nearer to any of <paramref name="enemies"/>: no corner, out of which the only way is back past them.</summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">The landing.</param>
    /// <param name="enemies">Where they stand.</param>
    internal static bool HasWayOn(MapGrid grid, Point at, IReadOnlyList<Point> enemies)
    {
        var off = enemies.Count == 0 ? 0 : enemies.Min(e => e.DistanceTo(at));
        for (var i = 0; i < Directions; i++)
        {
            var angle = 2 * Math.PI * i / Directions;
            var on = new Point(at.X + (int)Math.Round(On * Math.Cos(angle)), at.Y + (int)Math.Round(On * Math.Sin(angle)));
            if (grid.IsWalkable(on) && enemies.All(e => e.DistanceTo(on) >= off))
                return true;
        }

        return false;
    }

    /// <summary>How far from every enemy a spot to drink at is: beyond what a monster runs or a pack's shots cross in a few seconds.</summary>
    // (The Chaos Sanctuary's Doom and Oblivion Knights run 7 to 9 a second and shoot from 15 (MonsterStrength.ShotReach).)
    public const int Safe = 25;

    /// <summary>
    /// The first hop to a spot <see cref="Safe"/> from every one of <paramref name="enemies"/>: in one hop when there is one,
    /// else the hop from whose landing a second one reaches such a spot, else the landing farthest from them; null when none is <see cref="Clear"/> of them.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="enemies">Where they stand.</param>
    /// <param name="reached">Whether a cast reaches a landing from where the character stands (any, when null).</param>
    /// <param name="shooters">Where those of them stand that shoot from afar (null: none does): a spot <see cref="Clear"/> of them all that none of these has a clear line to is as good as one <see cref="Safe"/> from them, and goes before a way of two hops.</param>
    /// <param name="known">How early the character came there first, lower the earlier; null: never (not asked, when null): back over that ground before any other.</param>
    // (Hopped clear at 46 % life to 17 off three champion Bone Archers, in the open line of them: two arrows more, 251 the hardest, and dead in Hell's
    // Jail 4 s later; run4191 22:55:19-22:55:23, 26 December 2026.)
    // (At 49 % life on towards the temple of Travincal, onto ground not seen yet: the Council's hydras rose there, 18 % a second later; run4223 05:45:06, 27 December 2026.)
    public static Point? SafeLanding(MapGrid grid, Point at, IReadOnlyList<Point> enemies, Func<Point, bool>? reached = null, IReadOnlyCollection<Point>? shooters = null,
        Func<Point, int?>? known = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(enemies);
        if (enemies.Count == 0)
            return null;
        if (Landing(grid, at, enemies, reached, known, clear: Safe) is { } one)
            return one;
        if (shooters is { Count: > 0 } && Landing(grid, at, enemies, p => (reached?.Invoke(p) ?? true) && !shooters.Any(s => grid.IsLineClear(s, p)), known) is { } hidden)
            return hidden;
        // (The second hop is asked of the first's landings farthest off, a few of them: the whole search for each costs too much.)
        var firsts = Enumerable.Range(0, 8).Select(i => (Angle: i * Math.PI / 4, Off: (double)Reach))
            .Select(d => new Point(at.X + (int)Math.Round(d.Off * Math.Cos(d.Angle)), at.Y + (int)Math.Round(d.Off * Math.Sin(d.Angle))))
            .Where(p => grid.IsWalkable(p) && (reached?.Invoke(p) ?? true) && enemies.Min(e => e.DistanceTo(p)) >= Clear)
            .OrderByDescending(p => enemies.Min(e => e.DistanceTo(p))).Select(p => (Point?)p);
        // (So many about that nothing is that clear: the farthest landing there is, off them all by <see cref="Clear"/> at the least, rather than
        // out of the game. 63 % life among 19 at De Seis's seal, run4039 23:20:45, 24 December 2026.)
        return firsts.FirstOrDefault(p => Landing(grid, p!.Value, enemies, clear: Safe) is not null) ?? Landing(grid, at, enemies, reached, known);
    }

    /// <summary>Their own standing portal as the landing of a hop for their life, when it is <see cref="Clear"/> of every one of <paramref name="enemies"/>; null otherwise, and beside it already.</summary>
    /// <param name="portal">Where it stands, one hop off; null: none does.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="enemies">Those about.</param>
    // (Hopped clear of Mephisto at 51 % life to 36 off their portal, which had stood 13 off: at 28 % two seconds later the way back to it was too long, and the game was left
    // with Mephisto at 49 %; run4242 09:52:55-09:52:57, 27 December 2026.)
    internal static Point? BesidePortal(Point? portal, Point at, IReadOnlyList<Monster> enemies) =>
        portal is { } home && home.DistanceTo(at) >= LeastHop && enemies.All(m => m.Position.DistanceTo(home) >= Clear) ? home : null;

    // A step, not a hop, is nearer.
    private const int LeastHop = 7;

    /// <summary>How far, of the farthest landing's distance, one on ground the character has been over may lie and still go first.</summary>
    public const double NearlyAsFar = 0.7;
}
