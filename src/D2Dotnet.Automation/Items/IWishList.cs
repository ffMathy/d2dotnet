using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What an item is wanted for.</summary>
public enum WishKind
{
    /// <summary>A quest's item.</summary>
    Quest,

    /// <summary>The tomes and the Horadric Cube.</summary>
    Tool,

    /// <summary>Keys for the locked chests.</summary>
    Key,

    /// <summary>A potion or a scroll.</summary>
    Supply,

    /// <summary>A rune.</summary>
    Rune,

    /// <summary>A gem.</summary>
    Gem,

    /// <summary>The base of a runeword.</summary>
    Base,

    /// <summary>The plain item Charsi's imbue is for.</summary>
    Imbue,

    /// <summary>Better than what the character wears, alone or with what the character has beside it.</summary>
    Gear,

    /// <summary>Better than what the mercenary wears.</summary>
    MercenaryGear,

    /// <summary>Better than what the character or the mercenary wears, once a few levels are gained.</summary>
    LaterGear,

    /// <summary>What the character wore before, kept until what replaced it has proven itself.</summary>
    FormerGear,

    /// <summary>The base, the jewel or the gem of a craft worth making in the Horadric Cube.</summary>
    Craft,

    /// <summary>A charm that helps them, carried.</summary>
    Charm,

    /// <summary>A unique or set item of no use now; the worst of them makes way when the stash is full.</summary>
    Treasure,
}

/// <summary>Why an item the character has, or could have, is wanted.</summary>
/// <param name="Kind">What it is for.</param>
/// <param name="Reason">The reason as a player would say it: "a base for their Spirit".</param>
public sealed record Wish(WishKind Kind, string Reason);

/// <summary>Something the character is still looking for.</summary>
/// <param name="Kind">What it is for.</param>
/// <param name="What">What is looked for, as a player would say it: "an Ort rune".</param>
/// <param name="Reason">Why: "for their Spirit".</param>
/// <param name="Count">How many are still wanted.</param>
public sealed record OpenWish(WishKind Kind, string What, string Reason, int Count = 1);

/// <summary>
/// What the character wants now and why: the one answer for every place that picks up, keeps, stashes, swaps, sells, drops, cubes or
/// buys an item. What is on it is never sold and never dropped; what is owned beyond what is wanted is not on it.
/// </summary>
/// <remarks>
/// Default <see cref="WishList"/>, worked out from their plans. Register one of your own before <c>AddD2Automation</c>, and
/// every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IWishList"/></example>
public interface IWishList
{
    /// <summary>Why <paramref name="item"/> (theirs, on the ground or in a shop) is wanted; null: it is not, or the character has enough of its kind.</summary>
    Wish? For(Item item);

    /// <summary>The reasons last given for the items of this game, by item; for the panel, from any thread.</summary>
    IReadOnlyDictionary<UnitId, Wish> Reasons { get; }

    /// <summary>What the character is still looking for, as of the last <see cref="Refresh"/>; for the panel, from any thread.</summary>
    IReadOnlyList<OpenWish> Open { get; }

    /// <summary>How many of a rune the runewords aimed at take: never cubed up.</summary>
    int Needed(ItemId rune);

    /// <summary>What the character is looking for worked out again (in town: the runewords are weighed); what is new and what was met is logged.</summary>
    void Refresh();
}
