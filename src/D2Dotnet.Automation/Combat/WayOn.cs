using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>Whether the ground leads on from a spot, away from the monsters: not a dead end one on foot is caught in.</summary>
// (Stepped back from two Urdars into a dead end ten wide and fourteen deep, their portal near its mouth, Kessra stood there between them for 25 s with "no spot clear of them within
// reach" and the game was left at 15 % of their life; run4498 06:44:16-06:44:44, 30 December 2026.)
internal static class WayOn
{
    // So many steps on from the spot, the ground leads on: a step back's length and as much again nearly.
    private const int Steps = 25;

    // The way on comes no nearer to a monster than this, or than the spot itself stands to it.
    private const int NotNearer = 12;

    /// <summary>Asks of a spot whether one there can run on: over <paramref name="grid"/>, nearer to none of <paramref name="monsters"/>.</summary>
    /// <param name="grid">The ground.</param>
    /// <param name="monsters">The monsters run from.</param>
    public static Func<Point, bool> From(MapGrid grid, IReadOnlyList<Monster> monsters)
    {
        // (Asked of every spot of a search: answered once for each three by three.)
        var known = new Dictionary<Point, bool>();
        return spot =>
        {
            var block = new Point(spot.X / 3, spot.Y / 3);
            return known.TryGetValue(block, out var leads) ? leads : known[block] = LeadsOn(grid, spot, monsters);
        };
    }

    /// <summary>Whether one at <paramref name="spot"/> can run on for a while without coming nearer to any of <paramref name="monsters"/>.</summary>
    /// <param name="grid">The ground.</param>
    /// <param name="spot">Where a step back would end.</param>
    /// <param name="monsters">The monsters run from.</param>
    public static bool LeadsOn(MapGrid grid, Point spot, IReadOnlyList<Monster> monsters)
    {
        var keep = monsters.Select(m => (At: m.Position, Off: Math.Min(NotNearer, m.Position.DistanceTo(spot))))
            .Where(m => m.At.DistanceTo(spot) <= Steps + NotNearer).ToList();
        var seen = new HashSet<Point> { spot };
        var edge = new List<Point> { spot };
        for (var step = 1; step <= Steps; step++)
        {
            var next = new List<Point>();
            foreach (var at in edge)
                foreach (var to in (ReadOnlySpan<Point>)[new(at.X + 1, at.Y), new(at.X - 1, at.Y), new(at.X, at.Y + 1), new(at.X, at.Y - 1)])
                    if (grid.IsWalkable(to) && !seen.Contains(to) && keep.TrueForAll(m => to.DistanceTo(m.At) >= m.Off))
                    {
                        seen.Add(to);
                        next.Add(to);
                    }

            if (next.Count == 0)
                return false;
            edge = next;
        }

        return true;
    }
}
