using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// One who fights at arm's length, with guards about who came in sight of an enemy that blows up corpses (Nihlathak): back out of its sight first, where
/// those who follow are killed and their bodies lie out of its reach.
/// </summary>
/// <remarks>Not for one who fights from afar, whose dead lie far from them, nor once the enemy itself is at hand: it is struck then.</remarks>
// (Three Ice Spawn killed 3 from the character with Nihlathak some 28 off, and one of the bodies took 67 % of their life in 61 ms, out of the game at 21 %; run4669 11:29:16-11:29:19, 2 January 2027.
// Its guards drawn away from it and killed out of its sight: theamazonbasin.com's Betrayal of Harrogath, maxroll.gg/d2/meta/nihlathak-farming-guide.)
public sealed class AwayFromTheCorpseBlower : IFightTactic
{
    // So far off it is taken to leave the dead alone. (The game's tables name no such distance: a body was blown up with Nihlathak some 28 off, and three at once with it some 35 off,
    // 1,038 life in one blow and the character dead; run4670 11:45:03, 2 January 2027.) Led back a few steps farther than that, for it walks about.
    internal const int Aware = 45, Clear = 52;

    // At hand: a walk of a second and it is struck itself.
    private const int AtHand = 10;

    // So many guards about leave bodies enough; one alone is killed where it stands.
    private const int Guards = 2, GuardsWithin = 20;

    // The way back: as far as from beside it to out of its sight, round a pillar or two.
    private const int LongestWay = 90;

    // Followers this near are fought; the cap is for those who do not follow, and then the guards are fought where they stand.
    // (Left so for long only the third time nobody came: those not awake yet come once the character has been near.)
    private const double Followed = 10;
    private const int TimesInVain = 3;
    private static readonly TimeSpan MostWaitedFor = TimeSpan.FromSeconds(3), SoonAgain = TimeSpan.FromSeconds(3), NotAgainFor = TimeSpan.FromSeconds(20);

    // So much of their life gone from one look to the next, in hundredths, is a blow: no more waiting.
    private const int Blow = 5;

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IGameClock _clock;
    private readonly ICharacterProfileProvider _profiles;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private bool _underWay;
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;
    private int _inVain;

    /// <summary>Takes the way back through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about them, and which of them blows up corpses.</param>
    /// <param name="movement">The way back.</param>
    /// <param name="player">Where they have got to.</param>
    /// <param name="clock">The wait for those who follow.</param>
    /// <param name="profiles">Whether they fight from afar.</param>
    /// <param name="steps">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public AwayFromTheCorpseBlower(MonsterQueries monsters, IMovement movement, HeartbeatPlayer player, IGameClock clock, ICharacterProfileProvider profiles, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(steps);
        (_monsters, _movement, _player, _clock, _profiles, _steps) = (monsters, movement, player, clock, profiles, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 885;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_underWay || Lead(context.Player, context.Grid) is not var (blower, guards, way))
            return TacticResult.Pass;
        _underWay = true;
        try
        {
            await _steps.MarkAsync($"leading {guards.Count} guards out of sight of {NameWords.Of(blower.Class.ToString())}, who blows up the dead", cancellationToken).ConfigureAwait(false);
            await _movement.MoveAsync(new MoveRequest(way[^1]) { OnFootFirst = true, Quick = true }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _underWay = false;
        }

        var (life, struck, nearest) = (_player.Player().LifePercent ?? 0, false, double.PositiveInfinity);
        var came = await _clock.UntilAsync(() =>
        {
            var now = _player.Player();
            (struck, life) = ((now.LifePercent ?? 0) <= life - Blow, now.LifePercent ?? 0);
            nearest = _monsters.Enemies(now.Position, Aware).Where(m => m.Id != blower.Id).Select(m => m.Position.DistanceTo(now.Position)).DefaultIfEmpty(double.PositiveInfinity).Min();
            return struck || nearest <= Followed;
        }, MostWaitedFor, "AwayFromTheCorpseBlower.TheyFollow", cancellationToken).ConfigureAwait(false);
        _inVain = came ? 0 : _inVain + 1;
        if (!came)
            _notBefore = Now + (_inVain % TimesInVain == 0 ? NotAgainFor : SoonAgain);
        CombatLog.Line(_logger, $"Out of sight of {blower.Class}, who blows up the dead: {way.Count} steps back with {guards.Count} guards about, {_player.Player().Position.DistanceTo(blower.Position):F0} from it now; {(came ? "they follow" : "nobody follows")}, the nearest {nearest:F1} off.");
        return TacticResult.Handled;
    }

    private DateTimeOffset Now => _clock.Time.GetUtcNow();

    /// <summary>Whether guards stand about <paramref name="player"/> who can be led out of the sight of an enemy that blows up corpses, the way back still free.</summary>
    /// <param name="player">The character.</param>
    /// <param name="grid">The ground about them.</param>
    // (Looked at twice a second, as a walk asks at each of its steps.)
    public bool CanLead(MainPlayer player, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        if (_underWay)
            return false;
        if (Now - _looked.At >= LookedAtAgain)
            _looked = (Now, Lead(player, grid) is not null);
        return _looked.Can;
    }

    private static readonly TimeSpan LookedAtAgain = TimeSpan.FromMilliseconds(500);

    private (DateTimeOffset At, bool Can) _looked = (DateTimeOffset.MinValue, false);

    private (Monster Blower, List<Monster> Guards, IReadOnlyList<Point> Way)? Lead(MainPlayer player, MapGrid grid)
    {
        if (_profiles.For(player).Style.FightsFromAfar || Now < _notBefore
            || _monsters.Enemies(player.Position, Aware - 1).FirstOrDefault(m => _monsters.BlowsUpCorpses(m) > 0) is not { } blower
            || blower.Position.DistanceTo(player.Position) <= AtHand)
            return null;
        var guards = _monsters.Enemies(player.Position, GuardsWithin).Where(m => m.Id != blower.Id).ToList();
        return guards.Count < Guards
            || grid.FindPathTo(player.Position, p => p.DistanceTo(blower.Position) >= Clear && HammerPositioning.IsOpen(p, grid), maxLength: LongestWay) is not { Count: > 1 } way
            || way.Any(p => guards.Exists(m => m.Position.DistanceTo(p) < 1.5)) ? null : (blower, guards, way);
    }
}
