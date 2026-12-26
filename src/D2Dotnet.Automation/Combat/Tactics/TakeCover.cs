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
/// of their lines do not reach, and the fight from there, at those that come round it one by one.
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

    /// <summary>Whether the character's traps fight on their own, so no cast is missed by walking (none: no one's do).</summary>
    // (Kessra waited 2.2 s by five traps in the line of five Bone Mages, no wall near: 67 % to 38 % of their life, and out of the game;
    // run4102 16:56:40-16:56:44, 25 December 2026.)
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <summary>Their style: one who fights at arm's length stays with those that strike beside them (null: always behind the wall).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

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
        if (now < _until && player.Position.DistanceTo(_spot) <= 3)
            return await InCoverAsync(context, grid, cancellationToken).ConfigureAwait(false);

        var trapsWork = TrapsWork?.Invoke(player, context.Target) == true;
        if (now - _last < Between && !trapsWork || player.LifePercent is not { } life || !Losing(now, life))
            return TacticResult.Pass;
        var shooters = Shooting(player).ToList();
        var seeing = shooters.Where(m => grid.IsLineClear(m.Position, player.Position)).ToList();
        if (seeing.Count < Shooters)
            return TacticResult.Pass;
        var near = _monsters.Enemies(player.Position, Within + Clear).ToList();
        if (Profiles?.For(player).Style.FightsFromAfar == false
            && ComeAlong(player.Position, [.. near.Where(m => !_monsters.IsImmune(player, m) && !_shooters.Shoots(m, player.Area))]))
            return TacticResult.Pass;
        if (Spot(grid, player.Position, shooters, near) is not { } cover)
        {
            if (trapsWork && Back(grid, player.Position, seeing, near) is { } back)
            {
                await Steps.MarkAsync($"back from {seeing.Count} shooting at them while the traps work", cancellationToken).ConfigureAwait(false);
                await _movement.MoveAsync(new MoveRequest(back) { Quick = true, Straight = true, OnFootFirst = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
                CombatLog.Line(_logger, $"Back from {seeing.Count} shooting at them while the traps work ({life}% life): to a spot {player.Position.DistanceTo(back):F1} off, "
                    + $"{seeing.Min(m => m.Position.DistanceTo(back)):F1} from the nearest.");
                return TacticResult.Handled;
            }

            _last = now;
            CombatLog.Line(_logger, $"No cover within {Within} from the {seeing.Count} shooting at them ({life}% life).");
            return TacticResult.Pass;
        }

        (_spot, _until, _last) = (cover.At, now + Holds, now);
        await Steps.MarkAsync($"behind a wall, out of the line of {seeing.Count} shooting at them", cancellationToken).ConfigureAwait(false);
        await _movement.MoveAsync(new MoveRequest(cover.At) { Quick = true, Straight = true, OnFootFirst = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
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
        if (grid.IsLineClear(player.Position, context.Target.Position) && player.Position.DistanceTo(context.Target.Position) <= context.Reach)
            return TacticResult.Pass;
        // (One close is the fight's own: a melee one round the corner is met by the tactics after this one.)
        if (_monsters.Enemies(player.Position, Clear).Any())
            return TacticResult.Pass;
        if (_monsters.Enemies(player.Position, context.Reach).Any(m => m.Id != context.Target.Id && grid.IsLineClear(player.Position, m.Position)))
            return TacticResult.End("in cover: another is in sight");
        await Steps.MarkAsync($"in cover, letting {context.Session.Said} come round", cancellationToken).ConfigureAwait(false);
        await _clock.DelayAsync(Look, "TakeCover.Wait", cancellationToken: cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }

    private bool Losing(DateTime now, int life) =>
        life < Low || Vitals is { } vitals && vitals.HighestWithin(now, Over, life) - life >= Fallen;

    private IEnumerable<Monster> Shooting(MainPlayer player) =>
        _monsters.Enemies(player.Position, MonsterStrength.ShotReach).Where(m => _shooters.Shoots(m, player.Area));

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
