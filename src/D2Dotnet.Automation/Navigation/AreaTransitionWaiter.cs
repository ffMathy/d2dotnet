using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of docs/architecture.md: the SampleBot's Bot.WaitWhileIn, WaitForArea and WaitWhileLoading (Bot.Travel.cs),
// moved verbatim with their comments. What changed: the times come from the clock's TimeProvider (the system's in the
// bot, so the same as DateTime.UtcNow); the waits were the clock's already.
// Stage 61: the waits are asynchronous (WaitWhileInAsync, WaitForAreaAsync, WaitWhileLoadingAsync), each awaited on the
// clock with the same duration and name, a token passed down; nothing else changed.

/// <summary>The waits between areas: out of one, into another, through the loading screen.</summary>
/// <remarks>
/// Default <see cref="AreaTransitionWaiter"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IAreaTransitionWaiter"/></example>
public interface IAreaTransitionWaiter
{
    /// <summary>
    /// Until she leaves <paramref name="start"/> (or <paramref name="seconds"/> pass; a loading screen keeps it going).
    /// With <paramref name="stillFor"/>: also over once she has stood still in the same spot that long with no loading
    /// screen (a click that took her nowhere).
    /// </summary>
    Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Until the game says she is in <paramref name="area"/> (and its units have had a moment to load); false when
    /// <paramref name="seconds"/> pass first (a loading screen keeps it going).
    /// </summary>
    Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default);

    /// <summary>Waits for the loading screen between areas to go (15 s at most).</summary>
    Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default);
}

/// <summary>The waits between areas, over the game's reads and the clock.</summary>
public sealed class AreaTransitionWaiter : IAreaTransitionWaiter
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>Waits that read <paramref name="reader"/> and wait on <paramref name="clock"/>.</summary>
    /// <param name="reader">Her area and spot, and the loading screen.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">Where the time each arrival took is written; null for nowhere.</param>
    public AreaTransitionWaiter(GameReader reader, IGameClock clock, ILogger<AreaTransitionWaiter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _clock) = (reader, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // After a warp's click: until the player is out of the level, a loading screen (however long) not counting as
    // the click having failed (it was taken for one after 8 seconds, and the warp clicked again mid-load).
    // Until she leaves the area (or the time is up). With stillFor: also over once she has stood still, in the same spot,
    // that long with no loading screen: a click that took her nowhere (8 s waited for nothing, each time).
    /// <inheritdoc />
    public async Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddSeconds(seconds);
        var (spot, since) = (_reader.ReadMainPlayer()?.Position ?? default, Now());
        while (Now() < deadline && _reader.ReadMainPlayer() is var me && (me?.Area ?? start) == start)
        {
            if (_reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, Now().AddSeconds(3).Ticks), DateTimeKind.Utc);
                since = Now();
            }
            else if (me is not null && me.Position.DistanceTo(spot) > 1)
                (spot, since) = (me.Position, Now());
            else if (stillFor is { } still && Now() - since > TimeSpan.FromSeconds(still))
                return;
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "WaitWhileIn", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddSeconds(seconds);
        var (phases, loading) = (new PhaseTimes(_clock.Time), false);
        while (Now() < deadline)
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(150), "WaitForArea", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadMenus().LoadingScreen)
            {
                if (!loading)
                    phases.Ended("until the loading screen");
                loading = true;
                deadline = new DateTime(Math.Max(deadline.Ticks, Now().AddSeconds(3).Ticks), DateTimeKind.Utc);
                continue;
            }

            if (_reader.ReadMainPlayer() is { } p && p.Area == area)
            {
                phases.Ended(loading ? "the loading screen" : "no loading screen seen,");
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(300), "WaitForArea", cancellationToken).ConfigureAwait(false); // the level's units load
                phases.Ended("its units");
                NavigationLog.Line(_logger, $"Into {area}: {phases}.");
                return true;
            }
        }

        return false;
    }

    // Waits for the loading screen between areas to go.
    /// <inheritdoc />
    public async Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddSeconds(15);
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(300), "WaitWhileLoading", cancellationToken).ConfigureAwait(false);
        while (Now() < deadline && _reader.ReadMenus().LoadingScreen)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(200), "WaitWhileLoading", cancellationToken).ConfigureAwait(false);
    }
}
