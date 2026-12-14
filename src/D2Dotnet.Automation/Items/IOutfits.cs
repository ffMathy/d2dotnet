using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>A whole outfit: everything worn at once, weighed together.</summary>
/// <param name="Pieces">What is worn, in the order it can be put on in (a ring's Strength before the sword it lets her hold).</param>
/// <param name="Worth">What it is worth together, in about points of life (see <see cref="GearValue"/>).</param>
public sealed record Outfit(IReadOnlyList<Item> Pieces, double Worth)
{
    /// <summary>The weapon or claw held in the off hand, by a class that can; null for none.</summary>
    public Item? OffHandWeapon { get; init; }

    /// <summary>True when the item is in it.</summary>
    public bool Holds(UnitId item) => Pieces.Any(p => p.Id == item);
}

/// <summary>What pieces would add: the best outfit with them against the best without.</summary>
/// <param name="Gain">What the best outfit gains by them; 0 when none of them is in it.</param>
/// <param name="With">The best outfit with them to choose from.</param>
/// <param name="Without">The best outfit of what there is now.</param>
public sealed record OutfitGain(double Gain, Outfit With, Outfit Without)
{
    /// <summary>The difference in a player's words: "a Broad Sword with a Tower Shield beats the Claymore: faster casts, +25 fire resistance".</summary>
    public string Why { get; init; } = "";
}

/// <summary>Something on offer, and what it costs.</summary>
/// <param name="Item">The item.</param>
/// <param name="Price">Its price in gold.</param>
public sealed record OutfitOffer(Item Item, int Price);

/// <summary>What is best bought.</summary>
/// <param name="Items">One piece, or two that are worth it together (a sword and a shield for a staff).</param>
/// <param name="Price">What they cost together.</param>
/// <param name="Gain">What they add.</param>
public sealed record OutfitPurchase(IReadOnlyList<Item> Items, int Price, OutfitGain Gain);

/// <summary>
/// Which outfit is best of everything there is: all combinations of weapon and off hand or a two-handed weapon, helm, armour,
/// gloves, boots, belt, amulet and two rings, weighed whole: the skills of her build, life and mana, resistances to the cap,
/// cast, recovery and block rates by the steps they work in, sets' bonuses, charms, and whether it can be put on at all.
/// Ask this, not a comparison of one slot, whenever the worth of a piece to her is the question.
/// </summary>
/// <remarks>
/// Default <see cref="OutfitPlanner"/>, by the needs and the hands (<see cref="Characters.HandRules"/>) of the class's profile;
/// its answer is kept until her items, level or stats change.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IOutfits"/></example>
public interface IOutfits
{
    /// <summary>The best outfit of everything she wears, carries and has in the stash now.</summary>
    Outfit Best();

    /// <summary>
    /// What <paramref name="pieces"/> would add for her, all of them to be had: one on the ground or in a shop, one still to be
    /// made or crafted (made up as an item), or several together.
    /// </summary>
    OutfitGain Adds(params IReadOnlyList<Item> pieces);

    /// <summary>What <paramref name="pieces"/> would add for the mercenary, beside what he wears and what she does not need; null without one.</summary>
    OutfitGain? AddsForMercenary(params IReadOnlyList<Item> pieces);

    /// <summary>
    /// True for an item to keep: part of her best outfit now, of the one a few levels on, or of the one she would wear with a
    /// hand free (a fine shield waits for its sword).
    /// </summary>
    bool Keeps(Item item);

    /// <summary>The pieces the game would not let her wear: left out of every outfit for the rest of this game.</summary>
    void Refuse(UnitId piece);

    /// <summary>The best buy of <paramref name="offers"/> for her with <paramref name="gold"/> to spend, two together included; null for none worth it.</summary>
    OutfitPurchase? BestBuy(IReadOnlyList<OutfitOffer> offers, long gold);
}
