using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

/// <summary>
/// What she has on her, as the items card shows it: what she carries with what each gives, the plain things (tomes, runes,
/// keys) named together, the potions of her belt counted, and what she wears.
/// </summary>
public sealed record ItemsPanelModel
{
    /// <summary>The carried items that give something (charms, gear found), nearest the top of the inventory first.</summary>
    public IReadOnlyList<ItemLine> Carried { get; init; } = [];

    /// <summary>The carried things with nothing to tell but their names, each kind once with its number: "Key x3".</summary>
    public IReadOnlyList<string> Plain { get; init; } = [];

    /// <summary>The belt's potions counted, "8 Super Healing Potion".</summary>
    public IReadOnlyList<string> Belt { get; init; } = [];

    /// <summary>What she wears.</summary>
    public IReadOnlyList<ItemLine> Worn { get; init; } = [];

    /// <summary>How many items the stash's tabs hold (as far as the game has read them).</summary>
    public int Stashed { get; init; }

    /// <summary>True when there is nothing to show.</summary>
    public bool IsEmpty => Carried.Count + Plain.Count + Belt.Count + Worn.Count == 0;

    /// <inheritdoc/>
    public bool Equals(ItemsPanelModel? other) =>
        other is not null && Stashed == other.Stashed && Carried.SequenceEqual(other.Carried) && Plain.SequenceEqual(other.Plain)
        && Belt.SequenceEqual(other.Belt) && Worn.SequenceEqual(other.Worn);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Carried.Count, Plain.Count, Belt.Count, Worn.Count, Stashed);
}

/// <summary>An item on the items card.</summary>
/// <param name="Name">Its name ("Magefist").</param>
/// <param name="Base">Its base item's name when that says more ("Light Gauntlets"), else empty.</param>
/// <param name="Quality">Its quality, which colours the name.</param>
/// <param name="IsRuneword">True for a runeword.</param>
/// <param name="Specs">What it gives, in the game's words, joined: "+20% Faster Cast Rate · Regenerate Mana 25%".</param>
public sealed record ItemLine(string Name, string Base, ItemQuality Quality, bool IsRuneword, string Specs);
