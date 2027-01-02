using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// A healing potion drunk while the character walks on hurt, when one is to spare: it works on the way, and the next pack is met with more life.
/// Nothing is waited for.
/// </summary>
// (The survival check drinks for a loss, or once life is low: with a pack dead and nothing hurting them, the character went on at 76 %, 75 % and 63 % of
// their life into the next one in the Flayer Dungeon, and was sent home at 50 to 58 % seconds later, one to three potions missing from the belt:
// run4452 19:13:12, 19:14:54 and 19:17:04, 29 December 2026.)
public sealed class DrinkAlongInterjection : IInterjection
{
    /// <summary>The life (percent) below which one is drunk: a strong potion gives a quarter of it, and none is wasted.</summary>
    public const int Below = 80;

    // How long the game may take to show a potion at work, in which no second one is drunk.
    private static readonly TimeSpan Shows = TimeSpan.FromSeconds(1);

    private readonly Func<DateTime> _lastHealing;
    private readonly Func<MainPlayer, bool> _drink;
    private readonly HeartbeatPlayer _player;
    private readonly IWalkState _walk;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Drinks through <paramref name="drink"/>.</summary>
    /// <param name="lastHealing">When a healing potion was last drunk.</param>
    /// <param name="drink">Drinks a healing potion; false when none is to spare.</param>
    /// <param name="player">The character.</param>
    /// <param name="walk">The retreat (which drinks by its own rules).</param>
    /// <param name="clock">The time.</param>
    /// <param name="logger">The log lines.</param>
    public DrinkAlongInterjection(Func<DateTime> lastHealing, Func<MainPlayer, bool> drink, HeartbeatPlayer player, IWalkState walk, IGameClock clock,
        ILogger<DrinkAlongInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(lastHealing);
        ArgumentNullException.ThrowIfNull(drink);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clock);
        (_lastHealing, _drink, _player, _walk, _time) = (lastHealing, drink, player, walk, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The same on a run past monsters, where more blows come before it is over.</summary>
    public const int BelowOnARun = 90;

    /// <summary>The life (percent) below which one is drunk here: <see cref="Below"/> unless told otherwise.</summary>
    public int Under { get; init; } = Below;

    /// <summary>After the rest that follows a blast, before the loot and the chests.</summary>
    public int Priority => 165;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context) => IsDue();

    private bool IsDue()
    {
        if (_walk.Retreating || _time.GetUtcNow().UtcDateTime - _lastHealing() < Shows)
            return false;
        var player = _player.Player();
        return player.LifePercent is > 0 and var life && life < Under && !player.Area.IsTown() && !player.HasState(StateId.HealthPotion);
    }

    /// <inheritdoc/>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        Drink();
        return Task.CompletedTask;
    }

    /// <summary>Drinks one if it is due and there is one to spare, for who goes on without the walk's interjections (<see cref="RunPast"/>); whether one was drunk.</summary>
    public bool DrinkIfDue() => IsDue() && Drink();

    private bool Drink()
    {
        var player = _player.Player();
        if (!_drink(player))
            return false;
        CombatLog.Line(_logger, $"Life {player.LifePercent}%: a healing potion drunk while going on.");
        return true;
    }
}
