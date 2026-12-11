global using Slot = D2Dotnet.Automation.Items.GearSlot;
using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

// Stage 39 of docs/architecture.md: what the bot thinks of items is the library's. The instance rules (slots, wearing,
// scores, gains, set groups, the mercenary's, the pick-up) are Items.GearEvaluator (Bot.Items); the Strength her gear
// asks is its GearStrengthGoal; the keep rules Items.KeepPolicy; the sale's rule and the charms Items.SellPolicy
// (Bot.Selling); the stash's questions Items.GearStashPolicy. Slot is the library's GearSlot (the alias above). What the
// SampleBot still calls statically stays here as one-line forwarders until stage 69.

/// <summary>The static item rules, forwarded to the library's keep and sale policies.</summary>
internal static class ItemRules
{
    /// <summary>Total gold (carried and stashed) below which the bot picks up and sells magic items.</summary>
    public const int SellingBelowGold = SellPolicy.SellingBelowGold;

    /// <summary>The gold (carried and stashed) from which gold on the ground is left lying.</summary>
    public const int GoldEnough = GearEvaluator.GoldEnough;

    /// <summary>True when the item wears out and has no durability left.</summary>
    public static bool IsBroken(Item item) => KeepPolicy.IsBroken(item);

    /// <summary>True for items picked up and kept whatever they are worth.</summary>
    public static bool IsSupply(Item item) => KeepPolicy.IsSupply(item);

    /// <summary>The tome a scroll goes into, or null.</summary>
    public static D2Dotnet.ItemId? TomeOf(Item item) => KeepPolicy.TomeOf(item);

    /// <summary>True for a scroll whose tome is carried.</summary>
    public static bool IsLooseScroll(Item item, IEnumerable<Item> carried, bool full) => KeepPolicy.IsLooseScroll(item, carried, full);

    /// <summary>True for items the bot never sells.</summary>
    public static bool IsKept(Item item) => KeepPolicy.IsKept(item);

    /// <summary>A unique or set item.</summary>
    public static bool IsTreasure(Item item) => KeepPolicy.IsTreasure(item);

    /// <summary>A rune.</summary>
    public static bool IsRune(Item item) => KeepPolicy.IsRune(item);

    /// <summary>True when the mercenary meets the item's level, strength and dexterity.</summary>
    public static bool MercenaryCanWear(Monster mercenary, Item item) => GearEvaluator.MercenaryCanWear(mercenary, item);
}
