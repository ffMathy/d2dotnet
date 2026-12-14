using System.Drawing;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>
/// What she is after, on one card in the style of the items': a row to a goal, what she has for it in green and what is
/// missing in amber, hers first, then the mercenary's; the first of each is worth most.
/// </summary>
internal static class WishCards
{
    private static readonly Color Dim = Color.FromArgb(150, 145, 130), Gold = Color.FromArgb(224, 184, 90),
        Had = Color.FromArgb(120, 220, 100), Lacking = Color.FromArgb(255, 200, 95);

    /// <summary>The card of <paramref name="goals"/>; none without any.</summary>
    public static IReadOnlyList<Card> Of(IReadOnlyList<WishGoal> goals, TextWidth measure, CardMeasures measures)
    {
        if (goals.Count == 0)
            return [];
        var card = new CardWriter(measure, measures, picture: false);
        card.Line(new CardText("What she is after", Gold), CardFont.Name);
        foreach (var whose in goals.GroupBy(g => g.ForMercenary).OrderBy(g => g.Key))
        {
            if (whose.Key)
            {
                card.Rule();
                card.Line(new CardText("For the mercenary", Dim));
            }

            foreach (var goal in whose)
                Row(card, goal);
        }

        var again = new CardWriter(measure, measures, picture: false);
        again.Line(new CardText("What she is after, continued", Gold), CardFont.Name);
        return [new Card(Gold, null, card.Lines, again.Lines)];
    }

    // "Spirit · has Tal Rune · Thul Rune · needs a Crystal Sword with 4 sockets": what is in a row stands in under its name.
    private static void Row(CardWriter card, WishGoal goal)
    {
        card.Line(new CardText(goal.What, ItemCards.ColourOf(goal.Tone)));
        Parts("has", goal.Has, Had);
        Parts("needs", goal.Missing, Lacking);

        void Parts(string word, IReadOnlyList<WishPart> parts, Color ink)
        {
            if (parts.Count > 0)
                card.Flow([new CardText(word, Dim), .. parts.Select(p => new CardText(p.Count > 1 ? $"{p.Count} x {p.Name}" : p.Name, ink, p.Picture))], standsIn: true);
        }
    }
}
