using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

/// <summary>The walker's path helpers that need no walk: back onto a path, round monsters on it, what nearness to them costs.</summary>
public sealed partial class Walker
{
    /// <summary>
    /// The walk from <paramref name="at"/> back onto <paramref name="path"/> where it passes nearest, and on along it; null
    /// when it passes nowhere near, or there is no short walk to it.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character is.</param>
    /// <param name="path">The path found before.</param>
    public static IReadOnlyList<Point>? BackOnto(MapGrid grid, Point at, IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count == 0)
            return null;
        var nearest = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(at));
        return path[nearest].DistanceTo(at) <= 20 && grid.FindPathTo(at, p => p == path[nearest], maxLength: 40) is { } link
            ? [.. link, .. path.Skip(nearest + 1)]
            : null;
    }

    /// <summary>
    /// The monsters (at <paramref name="monsters"/>) standing on the next 25 steps of <paramref name="path"/> (within 2
    /// of it), and a way round them from <paramref name="me"/> when one exists that is at most 40 steps longer and keeps
    /// off them; null when none is on the way.
    /// </summary>
    public static (int Count, IReadOnlyList<Point>? Around)? MonstersOnWay(MapGrid grid, Point me, IReadOnlyList<Point> monsters,
        IReadOnlyList<Point> path, Point target)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(path);
        if (monsters.Count == 0)
            return null;
        var ahead = path.Take(25).ToList();
        var blocking = monsters.Where(m => ahead.Exists(p => Stops(p, m, me))).ToList();
        if (blocking.Count == 0)
            return null;
        // (A way dearer than one 40 steps longer, all of them diagonal, is of no use: not searched for. With none round
        // them, the whole Chaos Sanctuary was searched, 0.9 s.)
        var around = grid.FindPath(me, target, p => InTheirWay(p, monsters, me) ? 1000f : 0f, (path.Count + 40) * 1.4143f + (grid.Costs?.Sum(path) ?? 0));
        var clear = around is not null && around.Count <= path.Count + 40 && !around.Take(25).Any(p => InTheirWay(p, monsters, me));
        return (blocking.Count, clear ? around : null);
    }

    /// <summary>
    /// Whether the character cannot step on <paramref name="p"/> from <paramref name="me"/> for the monster at <paramref name="monster"/>: a monster takes up three subtiles each way
    /// and the character one on each side of their own, so their middles come no nearer than this. A step that leads away from one they already stand against is free.
    /// </summary>
    // (Reckoned as one subtile each: a way two steps beside a Strangler at the edge of the lava was walked against for 16 s, 100 % to 59 % of their life, and out of the game;
    // run4502 08:11:35-08:11:53, 30 December 2026. The game's own flags there: three by three for the Strangler, a cross of five for the character.)
    // (A step away is free: whoever stands beside the character, or behind, is on the very spot every way begins at, and none led round them. A Zealot that had come up to Kessra
    // "filled" the open ground before the Council's temple, 60 wide, and the run past them all became a fight with them all; run4461 21:16:03, 29 December 2026.)
    internal static bool Stops(Point p, Point monster, Point me)
    {
        static int Squared(Point a, Point b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
        return p != me && Squared(p, monster) is <= NoRoom and var there && there <= Squared(me, monster);
    }

    // Two steps one way and one the other, squared: from there nearer the two of them overlap.
    private const int NoRoom = 5;

    /// <summary>Whether one of <paramref name="monsters"/> stops the character there (<see cref="Stops"/>).</summary>
    internal static bool InTheirWay(Point p, IReadOnlyList<Point> monsters, Point me)
    {
        foreach (var m in monsters)
        {
            if (Stops(p, m, me))
                return true;
        }

        return false;
    }

    /// <summary>How much a subtile that one of <paramref name="monsters"/> stops the character on costs a run past them: some thirty steps' worth, so any gap that has room is taken first.</summary>
    internal static float Body(Point p, IReadOnlyList<Point> monsters, Point me) => InTheirWay(p, monsters, me) ? 30 : 0;

    /// <summary>
    /// How much a subtile of a barricade's gate standing at one of <paramref name="gates"/> costs a walk: across it some 30 steps' worth, the time it takes to break it down.
    /// </summary>
    // (The game's map holds the gap open and the gate is a monster in it: pressed against for up to 2.7 s at each, under fire, before the way round was looked for; Arreat Plateau,
    // run4405 05:29:07-05:32:36, 29 December 2026.)
    internal static float Shut(Point p, IReadOnlyList<Point> gates) => gates.Any(g => Math.Max(Math.Abs(g.X - p.X), Math.Abs(g.Y - p.Y)) <= 2) ? 6 : 0;

    /// <summary>
    /// How much a subtile near <paramref name="stunners"/> costs any walk: up to 6 for one next to one of them, nothing from 8 away, and at most 12 for a pack, so that a way
    /// some steps longer keeps out of their reach, and one much longer is not taken for them.
    /// </summary>
    // (The user, 28 December 2026: "Maybe stunners should penalize the pathfinding a bit, both for teleport and walking paths." Eight Maulers in the Durance's second level held the
    // character until 91 % of their life was 23 %; run4366 18:27:07-18:27:10.)
    internal static float Stunning(Point p, IReadOnlyList<Point> stunners)
    {
        var cost = 0f;
        foreach (var m in stunners)
            cost += Math.Max(0, 8 - (float)p.DistanceTo(m)) * 0.75f;
        return Math.Min(12, cost);
    }

    /// <summary>
    /// How much a subtile within the shots of <paramref name="shooters"/>, who hit hard from afar, costs a walk without a fight beside <see cref="Danger"/>: up to 1.5 for one, nothing from
    /// as far as a shot flies, and at most 6 for a pack: round their fire where the ground leaves room for it, and through it where only that leads on.
    /// </summary>
    // (Past Burning Souls at some 20 steps in the open Plains of Despair, nothing within 10 of the way: 91 % to 49 % of their life in 2 s, and 100 % to 65 % in the first second back;
    // run4472 23:40:43 and 23:41:01, 29 December 2026.)
    internal static float UnderFire(Point p, IReadOnlyList<Point> shooters)
    {
        var cost = 0f;
        foreach (var m in shooters)
            cost += Math.Max(0, 1 - (float)p.DistanceTo(m) / Data.MonsterStrength.ShotReach) * 1.5f;
        return Math.Min(6, cost);
    }

    /// <summary>
    /// How much a subtile near <paramref name="monsters"/> costs a walk without a fight: up to 3 for one next to a monster, nothing from 10 away, and at most 15 for a pack: right
    /// past one is worth some thirty steps of a way round, through a pack one of some two hundred.
    /// </summary>
    // (One monster beside the way was worth nine hundred steps, a hundred seconds of running: with the High Council after the character, 60 steps from the open stairs, the way was
    // sent from one side of the temple to the other for 27 s until they were caught; the same stairs were reached in 5 to 13 s with none in between; run4369 18:54:31-18:54:58,
    // 28 December 2026.)
    public static float Danger(Point p, IReadOnlyList<Point> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        var cost = 0f;
        foreach (var m in monsters)
            cost += Math.Max(0, 10 - (float)p.DistanceTo(m)) * 0.3f;
        return Math.Min(15, cost);
    }
}
