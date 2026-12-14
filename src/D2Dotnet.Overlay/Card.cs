using System.Drawing;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>The sizes of text on a card.</summary>
internal enum CardFont
{
    /// <summary>The lines of a card.</summary>
    Text,

    /// <summary>Its name.</summary>
    Name,
}

/// <summary>How wide a text is in a font, in the cards' units.</summary>
internal delegate float TextWidth(string text, CardFont font);

/// <summary>A word or more of one colour, kept on one line where it fits on one, with a small picture before it or none.</summary>
internal readonly record struct CardText(string Text, Color Ink, ItemPicture? Picture = null);

/// <summary>A piece of a line as it is drawn: the text at <paramref name="X"/> from the card's left edge.</summary>
internal readonly record struct CardPiece(float X, string Text, Color Ink, ItemPicture? Picture);

/// <summary>A line of a card: its pieces, or a thin rule across it without any.</summary>
internal sealed record CardLine(int Height, CardFont Font, IReadOnlyList<CardPiece> Pieces);

/// <summary>
/// A card: a frame in a colour, a picture at its top left, and lines of text. Its text is already broken into lines that fit
/// its width; nothing on it is cut short.
/// </summary>
/// <param name="Edge">The colour of its frame.</param>
/// <param name="Picture">Its picture, or null.</param>
/// <param name="Lines">Its lines from the top.</param>
/// <param name="Again">The lines that head its rest where it goes on in another column.</param>
internal sealed record Card(Color Edge, ItemPicture? Picture, IReadOnlyList<CardLine> Lines, IReadOnlyList<CardLine> Again);

/// <summary>
/// The measures of the cards in a window: they grow in the cards' units where those are drawn small, so the text is at
/// least <see cref="SmallestText"/> pixels high in any window.
/// </summary>
internal sealed record CardMeasures(double Zoom)
{
    /// <summary>The least size of text, in pixels of the screen.</summary>
    public const double SmallestText = 12.5;

    /// <summary>The size of the lines' text where a unit is a pixel.</summary>
    public const double TextSize = 12.7;

    /// <summary>The measures for a layout of <paramref name="scale"/> pixels to a unit.</summary>
    public static CardMeasures For(double scale) => new(Math.Max(1, SmallestText / TextSize / scale));

    /// <summary>The width of a card.</summary>
    public int Width => (int)(OverlayLayout.CardWidth * Zoom);

    /// <summary>The room between a card's frame and its text.</summary>
    public int Pad => (int)(10 * Zoom);

    /// <summary>The room between two cards.</summary>
    public int Between => (int)(12 * Zoom);

    /// <summary>The height of a rule with the room round it.</summary>
    public int Rule => (int)(9 * Zoom);

    /// <summary>The room a card's picture has at its top left, in which it is drawn whole.</summary>
    public Size Picture => new((int)(46 * Zoom), (int)(68 * Zoom));

    /// <summary>The side of a small picture in a line.</summary>
    public int Icon => (int)(17 * Zoom);

    /// <summary>How far the rest of a broken line stands in, so it is seen to belong to the line above.</summary>
    public int Hang => (int)(14 * Zoom);

    /// <summary>The height of a line.</summary>
    public int Line(CardFont font) => (int)Math.Ceiling((font == CardFont.Name ? 21 : 17) * Zoom);
}

/// <summary>Writes a card's lines: each text broken where it does not fit, beside the picture as long as it goes down.</summary>
internal sealed class CardWriter(TextWidth measure, CardMeasures measures, bool picture)
{
    private const string Separator = "  ·  ";

    private readonly List<CardLine> _lines = [];
    private readonly Color _dot = Color.FromArgb(110, 105, 95);
    private int _height;

    /// <summary>The lines so far.</summary>
    public IReadOnlyList<CardLine> Lines => _lines;

    // Where the lines begin: past the picture for a part of the card that begins beside it, so a part's lines stay in line.
    private int _left = measures.Pad + (picture ? measures.Picture.Width + measures.Pad : 0);

    private int Right => measures.Width - measures.Pad;

    /// <summary>A thin rule.</summary>
    public void Rule()
    {
        if (_height + measures.Rule >= measures.Picture.Height)
            _left = measures.Pad;
        Add(new CardLine(measures.Rule, CardFont.Text, []));
    }

    /// <summary>One text, broken between words; its further lines stand in.</summary>
    public void Line(CardText text, CardFont font = CardFont.Text) => Flow([text], font);

    /// <summary>
    /// Texts one after the other with a dot between, each whole on a line where it fits on one;
    /// <paramref name="standsIn"/>: all of it as the further lines of the one above.
    /// </summary>
    public void Flow(IReadOnlyList<CardText> texts, CardFont font = CardFont.Text, bool standsIn = false)
    {
        var pieces = new List<CardPiece>();
        float x = _left + (standsIn ? measures.Hang : 0);
        void Break(bool hang)
        {
            if (pieces.Count == 0)
                return;
            Add(new CardLine(measures.Line(font), font, pieces));
            pieces = [];
            x = _left + (hang || standsIn ? measures.Hang : 0);
        }

        foreach (var text in texts)
        {
            var icon = text.Picture is null ? 0 : measures.Icon + measures.Pad / 3;
            if (pieces.Count > 0)
            {
                var dot = measure(Separator, font);
                if (x + dot + icon + measure(text.Text, font) > Right)
                {
                    Break(hang: false);
                }
                else
                {
                    pieces.Add(new CardPiece(x, Separator, _dot, null));
                    x += dot;
                }
            }

            var (rest, first) = (text.Text, true);
            while (rest.Length > 0)
            {
                var at = x + (first ? icon : 0);
                var fits = Fits(rest, font, Right - at);
                pieces.Add(new CardPiece(x, rest[..fits].TrimEnd(), text.Ink, first ? text.Picture : null));
                x = at + measure(rest[..fits].TrimEnd(), font);
                (rest, first) = (rest[fits..].TrimStart(), false);
                if (rest.Length > 0)
                    Break(hang: true);
            }
        }

        Break(hang: false);
    }

    // How much of the text goes on a line of this width: to the last word that fits, or of a word too long for any line as many letters as fit.
    private int Fits(string text, CardFont font, float width)
    {
        if (measure(text, font) <= width)
            return text.Length;
        var fits = 0;
        for (var space = text.IndexOf(' '); space > 0 && measure(text[..space], font) <= width; space = text.IndexOf(' ', space + 1))
            fits = space;
        if (fits > 0)
            return fits;
        fits = 1;
        while (fits < text.Length && measure(text[..(fits + 1)], font) <= width)
            fits++;
        return fits;
    }

    private void Add(CardLine line)
    {
        _lines.Add(line);
        _height += line.Height;
    }
}
