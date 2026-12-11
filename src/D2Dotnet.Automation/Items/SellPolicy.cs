using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of docs/architecture.md (section 5.4, ISellRule): the SampleBot's ItemRules.IsToSell, IsCharm and IsGoodCharm
// and the SellingBelowGold mark, moved verbatim with their comments, over the GearEvaluator. The sale itself (what else is
// sold: spare potions, loose scrolls, clutter, an unwearable runeword, a swapped treasure; the shop's clicks) stays the
// SampleBot's TownChores.Sell until the town's sale moves. Departure from the plan's sketch (ISellRule per rule over a
// TownContext): this is the gear's one rule, asked as before; the other rules come apart with the sale.

/// <summary>What gear is sold: not worn, not kept, not a supply, not an upgrade, a good charm or a runeword's base.</summary>
public sealed class SellPolicy
{
    /// <summary>Total gold (carried and stashed) below which the bot picks up and sells magic items.</summary>
    public const int SellingBelowGold = 100_000;

    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;

    /// <summary>The sale's rule over <paramref name="gear"/>.</summary>
    /// <param name="data">The item types (charms).</param>
    /// <param name="gear">What an item is worth to her.</param>
    public SellPolicy(GameDatabase data, GearEvaluator gear)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        (_data, _gear) = (data, gear);
    }

    /// <summary>
    /// True when a carried item is to be sold: not worn, not kept, not a supply, and not an upgrade (unidentified magic
    /// items wait for identifying).
    /// </summary>
    public bool IsToSell(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Location == ItemLocation.Inventory && !KeepPolicy.IsKept(item) && !KeepPolicy.IsSupply(item) && item.Class != ItemId.Gold
               // Keys open the locked chests (every stack was sold at each visit: a key is neither kept nor a supply, and in
               // Act 3 none is sold at Ormus, so she went on without, the locked chests passed by). Extra stacks: clutter.
               && item.Class != ItemId.Key
               && (item.IsIdentified || item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique))
               && !_gear.IsUpgrade(item, player, equipped)
               && !IsGoodCharm(item, player)
               && !_gear.IsBase(item);
    }

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public bool IsCharm(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.TypeCode is { } type && _data.IsItemType(type, "char");
    }

    /// <summary>
    /// True for an identified charm worth carrying for the class (life, resistances, skills... scoring 5 or more), kept
    /// instead of sold.
    /// </summary>
    public bool IsGoodCharm(Item item, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return IsCharm(item) && _gear.Score(item, player.Class) >= 5;
    }
}
