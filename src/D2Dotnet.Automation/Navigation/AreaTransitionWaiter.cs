using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of the architecture's migration: the SampleBot's Bot.WaitWhileIn, WaitForArea and WaitWhileLoading (Bot.Travel.cs),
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
    /// Until the character leaves <paramref name="start"/> (or <paramref name="seconds"/> pass; a loading screen keeps it going).
    /// With <paramref name="stillFor"/>: also over once the character has stood still in the same spot that long with no loading
    /// screen (a click that took them nowhere).
    /// </summary>
    Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Until the game says the character is in <paramref name="area"/> (and its units have had a moment to load); false when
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
    /// <param name="reader">Their area and spot, and the loading screen.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">Where the time each arrival took is written; null for nowhere.</param>
    public AreaTransitionWaiter(GameReader reader, IGameClock clock, ILogger<AreaTransitionWaiter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _clock) = (reader, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// The enemies near them: with any within 10, a click that has not set them off in 0.4 s has taken them nowhere, and the character sees to
    /// them instead (null: the full time is waited whoever is there).
    /// </summary>
    public Lazy<MonsterQueries>? Monsters { get; init; }

    private const double StillBesideThem = 0.4;

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // After a warp's click: until the player is out of the level, a loading screen (however long) not counting as
    // the click having failed (it was taken for one after 8 seconds, and the warp clicked again mid-load).
    // Until the character leaves the area (or the time is up). With stillFor: also over once the character has stood still, in the same spot,
    // that long with no loading screen: a click that took them nowhere (8 s waited for nothing, each time).
    /// <inheritdoc />
    public async Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddSeconds(seconds);
        var (spot, since, up) = (_reader.ReadMainPlayer()?.Position ?? default, Now(), (DateTime?)null);
        while ((Now() < deadline || up is not null) && _reader.ReadMainPlayer() is var me && (me?.Area ?? start) == start)
        {
            if (_reader.ReadMenus().LoadingScreen)
            {
                up ??= Now();
                if (Now() - up >= Load)
                    deadline = new DateTime(Math.Max(deadline.Ticks, Now().AddSeconds(3).Ticks), DateTimeKind.Utc);
                since = Now();
                await _clock.DelayAsync(Poll, "WaitWhileIn", cancellationToken).ConfigureAwait(false);
                continue;
            }

            up = null;
            if (me is not null && me.Position.DistanceTo(spot) > 1)
                (spot, since) = (me.Position, Now());
            else if (stillFor is { } still && Now() - since is var stood && (stood > TimeSpan.FromSeconds(still)
                     || stood > TimeSpan.FromSeconds(StillBesideThem) && me is not null && Monsters?.Value.Enemies(me.Position, 10).Any() == true))
                return;
            await _clock.DelayAsync(Poll, "WaitWhileIn", cancellationToken).ConfigureAwait(false);
        }
    }

    // How often a load is looked at: the character moves on as soon as it is over, not up to a fifth of a second later.
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(25);

    // The loading flag up without a break for this long is a load, and the wait is given more time; for less, only until it is down. (The game sets it for a moment at a teleport and at
    // a click on a portal that takes them nowhere. 119 s waited for Lut Gholein in front of the portal, wedged in a corner of Tal Rasha's Tomb: each moment of it gave the wait 3 s
    // more; run4585 11:40:24-11:42:25, 31 December 2026. The overlay's LoadWatch reckons the same.)
    private static readonly TimeSpan Load = TimeSpan.FromMilliseconds(500);

    // Without a loading screen seen, this long in the area before it counts: the screen may come a moment after the area.
    private static readonly TimeSpan Steady = TimeSpan.FromMilliseconds(150);

    // The most waited for the level's units round them, and for a loading screen to come up at all.
    private static readonly TimeSpan UnitsAtMost = TimeSpan.FromMilliseconds(300);

    // The last arrival waited out, so a second wait for the same load is none.
    private (AreaId Area, DateTime At)? _arrived;

    /// <inheritdoc />
    public async Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddSeconds(seconds);
        var began = Now();
        var (phases, loading, there, up, moments) = (new PhaseTimes(_clock.Time), false, (DateTime?)null, (DateTime?)null, 0);
        while (Now() < deadline || up is not null)
        {
            await _clock.DelayAsync(Poll, "WaitForArea", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadMenus().LoadingScreen)
            {
                if (!loading)
                    phases.Ended("until the loading screen");
                loading = true;
                if (up is null)
                    moments++;
                up ??= Now();
                if (Now() - up >= Load)
                    deadline = new DateTime(Math.Max(deadline.Ticks, Now().AddSeconds(3).Ticks), DateTimeKind.Utc);
                continue;
            }

            up = null;
            if (_reader.ReadMainPlayer()?.Area != area)
            {
                there = null;
                continue;
            }

            there ??= Now();
            if (!loading && Now() - there < Steady)
                continue;
            phases.Ended(loading ? "the loading screen" : "no loading screen seen,");
            await WaitForUnitsAsync("WaitForArea", cancellationToken).ConfigureAwait(false);
            phases.Ended("its units");
            NavigationLog.Line(_logger, $"Into {area}: {phases}.");
            _arrived = (area, Now());
            return true;
        }

        NavigationLog.Line(_logger, $"Not into {area} after {(Now() - began).TotalSeconds:F1} s: in {_reader.ReadMainPlayer()?.Area.ToString() ?? "no level"}, the loading flag up {moments} times.");
        return false;
    }

    // Waits for the loading screen between areas to go: not at all for a load WaitForAreaAsync has just waited out (300 ms
    // stood after every waypoint to another act).
    /// <inheritdoc />
    public async Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default)
    {
        if (_arrived is { } arrived && Now() - arrived.At < TimeSpan.FromSeconds(1)
            && !_reader.ReadMenus().LoadingScreen && _reader.ReadMainPlayer()?.Area == arrived.Area)
            return;
        var (start, deadline, loading, there) = (Now(), Now().AddSeconds(15), false, (DateTime?)null);
        // (When, under the loading screen, their new level and its units could already be read: to tell the game's load from
        // a flag that stays up after it, 4 to 6 s from a town portal to town on every trip, 17 December 2026.)
        (DateTime? Area, DateTime? Units, AreaId From) underScreen = (null, null, _reader.ReadMainPlayer()?.Area ?? AreaId.None);
        while (Now() < deadline)
        {
            await _clock.DelayAsync(Poll, "WaitWhileLoading", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadMenus().LoadingScreen)
            {
                loading = true;
                if (_reader.ReadMainPlayer() is { Area: not AreaId.None } me && me.Area != underScreen.From)
                {
                    underScreen.Area ??= Now();
                    if (underScreen.Units is null && UnitsThere())
                        underScreen.Units = Now();
                }
                continue;
            }

            if (loading)
            {
                NavigationLog.Line(_logger, $"Loading screen gone after {(Now() - start).TotalMilliseconds:F0} ms; under it the new level read at "
                    + $"{(underScreen.Area is { } a ? $"{(a - start).TotalMilliseconds:F0} ms" : "no time")}, its units at "
                    + $"{(underScreen.Units is { } u ? $"{(u - start).TotalMilliseconds:F0} ms" : "no time")}.");
                return;
            }
            // No loading screen: over once one had time to come up, sooner with them and the level's units there.
            there = _reader.ReadMainPlayer() is { Area: not AreaId.None } ? there ?? Now() : null;
            if (Now() - start >= UnitsAtMost || (there is { } since && Now() - since >= Steady && UnitsThere()))
                return;
        }
    }

    // Until the level's units are read round them (300 ms were stood here whatever was there).
    private async Task WaitForUnitsAsync(string why, CancellationToken cancellationToken)
    {
        var until = Now() + UnitsAtMost;
        while (!UnitsThere() && Now() < until)
            await _clock.DelayAsync(Poll, why, cancellationToken).ConfigureAwait(false);
    }

    // An object or a monster (a townsperson) of the level the character is in: close to them, so none left over from the last one.
    private bool UnitsThere() =>
        _reader.ReadMainPlayer() is { } me
        && (_reader.ReadObjects().Any(o => o.Position.DistanceTo(me.Position) < 80)
            || _reader.ReadMonsters().Any(m => m.Position.DistanceTo(me.Position) < 80));
}
