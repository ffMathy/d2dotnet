using System.Collections.Immutable;

namespace D2Dotnet.Automation.Items.Packing;

/// <summary>An item picked up from one place and put down in another.</summary>
internal readonly record struct PackingMove(uint Id, int FromX, int FromY, int X, int Y);

/// <summary>When moving items about is worth the clicks.</summary>
internal sealed record PackingOptions
{
    /// <summary>The finds more a move must make room for, to be made for room alone: a move takes half a second.</summary>
    public double FindsPerMove { get; init; } = 0.5;

    /// <summary>The moves made at most at one time.</summary>
    public int MostMoves { get; init; } = 8;
}

/// <summary>
/// Where an item goes in a grid, and which are moved for more room: of every place, the one that leaves room for the most of
/// what the character finds. A layout's room is how many more finds go in before one does not, over the same runs of finds in the
/// sizes the character really finds them.
/// </summary>
/// <remarks>Pure: no game, no clock, no chance. The same grid gives the same answer.</remarks>
internal sealed class GridPacker(PackingGrid grid, FindSizes finds, PackingOptions? options = null)
{
    // The places simulated for one item.
    private const int PlacesTried = 12;

    private readonly PackingOptions _options = options ?? new PackingOptions();

    public PackingGrid Grid => grid;

    /// <summary>How many more finds go in, on average, before one does not fit.</summary>
    public double Room(UInt128 used)
    {
        var fitted = 0;
        foreach (var run in finds.Sequences)
        {
            var taken = used;
            foreach (var (width, height) in run)
            {
                // (Each put as the next is in the bag: small ones from the one end, the rest from the other. Tried with the
                // best place for each it ranks layouts the same, a hundred times slower.)
                var places = grid.Places(taken, width, height);
                if (places == 0)
                    break;
                var (x, y) = grid.At(PackingGrid.First(places));
                taken |= grid.Cells(x, y, width, height);
                fitted++;
            }
        }

        return fitted / (double)finds.Sequences.Length;
    }

    /// <summary>The place for an item of the size that leaves the most room; null when none is free.</summary>
    public (int X, int Y)? PlaceFor(UInt128 used, int width, int height)
    {
        (int X, int Y)? best = null;
        var room = double.MinValue;
        // (Those that break up the least room, the first of them first: the best is among the dozen, and an empty stash page has
        // seventy places.)
        var places = new List<(int X, int Y, int Contact)>();
        for (var starts = grid.Places(used, width, height); starts != 0; starts &= starts - 1)
        {
            var (x, y) = grid.At(PackingGrid.First(starts));
            places.Add((x, y, grid.Contact(used, x, y, width, height)));
        }

        foreach (var (x, y, _) in places.OrderByDescending(p => p.Contact).Take(PlacesTried))
        {
            if (Room(used | grid.Cells(x, y, width, height)) is var after && after > room)
                (best, room) = ((x, y), after);
        }

        return best;
    }

    /// <summary>
    /// The fewest moves after which an item of the size fits, and where it goes then; no moves when it fits already, null
    /// when it fits in no layout found.
    /// </summary>
    public (IReadOnlyList<PackingMove> Moves, (int X, int Y) Place)? MakeRoomFor(IReadOnlyList<PackedItem> items, int width, int height)
    {
        var used = grid.Used(items);
        if (PlaceFor(used, width, height) is { } free)
            return ([], free);
        if (grid.Columns * grid.Rows - PackingGrid.Count(used) < width * height)
            return null;
        // One place cleared: what lies on it put elsewhere, the biggest first. Of the places, the fewest moves, then the most room.
        (IReadOnlyList<PackingMove> Moves, (int X, int Y) Place)? best = null;
        var bestRoom = double.MinValue;
        for (var starts = grid.Places(0, width, height); starts != 0; starts &= starts - 1)
        {
            var (x, y) = grid.At(PackingGrid.First(starts));
            var place = grid.Cells(x, y, width, height);
            var under = items.Where(i => (grid.Cells(i) & place) != 0).ToList();
            if (under.Exists(i => i.Fixed) || under.Count > (best?.Moves.Count ?? _options.MostMoves))
                continue;
            if (Cleared(used, place, under) is not { } cleared || cleared.Moves.Count > (best?.Moves.Count ?? int.MaxValue))
                continue;
            var room = Room(cleared.Used | place);
            if (best is null || cleared.Moves.Count < best.Value.Moves.Count || room > bestRoom)
                (best, bestRoom) = ((cleared.Moves, (x, y)), room);
        }

        if (best is not null)
            return best;
        // Else the whole grid laid out anew with it.
        var all = Arrange([.. items, new PackedItem(uint.MaxValue, 0, 0, width, height)]);
        if (all is null || Way(items, all.Where(i => i.Id != uint.MaxValue).ToList()) is not { } way)
            return null;
        var its = all.Single(i => i.Id == uint.MaxValue);
        return (way, (its.X, its.Y));
    }

    /// <summary>The moves that clear a place for one of the items (<paramref name="forItem"/>, itself left where it is); null when they cannot.</summary>
    public IReadOnlyList<PackingMove>? ClearPlace(IReadOnlyList<PackedItem> items, uint forItem, int x, int y, int width, int height)
    {
        var place = grid.Cells(x, y, width, height);
        var under = items.Where(i => i.Id != forItem && (grid.Cells(i) & place) != 0).ToList();
        return under.Exists(i => i.Fixed) ? null : Cleared(grid.Used(items), place, under)?.Moves;
    }

    // The items under a place put in the free cells off it.
    private (IReadOnlyList<PackingMove> Moves, UInt128 Used)? Cleared(UInt128 used, UInt128 place, List<PackedItem> under)
    {
        var moves = new List<PackingMove>();
        foreach (var item in under.OrderByDescending(i => i.Width * i.Height).ThenBy(i => i.Id))
        {
            // (It may overlap the place it leaves, off the place to be cleared.)
            var without = used & ~grid.Cells(item);
            if (BestContact(without | place, item.Width, item.Height) is not { } to)
                return null;
            moves.Add(new PackingMove(item.Id, item.X, item.Y, to.X, to.Y));
            used = without | grid.Cells(to.X, to.Y, item.Width, item.Height);
        }

        return (moves, used);
    }

    private (int X, int Y)? BestContact(UInt128 used, int width, int height)
    {
        (int X, int Y)? best = null;
        var most = -1;
        for (var places = grid.Places(used, width, height); places != 0; places &= places - 1)
        {
            var (x, y) = grid.At(PackingGrid.First(places));
            if (grid.Contact(used, x, y, width, height) is var contact && contact > most)
                (best, most) = ((x, y), contact);
        }

        return best;
    }

    /// <summary>The moves that win enough room to be worth making, the best first; none when none is.</summary>
    public IReadOnlyList<PackingMove> Tidy(IReadOnlyList<PackedItem> items)
    {
        // Laid out anew, and the way there; or a move at a time, each the one that wins most.
        var now = items.ToList();
        var moves = new List<PackingMove>();
        var start = Room(grid.Used(items));
        var room = start;
        while (moves.Count < _options.MostMoves)
        {
            var used = grid.Used(now);
            (int Index, int X, int Y)? best = null;
            var bestRoom = room + _options.FindsPerMove;
            for (var i = 0; i < now.Count; i++)
            {
                var item = now[i];
                if (item.Fixed)
                    continue;
                var without = used & ~grid.Cells(item);
                if (PlaceFor(without, item.Width, item.Height) is { } to && (to.X != item.X || to.Y != item.Y)
                    && Room(without | grid.Cells(to.X, to.Y, item.Width, item.Height)) is var after && after >= bestRoom)
                    (best, bestRoom) = ((i, to.X, to.Y), after);
            }

            if (best is not { } move)
                break;
            moves.Add(new PackingMove(now[move.Index].Id, now[move.Index].X, now[move.Index].Y, move.X, move.Y));
            now[move.Index] = now[move.Index] with { X = move.X, Y = move.Y };
            room = bestRoom;
        }

        if (Arrange(items) is { } anew && Way(items, anew) is { Count: > 0 } way && way.Count <= _options.MostMoves
            && Room(grid.Used(anew)) is var won && won - start >= _options.FindsPerMove * way.Count && won - way.Count * _options.FindsPerMove > room - moves.Count * _options.FindsPerMove)
            return way;
        return moves;
    }

    // The orders the items are laid out in: by size, height, width or longest side, the biggest first.
    private static readonly ImmutableArray<Func<PackedItem, (int, int)>> Orders =
    [
        i => (i.Width * i.Height, i.Height), i => (i.Height, i.Width), i => (i.Width, i.Height), i => (Math.Max(i.Width, i.Height), i.Width * i.Height),
    ];

    /// <summary>The whole grid laid out anew for the most room, the fixed ones left; null when no order tried fits them all.</summary>
    public IReadOnlyList<PackedItem>? Arrange(IReadOnlyList<PackedItem> items)
    {
        IReadOnlyList<PackedItem>? best = null;
        var most = double.MinValue;
        var still = items.Where(i => i.Fixed).ToList();
        foreach (var order in Orders)
        {
            foreach (var byContact in (ReadOnlySpan<bool>)[true, false])
            {
                var laid = new List<PackedItem>(still);
                var used = grid.Used(still);
                foreach (var item in items.Where(i => !i.Fixed).OrderByDescending(order).ThenBy(i => i.Id))
                {
                    var places = grid.Places(used, item.Width, item.Height);
                    if (places == 0)
                        break;
                    var (x, y) = byContact ? BestContact(used, item.Width, item.Height)!.Value : grid.At(PackingGrid.First(places));
                    laid.Add(item with { X = x, Y = y });
                    used |= grid.Cells(x, y, item.Width, item.Height);
                }

                if (laid.Count == items.Count && Room(used) is var room && room > most)
                    (best, most) = (laid, room);
            }
        }

        return best;
    }

    /// <summary>
    /// The moves from one layout to the other, each into cells free at that moment, so that a move undone halfway has its old
    /// place free still; null when there is no such way found (nothing has room to be set aside).
    /// </summary>
    public IReadOnlyList<PackingMove>? Way(IReadOnlyList<PackedItem> from, IReadOnlyList<PackedItem> to)
    {
        // Items of one size are alike: one that lies where another of its size should be stays.
        var target = new Dictionary<uint, (int X, int Y)>();
        foreach (var size in from.Where(i => !i.Fixed).GroupBy(i => (i.Width, i.Height)))
        {
            var places = to.Where(i => !i.Fixed && (i.Width, i.Height) == size.Key).Select(i => (i.X, i.Y)).ToList();
            foreach (var item in size.Where(i => places.Remove((i.X, i.Y))).ToList())
                target[item.Id] = (item.X, item.Y);
            foreach (var item in size.Where(i => !target.ContainsKey(i.Id)).OrderBy(i => i.Id))
            {
                target[item.Id] = places[0];
                places.RemoveAt(0);
            }
        }

        var now = from.ToList();
        var moves = new List<PackingMove>();
        void Move(int index, (int X, int Y) place)
        {
            moves.Add(new PackingMove(now[index].Id, now[index].X, now[index].Y, place.X, place.Y));
            now[index] = now[index] with { X = place.X, Y = place.Y };
        }

        bool Done(PackedItem i) => i.Fixed || (i.X, i.Y) == target[i.Id];
        var aside = new HashSet<uint>();
        while (now.Exists(i => !Done(i)))
        {
            var used = grid.Used(now);
            var next = now.FindIndex(i => !Done(i) && (used & ~grid.Cells(i) & grid.Cells(target[i.Id].X, target[i.Id].Y, i.Width, i.Height)) == 0);
            if (next >= 0)
            {
                Move(next, target[now[next].Id]);
                continue;
            }

            // Each in another's place: the smallest set aside, off the places still wanted where it can be. Once each.
            UInt128 wanted = 0;
            foreach (var i in now.Where(i => !Done(i)))
                wanted |= grid.Cells(target[i.Id].X, target[i.Id].Y, i.Width, i.Height);
            var parked = false;
            foreach (var i in now.Where(i => !Done(i) && !aside.Contains(i.Id)).OrderBy(i => i.Width * i.Height).ThenBy(i => i.Id).ToList())
            {
                var without = used;
                if ((BestContact(without | wanted, i.Width, i.Height) ?? BestContact(without, i.Width, i.Height)) is not { } place)
                    continue;
                aside.Add(i.Id);
                Move(now.FindIndex(n => n.Id == i.Id), place);
                parked = true;
                break;
            }

            if (!parked)
                return null;
        }

        return moves;
    }
}
