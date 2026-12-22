using System.Drawing;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

using Point = System.Drawing.Point;

/// <summary>A word or more of one colour on a tooltip.</summary>
internal readonly record struct TipText(string Text, Color Ink);

/// <summary>What stands on a line of its own on a tooltip: one text, or several with a dot between; none is a thin rule across.</summary>
internal sealed record TipLine(params TipText[] Texts);

/// <summary>A piece of a laid out line: <paramref name="X"/> from the tooltip's left edge, on the line at <paramref name="Y"/> from its top.</summary>
internal readonly record struct TipPiece(float X, float Y, string Text, Color Ink);

/// <summary>
/// The game's own tooltip (_profilehd.json's TooltipStyle): centred lines in its title font over a black three quarters
/// solid, as large as the game draws it in a window of this height, over the item and pushed back on to the screen. All in
/// pixels of the window.
/// </summary>
/// <param name="Box">Where it is.</param>
/// <param name="Em">The size of its font.</param>
/// <param name="Pieces">Its text.</param>
/// <param name="Rules">Where a rule crosses it, from its top.</param>
internal sealed record Tooltip(Rectangle Box, float Em, IReadOnlyList<TipPiece> Pieces, IReadOnlyList<float> Rules)
{
    /// <summary>The height of a line to the size of the font, as measured on the game's.</summary>
    public const float Pitch = 54.5f / 48;

    private const string Dot = "  ·  ";

    // (36 points on a 2160 high screen, the room round the text, and the widest line, in its pixels.)
    private const float GameEm = 48, PadX = 20, PadY = 12, Widest = 1500, SmallestEm = 13;

    /// <summary>
    /// The tooltip of <paramref name="lines"/> over <paramref name="item"/> in a window of <paramref name="window"/>: every
    /// word on it, broken between words; smaller only where it would be higher than the window. <paramref name="width"/> tells
    /// how wide a text is in a font of size 1.
    /// </summary>
    public static Tooltip Over(RectangleF item, Size window, IReadOnlyList<TipLine> lines, Func<string, float> width)
    {
        var unit = window.Height / 2160f;
        var em = Math.Max(SmallestEm, GameEm * unit);
        while (true)
        {
            var (padX, padY, line) = (PadX * unit, PadY * unit, em * Pitch);
            var room = Math.Min(window.Width - 2 * padX - 2, Math.Max(Widest * unit, lines.Any(l => l.Texts.Length > 12) ? window.Width * 0.7f : 0));
            var (rows, rules, y) = (new List<(float Y, List<TipText> Texts)>(), new List<float>(), padY);
            foreach (var told in lines)
            {
                if (told.Texts.Length == 0)
                {
                    rules.Add(y + padY);
                    y += 2 * padY;
                    continue;
                }

                foreach (var row in Rows(told.Texts, room, t => width(t) * em))
                {
                    rows.Add((y, row));
                    y += line;
                }
            }

            var size = new Size((int)Math.Ceiling(Math.Min(window.Width, rows.Max(r => r.Texts.Sum(t => width(t.Text) * em)) + 2 * padX)), (int)Math.Ceiling(y + padY));
            if (size.Height > window.Height && em > 4)
            {
                em *= Math.Max(0.8f, Math.Min(0.97f, (float)window.Height / size.Height));
                continue;
            }

            var at = new Point((int)(item.X + (item.Width - size.Width) / 2), (int)item.Y - size.Height);
            var box = new Rectangle(new Point(Math.Clamp(at.X, 0, window.Width - size.Width), Math.Clamp(at.Y, 0, Math.Max(0, window.Height - size.Height))), size);
            var pieces = new List<TipPiece>();
            foreach (var (top, texts) in rows)
            {
                var x = (size.Width - texts.Sum(t => width(t.Text) * em)) / 2;
                foreach (var text in texts)
                {
                    pieces.Add(new TipPiece(x, top, text.Text, text.Ink));
                    x += width(text.Text) * em;
                }
            }

            return new Tooltip(box, em, pieces, rules);
        }
    }

    /// <summary>A text broken between words into lines no wider than <paramref name="room"/>; a word too wide for any line between letters.</summary>
    public static IReadOnlyList<string> Broken(string text, float room, Func<string, float> width)
    {
        var lines = new List<string>();
        while (text.Length > 0)
        {
            var fits = text.Length;
            if (width(text) > room)
            {
                fits = 0;
                for (var space = text.IndexOf(' '); space > 0 && width(text[..space]) <= room; space = text.IndexOf(' ', space + 1))
                    fits = space;
                if (fits == 0)
                {
                    fits = 1;
                    while (fits < text.Length && width(text[..(fits + 1)]) <= room)
                        fits++;
                }
            }

            lines.Add(text[..fits].TrimEnd());
            text = text[fits..].TrimStart();
        }

        return lines;
    }

    // Texts one after the other with a dot between, each whole where it fits on a line.
    private static IEnumerable<List<TipText>> Rows(IReadOnlyList<TipText> texts, float room, Func<string, float> width)
    {
        var (row, taken) = (new List<TipText>(), 0f);
        foreach (var text in texts)
        {
            var lines = Broken(text.Text, room, width);
            for (var i = 0; i < lines.Count; i++)
            {
                var (wide, dot) = (width(lines[i]), row.Count > 0 ? width(Dot) : 0);
                if (row.Count > 0 && (i > 0 || taken + dot + wide > room))
                {
                    yield return row;
                    (row, taken, dot) = ([], 0, 0);
                }

                if (row.Count > 0)
                    row.Add(new TipText(Dot, TipWords.Dim));
                row.Add(text with { Text = lines[i] });
                taken += dot + wide;
            }
        }

        if (row.Count > 0)
            yield return row;
    }
}

/// <summary>What a tooltip says: an item as the game tells it, line by line in the game's order and colours; the stash; a wish.</summary>
internal static class TipWords
{
    // The game's colours (_profilehd.json).
    private static readonly Color White = Color.FromArgb(240, 240, 240), Red = Color.FromArgb(252, 70, 70), Green = Color.FromArgb(0, 252, 0), Blue = Color.FromArgb(110, 110, 255),
        Gold = Color.FromArgb(199, 179, 119), Yellow = Color.FromArgb(255, 255, 100), Orange = Color.FromArgb(255, 168, 0);

    /// <summary>The grey of what is not the item's own: the game's for its hints.</summary>
    public static readonly Color Dim = Color.FromArgb(148, 148, 148);

    /// <summary>The colour the game writes a name of <paramref name="tone"/> in.</summary>
    public static Color ColourOf(ItemTone tone) => tone switch
    {
        ItemTone.Unique => Gold,
        ItemTone.Magic => Blue,
        ItemTone.Rare => Yellow,
        ItemTone.Set => Green,
        ItemTone.Crafted => Orange,
        ItemTone.Socketed => Dim,
        _ => White,
    };

    /// <summary>The lines about what a spot shows.</summary>
    public static IReadOnlyList<TipLine> Of(object subject) => subject switch
    {
        ItemIcon item => Of(item),
        WishGoal goal => Of(goal),
        IReadOnlyList<Supply> stash => [One($"In the stash: {stash.Sum(s => s.Count)}", Gold), Kinds(stash)],
        _ => [],
    };

    private static List<TipLine> Of(ItemIcon item)
    {
        var about = item.About;
        var colour = ColourOf(about.Tone);
        var lines = new List<TipLine> { One(about.Name, colour) };
        // (A magic item's name has its base in it.)
        if (!about.Name.Contains(about.Base, StringComparison.Ordinal))
            lines.Add(One(about.Base, colour));
        if (about.Hint.Length > 0)
            lines.Add(One(about.Hint, White));
        lines.AddRange(about.Facts.Select(f => One(f.Text, f.Bad ? Red : f.Raised ? Blue : White)));
        lines.AddRange(about.Requirements.Select(r => One(r.Text, r.Met ? White : Red)));
        if (about.WeaponClass.Length > 0)
            lines.Add(One(about.WeaponClass, White));
        lines.AddRange(about.Modifiers.Select(m => One(m, Blue)));
        if (about.State.Length > 0)
            lines.Add(One(about.State, Blue));
        lines.AddRange(about.SetBonuses.Select(b => One(b.Text, b.Active ? Green : Dim)));
        if (about.SetPieces.Count > 0)
        {
            lines.Add(new TipLine());
            lines.Add(One(about.Set, Gold));
            lines.AddRange(about.SetPieces.Select(p => One(p.Name, p.Worn ? Green : Red)));
        }

        // (Under a rule, as the game has its hints: what it does not tell itself.)
        List<TipLine> more = item.Where.Length > 0 ? [One(item.Where, Dim)] : [];
        if (about.Socketed.Count > 0)
            more.Add(new TipLine([new TipText("Holds", Dim), .. about.Socketed.Select(s => new TipText(s.Name, Orange))]));
        if (item.Holds.Count > 0)
            more.Add(Kinds(item.Holds));
        if (item.Note.Length > 0)
            more.Add(One(item.Note, Orange));
        if (more.Count > 0)
            lines.AddRange([new TipLine(), .. more]);
        return lines;
    }

    private static List<TipLine> Of(WishGoal goal)
    {
        var lines = new List<TipLine> { One(goal.What, ColourOf(goal.Tone)), One(goal.ForMercenary ? "for the mercenary" : "for them", Dim) };
        lines.AddRange(goal.Has.Select(p => One($"Has {Counted(p)}", Green)));
        lines.AddRange(goal.Missing.Select(p => One($"Needs {Counted(p)}", Red)));
        return lines;
    }

    private static TipLine Kinds(IReadOnlyList<Supply> kinds) => new([.. kinds.Select(k => new TipText(k.Count > 1 ? $"{k.Count} {k.Name}" : k.Name, ColourOf(k.Tone)))]);

    private static string Counted(WishPart part) => part.Count > 1 ? $"{part.Count} {part.Name}" : part.Name;

    private static TipLine One(string text, Color ink) => new(new TipText(text, ink));
}
