namespace D2Dotnet.Maps;

/// <summary>A patch of ground that is dear to walk on.</summary>
/// <param name="What">What it is, in a player's words ("the poison cloud"): patches of the same thing do not add up.</param>
/// <param name="At">Its middle.</param>
/// <param name="Reach">How far from it (subtiles) it costs the most.</param>
/// <param name="PerStep">What each step in it costs, in steps the character would rather walk elsewhere.</param>
public readonly record struct DearPatch(string What, Point At, int Reach, float PerStep);

/// <summary>
/// What the ground costs besides the step itself, for a while and round one place: the overlay a <see cref="MapGrid"/> is
/// searched with (<see cref="MapGrid.With"/>), the map untouched. Costs the most within a patch and falls off over the
/// <see cref="Fringe"/> subtiles round it; never a wall, so a place behind it stays in reach by the shortest crossing.
/// </summary>
public sealed class GroundCosts
{
    /// <summary>Over how many subtiles round a patch its cost falls off to nothing.</summary>
    public const int Fringe = 3;

    private readonly Rect _bounds;
    private readonly float[] _extra;
    private readonly IReadOnlyList<DearPatch> _patches;

    private GroundCosts(Rect bounds, float[] extra, IReadOnlyList<DearPatch> patches) => (_bounds, _extra, _patches) = (bounds, extra, patches);

    /// <summary>The costs of <paramref name="patches"/>; null when there are none.</summary>
    /// <param name="patches">The patches: of those of one thing the dearest counts where they overlap, different things add up.</param>
    public static GroundCosts? Of(IReadOnlyList<DearPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        IReadOnlyList<DearPatch> dear = [.. patches.Where(p => p.PerStep > 0)];
        if (dear.Count == 0)
            return null;
        var left = dear.Min(p => p.At.X - p.Reach - Fringe);
        var top = dear.Min(p => p.At.Y - p.Reach - Fringe);
        var bounds = new Rect(left, top, dear.Max(p => p.At.X + p.Reach + Fringe) - left + 1, dear.Max(p => p.At.Y + p.Reach + Fringe) - top + 1);
        var sum = new float[bounds.Width * bounds.Height];
        foreach (var thing in dear.GroupBy(p => p.What))
        {
            var one = new float[sum.Length];
            foreach (var patch in thing)
            {
                var wide = patch.Reach + Fringe;
                for (var y = patch.At.Y - wide; y <= patch.At.Y + wide; y++)
                {
                    for (var x = patch.At.X - wide; x <= patch.At.X + wide; x++)
                    {
                        var past = (float)patch.At.DistanceTo(new Point(x, y)) - patch.Reach;
                        if (past >= Fringe)
                            continue;
                        var i = (y - top) * bounds.Width + x - left;
                        one[i] = Math.Max(one[i], patch.PerStep * (1 - Math.Max(0, past) / Fringe));
                    }
                }
            }

            for (var i = 0; i < sum.Length; i++)
                sum[i] += one[i];
        }

        return new GroundCosts(bounds, sum, dear);
    }

    /// <summary>What entering <paramref name="p"/> costs besides the step, in steps; 0 where nothing is.</summary>
    public float this[Point p] =>
        p.X >= _bounds.X && p.Y >= _bounds.Y && p.X < _bounds.Right && p.Y < _bounds.Bottom ? _extra[(p.Y - _bounds.Y) * _bounds.Width + p.X - _bounds.X] : 0;

    /// <summary>What walking over <paramref name="points"/> costs besides the steps.</summary>
    public float Sum(IEnumerable<Point> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return points.Sum(p => this[p]);
    }

    /// <summary>What lies on <paramref name="points"/>, the dearest of it, in a player's words; null when nothing does.</summary>
    public string? WhatIsOn(IReadOnlyList<Point> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return _patches.Where(d => points.Any(p => p.DistanceTo(d.At) < d.Reach + Fringe)).OrderByDescending(d => d.PerStep).Select(d => d.What).FirstOrDefault();
    }
}
