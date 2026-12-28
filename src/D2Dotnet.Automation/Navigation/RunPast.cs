using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The way through a level run past its monsters instead of fought through: where a boss that a new game brings back stands before it, each level gained counts for more than
/// what stands in it. Only while the character is well and under no curse that doubles what strikes them; their town portal is brought along.
/// </summary>
// (On the way to the waypoint of the Durance's second level two champion Maulers were fought for 6 s some 45 steps from it, slower than the character by a third, and the game
// was left at 45 % life with the way past the High Council to go again; run4365 18:06:14-18:06:20, and the same at 18:17:38, 28 December 2026.)
public sealed class RunPast
{
    // Under this much of their life (percent) the run is over, and the rest of the way is fought for.
    private const int Above = 60;

    // How far the character runs before the portal is brought along again.
    private const int Stretch = 40;

    private readonly HeartbeatPlayer _player;
    private readonly Wolverine.IMessageBus _bus;
    private readonly Func<MainPlayer, bool> _where;
    private readonly Func<CancellationToken, Task> _bringPortal;
    private readonly ILogger _logger;

    /// <summary>Runs where <paramref name="where"/> holds.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="bus">The walks, as commands.</param>
    /// <param name="where">Whether the level the character is in is run through.</param>
    /// <param name="bringPortal">Opens another portal once the last is some way behind and nothing is near (<see cref="Town.TownPortalService.BringPortalAlongAsync"/>).</param>
    /// <param name="logger">The log lines.</param>
    public RunPast(HeartbeatPlayer player, Wolverine.IMessageBus bus, Func<MainPlayer, bool> where, Func<CancellationToken, Task> bringPortal, ILogger<RunPast>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(bringPortal);
        (_player, _bus, _where, _bringPortal) = (player, bus, where, bringPortal);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Runs to within <paramref name="arriveWithin"/> of <paramref name="target"/>, or until <paramref name="until"/> holds: true when the character is there, still well.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What is there, by name, for the panel and the log.</param>
    /// <param name="until">Ends the run, as there, once it holds.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> RunAsync(MapGrid grid, Point target, int arriveWithin, string what, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var from = _player.Player();
        bool Well() => _player.Player() is var now && now.LifePercent >= Above && !Town.HealInTownHandler.Cursed(now);
        if (!_where(from) || !Well())
            return false;
        NavigationLog.Line(_logger, $"To {what} past what stands about, without a fight: what is beyond the boss counts more.");
        while (Well() && until?.Invoke() != true)
        {
            await _bringPortal(cancellationToken).ConfigureAwait(false);
            var began = _player.Player().Position;
            await _bus.InvokeAsync(new WalkTo(grid, target, arriveWithin, Fight: false,
                Until: () => !Well() || until?.Invoke() == true || _player.Player().Position.DistanceTo(began) >= Stretch, What: what), cancellationToken).ConfigureAwait(false);
            if (_player.Player() is var now && (now.Area != from.Area || now.Position.DistanceTo(began) < Stretch))
                break; // (there, or a walk that ended for a reason of its own)
        }

        return Well();
    }
}
