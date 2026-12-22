using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Where the monsters about will be when a blast called down now comes down (a Meteor falls for 2.4 s), and the spot that
/// will have the most of them: each goes on as it went the last moment, and one that comes at them or at their mercenary
/// stops there.
/// </summary>
/// <param name="motion">How each monster moved lately.</param>
public sealed class BlastForecast(MonsterMotionTracker motion)
{
    // How near one walks up to whom it comes at.
    private const double ArmsLength = 2;

    // One whose way passes this near to them or their mercenary comes at them.
    private const double ComesAt = 4;

    /// <summary>The spot for a blast, and who will stand in it.</summary>
    /// <param name="At">Where to call it down.</param>
    /// <param name="Hit">Who will be within the blast when it comes down.</param>
    public sealed record Spot(Point At, IReadOnlyList<Monster> Hit);

    /// <summary>Where <paramref name="monster"/> will stand in <paramref name="ahead"/>; null when it was not watched long enough to tell.</summary>
    /// <param name="monster">As read now.</param>
    /// <param name="ahead">The time until the blast.</param>
    /// <param name="fronts">Whom the monsters come at: them, and their mercenary.</param>
    public Point? PositionIn(Monster monster, TimeSpan ahead, IReadOnlyCollection<Point> fronts)
    {
        ArgumentNullException.ThrowIfNull(monster);
        ArgumentNullException.ThrowIfNull(fronts);
        if (motion.VelocityOf(monster) is not { } velocity)
            return null;
        var speed = Math.Sqrt(velocity.X * velocity.X + velocity.Y * velocity.Y);
        if (speed == 0)
            return monster.Position;
        var (way, dx, dy) = (speed * ahead.TotalSeconds, velocity.X / speed, velocity.Y / speed);
        foreach (var front in fronts)
        {
            double fx = front.X - monster.Position.X, fy = front.Y - monster.Position.Y;
            var along = fx * dx + fy * dy;
            // (Past it, or well beside its way: it goes elsewhere.)
            if (along >= 0 && Math.Abs(fx * dy - fy * dx) <= ComesAt)
                way = Math.Min(way, Math.Max(0, along - ArmsLength));
        }

        return new Point((int)Math.Round(monster.Position.X + dx * way), (int)Math.Round(monster.Position.Y + dy * way));
    }

    /// <summary>The spot that will have the most of <paramref name="monsters"/> in a blast in <paramref name="ahead"/>; null when none is watched.</summary>
    /// <param name="monsters">Those the blast hurts.</param>
    /// <param name="ahead">The time until the blast.</param>
    /// <param name="radius">How far the blast reaches.</param>
    /// <param name="fronts">Whom the monsters come at.</param>
    /// <param name="allowed">The spots the character may call it down on (all when null).</param>
    public Spot? Best(IEnumerable<Monster> monsters, TimeSpan ahead, int radius, IReadOnlyCollection<Point> fronts, Func<Point, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        var then = monsters.Select(m => (Monster: m, At: PositionIn(m, ahead, fronts))).Where(m => m.At is not null).Select(m => (m.Monster, At: m.At!.Value)).ToList();
        Spot? best = null;
        foreach (var at in then.Select(m => m.At).Distinct())
        {
            var hit = then.Where(m => m.At.DistanceTo(at) <= radius).ToList();
            if (hit.Count <= (best?.Hit.Count ?? 0))
                continue;
            // The middle of them when it has them all too: the one at the edge of the first spot is less of a guess then.
            var middle = new Point((int)Math.Round(hit.Average(m => m.At.X)), (int)Math.Round(hit.Average(m => m.At.Y)));
            var spot = hit.All(m => m.At.DistanceTo(middle) <= radius) ? middle : at;
            if (allowed is null || allowed(spot))
                best = new Spot(spot, [.. hit.Select(m => m.Monster)]);
            else if (allowed(at))
                best = new Spot(at, [.. hit.Select(m => m.Monster)]);
        }

        return best;
    }
}
