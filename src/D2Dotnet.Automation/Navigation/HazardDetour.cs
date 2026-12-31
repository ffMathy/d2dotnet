using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

/// <summary>A path looked at again when dangerous ground lies on what is left of it.</summary>
/// <param name="Path">The way to take: round it, or the path as it was when that is cheaper.</param>
/// <param name="What">What lies on the path as it was, in a player's words; null when nothing does.</param>
/// <param name="StepsMore">How many steps more the way round is; 0 when there is none worth it.</param>
/// <param name="Cost">What the path as it was would cost, in steps the character would rather walk.</param>
internal sealed record HazardDetour(IReadOnlyList<Point> Path, string? What, int StepsMore, float Cost)
{
    /// <summary>True when the path goes round it.</summary>
    public bool IsRound { get; private init; }

    // How far ahead on the path it is looked for: no farther than the ground is seen.
    private const int Ahead = 60;

    // How far past it the way round joins the path again at the soonest.
    private const int Beyond = 25;

    /// <summary>
    /// <paramref name="path"/> with the stretch through dear ground (<see cref="MapGrid.Costs"/>) replaced by the cheapest way,
    /// its steps and what lies on it counted together; the path itself when nothing lies on it or nothing is cheaper.
    /// </summary>
    /// <param name="grid">The level's grid, with what its ground costs now.</param>
    /// <param name="path">The path from where the character stands.</param>
    /// <param name="shut">What a subtile costs a walk besides (a barricade across it); null: nothing.</param>
    public static HazardDetour Of(MapGrid grid, IReadOnlyList<Point> path, Func<Point, float>? shut = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(path);
        if (grid.Costs is not { } costs || path.Count < 3)
            return new(path, null, 0, 0);
        var last = -1;
        for (var i = Math.Min(Ahead, path.Count) - 1; i > 0 && last < 0; i--)
            if (costs[path[i]] > 0)
                last = i;
        if (last < 0)
            return new(path, null, 0, 0);
        // Back on it some way past it (straight back beside it would be a longer way round than there is), at a clear step.
        var on = Math.Min(last + Beyond, path.Count - 1);
        while (on < path.Count - 1 && costs[path[on]] > 0)
            on++;
        var stretch = path.Take(on + 1).ToList();
        var dear = costs.Sum(stretch.Skip(1));
        var what = costs.WhatIsOn(stretch);
        // (Nothing cheaper than the way through is looked for further: the search is over within its reach.)
        if (grid.FindPath(path[0], path[on], shut, Length(stretch) + dear + (shut is null ? 0 : stretch.Skip(1).Sum(shut)) - 0.5f) is not { Count: > 1 } round)
            return new(path, what, 0, dear);
        return new([.. round, .. path.Skip(on + 1)], what, (int)MathF.Round(Length(round) - Length(stretch)), dear) { IsRound = true };
    }

    private static float Length(IReadOnlyList<Point> path)
    {
        var sum = 0f;
        for (var i = 1; i < path.Count; i++)
            sum += path[i].X != path[i - 1].X && path[i].Y != path[i - 1].Y ? 1.4142135f : 1;
        return sum;
    }
}
