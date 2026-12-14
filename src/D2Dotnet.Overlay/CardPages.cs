using System.Drawing;

namespace D2Dotnet.Overlay;

/// <summary>A card, or a part of one, where it is drawn (in the layout's units).</summary>
internal sealed record PlacedCard(Rectangle Box, Card Card, IReadOnlyList<CardLine> Lines, bool IsFirst);

/// <summary>
/// Cards laid out in the free columns of a window, as many pages as they take: each card in the first column with room for
/// it, in their order; one higher than any column goes on in the next.
/// </summary>
internal sealed class CardPages
{
    // Its name and a few lines at least: a column too low for them is passed over.
    private const int LeastLines = 4;

    private readonly IReadOnlyList<Rectangle> _columns;
    private readonly CardMeasures _measures;
    private readonly int _heading;
    private readonly List<IReadOnlyList<PlacedCard>> _pages = [];
    private readonly int[] _tops;
    private List<PlacedCard> _page = [];

    private CardPages(IReadOnlyList<Rectangle> columns, CardMeasures measures, int heading) =>
        (_columns, _measures, _heading, _tops) = (columns, measures, heading, new int[columns.Count]);

    /// <summary>The pages of <paramref name="cards"/> in <paramref name="columns"/>, the first <paramref name="heading"/> units of the first column kept free; none without columns.</summary>
    public static IReadOnlyList<IReadOnlyList<PlacedCard>> Arrange(IReadOnlyList<Card> cards, IReadOnlyList<Rectangle> columns, CardMeasures measures, int heading)
    {
        if (columns.Count == 0 || cards.Count == 0)
            return [];
        var pages = new CardPages(columns, measures, heading);
        pages.Start();
        var most = Enumerable.Range(0, columns.Count).Max(pages.Room);
        foreach (var card in cards)
        {
            var height = HeightOf(card.Lines, card, measures);
            if (height > most)
            {
                pages.Split(card);
                continue;
            }

            if (pages.FirstColumn(i => pages.Room(i) >= height) < 0)
                pages.Start();
            pages.Put(pages.FirstColumn(i => pages.Room(i) >= height), card, card.Lines, first: true);
        }

        return pages._pages;
    }

    /// <summary>The height of a card with these lines (and <paramref name="pictured"/>'s picture beside them).</summary>
    public static int HeightOf(IReadOnlyList<CardLine> lines, Card? pictured, CardMeasures measures) =>
        Math.Max(lines.Sum(l => l.Height), pictured?.Picture is null ? 0 : measures.Picture.Height) + 2 * measures.Pad;

    /// <summary>How long a page stays: long enough to read its lines.</summary>
    public static TimeSpan TimeFor(IReadOnlyList<PlacedCard> page) => TimeSpan.FromSeconds(Math.Clamp(page.Sum(c => c.Lines.Count) * 0.45, 8, 25));

    private void Start()
    {
        _pages.Add(_page = []);
        for (var i = 0; i < _tops.Length; i++)
            _tops[i] = _columns[i].Top + (i == 0 ? _heading : 0);
    }

    private int Room(int column) => _columns[column].Bottom - _tops[column];

    private int FirstColumn(Func<int, bool> fits) => Enumerable.Range(0, _tops.Length).FirstOrDefault(fits, -1);

    private void Put(int column, Card card, IReadOnlyList<CardLine> lines, bool first)
    {
        var height = HeightOf(lines, first ? card : null, _measures);
        _page.Add(new PlacedCard(new Rectangle(_columns[column].X, _tops[column], _measures.Width, height), card, lines, first));
        _tops[column] += height + _measures.Between;
    }

    // Higher than any column: its lines over as many columns as they take, its name on each.
    private void Split(Card card)
    {
        for (var from = 0; from < card.Lines.Count;)
        {
            var first = from == 0;
            var least = Math.Min(LeastLines, card.Lines.Count - from);
            var column = FirstColumn(i => Fitting(card, from, Room(i)) >= least);
            if (column < 0 && _page.Count > 0)
            {
                Start();
                continue;
            }

            // (No column has room for that much even when empty: the highest takes what it can.)
            if (column < 0)
                column = Enumerable.Range(0, _tops.Length).MaxBy(Room);
            var count = Math.Max(1, Fitting(card, from, Room(column)));
            Put(column, card, [.. first ? [] : card.Again, .. card.Lines.Skip(from).Take(count)], first);
            from += count;
        }
    }

    // How many of the card's lines from this one on go into the room, under its name.
    private int Fitting(Card card, int from, int room)
    {
        var height = from == 0 ? 2 * _measures.Pad : HeightOf(card.Again, null, _measures);
        var count = 0;
        while (from + count < card.Lines.Count && (height += card.Lines[from + count].Height) <= room)
            count++;
        return count;
    }
}
