using System.Drawing;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>
/// Her items as cards, in the spirit of the game's own tooltips: the name in its quality's colour, what the item is and
/// where, its numbers (blue where magic raised them), what it asks for (red where she lacks it), all it gives, what its set
/// adds, what sits in its sockets. The plain things are together on one card.
/// </summary>
internal static class ItemCards
{
    private static readonly Color Dim = Color.FromArgb(150, 145, 130), White = Color.FromArgb(235, 230, 215), Blue = Color.FromArgb(140, 155, 255),
        Red = Color.FromArgb(255, 95, 85), Green = Color.FromArgb(80, 225, 90), Amber = Color.FromArgb(255, 200, 95), Orange = Color.FromArgb(255, 175, 60);

    /// <summary>The colour the game writes a name of <paramref name="tone"/> in.</summary>
    public static Color ColourOf(ItemTone tone) => tone switch
    {
        ItemTone.Unique => Color.FromArgb(214, 196, 140),
        ItemTone.Magic => Color.FromArgb(135, 150, 255),
        ItemTone.Rare => Color.FromArgb(250, 240, 110),
        ItemTone.Set => Green,
        ItemTone.Crafted => Orange,
        ItemTone.Socketed => Color.FromArgb(170, 170, 170),
        _ => White,
    };

    /// <summary>The cards of <paramref name="items"/> in their order, the plain things last.</summary>
    public static IReadOnlyList<Card> Of(ItemsPanelModel items, TextWidth measure, CardMeasures measures)
    {
        var cards = items.Cards.Select(c => Of(c, measure, measures)).ToList();
        if (items.Supplies.Count > 0)
            cards.Add(Of(items.Supplies, measure, measures));
        return cards;
    }

    /// <summary>One item's card.</summary>
    public static Card Of(ItemCard item, TextWidth measure, CardMeasures measures)
    {
        var about = item.About;
        var colour = ColourOf(about.Tone);
        var name = item.Count > 1 ? $"{about.Name} ({item.Count})" : about.Name;
        var card = new CardWriter(measure, measures, item.Picture is not null);
        card.Line(new CardText(name, colour), CardFont.Name);
        List<CardText> what = about.Base == about.Name ? [] : [new CardText(about.Base, colour)];
        if (about.Set.Length > 0)
            what.Add(new CardText(about.Set, Green));
        card.Flow([.. what, new CardText(item.Place, Dim)]);
        card.Flow([.. about.Facts.Select(f => new CardText(f.Text, f.Bad ? Red : f.Raised ? Blue : White))]);
        card.Flow([.. about.Requirements.Select(r => new CardText(r.Text, r.Met ? Dim : Red))]);
        if (about.Modifiers.Count + about.SetBonuses.Count > 0)
            card.Rule();
        foreach (var line in about.Modifiers)
            card.Line(new CardText(line, Blue));
        foreach (var bonus in about.SetBonuses)
            card.Line(new CardText(bonus.Text, bonus.Active ? Green : Color.FromArgb(95, 130, 95)));
        if (about.Sockets > 0)
        {
            card.Rule();
            var empty = about.Sockets - about.Socketed.Count;
            List<CardText> sockets = [new CardText(about.Sockets == 1 ? "1 socket" : $"{about.Sockets} sockets", ColourOf(ItemTone.Socketed))];
            sockets.AddRange(about.Socketed.Select((s, i) => new CardText(s.Name, Orange, i < item.Socketed.Count ? item.Socketed[i] : null)));
            if (empty > 0)
                sockets.Add(new CardText(empty == about.Sockets ? "empty" : $"{empty} empty", Dim));
            card.Flow(sockets);
        }

        if (about.ItemLevel is { } level)
            card.Line(new CardText($"Item Level: {level}", Dim));
        if (item.Note.Length > 0)
            card.Line(new CardText(item.Note, Amber));
        return new Card(colour, item.Picture, card.Lines, Again(name, colour, measure, measures));
    }

    private static Card Of(IReadOnlyList<Supply> supplies, TextWidth measure, CardMeasures measures)
    {
        const string name = "Supplies";
        var card = new CardWriter(measure, measures, picture: false);
        card.Line(new CardText(name, White), CardFont.Name);
        card.Flow([.. supplies.Select(s => new CardText(s.Count > 1 ? $"{s.Count} {s.Name}" : s.Name, ColourOf(s.Tone), s.Picture))]);
        return new Card(Dim, null, card.Lines, Again(name, White, measure, measures));
    }

    private static IReadOnlyList<CardLine> Again(string name, Color colour, TextWidth measure, CardMeasures measures)
    {
        var again = new CardWriter(measure, measures, picture: false);
        again.Line(new CardText($"{name}, continued", colour), CardFont.Name);
        return again.Lines;
    }
}
