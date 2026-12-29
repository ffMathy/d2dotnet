using System.Drawing;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

/// <summary>Which edge of the window a card belongs to.</summary>
internal enum OverlaySide
{
    /// <summary>The left edge.</summary>
    Left,

    /// <summary>The right edge.</summary>
    Right,
}

/// <summary>
/// Where the overlay's cards go in a window of any size and shape: in the space the game's own interface leaves free.
/// The game scales its interface by the window's height alone (its layouts are drawn for a 2160 pixels high screen) and
/// hangs each part on an edge or the middle, so what it covers is known for every size; the cards are placed round it,
/// round each other and clear of them.
/// </summary>
/// <remarks>
/// Every rectangle here is in the overlay's own units: pixels divided by <see cref="Scale"/>. The cards are drawn in
/// those units, so a card keeps its proportions from a small window to a 4K full screen.
/// </remarks>
internal sealed class OverlayLayout
{
    /// <summary>The height the cards were drawn for: there one unit is one pixel.</summary>
    public const double DesignHeight = 1387;

    /// <summary>The smallest scale: below it the text could not be read, so a small window gets fewer lines rather than smaller ones.</summary>
    public const double SmallestScale = 0.8;

    /// <summary>The room kept between a card and anything else.</summary>
    public const int Gap = 8;

    private const double GameHeight = 2160;

    private readonly List<Rectangle> _taken = [];
    private readonly Rectangle? _left, _right;

    private OverlayLayout(Size window, OpenMenus menus, Point? character, int companions)
    {
        Window = window;
        // (A window narrower than the game allows still has both edges' cards: each at most 0.34 of the width.)
        Scale = Math.Min(Math.Max(window.Height / DesignHeight, SmallestScale), window.Width * 0.34 / CardWidth);
        Width = (int)(window.Width / Scale);
        Height = (int)(window.Height / Scale);
        var unit = window.Height / GameHeight / Scale;
        Rectangle Part(double x, double y, double width, double height) =>
            Rectangle.FromLTRB((int)Math.Floor(x * unit), (int)Math.Floor(y * unit), (int)Math.Ceiling((x + width) * unit), (int)Math.Ceiling((y + height) * unit));
        var right = window.Width / (window.Height / GameHeight);
        var middle = right / 2;

        // The game's parts, from its layout files (data/global/ui/layouts/*hd.json), in its 2160-high units.
        // The mercenary's portrait and those of summoned companions, each 120 wide from (46, 41), 204 apart in a row, the
        // name under each (hireablespanelhd). (Taken as a column, the second one, a Warlock's Goatman beside their mercenary,
        // was under the character's card, its name over their strength: 19 December 2026.) The cards are under the row, never beside it: a
        // summoner's allies take the whole width of the window.
        Portraits = companions > 0 ? Part(40, 30, 136 + (204 * (companions - 1)), 210) : Rectangle.Empty;
        // The name and life of the monster aimed at, its traits under them and what it is immune to under those (hudmonsterhealthhd): as wide as the name.
        // (Two lines were kept clear, and a unique's immunities in Hell stood behind the card of what the character does: 28 December 2026.)
        MonsterName = Part(middle - 620, 50, 1240, 195);
        // The life and mana globes, the skills and the belt (hudpanelhd): 2952 wide, its highest part 350 above the bottom.
        Controls = Part(middle - 1476, GameHeight - 412, 2952, 412);
        // The buttons of points not spent and of the quest log over it (hudpanelhd): they come and go.
        PointButtons = Part(middle - 1060, GameHeight - 790, 2110, 380);
        // Over the game's belt (hudpanelhd: its first cell at 262 from the middle, 125 from one to the next), between the globes, down to
        // the experience bar: free, though within the box round the globes.
        OverBelt = Part(middle + 249, GameHeight - 397, 500, 180);
        if (companions > 0)
            _taken.Add(Portraits);
        _taken.AddRange([MonsterName, Controls, PointButtons]);
        // The game's name, the area and the difficulty at the top right while the map is shown (hudwarningshd).
        if (menus.MapShown)
            _taken.Add(Part(right - 760, 0, 760, 420));
        // The side panels (_profilehd): 1162 by 1507, 651 above 0.397 of the height, with their frames round them.
        if (menus.Character || menus.Stash || menus.NpcShop || menus.Cube || menus.QuestLog || menus.Waypoint || menus.Anvil)
            _taken.Add((_left = Part(0, 0.397 * GameHeight - 690, 1440, 1590)).Value);
        if (menus.Inventory || menus.SkillTree)
            _taken.Add((_right = Part(right - 1436, 0.397 * GameHeight - 690, 1436, 1590)).Value);
        if (character is { } at)
        {
            var (x, y) = ((int)(at.X / Scale), (int)(at.Y / Scale));
            Character = new Rectangle(x - 80, y - 130, 160, 190);
            _taken.Add(Character.Value);
        }
    }

    /// <summary>The width of a card.</summary>
    public const int CardWidth = 400;

    /// <summary>The window's size, in pixels.</summary>
    public Size Window { get; }

    /// <summary>Pixels to a unit of the cards.</summary>
    public double Scale { get; }

    /// <summary>The window's width, in units.</summary>
    public int Width { get; }

    /// <summary>The window's height, in units.</summary>
    public int Height { get; }

    /// <summary>The row of the mercenary's and companions' portraits; empty with none.</summary>
    public Rectangle Portraits { get; }

    /// <summary>Where the game writes the name of the monster aimed at.</summary>
    public Rectangle MonsterName { get; }

    /// <summary>The globes, the skills and the belt.</summary>
    public Rectangle Controls { get; }

    /// <summary>The room right over the game's belt, a column of it over each of the game's; within <see cref="Controls"/>, and clear of the globes.</summary>
    public Rectangle OverBelt { get; }

    /// <summary>The buttons of unspent points and the quest log, over <see cref="Controls"/>.</summary>
    public Rectangle PointButtons { get; }

    /// <summary>Their own place, kept clear.</summary>
    public Rectangle? Character { get; }

    /// <summary>Everything the game draws and every card placed so far.</summary>
    public IReadOnlyList<Rectangle> Taken => _taken;

    /// <summary>
    /// The layout of a window of <paramref name="window"/> pixels with <paramref name="menus"/> open, them at
    /// <paramref name="character"/> (its pixels) and the game's portraits of <paramref name="companions"/> (their mercenary and their
    /// summons) kept clear.
    /// </summary>
    public static OverlayLayout Of(Size window, OpenMenus menus = default, Point? character = null, int companions = 1) => new(window, menus, character, companions);

    /// <summary>
    /// The card at the top of the window's middle, <paramref name="width"/> wide (at most the window's) and
    /// <paramref name="height"/> high, under the name of the monster aimed at (<see cref="MonsterName"/>), which the game
    /// writes there; it is taken, so no other card goes where it grows.
    /// </summary>
    public Rectangle PlaceTopMiddle(int width, int height)
    {
        width = Math.Min(width, Width - 2 * Gap);
        var box = new Rectangle((Width - width) / 2, MonsterName.Bottom + Gap, width, height);
        _taken.Add(box);
        return box;
    }

    /// <summary>
    /// The widest stretch of the window's top <paramref name="height"/> units the game leaves free (the strip of quests);
    /// null when none is at least <paramref name="least"/> wide.
    /// </summary>
    public Rectangle? PlaceStrip(int height, int least = 240)
    {
        var edges = _taken.Where(t => t.Top < height).OrderBy(t => t.Left).ToList();
        var (best, from) = (default(Rectangle), Gap);
        foreach (var part in edges.Append(new Rectangle(Width, 0, 1, height)))
        {
            if (part.Left - Gap - from > best.Width)
                best = new Rectangle(from, 0, part.Left - Gap - from, height);
            from = Math.Max(from, part.Right + Gap);
        }

        if (best.Width < least)
            return null;
        _taken.Add(best);
        return best;
    }

    /// <summary>
    /// A place for a card <see cref="CardWidth"/> wide on <paramref name="side"/>, <paramref name="wanted"/> high, or as high
    /// as fits from <paramref name="least"/>: the topmost free one, nearest the edge, or the lowest when
    /// <paramref name="fromBottom"/>. Only a card that <paramref name="mayMove"/> goes towards the middle, when a panel of the
    /// game's covers its side; the others wait until it closes.
    /// </summary>
    public Rectangle? Place(OverlaySide side, int wanted, int least, bool fromBottom = false, bool mayMove = false)
    {
        var covered = (side == OverlaySide.Left ? _left : _right) is not null;
        var reach = mayMove && covered ? Width - CardWidth - Gap : Gap;
        Rectangle? best = null;
        for (var step = Gap; step < reach + 4; step += 4)
        {
            var off = Math.Min(step, reach);
            var x = side == OverlaySide.Left ? off : Width - CardWidth - off;
            foreach (var (top, bottom) in Free(x, CardWidth))
            {
                var height = Math.Min(wanted, bottom - top);
                var y = fromBottom ? bottom - height : top;
                // (The most of the card first, then nearest the top, or the bottom.)
                if (height < least || best is { } had && (height < had.Height || height == had.Height && (fromBottom ? y <= had.Y : y >= had.Y)))
                    continue;
                best = new Rectangle(x, y, CardWidth, height);
            }
        }

        if (best is { } place)
            _taken.Add(place);
        return best;
    }

    /// <summary>
    /// A place for each of <paramref name="sizes"/> in turn, whole: the right side from the edge inwards, then the left, the
    /// topmost room in each column. The middle of the window, <paramref name="middle"/> of its width, is left free (it is
    /// where the character plays); in a narrow window each side still has the one column at its edge. Null when there is not room for
    /// all; with <paramref name="orSome"/> those without are null instead.
    /// </summary>
    public IReadOnlyList<Rectangle?>? PlaceAll(IReadOnlyList<Size> sizes, double middle, bool orSome)
    {
        var (before, places) = (_taken.Count, new List<Rectangle?>());
        foreach (var size in sizes)
        {
            Rectangle? place = null;
            foreach (var x in Across(size.Width, middle))
            {
                if (Free(x, size.Width).Where(f => f.Bottom - f.Top >= size.Height).Select(f => (int?)f.Top).FirstOrDefault() is not { } top)
                    continue;
                place = new Rectangle(new System.Drawing.Point(x, top), size);
                _taken.Add(place.Value);
                break;
            }

            if (place is null && !orSome)
            {
                _taken.RemoveRange(before, _taken.Count - before);
                return null;
            }

            places.Add(place);
        }

        return places;
    }

    // The columns this wide, beside the middle that is kept free.
    private IEnumerable<int> Across(int width, double middle)
    {
        var edge = Width - Gap - width;
        for (var x = edge; x == edge || x >= Width * (1 + middle) / 2; x -= width + Gap)
            yield return x;
        edge = Gap;
        for (var x = edge; x == edge || x + width <= Width * (1 - middle) / 2; x += width + Gap)
            yield return x;
    }

    // The free stretches of the column a card at x would stand in, from the top.
    private IEnumerable<(int Top, int Bottom)> Free(int x, int width)
    {
        var from = Gap;
        foreach (var part in _taken.Where(t => t.Left < x + width + Gap && t.Right > x - Gap).OrderBy(t => t.Top))
        {
            if (part.Top - Gap > from)
                yield return (from, part.Top - Gap);
            from = Math.Max(from, part.Bottom + Gap);
        }

        if (Height - Gap > from)
            yield return (from, Height - Gap);
    }
}
