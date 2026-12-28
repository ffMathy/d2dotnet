using System.Collections.Frozen;
using System.Drawing;

namespace D2Dotnet.Overlay;

using Point = System.Drawing.Point;

/// <summary>The parts of the item view, each placed where the game's interface leaves room.</summary>
internal enum ItemPanel
{
    /// <summary>What the character wears: the game's slots, the empty ones too.</summary>
    Character,

    /// <summary>What the character only carries: the inventory's grid, and the stash's one line under it.</summary>
    Bag,

    /// <summary>The rows of their belt the game does not show, over the row it does, and what the character holds beside them.</summary>
    Belt,

    /// <summary>What the mercenary wears.</summary>
    Mercenary,

    /// <summary>What the character is after.</summary>
    Wishes,
}

/// <summary>A place the pointer can be on.</summary>
/// <param name="Box">Where, in the layout's units.</param>
/// <param name="Subject">What is there: an <see cref="ItemIcon"/>, the stash's <see cref="Supply"/> list or a <see cref="WishGoal"/>.</param>
/// <param name="Panel">The part it is on.</param>
internal sealed record ItemSpot(RectangleF Box, object Subject, ItemPanel Panel);

/// <summary>A row of the wish card: its name's lines and the pictures of what it takes, each had or missing.</summary>
internal sealed record WishRow(WishGoal Goal, RectangleF Box, IReadOnlyList<(PointF At, string Text)> Name, IReadOnlyList<(RectangleF Box, WishPart Part, bool Had)> Parts);

/// <summary>
/// Where every item is drawn and what is under a point: the game's own arrangement (its layout files
/// playerinventoryoriginallayouthd.json and hirelinginventorypanelhd.json, in pixels of a 2160 high screen) at the size
/// that fits the room <see cref="OverlayLayout"/> finds. Nothing here draws.
/// </summary>
internal sealed class ItemsView
{
    /// <summary>The side of a cell in the game's layouts.</summary>
    public const float GameCell = 98;

    /// <summary>The columns and rows of the inventory's grid, and the columns of a belt.</summary>
    public const int Columns = 10, Rows = 4, BeltColumns = 4;

    /// <summary>The part of the game's inventory panel with their slots.</summary>
    public static readonly Rectangle CharacterInGame = new(84, 172, 996, 706);

    /// <summary>The part of it with the grid.</summary>
    public static readonly Rectangle BagInGame = new(84, 888, 996, 410);

    /// <summary>The part of the game's mercenary panel shown: the slots, without their numbers.</summary>
    public static readonly Rectangle MercenaryInGame = new(84, 172, 996, 573);

    // The largest and smallest side of a cell, in the layout's units, and the part of the window's width kept free in the middle.
    private const float Largest = 35, Smallest = 17;
    private const double Middle = 0.5;

    private static readonly Point Grid = new(93, 897);

    /// <summary>The game's slots on their panel by its number for the place of the body; the second set's half as large between the others.</summary>
    public static readonly FrozenDictionary<int, Rectangle> Slots = new Dictionary<int, Rectangle>
    {
        [1] = new(482, 185, 196, 196), [2] = new(718, 353, 98, 98), [3] = new(482, 428, 196, 294), [4] = new(108, 232, 196, 392), [5] = new(860, 232, 196, 392),
        [6] = new(344, 770, 98, 98), [7] = new(718, 770, 98, 98), [8] = new(483, 769, 196, 98), [9] = new(859, 672, 196, 196), [10] = new(107, 672, 196, 196),
        [11] = new(344, 520, 98, 196), [12] = new(718, 520, 98, 196),
    }.ToFrozenDictionary();

    /// <summary>The mercenary's slots on theirs.</summary>
    public static readonly FrozenDictionary<int, Rectangle> MercenarySlots = new Dictionary<int, Rectangle>
    {
        [1] = new(481, 193, 196, 196), [3] = new(481, 433, 196, 294), [4] = new(108, 336, 196, 392), [5] = new(861, 336, 196, 392),
    }.ToFrozenDictionary();

    private readonly List<ItemSpot> _spots = [];
    private readonly Dictionary<ItemPanel, Rectangle> _panels = [];

    // The most rows of a belt over the one the game shows, and the room for them.
    private const int HiddenRows = 3;
    private Rectangle _belt;

    private ItemsView(float cell) => Cell = cell;

    /// <summary>The side of a cell, in the layout's units.</summary>
    public float Cell { get; }

    /// <summary>The parts with room for them, and where.</summary>
    public IReadOnlyDictionary<ItemPanel, Rectangle> Panels => _panels;

    /// <summary>Every place with something to tell.</summary>
    public IReadOnlyList<ItemSpot> Spots => _spots;

    /// <summary>The rows of the wish card, and its title's place.</summary>
    public IReadOnlyList<WishRow> Wishes { get; private set; } = [];

    /// <summary>Where the stash's line is; empty without one.</summary>
    public RectangleF Stash { get; private set; }

    /// <summary>Where what the character holds is drawn; empty when the character holds nothing.</summary>
    public RectangleF InHand { get; private set; }

    /// <summary>The zoom of the small text: 1, more where the units are small.</summary>
    public float Zoom { get; private init; } = 1;

    /// <summary>The height of a row of small text.</summary>
    public float Row => 18 * Zoom;

    /// <summary>
    /// The view of <paramref name="items"/> and <paramref name="wishes"/> in the room <paramref name="layout"/> has left, as
    /// large as every part of it fits; in a window too small for all, those that fit at the smallest. <paramref name="width"/>
    /// tells how wide the small text is, in units, at a zoom of 1.
    /// </summary>
    public static ItemsView Of(OverlayLayout layout, ItemsPanelModel? items, IReadOnlyList<WishGoal> wishes, Func<string, float> width)
    {
        var zoom = (float)Math.Max(1, 12.5 / 12.7 / layout.Scale);
        for (var cell = Largest;; cell--)
        {
            var view = new ItemsView(cell) { Zoom = zoom };
            var rows = view.RowsOf(wishes, width, out var wishHeight);
            var parts = new List<(ItemPanel Panel, Size Size)>();
            var across = (int)Math.Ceiling(CharacterInGame.Width * view.Unit);
            if (items is not null)
            {
                parts.Add((ItemPanel.Character, new Size(across, (int)Math.Ceiling(CharacterInGame.Height * view.Unit + view.Row))));
                parts.Add((ItemPanel.Bag, new Size(across, (int)Math.Ceiling(BagInGame.Height * view.Unit + view.Row + (items.Stash.Count > 0 ? view.StashLine + 4 : 0)))));
                if (items.HasMercenary)
                    parts.Add((ItemPanel.Mercenary, new Size(across, (int)Math.Ceiling(MercenaryInGame.Height * view.Unit + view.Row))));
            }

            if (wishes.Count > 0)
                parts.Add((ItemPanel.Wishes, new Size(view.WishWidth, (int)Math.Ceiling(wishHeight))));
            if (layout.PlaceAll([.. parts.Select(p => p.Size)], Middle, orSome: cell <= Smallest) is not { } boxes)
                continue;
            foreach (var ((panel, _), box) in parts.Zip(boxes))
            {
                if (box is { } at)
                    view._panels[panel] = at;
            }

            if (items is not null && (items.BeltRows > 1 || items.InHand is not null))
            {
                // (Beside the game's own belt, which shows the bottom row: always the same place, whatever else there is room for.)
                var over = layout.OverBelt;
                var held = (int)Math.Ceiling(2f * over.Height / HiddenRows) + 8;
                view._panels[ItemPanel.Belt] = new Rectangle(over.X - held, over.Y, over.Width + held, over.Height);
                view._belt = over;
            }

            view.Fill(items, rows);
            return view;
        }
    }

    /// <summary>What is at a point (in the layout's units), or null.</summary>
    public ItemSpot? At(PointF point) => _spots.Find(s => s.Box.Contains(point));

    /// <summary>Where a rectangle of the game's panel is on the view.</summary>
    public RectangleF Place(ItemPanel panel, RectangleF inGame)
    {
        var (box, part) = (_panels[panel], InGame(panel));
        return new RectangleF(box.X + (inGame.X - part.X) * Unit, box.Y + Row + (inGame.Y - part.Y) * Unit, inGame.Width * Unit, inGame.Height * Unit);
    }

    /// <summary>The part of the game's panel a part of the view is, under the row with its title.</summary>
    public static Rectangle InGame(ItemPanel panel) => panel switch { ItemPanel.Mercenary => MercenaryInGame, ItemPanel.Bag => BagInGame, _ => CharacterInGame };

    /// <summary>A cell of the inventory's grid, or the cells of an item there.</summary>
    public RectangleF Cells(int x, int y, int width = 1, int height = 1) =>
        Place(ItemPanel.Bag, new RectangleF(Grid.X + x * GameCell, Grid.Y + y * GameCell, width * GameCell, height * GameCell));

    /// <summary>A cell over the game's belt by the game's number for it: 4 to 7 the row above the one the game shows (0 to 3), and so on.</summary>
    public RectangleF BeltCell(int place)
    {
        var (row, x) = Math.DivRem(place, BeltColumns);
        var (width, height) = ((float)_belt.Width / BeltColumns, (float)_belt.Height / HiddenRows);
        return new RectangleF(_belt.X + x * width, _belt.Bottom - row * height, width, height);
    }

    /// <summary>
    /// Where the sockets of an item <paramref name="width"/> by <paramref name="height"/> cells are, as the game sets them: in
    /// one column where they fit in one, else in two with an odd one in the middle row. In cells, each socket's middle.
    /// </summary>
    public static IReadOnlyList<PointF> Sockets(int count, int width, int height)
    {
        var middle = width / 2f;
        if (width < 2 || count <= Math.Min(3, height))
            return [.. Enumerable.Range(0, count).Select(i => new PointF(middle, (i + 0.5f) * height / count))];
        var rows = (count + 1) / 2;
        var places = new List<PointF>();
        for (var row = 0; row < rows; row++)
        {
            var y = (row + 0.5f) * height / rows;
            if (count % 2 == 1 && row == rows / 2)
                places.Add(new PointF(middle, y));
            else
                places.AddRange([new PointF(middle - width / 4f, y), new PointF(middle + width / 4f, y)]);
        }

        return places;
    }

    private float Unit => Cell / GameCell;

    private float StashLine => Row + 6;

    private int WishWidth => (int)(230 * Zoom);

    private void Fill(ItemsPanelModel? items, IReadOnlyList<WishRow> rows)
    {
        if (items is not null)
        {
            if (_panels.ContainsKey(ItemPanel.Character))
                _spots.AddRange(items.Worn.Where(i => Slots.ContainsKey(i.X)).Select(i => new ItemSpot(Place(ItemPanel.Character, Slots[i.X]), i, ItemPanel.Character)));
            if (_panels.TryGetValue(ItemPanel.Bag, out var bag))
            {
                _spots.AddRange(items.Carried.Select(i => new ItemSpot(Cells(i.X, i.Y, i.Width, i.Height), i, ItemPanel.Bag)));
                if (items.Stash.Count > 0)
                {
                    Stash = new RectangleF(bag.X, bag.Bottom - StashLine, bag.Width, StashLine);
                    _spots.Add(new ItemSpot(Stash, items.Stash, ItemPanel.Bag));
                }
            }

            if (_panels.ContainsKey(ItemPanel.Mercenary))
                _spots.AddRange(items.Mercenary.Where(i => MercenarySlots.ContainsKey(i.X)).Select(i => new ItemSpot(Place(ItemPanel.Mercenary, MercenarySlots[i.X]), i, ItemPanel.Mercenary)));
            if (_panels.TryGetValue(ItemPanel.Belt, out var belt))
            {
                _spots.AddRange(items.Belt.Where(i => i.X is >= BeltColumns and < BeltColumns * (HiddenRows + 1)).Select(i => new ItemSpot(BeltCell(i.X), i, ItemPanel.Belt)));
                if (items.InHand is { } held)
                {
                    var by = Math.Min((float)belt.Height / HiddenRows, (float)belt.Height / held.Height);
                    InHand = new RectangleF(_belt.X - 8 - held.Width * by, belt.Bottom - held.Height * by, held.Width * by, held.Height * by);
                    _spots.Add(new ItemSpot(InHand, held, ItemPanel.Belt));
                }
            }
        }

        if (!_panels.TryGetValue(ItemPanel.Wishes, out var card))
            return;
        Wishes =
        [
            .. rows.Select(r => r with
            {
                Box = Moved(r.Box, card.Location), Name = [.. r.Name.Select(n => (new PointF(n.At.X + card.X, n.At.Y + card.Y), n.Text))],
                Parts = [.. r.Parts.Select(p => (Moved(p.Box, card.Location), p.Part, p.Had))],
            }),
        ];
        _spots.AddRange(Wishes.Select(r => new ItemSpot(r.Box, r.Goal, ItemPanel.Wishes)));
        static RectangleF Moved(RectangleF box, Point by) => new(box.X + by.X, box.Y + by.Y, box.Width, box.Height);
    }

    // The card's rows from its corner: a name, broken between words where it is longer than the card is wide, then small
    // pictures after it, or on rows of their own where there is no room after it.
    private List<WishRow> RowsOf(IReadOnlyList<WishGoal> wishes, Func<string, float> width, out float height)
    {
        var (pad, icon) = (6 * Zoom, Row);
        var (rows, y, right) = (new List<WishRow>(), pad + Row, WishWidth - pad);
        foreach (var goal in wishes.OrderBy(w => w.ForMercenary))
        {
            var top = y;
            var name = new List<(PointF, string)>();
            var words = goal.ForMercenary ? $"{goal.What} (mercenary)" : goal.What;
            foreach (var line in Tooltip.Broken(words, right - pad, t => width(t) * Zoom))
            {
                name.Add((new PointF(pad, y), line));
                y += Row;
            }

            var parts = new List<(RectangleF, WishPart, bool)>();
            var x = pad + width(name[^1].Item2) * Zoom + pad;
            var needed = (goal.Has.Count + goal.Missing.Count) * icon;
            y -= x + needed <= right ? Row : 0;
            x = x + needed <= right ? right - needed : pad;
            foreach (var (part, had) in goal.Has.Select(p => (p, true)).Concat(goal.Missing.Select(p => (p, false))))
            {
                if (x + icon > right + 0.5f)
                    (x, y) = (pad, y + icon);
                parts.Add((new RectangleF(x, y, icon, icon), part, had));
                x += icon;
            }

            y += Row;
            rows.Add(new WishRow(goal, new RectangleF(0, top, WishWidth, y - top), name, parts));
        }

        height = y + pad;
        return rows;
    }
}
