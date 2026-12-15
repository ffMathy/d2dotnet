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
/// Three or more within 8 of her with a boss about, or four with her life going (not those that shoot from afar): a hop right out of them, the
/// farthest landing from them all, and the fight over, so that the next target is the first that comes after her.
/// </summary>
// (Izual's twelve guards in the Plains of Despair, 01:22:24 to 01:23:01 on 2026-12-14: sixteen off Izual at each hop and
// among his guards every time, her casts aimed past them at him: out at 29%, her mercenary dead, a potion a second. And at
// 01:35:43 the hop came with twelve on her already: their blows broke off two casts of it, dead from 69% in 3 s. So the hop
// goes while they are still on their way. But not at every turn: hopping at three within 12, the shooting Burning Souls
// among them, she fired one shot in 12 s.)
// (One that blows up as it dies is out of a pack of its own: in the Durance of Hate four undead Stygian Dolls died beside her
// and took 58% of her life within a second, 2026-12-14, 10:30:03. She shoots them from where she lands.)
public sealed class OutOfThePack : IFightTactic
{
    /// <summary>How near the enemies count, and how many are a pack she gets out of: her life going, no boss about.</summary>
    public const int Close = 8, Pack = 4;

    /// <summary>How many with a boss about (within 30).</summary>
    public const int PackByBoss = 3;

    // Between two hops: time for a few shots at what comes after her; with her life below Hurt, less.
    // From one that blows up as it dies at once again: whoever kills it beside her, she is hit. (Durance of Hate, 14 December
    // 2026: the next two dolls came a second after a hop from others: 97% to 39% at 17:09:48, 81% to 10% at 17:10:48.)
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2.5), BetweenHurt = TimeSpan.FromSeconds(1), BetweenBlasts = TimeSpan.FromMilliseconds(300);
    private const int Hurt = 60;

    /// <summary>How far she hops at most, and how far from every enemy the landing is at least.</summary>
    public const int Reach = 24, Clear = 13;

    private const int MostHops = 25;

    // Clear of a deadly crowd at least, when no landing is Clear: out of a melee monster's reach and a step more.
    private const int DeadlyClear = 6;

    // One that blows up is shot while it is still far enough off, by when the shot lands, for the blast to miss her: a
    // running one closes what it runs in ShotTakes (the cast, 250 ms, and the flight). (Read
    // every 20 ms, Durance of Hate 1, 14 December 2026, 18:36:40: two dolls 8.6 and 9.9 off as the fight began, 5 and 6.4 as
    // she clicked the Fire Ball, 2.2 and 5 as it hit: 791 life to 421.)
    private const double ShotTakes = 0.35;

    // From one still running up, the landing leaves time for the next shot: never a hop after a hop and no shot between.
    private const int ClearOfARunner = 19;

    // Walking or running, by the game's monster modes.
    private static bool Comes(Monster monster) => monster.Mode is 2 or 15;

    private bool BlowsUpOnHer(Monster monster, double off) => BlowsUpOnHer(_monsters, Strength, monster, off, ShotTakes);

    /// <summary>
    /// True for one that blows up as it dies, <paramref name="off"/> away, whose blast can reach her within
    /// <paramref name="seconds"/>: what it runs in them counted.
    /// </summary>
    internal static bool BlowsUpOnHer(MonsterQueries monsters, MonsterStrength? strength, Monster monster, double off, double seconds) => monsters.ExplodesOnDeath(monster)
        && off <= MonsterStrength.BlastReach + 1 + (Comes(monster) ? (strength?.Of(monster.Class, Difficulty.Normal, 0, MonsterType.Normal)?.PaceOf(monster) ?? 0) * seconds : 0);

    // Clear of one that blows up with a shot's time to spare; else out of its blast; else at least farther from it than here.
    // (With nothing 19 clear she stood and shot: a doll 6.7 off, dead at 2.8 from her. Durance of Hate 1, 2026-12-14, 19:20:41.)
    private Point? ClearOfBlasts(MapGrid grid, Point at, IReadOnlyList<Point> enemies, Func<Point, bool>? reached, Func<Point, int?>? known, bool beside) =>
        (beside ? null : Landing(grid, at, enemies, reached, known, ClearOfARunner))
        ?? Landing(grid, at, enemies, reached, known)
        ?? Landing(grid, at, enemies, reached, null, Math.Max((int)MonsterStrength.BlastReach + 1, (int)Math.Ceiling(enemies.Min(e => e.DistanceTo(at))) + Farther));

    private const int Farther = 4;

    // The will-o'-wisps: their lightning reaches her wherever she hops to.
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
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="movement">The hop (no walk: they are faster).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between two hops.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    /// <param name="walked">Where she has been, if noted: a landing there before any other.</param>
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

    /// <summary>How fast the tables say each comes (null: one that blows up is got away from only when it is near already).</summary>
    public MonsterStrength? Strength { get; init; }

    /// <summary>
    /// What the crowd round her takes a second, from the game's tables (null: only the counts above decide). A crowd that takes
    /// half of the life she has in the time a hop out takes is left at once, her life full or not, before it is at work.
    /// </summary>
    // (The Chaos Sanctuary, run2739 06:37:38: 18 within 1 to 5, the pack's forecast 1080 a second against her 814 life, a
    // rejuvenation drunk at 57% and dead within the second. Every class: the forecast is hers, her defence, block and resistances.)
    public IThreatAssessment? Threats { get; init; }

    /// <summary>How long a hop out of a crowd is taken to keep her under its blows: the cast, the break-offs, the landing.</summary>
    public static readonly TimeSpan HopOutTakes = TimeSpan.FromSeconds(1);

    private bool Deadly(MainPlayer player, IReadOnlyCollection<Monster> close) =>
        Threats is { } threats && close.Count > 0
        && threats.Assess(player, player.Position, close, ThreatStay.Fighting).LifePerSecond * HopOutTakes.TotalSeconds >= (player.GetStat(StatId.Life) ?? 0) / 2.0;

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
            && (beside || _monsters.Enemies(player.Position, Reach).Any(m => BlowsUpOnHer(m, m.Position.DistanceTo(player.Position)))) is var blast
            && Deadly(player, close) is var deadly && !blast && !deadly && pack < PackByBoss
            || now - _last < (blast || deadly ? BetweenBlasts : player.LifePercent < Hurt ? BetweenHurt : Between))
            return TacticResult.Pass;
        var near = _monsters.Enemies(player.Position, 45).ToList();
        var boss = near.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique && m.Position.DistanceTo(player.Position) <= 30);
        // (So many that none of her attacks hurts: they are never thinned out, so out at once, her life full or not. Nightmare's
        // Doom Knights at the Chaos Sanctuary's door, 2026-12-14: 100% life to 59% within 3 s beside them.)
        var unhurt = close.Count(m => _monsters.IsImmune(player, m)) >= PackByBoss;
        if (!boss && !blast && !unhurt && !deadly && (player.LifePercent >= 70 || pack < Pack) || player.Area.IsTown() || !_movement.Can(MobilityKind.Blink, new MoveContext(player))
            || Where() is not { } to)
            return TacticResult.Pass;
        Point? Where()
        {
            var enemies = near.Select(m => m.Position).ToList();
            Func<Point, bool>? reached = _casts is null ? null : p => _casts.Reaches(player.Position, p);
            Func<Point, int?>? known = _walked is null ? null : p => _walked.Since(player.Area, p);
            // (A deadly crowd with no landing 13 clear of all: the clearest there is, on the side they are not on, rather than none.
            // In the replay of run2739 06:37:38 none was 13 clear, and she stayed among them.)
            return blast ? ClearOfBlasts(context.Grid, player.Position, enemies, reached, known, beside)
                : Landing(context.Grid, player.Position, enemies, reached, known) ?? (deadly ? Landing(context.Grid, player.Position, enemies, reached, null, DeadlyClear) : null);
        }

        _last = now;
        context.Session.PackHops++;
        _reporter.Step = $"hopping {(blast ? "clear of one that blows up as it dies" : $"out of {pack} monsters round her")}";
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return TacticResult.Pass;
        CombatLog.Line(_logger, $"Hopped out of the pack round her (life {player.LifePercent}%, {near.Count} about): to {to}, {near.Min(m => m.Position.DistanceTo(to)):0} from the nearest{(_walked is null ? "" : _walked.Knows(player.Area, to) ? ", the way she came" : ", new ground")}.");
        return TacticResult.End("out of the pack");
    }

    /// <summary>
    /// The walkable landing within a hop of <paramref name="at"/> that is the farthest from every one of
    /// <paramref name="enemies"/>, one in sight of the nearest of them before one that is not, and before all one on ground
    /// she has been over, what she came to first before the rest (the ground ahead only looks empty, and what she was driven
    /// onto a moment ago is no way back); null when none is <paramref name="clear"/> from them all.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where she stands.</param>
    /// <param name="enemies">Where they stand.</param>
    /// <param name="reached">Whether a cast reaches a landing (any, when null).</param>
    /// <param name="known">How early she came there first, lower the earlier; null: never (not asked, when null).</param>
    /// <param name="clear">How far from them all it is at the least.</param>
    public static Point? Landing(MapGrid grid, Point at, IReadOnlyList<Point> enemies, Func<Point, bool>? reached = null, Func<Point, int?>? known = null, int clear = Clear)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(enemies);
        if (enemies.Count == 0)
            return null;
        var steps = Enumerable.Range(-Reach / 2, Reach + 1);
        var landings = steps.SelectMany(x => steps.Select(y => new Point(at.X + 2 * x, at.Y + 2 * y)))
            .Where(p => p.DistanceTo(at) is >= 10 and <= Reach && grid.IsWalkable(p) && (reached?.Invoke(p) ?? true))
            .Select(p => (At: p, Off: enemies.Min(e => e.DistanceTo(p))))
            .Where(l => l.Off >= clear).OrderByDescending(l => l.Off).ToList();
        if (known is not null && landings.Select(l => (Landing: l, Since: known(l.At))).Where(l => l.Since is not null).OrderBy(l => l.Since).Select(l => l.Landing).ToList() is { Count: > 0 } back)
            landings = back;
        landings = landings.Take(40).ToList();
        if (landings.Count == 0)
            return null;
        bool Sees(Point p) => grid.IsLineClear(p, enemies.MinBy(e => e.DistanceTo(p)));
        return (landings.Where(l => Sees(l.At)).Select(l => (Point?)l.At).FirstOrDefault()) ?? landings[0].At;
    }
}
