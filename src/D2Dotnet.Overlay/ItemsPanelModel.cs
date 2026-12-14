using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>
/// What she has on her, as the item cards show it: each item whole, what is worn first (hers, then the mercenary's), then
/// what she carries; and the plain things (potions, scrolls, keys) counted by kind.
/// </summary>
public sealed record ItemsPanelModel
{
    /// <summary>The items with a card of their own, in the order they are shown.</summary>
    public IReadOnlyList<ItemCard> Cards { get; init; } = [];

    /// <summary>The plain things with nothing to tell but their names, each kind once.</summary>
    public IReadOnlyList<Supply> Supplies { get; init; } = [];

    /// <summary>How many items the stash's tabs hold (as far as the game has read them).</summary>
    public int Stashed { get; init; }

    /// <summary>True when there is nothing to show.</summary>
    public bool IsEmpty => Cards.Count + Supplies.Count == 0;

    /// <inheritdoc/>
    public bool Equals(ItemsPanelModel? other) =>
        other is not null && Stashed == other.Stashed && Cards.SequenceEqual(other.Cards) && Supplies.SequenceEqual(other.Supplies);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Cards.Count, Supplies.Count, Stashed);
}

/// <summary>An item on a card of its own.</summary>
/// <param name="About">All there is to tell of it, in the game's words.</param>
/// <param name="Place">Where it is ("worn on the head", "the mercenary's weapon", "carried").</param>
/// <param name="Picture">Its picture from the game's files, or null without.</param>
/// <param name="Count">How many of the same she has there.</param>
/// <param name="Note">A word on it, as why it is kept ("kept for Spirit"); empty for none (see <see cref="IItemNotes"/>).</param>
public sealed record ItemCard(ItemDescription About, string Place, ItemPicture? Picture = null, int Count = 1, string Note = "")
{
    /// <summary>What sits in its sockets, as pictures, in <see cref="ItemDescription.Socketed"/>'s order; null for one without.</summary>
    public IReadOnlyList<ItemPicture?> Socketed { get; init; } = [];

    /// <inheritdoc/>
    public bool Equals(ItemCard? other) =>
        other is not null && ReferenceEquals(About, other.About) && Place == other.Place && Count == other.Count && Note == other.Note && ReferenceEquals(Picture, other.Picture);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(About.Name, Place, Count, Note);
}

/// <summary>A kind of plain thing she has: "8 Super Healing Potion".</summary>
/// <param name="Name">Its name.</param>
/// <param name="Count">How many: its number of uses, or pieces.</param>
/// <param name="Tone">The colour of its name.</param>
/// <param name="Picture">Its picture from the game's files, or null without.</param>
public sealed record Supply(string Name, int Count, ItemTone Tone = ItemTone.Plain, ItemPicture? Picture = null);
