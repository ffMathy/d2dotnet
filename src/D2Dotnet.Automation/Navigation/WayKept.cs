namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// Which of two ways a walk past monsters takes, when the one just found leads elsewhere than the one the character is on: the first change is free, and each after it
/// must spare twice as much as the one before, so that monsters beside both ways cannot send the character from one to the other for long.
/// </summary>
/// <remarks>
/// (Two ways to Anya through the Frozen River, a pack beside each, and the nearer one always the dearer: 3 minutes to and fro over the same 60 steps, each pack coming along, until their
/// life was short and the character went to town; run4664 10:32:00-10:35:04, 2 January 2027.)
/// </remarks>
internal sealed class WayKept
{
    /// <summary>What the second change of way must spare, in steps: right past a pack for some ten of them.</summary>
    public const float SecondChange = 150;

    // So many steps along, a way this far from the other is another one, and not the same one round a monster.
    private const int Along = 30, Apart = 15;

    private int _changes;

    /// <summary>The way to take: <paramref name="found"/>, or <paramref name="onward"/> when the change is not worth it.</summary>
    /// <param name="onward">The way the character is on, from where they stand; null when they are on none.</param>
    /// <param name="found">The cheapest way from there now; null when there is none.</param>
    /// <param name="cost">What entering a subtile costs besides its step.</param>
    public IReadOnlyList<Point>? Choose(IReadOnlyList<Point>? onward, IReadOnlyList<Point>? found, Func<Point, float> cost)
    {
        if (onward is not { Count: > 0 } || found is not { Count: > 0 } || !LeadsElsewhere(onward, found))
            return found;
        if (_changes > 0 && CostOf(onward, cost) - CostOf(found, cost) < SecondChange * (1 << Math.Min(_changes - 1, 10)))
            return onward;
        _changes++;
        return found;
    }

    private static bool LeadsElsewhere(IReadOnlyList<Point> onward, IReadOnlyList<Point> found)
    {
        var there = found[Math.Min(Along, found.Count - 1)];
        return onward.All(p => p.DistanceTo(there) > Apart);
    }

    private static float CostOf(IReadOnlyList<Point> way, Func<Point, float> cost)
    {
        var sum = 0f;
        for (var i = 1; i < way.Count; i++)
            sum += (float)way[i].DistanceTo(way[i - 1]) + Math.Max(0, cost(way[i]));
        return sum;
    }
}
