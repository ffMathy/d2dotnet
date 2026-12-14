using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// Where she has been in each level of this game, noted at every heartbeat: ground she has fought clear or passed over, the
/// way to fall back. (Her hops out of a pack in the Chaos Sanctuary took the spot farthest from the monsters she saw, which
/// was the ground ahead she had not seen yet: 89 steps on, beside the next pack, and out of the level within seconds.)
/// </summary>
public sealed class WalkedGround : IHeartbeatGuard
{
    /// <summary>The order the beat runs it in: last, when nothing has interrupted.</summary>
    public const int DefaultOrder = 500;

    /// <summary>How near a place she has been is known ground.</summary>
    public const int Near = 8;

    // Two notes apart, and a jump no hop makes (a portal, a waypoint): not a way she went.
    private const int Apart = 5, Jump = 45;

    // (A beat can come from another thread's wait.)
    private readonly Lock _gate = new();
    private readonly Dictionary<AreaId, List<(Point From, Point To)>> _ways = [];
    private (AreaId Area, Point At)? _last;

    /// <inheritdoc/>
    public int Order => DefaultOrder;

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Note(context.Player.Area, context.Player.Position);
    }

    /// <summary>She is at <paramref name="at"/> in <paramref name="area"/>.</summary>
    public void Note(AreaId area, Point at)
    {
        lock (_gate)
        {
            if (area.IsTown() || at == default)
            {
                _last = null;
                return;
            }

            if (_last is { } last && last.Area == area && last.At.DistanceTo(at) < Apart)
                return;
            if (!_ways.TryGetValue(area, out var ways))
                _ways[area] = ways = [];
            ways.Add((_last is { } from && from.Area == area && from.At.DistanceTo(at) <= Jump ? from.At : at, at));
            _last = (area, at);
        }
    }

    /// <summary>Whether <paramref name="spot"/> in <paramref name="area"/> is within <see cref="Near"/> of where she has been.</summary>
    public bool Knows(AreaId area, Point spot) => Since(area, spot) is not null;

    /// <summary>
    /// How early she first came within <see cref="Near"/> of <paramref name="spot"/> in <paramref name="area"/>, as a number
    /// that is lower the earlier (0: where she came in); null when never.
    /// </summary>
    public int? Since(AreaId area, Point spot)
    {
        lock (_gate)
            return _ways.TryGetValue(area, out var ways) && ways.FindIndex(w => Off(spot, w.From, w.To) <= Near) is var first and >= 0 ? first : null;
    }

    /// <summary>All of it forgotten: a new game, its levels laid out or filled anew.</summary>
    public void ForgetGame()
    {
        lock (_gate)
        {
            _ways.Clear();
            _last = null;
        }
    }

    // How far a spot is from the line between two.
    private static double Off(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        var along = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        var (x, y) = (a.X + along * dx - p.X, a.Y + along * dy - p.Y);
        return Math.Sqrt(x * x + y * y);
    }
}
