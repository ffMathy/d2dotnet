using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of docs/architecture.md: the SampleBot's Bot.WaitWhileIn, WaitForArea and WaitWhileLoading (Bot.Travel.cs),
// moved verbatim with their comments. What changed: the times come from the clock's TimeProvider (the system's in the
// bot, so the same as DateTime.UtcNow); the waits were the clock's already.

/// <summary>The waits between areas: out of one, into another, through the loading screen.</summary>
public interface IAreaTransitionWaiter
{
    /// <summary>
    /// Until she leaves <paramref name="start"/> (or <paramref name="seconds"/> pass; a loading screen keeps it going).
    /// With <paramref name="stillFor"/>: also over once she has stood still in the same spot that long with no loading
    /// screen (a click that took her nowhere).
    /// </summary>
    void WaitWhileIn(AreaId start, int seconds, double? stillFor = null);

    /// <summary>
    /// Until the game says she is in <paramref name="area"/> (and its units have had a moment to load); false when
    /// <paramref name="seconds"/> pass first (a loading screen keeps it going).
    /// </summary>
    bool WaitForArea(AreaId area, int seconds);

    /// <summary>Waits for the loading screen between areas to go (15 s at most).</summary>
    void WaitWhileLoading();
}

/// <summary>The waits between areas, over the game's reads and the clock.</summary>
public sealed class AreaTransitionWaiter : IAreaTransitionWaiter
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;

    /// <summary>Waits that read <paramref name="reader"/> and wait on <paramref name="clock"/>.</summary>
    /// <param name="reader">Her area and spot, and the loading screen.</param>
    /// <param name="clock">The waits and the times.</param>
    public AreaTransitionWaiter(GameReader reader, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _clock) = (reader, clock);
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // After a warp's click: until the player is out of the level, a loading screen (however long) not counting as
    // the click having failed (it was taken for one after 8 seconds, and the warp clicked again mid-load).
    // Until she leaves the area (or the time is up). With stillFor: also over once she has stood still, in the same spot,
    // that long with no loading screen: a click that took her nowhere (8 s waited for nothing, each time).
    /// <inheritdoc />
    public void WaitWhileIn(AreaId start, int seconds, double? stillFor = null)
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
            _clock.Sleep(TimeSpan.FromMilliseconds(100), "WaitWhileIn");
        }
    }

    /// <inheritdoc />
    public bool WaitForArea(AreaId area, int seconds)
    {
        var deadline = Now().AddSeconds(seconds);
        while (Now() < deadline)
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(150), "WaitForArea");
            if (_reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, Now().AddSeconds(3).Ticks), DateTimeKind.Utc);
                continue;
            }

            if (_reader.ReadMainPlayer() is { } p && p.Area == area)
            {
                _clock.Sleep(TimeSpan.FromMilliseconds(300), "WaitForArea"); // the level's units load
                return true;
            }
        }

        return false;
    }

    // Waits for the loading screen between areas to go.
    /// <inheritdoc />
    public void WaitWhileLoading()
    {
        var deadline = Now().AddSeconds(15);
        _clock.Sleep(TimeSpan.FromMilliseconds(300), "WaitWhileLoading");
        while (Now() < deadline && _reader.ReadMenus().LoadingScreen)
            _clock.Sleep(TimeSpan.FromMilliseconds(200), "WaitWhileLoading");
    }
}
