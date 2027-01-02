using System.Collections.Immutable;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): the Hammerdin's place to stand. Blessed Hammers spiral out from them
// (clockwise from 9 o'clock) and vanish on walls (Maxroll's Blessed Hammer guide), so the target is kept close, on the
// spiral's first turn, with open ground round them; koolo's Hammerdin asks the same with step.Distance(2, 2) (research:
// koolo internal/character/hammerdin.go).
// Close is not enough: every hammer flies one and the same way, whatever it is cast at, and passes by what stands beside it.
// Duriel 1 west and 3 south of them lost 1 % in ten seconds of hammers, 2 west and 2 north of them 88 % in 26 s (run3958 22:15:33
// and 22:16:43, 23 December 2026). So the target is brought onto that way, as measured in the running game.

/// <summary>A Hammerdin's place to stand: the target on the hammers' first turn, in the open.</summary>
public sealed class HammerPositioning : IPositioning
{
    /// <summary>The nearest the target is kept, in subtiles (closer, the hammers pass round it).</summary>
    public const double Near = 1;

    /// <summary>The furthest the target is kept, in subtiles (the spiral's first turn).</summary>
    public const double Far = 3.5;

    /// <summary>
    /// Where a hammer passes in its first turn, in subtiles from where it was cast (x east, y south), in order: west of the caster
    /// after 0.2 s, north after 0.6 s, east only after 0.9 s and 4 off, south after 1.4 s and 6 off, which is beyond <see cref="Far"/>.
    /// </summary>
    // (Measured with `probe flight --missile blessedhammer`, 15 hammers in the Spider Forest, each the same to a subtile.)
    public static ImmutableArray<Point> FirstTurn { get; } =
        [new(0, 1), new(-1, 1), new(-2, 1), new(-2, 0), new(-2, -1), new(-2, -2), new(-2, -3), new(-1, -3), new(0, -4), new(1, -4), new(2, -3), new(3, -3)];

    /// <summary>
    /// The whole way of a hammer: each subtile it comes to, from where it was cast (x east, y south), and after how many seconds. Some two and a half turns,
    /// each 4.7 wider than the last, always the same.
    /// </summary>
    // (The game lays it out as it is cast: 32 points to a turn, each 9600/65536 of a subtile further off, 77 subtiles in all, from the middle of the caster's own; D2MOO,
    // PATH_ComputePathBlessedHammer, https://github.com/ThePhrozenKeep/D2MOO. Its first twelve are the twelve measured above. The last few it does not live to reach.)
    internal static ImmutableArray<(Point Step, double Seconds)> Flight { get; } = LayOut();

    private static ImmutableArray<(Point Step, double Seconds)> LayOut()
    {
        const int Points = 77, ToATurn = 32;
        const double Further = 9600 / 65536.0;
        var way = ImmutableArray.CreateBuilder<(Point, double)>(Points);
        var (last, flown) = (new Point(0, 0), 0.0);
        for (var n = 1; way.Count < Points; n++)
        {
            var (sin, cos) = Math.SinCos(n * 2 * Math.PI / ToATurn);
            var next = new Point((int)Math.Floor(0.5 + cos * n * Further), (int)Math.Floor(0.5 + sin * n * Further));
            if (next == last)
                continue;
            flown += next.DistanceTo(last);
            if (SecondsFor(flown) > Flies)
                break;
            way.Add((next, SecondsFor(flown)));
            last = next;
        }

        return way.ToImmutable();
    }

    // How long a hammer flies for so many subtiles: it starts slower and gathers speed (missiles.txt: Vel 18, MaxVel 30).
    private static double SecondsFor(double subtiles) => (Math.Sqrt(AtFirst * AtFirst + 2 * Gathers * subtiles) - AtFirst) / Gathers;

    // (Fitted to 34 hammers followed in the Throne of Destruction, within a tenth of a second along the whole way; 2 January 2027.)
    private const double AtFirst = 15.5, Gathers = 4.3;

    // missiles.txt: Range 120, in the game's frames, 25 a second.
    private const double Flies = 120 / 25.0;

    /// <summary>A place to throw hammers from: the way to it, and how many of those about a hammer comes to there and how soon, beside where the character stands.</summary>
    /// <param name="Way">The steps to it, the first where the character stands.</param>
    /// <param name="Hit">How many a hammer comes to from there.</param>
    /// <param name="Worth">Each of them by how soon: 1 at once, 0 at the flight's end; one nearly dead twice that.</param>
    /// <param name="HitHere">How many from where the character stands.</param>
    /// <param name="WorthHere">The same for where the character stands.</param>
    internal sealed record Place(IReadOnlyList<Point> Way, int Hit, double Worth, int HitHere, double WorthHere);

    // So many steps off a better place is looked for; so long a place stays good before those about have moved; what a walk takes before its first step; and so much
    // better, in monsters, it must be to go there.
    // (A walk of two or three subtiles took 220 ms each, 21 in a row; run4694 16:30:55-16:31:06, 2 January 2027.)
    private const int StepsLooked = 6;
    internal const double StaysGood = 2;
    private const double StartOfAWalk = 0.15, RunSpeed = 9, MuchBetter = 0.5;

    // How much the spot itself counts, each beside it in a straight line counting 1.
    // (Of 16 steps to a spot, 6 ended on it, the others 1 to 1.4 beside it; runs 4695 to 4697, 2 January 2027.)
    private const double OnIt = 4;

    private static ImmutableArray<(int X, int Y)> Around { get; } = [(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)];

    /// <summary>
    /// The place a few steps off from which hammers come to most of <paramref name="pack"/> soonest, the walk there counted in; null when none is clearly better than where the
    /// character stands.
    /// </summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="grid">The ground about them.</param>
    /// <param name="pack">Those to be hit.</param>
    /// <param name="refused">A place not to go to.</param>
    internal Place? BetterPlace(Point from, MapGrid grid, IReadOnlyList<Monster> pack, Func<Point, bool> refused)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(refused);
        var (hitHere, worthHere) = WorthOf(from, grid, pack);
        Dictionary<Point, (int Hit, double Worth)> weighed = [];
        (int Hit, double Worth) Weighed(Point at) => weighed.TryGetValue(at, out var known) ? known : weighed[at] = WorthOf(at, grid, pack);
        // (A step ends on its spot or a subtile beside it, as often the one as the other, and those about move meanwhile: a place counts with those beside it.)
        double WithThoseBeside(Point at)
        {
            var (sum, weight) = (OnIt * Weighed(at).Worth, OnIt);
            foreach (var (dx, dy) in Around)
            {
                var beside = new Point(at.X + dx, at.Y + dy);
                if (!grid.IsWalkable(beside))
                    continue;
                var share = dx != 0 && dy != 0 ? 0.5 : 1;
                (sum, weight) = (sum + share * Weighed(beside).Worth, weight + share);
            }

            return sum / weight;
        }

        var cameFrom = new Dictionary<Point, (Point Before, int Steps, double Length)> { [from] = (from, 0, 0) };
        var open = new Queue<Point>([from]);
        (Point At, int Hit, double Worth, double Counted)? best = null;
        while (open.TryDequeue(out var at))
        {
            var (_, steps, length) = cameFrom[at];
            if (at != from && !refused(at))
            {
                var (hit, worth) = Weighed(at);
                var counted = WithThoseBeside(at) * (1 - (StartOfAWalk + length / RunSpeed) / StaysGood);
                if (counted >= worthHere + MuchBetter && (best is not { } b || counted > b.Counted))
                    best = (at, hit, worth, counted);
            }

            if (steps >= StepsLooked)
                continue;
            foreach (var (dx, dy) in Around)
            {
                var next = new Point(at.X + dx, at.Y + dy);
                if (!cameFrom.ContainsKey(next) && grid.IsWalkable(next) && grid.IsWalkable(new Point(next.X, at.Y)) && grid.IsWalkable(new Point(at.X, next.Y))
                    && !pack.Any(m => m.Position.DistanceTo(next) < Room(m)))
                {
                    cameFrom[next] = (at, steps + 1, length + (dx != 0 && dy != 0 ? 1.41 : 1));
                    open.Enqueue(next);
                }
            }
        }

        if (best is not { } found)
            return null;
        var way = new List<Point> { found.At };
        while (way[^1] != from)
            way.Add(cameFrom[way[^1]].Before);
        way.Reverse();
        return new Place(way, found.Hit, found.Worth, hitHere, worthHere);
    }

    // How many of the pack a hammer thrown from here comes to before a wall ends it, and each by how soon. One that walks up is hit where it gets to: beside the character, on
    // the side it comes from.
    internal (int Hit, double Worth) WorthOf(Point from, MapGrid grid, IReadOnlyList<Monster> pack)
    {
        var left = new List<(Point At, double Within, double There, double Counts)>(pack.Count);
        foreach (var m in pack)
        {
            var (off, beside) = (m.Position.DistanceTo(from), Math.Max(1, Room(m)) + 0.5);
            // (One that the next hammer kills strikes no more: it counts for two.)
            var counts = m.LifePercent <= SummonersFirstSelector.NearlyDead ? 2 : 1;
            left.Add(m.Mode is 2 or 15 && off > beside
                ? (new Point(from.X + (int)Math.Round((m.Position.X - from.X) * beside / off), from.Y + (int)Math.Round((m.Position.Y - from.Y) * beside / off)), Within(m), (off - beside) / RunSpeed, counts)
                : (m.Position, Within(m), 0, counts));
        }

        var (at, hit, worth, all) = (from, 0, 0.0, Flight[^1].Seconds);
        foreach (var (step, seconds) in Flight)
        {
            var next = new Point(from.X + step.X, from.Y + step.Y);
            if (left.Count == 0 || !grid.IsLineClear(at, next) || !grid.IsLineClear(new Point(next.X - 1, next.Y), new Point(next.X + 1, next.Y)))
                break;
            for (var i = left.Count - 1; i >= 0; i--)
            {
                if (next.DistanceTo(left[i].At) > left[i].Within)
                    continue;
                hit++;
                worth += left[i].Counts * Math.Max(0, 1 - Math.Max(seconds, left[i].There) / all);
                left.RemoveAt(i);
            }

            at = next;
        }

        return (hit, worth);
    }

    /// <summary>How far from a hammer's way the target may stand to be hit, in subtiles: half the width of most.</summary>
    // (Further off none was hit: an Abyss Knight 1.4 off, 20 hammers, run3963 23:36:34-56; Duriel 2 off, 1 % in ten seconds; a Corpulent 2.2
    // off, 13 hammers.)
    public const double HitWithin = 1;

    /// <summary>The ground round them that must be open (walkable), in subtiles: hammers vanish on a wall.</summary>
    public const int OpenRadius = 2;

    // How near its middle a hammer has to come to hit a monster: by how wide it is, where that is known.
    internal Func<Monster, double> Within { get; init; } = _ => HitWithin;

    // The ground round them, in subtiles, in which the turns after the first fly: with a wall nearer, they end on it.
    internal const int WiderTurns = 6;

    // How near its middle the character can stand beside a monster: nearer their bodies would overlap, and no step gets there.
    internal Func<Monster, double> Room { get; init; } = _ => 0;

    // A spot this near one that could not be got to is behind the same thing.
    private const double BesideBlocked = 2;

    /// <summary>How far a spot is looked for, in steps.</summary>
    public const int MaxWay = 30;

    /// <inheritdoc/>
    public bool HasShot(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        return OnSpiral(player.Position, target.Position, grid, Within(target));
    }

    /// <inheritdoc/>
    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid) => SpotToAttackFrom(player, target, grid, []);

    /// <summary>As the other, but none beside the spots the character could not get to: something stands in the way there.</summary>
    /// <param name="player">Them.</param>
    /// <param name="target">The monster.</param>
    /// <param name="grid">The ground about them.</param>
    /// <param name="blocked">The spots a walk to was blocked.</param>
    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid, IReadOnlyCollection<Point> blocked) => SpotToAttackFrom(player, target, grid, blocked, [target]);

    // The same, and none where the body of one of `about` is.
    internal Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid, IReadOnlyCollection<Point> blocked, IReadOnlyCollection<Monster> about)
    {
        ArgumentNullException.ThrowIfNull(blocked);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        var within = Within(target);
        if (!blocked.Contains(player.Position) && OnSpiral(player.Position, target.Position, grid, within) && IsOpen(player.Position, grid))
            return player.Position;
        // In the open first; a spot by a wall only when there is no open one (a corridor).
        bool Good(Point p) => OnSpiral(p, target.Position, grid, within) && !blocked.Any(b => b.DistanceTo(p) < BesideBlocked)
            && !about.Any(m => m.Position.DistanceTo(p) < Room(m));
        return (grid.FindPathTo(player.Position, p => Good(p) && IsOpen(p, grid), maxLength: MaxWay)
                ?? grid.FindPathTo(player.Position, Good, maxLength: MaxWay)) is { Count: > 0 } way
            ? way[^1]
            : null;
    }

    /// <summary>
    /// True when a hammer cast at <paramref name="from"/> passes the target at <paramref name="target"/> in its first turn, with
    /// no wall on its way there.
    /// </summary>
    public static bool OnSpiral(Point from, Point target, MapGrid grid) => OnSpiral(from, target, grid, HitWithin);

    internal static bool OnSpiral(Point from, Point target, MapGrid grid, double within)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return IsNear(from, target, grid) && Turn(from, target, grid, within) == true;
    }

    // How a hammer's first turn from here ends: at the target (true), at a wall (false), or past both (null). The cell of each step is looked
    // at itself: a line's ends are not tested, and step by step it went through any wall a subtile thick.
    private static bool? Turn(Point from, Point target, MapGrid grid, double within)
    {
        var at = from;
        foreach (var step in FirstTurn)
        {
            var next = new Point(from.X + step.X, from.Y + step.Y);
            if (!grid.IsLineClear(at, next) || !grid.IsLineClear(new Point(next.X - 1, next.Y), new Point(next.X + 1, next.Y)))
                return false;
            if (next.DistanceTo(target) <= within)
                return true;
            at = next;
        }

        return null;
    }

    /// <summary>
    /// True when a hammer cast at <paramref name="from"/> does not come to the target beside them: it ends at a wall first, or its first
    /// turn passes the target by. No attack on it from there.
    /// </summary>
    public static bool MissOneBeside(Point from, Point target, MapGrid grid) => MissOneBeside(from, target, grid, HitWithin);

    internal static bool MissOneBeside(Point from, Point target, MapGrid grid, double within)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return from.DistanceTo(target) <= Far && Turn(from, target, grid, within) != true;
    }

    /// <summary>How far off the hammers' first turn hits, in subtiles: its furthest point, and the width of who stands there.</summary>
    public const int HitRange = 5;

    // So many within so far of them are a crowd: hammers are thrown among it from an open spot whoever they hit first, as they fly on for 4.8 s, each
    // turn wider than the last.
    // (Counted a little further than the first turn goes: with a Venom Lord and an Oblivion Knight at 5.1, a Doom Knight on the hammers' way beside
    // them was no crowd, and stepped round; run4141 03:23:53, 26 December 2026.)
    internal const int CrowdAbout = 3, CrowdWithin = 7;

    /// <summary>True when a hammer cast at <paramref name="from"/> passes <paramref name="at"/> in its first turn, whoever it is cast at.</summary>
    public static bool Passes(Point from, Point at, MapGrid grid) => Passes(from, at, grid, HitWithin);

    internal static bool Passes(Point from, Point at, MapGrid grid, double within)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return Turn(from, at, grid, within) == true;
    }

    // So many subtiles of the way behind them lie on the hammers' first turn: whoever follows walks through it, wherever in the passage they walk.
    private const int OfTheWay = 3;

    // So many steps straight on behind them tell where those who follow come from, and so much further than their bodies touch they may stand.
    // (A tunnel due north behind them, 45 long, and a unique Sand Maggot with its brood ten deep to the east: 100 s and not one of them hit, from 75 % to 35 % life. Who follows into it
    // comes from the south, where a hammer's first step goes; run4642 01:58:20-02:00:08, 2 January 2027.)
    private const int Straight = 4;
    private const double Touching = 0.75;

    // This near one of them, in subtiles, a tunnel is not wide enough to get past it.
    private const double PastOne = 3.5;

    /// <summary>
    /// The way to the nearest place where those who follow walk into the hammers: open ground <paramref name="room"/> wide, or a spot in a
    /// passage whose last steps to it lie on the hammers' first turn (south round the corner of a tunnel, or east of those who come). Null for none.
    /// </summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="grid">The ground.</param>
    /// <param name="steps">How far it may be, in steps.</param>
    /// <param name="room">How far round a place the ground is open for it to be a room, in subtiles.</param>
    /// <param name="pack">Where those stand who follow: no step of the way is nearer to them than the character stands, so none leads past them.</param>
    /// <param name="refused">A place not to go to: one that could not be got to.</param>
    /// <param name="within">How near the middle of those who follow a hammer hits them.</param>
    /// <param name="body">How near them the character stands when they touch; 0: not known.</param>
    // (A tunnel of the Maggot Lair four wide, no room within 40 steps, a pack to the east where no hammer comes: 50 s and not one thrown, 40 % of their life left. Round the
    // corner 14 steps back it runs south, and who follows comes from the north, onto the hammers' way; run4636 00:47:13-00:48:03, 2 January 2027.)
    internal static IReadOnlyList<Point>? WayWhereTheyFollow(Point from, MapGrid grid, int steps, int room, IReadOnlyList<Point> pack, Func<Point, bool> refused,
        double within = HitWithin, double body = 0)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(refused);
        // (One beside them may stand a little nearer for the first step round a corner.)
        var near = Nearest(from) - 0.5;
        var cameFrom = new Dictionary<Point, (Point Before, int Steps)> { [from] = (from, 0) };
        var open = new Queue<Point>([from]);
        while (open.TryDequeue(out var at))
        {
            var (_, walked) = cameFrom[at];
            if (at != from && !refused(at) && Nearest(at) > near + 1 && (IsOpen(at, grid, room) || Behind(at).Take(HitRange + 1).Count(p => Passes(at, p, grid)) >= OfTheWay || HitsWhoTouch(at)))
                return [.. Behind(at).Reverse(), at];
            if (walked >= steps)
                continue;
            // (The straight steps before the slanted ones, so that the way bends no more than it must.)
            foreach (var (dx, dy) in Around)
            {
                var next = new Point(at.X + dx, at.Y + dy);
                if (!cameFrom.ContainsKey(next) && grid.IsWalkable(next) && grid.IsWalkable(new Point(next.X, at.Y)) && grid.IsWalkable(new Point(at.X, next.Y))
                    // (And beside one of them only away from it: no way past two in the tunnel to the far side of them.)
                    && Nearest(next) is var off && off >= near && (off >= PastOne || off > Nearest(at)))
                {
                    cameFrom[next] = (at, walked + 1);
                    open.Enqueue(next);
                }
            }
        }

        return null;

        // Whether the hammers hit whoever has come along the way up to the character, wherever in the passage they then stand.
        bool HitsWhoTouch(Point place)
        {
            if (body <= 0 || Behind(place).Take(Straight).ToList() is not { Count: Straight } way)
                return false;
            var (dx, dy) = (way[^1].X - place.X, way[^1].Y - place.Y);
            var touching = Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(y => new Point(place.X + x, place.Y + y)))
                .Where(p => p.DistanceTo(place) is var off && off >= body && off < body + Touching && (p.X - place.X) * dx + (p.Y - place.Y) * dy > 0
                    && grid.IsWalkable(p) && grid.IsLineClear(place, p)).ToList();
            return touching.Count > 0 && touching.Count(p => Passes(place, p, grid, within)) * 3 >= touching.Count * 2;
        }

        double Nearest(Point p) => pack.Count == 0 ? double.PositiveInfinity : pack.Min(m => m.DistanceTo(p));

        // The way to it, backwards, without the place itself.
        IEnumerable<Point> Behind(Point place)
        {
            for (var p = place; p != from;)
                yield return p = cameFrom[p].Before;
        }
    }

    /// <summary>True when the target is as near as the hammers' first turns go, on their way or beside it, nothing between.</summary>
    public static bool IsNear(Point from, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var d = from.DistanceTo(target);
        return d >= Near && d <= Far && grid.IsLineClear(from, target);
    }

    /// <summary>True when every subtile within <see cref="OpenRadius"/> of <paramref name="at"/> is walkable.</summary>
    public static bool IsOpen(Point at, MapGrid grid) => IsOpen(at, grid, OpenRadius);

    internal static bool IsOpen(Point at, MapGrid grid, int within)
    {
        ArgumentNullException.ThrowIfNull(grid);
        for (var dy = -within; dy <= within; dy++)
            for (var dx = -within; dx <= within; dx++)
                if (dx * dx + dy * dy <= within * within && !grid.IsWalkable(new Point(at.X + dx, at.Y + dy)))
                    return false;
        return true;
    }
}
