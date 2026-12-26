using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// Spends the points of a level gained in the field as soon as no monster is near, so that the character fights on with them:
/// more life at once, and a skill just learned.
/// </summary>
// (They waited for the next town visit: Thornwyn reached level 24 in the Chaos Sanctuary at 20:54:49, the skill that hurts its
// fire immunes in that point, and fought on without it; run3872, 22 December 2026.)
public sealed class PointSpendInterjection : IInterjection
{
    private readonly Lazy<IPointSpender> _points;
    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private StepScope? _steps;

    // The level the points were last spent at and what was left over then (no skill of the build open to them): it waits for the next level or
    // town, but not a point that came since. (Akara's for the Den of Evil came after the town visit had spent the others, and Velmora carried it
    // across three areas; run4155 08:48:13, 26 December 2026.)
    private (int Level, int Points) _spentAt = (-1, 0);

    /// <summary>Spends through <paramref name="points"/>.</summary>
    /// <param name="points">What spends them by the build of their class.</param>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="clock">The clock the errand is timed by.</param>
    /// <param name="logger">The log.</param>
    public PointSpendInterjection(Lazy<IPointSpender> points, HeartbeatPlayer player, MonsterQueries monsters, IGameClock clock, ILogger<PointSpendInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(clock);
        (_points, _player, _monsters, _time) = (points, player, monsters, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The step scope its checkpoints are told in; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>No monster within this many subtiles: the panels cover the screen for a second or two.</summary>
    public int Quiet { get; init; } = 25;

    /// <inheritdoc/>
    public int Priority => 500;

    /// <summary>Points come since they were last spent (a new level, a quest's reward), out of town (a town visit spends them itself), and no monster near.</summary>
    public bool Wants(InterjectionContext context)
    {
        var player = _player.Player();
        return !player.Area.IsTown() && Unspent(player) is > 0 and var unspent && (player.Level != _spentAt.Level || unspent > _spentAt.Points)
            && !_monsters.Enemies(player.Position, Quiet).Any();
    }

    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync("spending the new points", cancellationToken).ConfigureAwait(false);
        var player = _player.Player();
        _spentAt = (player.Level, Unspent(player));
        using (new SlowTimer(_time, _logger, "spending points on the way"))
            await _points.Value.SpendPointsAsync(cancellationToken).ConfigureAwait(false);
        player = _player.Player();
        _spentAt = (player.Level, Unspent(player));
    }

    private static int Unspent(MainPlayer player) => (player.GetStat(StatId.StatPoints) ?? 0) + (player.GetStat(StatId.SkillPoints) ?? 0);
}
