using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

/// <summary>
/// Where and when their last blink (a Teleport, a Blade Warp, a Leap: any class's) set them down, told by the mobility that cast
/// it; read by what follows a landing up (<see cref="Combat.CrowdBlast"/>: a blast where those coming at them will be).
/// </summary>
// (The user's rule, 15 December 2026: "every time the bot teleports, it should also cast meteor on itself as long as there are
// monsters that are headed towards the bot", a Meteor meaning any spell that comes down on a spot.)
public sealed class BlinkLandings
{
    private readonly TimeProvider _time;
    private (Point At, DateTimeOffset When, bool Followed)? _last;
    private Point? _blasted;

    // A landing this near the spot blasted before the hop is followed up already.
    private const int SameSpot = 6;

    /// <summary>Landings timed by <paramref name="time"/>.</summary>
    public BlinkLandings(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>A blink set them down at <paramref name="at"/> now.</summary>
    public void Landed(Point at)
    {
        _last = (at, _time.GetUtcNow(), _blasted is { } spot && spot.DistanceTo(at) <= SameSpot);
        _blasted = null;
    }

    /// <summary>A blast was cast at <paramref name="landing"/> before the hop there: the landing needs no other.</summary>
    public void BlastedAhead(Point landing) => _blasted = landing;

    /// <summary>
    /// Where the last landing was, when it is no longer ago than <paramref name="within"/> and nothing has followed it up yet;
    /// null otherwise.
    /// </summary>
    public Point? Fresh(TimeSpan within) =>
        _last is { Followed: false } last && _time.GetUtcNow() - last.When <= within ? last.At : null;

    /// <summary>The last landing has been followed up: it is no longer <see cref="Fresh"/>.</summary>
    public void FollowedUp()
    {
        if (_last is { } last)
            _last = last with { Followed = true };
    }
}
