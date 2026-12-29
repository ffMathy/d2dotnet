using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md, IKeepPolicy): the SampleBot's static keep rules of ItemRules (IsBroken,
// IsSupply, TomeOf, IsLooseScroll, IsKept, IsTreasure, IsRune), moved verbatim with their comments. Pure and static as
// they were; RuneUpgrades.IsGem was CubeRecipes.IsGem already. Departure from the plan's sketch (an IKeepPolicy with
// Decide(item, KeepContext)): the keep rules are asked as plain predicates by the sale, the loot's room and the stash, and
// none of them needs a context; a replaceable keep policy (a NIP file) comes with its first other implementation.

/// <summary>What is never sold or dropped, and what counts as a supply.</summary>
public static class KeepPolicy
{
    /// <summary>True when the item wears out and has no durability left (a broken item does nothing worn).</summary>
    public static bool IsBroken(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return (item.GetStat(StatId.MaxDurability) ?? 0) > 0 && (item.GetStat(StatId.Durability) ?? 0) == 0;
    }

    /// <summary>True for items picked up and kept whatever they are worth: gold, potions, the Identify and Town Portal scrolls.</summary>
    public static bool IsSupply(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Class is ItemId.Gold or ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal || item.IsPotion
               // Chipped and standard gems: with 3 healing and 3 mana potions, a (full) rejuvenation in the Horadric Cube.
               || item.IsChippedGem || item.IsStandardGem;
    }

    /// <summary>The tome a scroll goes into (Identify, Town Portal), or null for anything else.</summary>
    public static ItemId? TomeOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Class switch
        {
            ItemId.ScrollOfIdentify => ItemId.TomeOfIdentify,
            ItemId.ScrollOfTownPortal => ItemId.TomeOfTownPortal,
            _ => null,
        };
    }

    /// <summary>
    /// True for a scroll whose tome is carried (<paramref name="full"/>: and holds its 20): a picked-up scroll goes into
    /// a tome with room by itself, so a loose one only takes a cell (ten of them filled a quarter of the inventory).
    /// </summary>
    public static bool IsLooseScroll(Item item, IEnumerable<Item> carried, bool full) =>
        TomeOf(item) is { } tome && carried.Any(t => t.Class == tome && (!full || (t.GetStat(StatId.Quantity) ?? 0) >= 20));

    /// <summary>True for items the bot never sells: tomes, quest items, keys, antidotes, thawing and stamina potions.</summary>
    public static bool IsKept(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.Key or ItemId.HoradricCube || item.IsQuestItem
               || item.IsAntidotePotion || item.IsThawingPotion || item.IsStaminaPotion || CubeRecipes.IsGem(item.Class) || IsTreasure(item) || IsRune(item)
               // (A runeword: Leaf, made, was sold nine seconds later for 5,000 at Charsi. Bases for one are kept by the
               // runeword plans: IsRunewordBase.)
               || item.IsRuneword;
    }

    /// <summary>
    /// A unique or set item: never sold or dropped; worn, given to the mercenary, or kept in the stash until it is of use
    /// (see the Town's StashService).
    /// </summary>
    public static bool IsTreasure(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Quality is ItemQuality.Unique or ItemQuality.Set;
    }

    /// <summary>
    /// The worse copies among <paramref name="items"/> of one and the same unique or set item, the worst first: the copy with the best rolls is not among them, nor the
    /// second of a ring, as two are worn. An ethereal one and one that is not are two things: a mercenary's and a character's.
    /// </summary>
    internal static IReadOnlyList<Item> WorseCopies(IEnumerable<Item> items) =>
        [.. items.Where(i => IsTreasure(i) && i.IsIdentified && !i.IsRuneword).GroupBy(i => (i.Quality, i.FileIndex, i.IsEthereal)).Where(g => g.Count() > 1)
            .SelectMany(g => ByRolls([.. g]).SkipLast(g.First().Class == ItemId.Ring ? 2 : 1))];

    // The copies of one item, the worst rolls first: each stat as a part of the best copy's, added up. What wears off is no roll.
    private static IEnumerable<Item> ByRolls(IReadOnlyList<Item> copies)
    {
        var best = copies.SelectMany(c => c.Stats).GroupBy(s => (s.Id, s.Layer)).ToDictionary(g => g.Key, g => g.Max(s => Math.Abs((double)s.Value)));
        return copies.OrderBy(c => c.Stats.Where(s => s.Id is not (StatId.Durability or StatId.Quantity) && best[(s.Id, s.Layer)] > 0).Sum(s => s.Value / best[(s.Id, s.Layer)]));
    }

    /// <summary>A rune: always picked up and kept (runewords: Tir and Ral for a Sorceress's Leaf).</summary>
    public static bool IsRune(Item item) => RunewordCatalog.IsRune(item); // (stage 12: the library's)

    /// <summary>A rune too rare to be left on the ground, from Fal up: fetched as a quest's own item is, with a trip to town for its room when there is none.</summary>
    /// <param name="item">The item.</param>
    // (The user, 27 December 2026: "never leave it on the ground and make sure it's picked up".)
    internal static bool IsPrized(Item item) => item.Class is >= ItemId.FalRune and <= ItemId.ZodRune;

    /// <summary>The most of one kind a slot of the stash's gems and runes tabs holds: the game takes no more, and no table of it says so.</summary>
    internal const int StackSize = 99;

    /// <summary>A rune or gem whose slot in the stash holds all it can: another one has no place there. Never a rare rune, which is kept wherever it finds room.</summary>
    /// <param name="item">The rune or gem.</param>
    /// <param name="items">All the character has, the stash's stacks among them.</param>
    // (The hundredth Flawless Diamond was tried at every visit to the stash, 2 s each, and carried back out; run4393-4395, 29 December 2026.)
    internal static bool IsStackFull(Item item, IEnumerable<Item> items) =>
        (CubeRecipes.IsGem(item.Class) || IsRune(item)) && !IsPrized(item) && items.Count(i => i.Location == ItemLocation.StackedStash && i.Class == item.Class) >= StackSize;
}
